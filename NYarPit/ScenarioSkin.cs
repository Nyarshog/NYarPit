using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Data.Files;

namespace SamplePlugin;

// Reskin > Misc. > Main Scenario. Border in screen pixels.
[Serializable]
public class ScenarioLook
{
    public bool Enabled { get; set; } = true;
    public SkinPlace Place { get; set; } = new();
    public int Border { get; set; } = 1;
    public Vector4 BackColor { get; set; } = new(0.12f, 0.12f, 0.12f, 1f);
    public Vector4 HoverColor { get; set; } = new(0.25f, 0.25f, 0.25f, 1f);
    public Vector4 TitleColor { get; set; } = new(0.06f, 0.06f, 0.06f, 1f); // behind "Main Scenario Quests"
    public Vector4 LineColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 SignColor { get; set; } = new(0.88f, 0.88f, 0.88f, 1f);
    public Vector4 MarkColor { get; set; } = new(1f, 0.7f, 0.2f, 1f); // the ! of the quests below it
    public Vector4 TextColor { get; set; } = new(0.93f, 0.93f, 0.93f, 1f);
    public NameplateFont Font { get; set; } = NameplateFont.Overpass;
    public bool Bold { get; set; } = false;
    public int TextSize { get; set; } = 13;

    // Instead of the game's guide: a button on the main menu that opens a window of ours (ScenarioWindow).
    public bool InMenu { get; set; } = false;
    public bool MenuLeft { get; set; } = true; // at the left or right end of the main menu
    public Vector4 BarColor { get; set; } = new(0.35f, 0.65f, 0.4f, 1f); // how far each expansion is
}

// The main scenario guide (window "ScenarioTree", ScenarioTree.uld) as boxes that share a line.
//
// Inside #5: the title #11 on its ribbon #12; the button #13 with the meteor (#3, or #4 with a number in it), the quest's name #6
// and the plate #7; below it up to two more quests, the buttons #7 and #8 in #6, with a sign #2 and a name #3.
// The meteor with a number and the balloon #10 keep the game's look.
public sealed unsafe class ScenarioSkin : IDisposable
{
    private const string Window = "ScenarioTree";
    private const string Sheet = "ui/uld/ScenarioTree_hr1.tex";
    private const int MeteorU = 228, MeteorV = 50, MeteorSide = 52; // in that sheet, in normal size
    private const int NewTextsPerFrame = 2;
    private const float TextGap = 7f;

    // In the units of #5.
    private const float Left = 22f, Cell = 54f, Right = 331f, TitleTop = 6f, Top = 28f, Bottom = 59f;

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private readonly HashSet<string> loggedErrors = [];
    private readonly WindowPlacer placer = new();
    private readonly SkinPlace outOfSight = new() { Filled = true, X = -20000, Y = 0 }; // far from any screen, also for the mouse
    private Task<JobSigns>? meteor;

    // Title and quest together, in the window's own units.
    public static readonly Vector2 BoxesSize = new(Right - Left, Bottom - TitleTop);

    // Not a setting: off again after a reload. TrackerMover draws the handle.
    public bool Unlocked;

    public ScenarioSkin(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreUpdate, Window, OnBeforeUpdate);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, Window, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Window, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Window, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnBeforeUpdate);
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        PutBack(Addon());
        texts.Dispose();
    }

    private static AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Window).Address;

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("ScenarioSkin.OnUpdate");
        var look = plugin.Configuration.ReskinScenario;
        var addon = Addon();
        if (!Plugin.KamiReady || !plugin.Configuration.ReskinEnabled || !look.Enabled)
        {
            PutBack(addon);
            return;
        }
        if (plugin.ScenarioWindow.Merged)
        {
            boxes.PutBack(addon); // out of sight: nothing to draw
            return;
        }
        if (addon == null || !addon->IsVisible || !addon->IsReady)
            return;
        try
        {
            texts.NewFrame(NewTextsPerFrame);
            Update(addon, look);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ScenarioSkin failed.");
            PutBack(addon);
        }
    }

    private void Update(AtkUnitBase* addon, ScenarioLook look)
    {
        var manager = &addon->UldManager;
        var holder = NodeLab.FindNode(manager, 5);
        var button = NodeLab.FindNode(manager, 13);
        var part = NodeLab.ComponentOf(button);
        if (holder == null || part == null || PixelSpace.Of(holder) is not { } at)
            return;
        if (loggedErrors.Add("pieces"))
            Plugin.Log.Information($"ScenarioSkin pieces: {SkinBoxes.PiecesOf(manager)}");
        boxes.Begin(holder, true);

        var line = Math.Clamp(look.Border, 0, 4);
        int left = at.X(Left), cell = at.X(Cell), right = at.X(Right), top = at.Y(Top), bottom = at.Y(Bottom);
        // The line on the right and below is shared with the next box.
        PixelBox Share(int from, int above, int to, int below) => new(from, above, to + line, below + line);

        // The title, as wide as its text.
        var title = (AtkTextNode*)NodeLab.FindNode(manager, 11);
        var ribbon = NodeLab.FindNode(manager, 12);
        if (title != null && title->AtkResNode.Type == NodeType.Text && SkinBoxes.IsShown(&title->AtkResNode))
        {
            var above = at.Y(TitleTop);
            var tint = PixelTint.Of(&title->AtkResNode, holder);
            var wide = boxes.Label(at, "title", BagSkin.WordsOf(title->NodeText.AsSpan().ToArray()), new PixelBox(left, above, right, top), look.TextSize - 2, look.Font, look.Bold, look.TextColor, tint, TextGap);
            if (wide > 0f)
            {
                var end = Math.Min(left + (int)MathF.Round((wide + 2f * TextGap) * at.Scale.X), right);
                boxes.Box(at, "title", Share(left, above, end, top), line, look.TitleColor, look.LineColor);
                boxes.Replaced.Add((nint)title);
                if (ribbon != null && ribbon->Type == NodeType.NineGrid)
                    boxes.Replaced.Add((nint)ribbon);
            }
        }

        if (SkinBoxes.IsShown(button))
        {
            var plate = NodeLab.FindNode(&part->UldManager, 7);
            var text = (AtkTextNode*)NodeLab.FindNode(&part->UldManager, 6);
            if (plate != null && plate->Type == NodeType.Image && text != null && text->AtkResNode.Type == NodeType.Text)
            {
                PutQuest("main", button, text, left, cell, right, top, bottom, look.TextSize);
                boxes.Replaced.Add((nint)plate);
                var picture = NodeLab.FindNode(&part->UldManager, 3);
                if (SkinBoxes.IsShown(picture) && IsMeteor(picture) && Meteor() is { } sign)
                {
                    var side = (int)MathF.Round(30f * at.Scale.Y);
                    var place = Middle(left, cell, top, bottom, side);
                    boxes.Picture(at, "meteor", place, (side, look.SignColor), () => sign.Draw(JobIconStyle.Sign, side, side, 0, look.SignColor), PixelTint.Of(picture, holder));
                    boxes.Replaced.Add((nint)picture);
                }
            }
        }

        // The quests below.
        for (var id = 7u; id <= 8; id++)
        {
            var row = NodeLab.FindNode(manager, id);
            var inside = NodeLab.ComponentOf(row);
            if (inside == null || row->ParentNode == null || !SkinBoxes.IsShown(row))
                continue;
            var name = (AtkTextNode*)NodeLab.FindNode(&inside->UldManager, 3);
            if (name == null || name->AtkResNode.Type != NodeType.Text || name->NodeText.AsSpan().Length == 0)
                continue;
            var start = row->ParentNode->Y + row->Y + 5f;
            int above = at.Y(start), below = at.Y(start + 26f);
            PutQuest($"row {id}", row, name, left, cell, right, above, below, look.TextSize - 1);
            var mark = NodeLab.FindNode(&inside->UldManager, 2);
            if (mark != null && mark->Type == NodeType.Image && ((AtkImageNode*)mark)->PartId == 7) // its ! and not another icon
            {
                boxes.Replaced.Add((nint)mark);
                if (SkinBoxes.IsShown(mark))
                {
                    var side = (int)MathF.Round(18f * at.Scale.Y);
                    boxes.Picture(at, $"mark {id}", Middle(left, cell, above, below, side), (side, look.MarkColor), () => MenuSigns.Draw(2, side, look.MarkColor), PixelTint.Of(mark, holder));
                }
            }
        }
        boxes.End();

        // A box for the sign and one for the name.
        void PutQuest(string id, AtkResNode* quest, AtkTextNode* name, int from, int middle, int to, int above, int below, int size)
        {
            var back = SkinBoxes.IsOver(quest) ? look.HoverColor : look.BackColor;
            boxes.Box(at, id + " sign", Share(from, above, middle, below), line, back, look.LineColor);
            boxes.Box(at, id, Share(middle, above, to, below), line, back, look.LineColor);
            var words = BagSkin.WordsOf(name->NodeText.AsSpan().ToArray());
            // Also while ours is not drawn yet: the game's dark letters are hard to read on our box.
            if (words != "")
                boxes.Replaced.Add((nint)name);
            boxes.Label(at, id, words, new PixelBox(middle, above, to, below), size, look.Font, look.Bold, look.TextColor, PixelTint.Of(&name->AtkResNode, holder), TextGap);
        }

        PixelBox Middle(int from, int to, int above, int below, int side)
        {
            int x = (from + to + line - side) / 2, y = (above + below + line - side) / 2;
            return new PixelBox(x, y, x + side, y + side);
        }
    }

    // Only numbers are read here, not the texture.
    private static bool IsMeteor(AtkResNode* node)
    {
        var image = (AtkImageNode*)node;
        if (node->Type != NodeType.Image || image->PartsList == null || image->PartsList->Parts == null || image->PartId >= image->PartsList->PartCount)
            return false;
        var place = image->PartsList->Parts[image->PartId];
        return place.U == MeteorU && place.V == MeteorV && place.Width == MeteorSide;
    }

    // Also for the button on the main menu. Null: not ready yet.
    public JobSigns? Meteor()
    {
        meteor ??= Task.Run(() =>
        {
            var file = Plugin.DataManager.GetFile<TexFile>(Sheet) ?? throw new InvalidOperationException($"{Sheet} not found");
            return LiftMeteor(file.ImageData, file.Header.Width, MeteorU * 2, MeteorV * 2, MeteorSide * 2);
        });
        if (meteor.IsFaulted)
            LogOnce(meteor.Exception!, "ScenarioSkin: the meteor could not be made.");
        return meteor.IsCompletedSuccessfully ? meteor.Result : null;
    }

    // The red parts of the game's picture, without its cream edge and circle. pixels: 4 bytes each (blue, green, red, alpha).
    private static JobSigns LiftMeteor(byte[] pixels, int width, int left, int top, int size)
    {
        var one = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var from = ((top + y) * width + left + x) * 4;
                var to = (y * size + x) * 4;
                var value = Math.Clamp((0.58f - pixels[from] / 255f) / 0.12f, 0f, 1f) * Math.Clamp((pixels[from + 3] / 255f - 0.8f) / 0.2f, 0f, 1f);
                if (pixels[from + 2] < 31) // its shadow
                    value = 0f;
                one[to] = one[to + 1] = one[to + 2] = (byte)(255f * (value == 0f ? 0f : 0.1f + 0.36f * value));
                one[to + 3] = 255;
            }
        }
        return JobSigns.FromLight(one, size, size);
    }

    // Before the game works out where everything is on screen.
    private void OnBeforeUpdate(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("ScenarioSkin.OnBeforeUpdate");
        var look = plugin.Configuration.ReskinScenario;
        if (!Plugin.KamiReady || !plugin.Configuration.ReskinEnabled || !look.Enabled)
            return; // OnUpdate puts it back
        try
        {
            // On the main menu instead: the game's guide goes where nobody sees it or clicks on it. Put back like any other move.
            // Not while Edit HUD is open: the game could save that place.
            if (plugin.ScenarioWindow.Merged && WindowPlacer.EditingHud)
                placer.PutBack((AtkUnitBase*)args.Addon.Address);
            else if (plugin.ScenarioWindow.Merged)
                placer.Apply((AtkUnitBase*)args.Addon.Address, outOfSight, Vector2.Zero, false);
            else if (placer.Apply((AtkUnitBase*)args.Addon.Address, look.Place, new Vector2(Left, TitleTop)))
                plugin.Configuration.Save();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ScenarioSkin: moving the window failed.");
        }
    }

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("ScenarioSkin.OnWindow");
        try
        {
            boxes.HideGamePieces((AtkUnitBase*)args.Addon.Address);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ScenarioSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        placer.Forget();
        PutBack(null);
    }

    private void PutBack(AtkUnitBase* addon)
    {
        try
        {
            placer.PutBack(addon);
            boxes.PutBack(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ScenarioSkin: putting the game's pieces back failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
