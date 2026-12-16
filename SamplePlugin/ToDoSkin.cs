using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;

namespace SamplePlugin;

// Reskin > Misc. > Duty List.
[Serializable]
public class DutyListLook
{
    public bool Enabled { get; set; } = true;
    // X: the edge with the icons, so the right one unless ToRight.
    public SkinPlace Place { get; set; } = new();
    public bool ToRight { get; set; } = false; // icons on the left, the text runs to the right of them
    public NameplateFont Font { get; set; } = NameplateFont.Overpass;
    public bool Bold { get; set; } = false;
    public int TextSize { get; set; } = 100; // percent of the game's, which has several sizes
    public Vector4 OutlineColor { get; set; } = new(0f, 0f, 0f, 1f);
}

// The duty list (window "_ToDoList", ToDoList.uld): its texts in our font, in the game's colors. No boxes.
//
// The game makes a line for each quest, objective, timer... as a copy of one of its templates #2 to #12, and every template holds
// a left and a right aligned form of its text. So the texts are looked up each frame instead of by number.
//
// Direction: the game has both itself, and picks by the half of the screen the window is in (read in its program file: OnMove sets
// RightAligned and has the list made again). New write: RightAligned, right before the game makes the list. After a change the
// game's own OnMove is called, the same that Edit HUD causes. When switched off the game picks again.
public sealed unsafe class ToDoSkin : IDisposable
{
    public const float Wide = 400f; // the window, in its own units

    private const string Window = "_ToDoList";
    private const uint MostNodeId = 1_000_000; // higher ones are other plugins' pieces, and ours
    private const int NewTextsPerFrame = 3;
    private const int MostTries = 3;

    // Lines null: something our fonts cannot show (colors, icons), so the game's text stays.
    private sealed record Words(byte[] Raw, int Width, string[]? Lines);

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private readonly WindowPlacer placer = new();
    private readonly Dictionary<string, Words> known = [];
    private readonly HashSet<string> loggedErrors = [];
    private bool turned; // we picked the direction
    private int tries;

    // Not a setting: off again after a reload. TrackerMover draws the handle.
    public bool Unlocked;

    // In the window's own units.
    public Vector2 BoxesSize { get; private set; } = new(Wide, 80f);

    public ToDoSkin(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreRequestedUpdate, Window, OnListChanging);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRequestedUpdate, Window, OnListChanged);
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
        Plugin.AddonLifecycle.UnregisterListener(OnListChanging);
        Plugin.AddonLifecycle.UnregisterListener(OnListChanged);
        Plugin.AddonLifecycle.UnregisterListener(OnBeforeUpdate);
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        PutBack(Addon());
        texts.Dispose();
    }

    private static AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Window).Address;

    private bool IsOn => Plugin.KamiReady && plugin.Configuration.ReskinEnabled && plugin.Configuration.ReskinDutyList.Enabled;

    private void OnUpdate(IFramework framework)
    {
        var addon = Addon();
        if (!IsOn)
        {
            PutBack(addon);
            return;
        }
        if (addon == null || !addon->IsVisible || !addon->IsReady)
            return;
        try
        {
            texts.NewFrame(NewTextsPerFrame);
            Update(addon, plugin.Configuration.ReskinDutyList);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ToDoSkin failed.");
            boxes.PutBack(addon);
        }
    }

    private void Update(AtkUnitBase* addon, DutyListLook look)
    {
        var root = addon->RootNode;
        if (PixelSpace.Of(root) is not { } at)
            return;
        BoxesSize = new Vector2(Wide, Math.Max((int)root->Height, 30));

        // All found first: our own pieces go into the same lists.
        var found = new List<(string Id, nint Text)>();
        Find(&addon->UldManager, "", 0, found);
        if (found.Count > 0 && loggedErrors.Add("pieces"))
            Plugin.Log.Information($"ToDoSkin: right {((AddonToDoList*)addon)->RightAligned}, pieces: {SkinBoxes.PiecesOf(&addon->UldManager)}");

        boxes.Begin(root, NodePosition.AsLastChild); // in front of the bars that have a number on them
        foreach (var (id, text) in found)
            PutText(at, id, (AtkTextNode*)text, root, look);
        boxes.End();
    }

    private static void Find(AtkUldManager* manager, string path, int depth, List<(string, nint)> found)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || node->NodeId >= MostNodeId || !node->IsVisible())
                continue;
            var id = $"{path}/{node->NodeId}";
            if (node->Type == NodeType.Text)
            {
                if (((AtkTextNode*)node)->NodeText.AsSpan().Length > 0 && SkinBoxes.IsShown(node))
                    found.Add((id, (nint)node));
                continue;
            }
            var part = NodeLab.ComponentOf(node);
            if (part != null && depth < 3)
                Find(&part->UldManager, id, depth + 1, found);
        }
    }

    private void PutText(PixelSpace at, string id, AtkTextNode* text, AtkResNode* root, DutyListLook look)
    {
        var node = &text->AtkResNode;
        var scale = new Vector2(node->Transform.M11, node->Transform.M22);
        if (!(scale.X > 0.1f) || !(scale.Y > 0.1f))
            return; // its place on screen is not known yet
        var raw = text->NodeText.AsSpan();
        var before = known.GetValueOrDefault(id);
        var words = before;
        if (words == null || words.Width != node->Width || !raw.SequenceEqual(words.Raw))
            known[id] = words = new Words(raw.ToArray(), node->Width, LinesOf(text));
        if (words.Lines is not { Length: > 0 } lines)
            return;

        // Numbered like a phone's keys: 0 to 2 at the top, 3 to 5 in the middle, 6 to 8 at the bottom; left, middle, right.
        var (side, height) = ((int)text->AlignmentType % 3, (int)text->AlignmentType / 3);
        var step = (text->LineSpacing > 0 ? text->LineSpacing : text->FontSize + 4) * scale.Y;
        float left = node->ScreenX, right = left + node->Width * scale.X, tall = node->Height * scale.Y;
        // Our font can be a bit wider: there is room on the side the text runs to.
        if (side != 0)
            left -= Wide * scale.X;
        if (side != 2)
            right += Wide * scale.X;
        var top = node->ScreenY + (height switch { 0 => 0f, 1 => (tall - step * lines.Length) / 2f, _ => tall - step * lines.Length });

        var size = (int)MathF.Round(text->FontSize * Math.Clamp(look.TextSize, 50, 200) / 100f);
        var tint = PixelTint.Of(node, root);
        var all = true;
        for (var i = 0; i < lines.Length; i++)
        {
            var box = new PixelBox((int)MathF.Round(left), (int)MathF.Round(top + i * step), (int)MathF.Round(right), (int)MathF.Round(top + (i + 1) * step));
            var align = side switch { 0 => AlignmentType.Left, 1 => AlignmentType.Center, _ => AlignmentType.Right };
            all &= boxes.Label(at, $"{id} {i}", lines[i], box, size, look.Font, look.Bold, SkinBoxes.ColorOf(text), tint, 0f, align, look.OutlineColor) > 0f;
        }
        if (all) // the game's stays until ours is drawn
            boxes.Replaced.Add((nint)text);
    }

    private static string[]? LinesOf(AtkTextNode* text)
    {
        var parsed = SeString.Parse(text->NodeText.AsSpan().ToArray());
        if (parsed.Payloads.Any(p => p.Type is PayloadType.Icon or PayloadType.UIForeground or PayloadType.UIGlow))
            return null;
        var lines = parsed.TextValue.Replace("\r\n", "\n").Split(['\n', '\r']).Select(l => l.Trim()).Where(l => l != "").ToArray();
        if (lines.Length != 1 || text->LineSpacing == 0)
            return lines;

        // A long one that the game breaks itself: as many lines, so it fits in the same room.
        ushort width = 0, height = 0;
        text->GetTextDrawSize(&width, &height, null, 0, -1, false);
        return Break(lines[0], Math.Clamp((int)MathF.Round((float)height / text->LineSpacing), 1, 4));
    }

    // Between words, in lines about as long as each other.
    public static string[] Break(string line, int count)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        count = Math.Min(count, words.Length);
        if (count <= 1)
            return [line];
        // The shortest length that needs no more lines than this.
        for (var most = line.Length / count; ; most++)
        {
            var lines = new List<string>();
            foreach (var word in words)
            {
                if (lines.Count > 0 && lines[^1].Length + 1 + word.Length <= most)
                    lines[^1] += " " + word;
                else
                    lines.Add(word);
            }
            if (lines.Count <= count)
                return [.. lines];
        }
    }

    // ---------- Place and direction ----------

    // Right before the game makes its list.
    private void OnListChanging(AddonEvent type, AddonArgs args)
    {
        var addon = (AddonToDoList*)args.Addon.Address;
        if (!IsOn || addon == null)
            return;
        addon->RightAligned = !plugin.Configuration.ReskinDutyList.ToRight;
        addon->XPosition = (ushort)((AtkUnitBase*)addon)->X; // it took it from the top piece, so maybe ours, and makes it the window's own
        turned = true;
    }

    private void OnListChanged(AddonEvent type, AddonArgs args) => Place((AtkUnitBase*)args.Addon.Address);

    // Before the game works out where everything is on screen.
    private void OnBeforeUpdate(AddonEvent type, AddonArgs args)
    {
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (!IsOn || addon == null)
            return; // OnUpdate puts it back
        try
        {
            if (((AddonToDoList*)addon)->RightAligned != plugin.Configuration.ReskinDutyList.ToRight)
                tries = 0;
            else if (tries < MostTries && addon->IsVisible && addon->IsReady)
            {
                tries++;
                addon->OnMove(); // makes the list again, through OnListChanging
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ToDoSkin: turning the list failed.");
        }
        Place(addon);
    }

    private void Place(AtkUnitBase* addon)
    {
        if (!IsOn)
            return;
        try
        {
            var look = plugin.Configuration.ReskinDutyList;
            if (placer.Apply(addon, look.Place, new Vector2(look.ToRight ? 0f : Wide, 0f)))
                plugin.Configuration.Save();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ToDoSkin: moving the window failed.");
        }
    }

    // ---------- The game's pieces ----------

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        try
        {
            boxes.HideGamePieces((AtkUnitBase*)args.Addon.Address);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ToDoSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        placer.Forget();
        turned = false;
        tries = 0;
        PutBack(null);
    }

    private void PutBack(AtkUnitBase* addon)
    {
        try
        {
            placer.PutBack(addon);
            boxes.PutBack(addon);
            known.Clear();
            if (turned)
            {
                turned = false;
                tries = 0;
                if (addon != null && addon->IsReady)
                    addon->OnMove(); // the game picks the direction again
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ToDoSkin: putting the game's pieces back failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
