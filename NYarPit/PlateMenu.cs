using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;

namespace NYarPit;

// "Update plate" at the end of the menu beside the player's own adventurer plate (Edit Portrait, ..., Help): a click saves the portrait
// (PlatePictures). It is no line of the game: the window gets one line taller and ours is below the game's list.
//
// What it writes to the game: the height of the window, its frame and its background, the same kind of write as CharacterMenu. What the game
// gave is remembered; a value that is not the one we wrote is a new one of the game. Put back when off and in Dispose.
public sealed unsafe class PlateMenu : IDisposable
{
    private const string Name = "CharaCardEditMenu";
    private const uint List = 3, Beside = 2, FirstLine = 5, Words = 2; // recorded 2026-12-18; #2 is a hidden text directly in the window
    private const uint MostNodeId = 1_000_000; // higher ones are other plugins' pieces, and ours
    private const float LineHeight = 22f, Large = 100f, EyeGap = 5f;

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private readonly Dictionary<nint, (ushort Game, ushort Ours)> heights = [];
    private readonly List<nint> found = [];
    private readonly HashSet<string> logged = [];
    private CollisionNode? zone;
    private nint window;
    private bool moved, clicked;

    public PlateMenu(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, Name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Name, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        RemoveOurs();
        PutLayoutBack(Addon());
        texts.Dispose();
    }

    private bool IsOn => Plugin.KamiReady && plugin.Configuration.MiscEnabled && plugin.Configuration.MiscCharacters.Enabled;

    private static AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address;

    // ---------- Room for our line ----------

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("PlateMenu.OnWindow");
        var addon = (AtkUnitBase*)args.Addon.Address;
        try
        {
            if (!IsOn || !Move(addon))
                PutLayoutBack(addon); // our line goes in OnUpdate: not while the window is being drawn
        }
        catch (Exception ex)
        {
            LogOnce(ex, "PlateMenu: failed, the game's layout stays.");
            PutLayoutBack(addon);
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        RemoveOurs();
        Forget();
    }

    private void Forget()
    {
        heights.Clear();
        window = 0;
        moved = clicked = false;
    }

    // False: pieces we do not know.
    private bool Move(AtkUnitBase* addon)
    {
        if (addon == null || !addon->IsReady)
            return false;
        if (window != (nint)addon)
        {
            Forget();
            window = (nint)addon;
        }
        var list = NodeLab.FindNode(&addon->UldManager, List);
        var place = NodeLab.FindNode(&addon->UldManager, Beside);
        if (addon->RootNode == null || addon->WindowNode == null || list == null || list->ParentNode != addon->RootNode || NodeLab.ComponentOf(list) == null
            || place == null || place->ParentNode != addon->RootNode || NodeLab.ComponentOf(place) != null)
        {
            if (logged.Add("pieces"))
                Plugin.Log.Information($"PlateMenu: other pieces than we know, the game's layout stays: {SkinBoxes.PiecesOf(&addon->UldManager)}");
            return false;
        }
        Find(addon);
        foreach (var piece in found)
        {
            var node = (AtkResNode*)piece;
            if (!heights.TryGetValue(piece, out var saved) || node->Height != saved.Ours)
                saved.Game = node->Height;
            saved.Ours = (ushort)(saved.Game + LineHeight);
            heights[piece] = saved; // first, so it is put back if something goes wrong
            if (node->Height != saved.Ours)
                node->SetHeight(saved.Ours);
        }
        moved = true;
        return true;
    }

    // The root, the window part, and in it the frame, the background and the place to click.
    private void Find(AtkUnitBase* addon)
    {
        found.Clear();
        var part = NodeLab.ComponentOf((AtkResNode*)addon->WindowNode);
        if (addon->RootNode == null || part == null)
            return;
        found.Add((nint)addon->RootNode);
        found.Add((nint)addon->WindowNode);
        for (var i = 0; i < part->UldManager.NodeListCount; i++)
        {
            var node = part->UldManager.NodeList[i];
            if (node != null && node->NodeId < MostNodeId && node->Type != NodeType.Text && (heights.TryGetValue((nint)node, out var saved) ? saved.Game : node->Height) > Large)
                found.Add((nint)node);
        }
    }

    // Only what is still there, and still as we wrote it: anything else is the game's.
    private void PutLayoutBack(AtkUnitBase* addon)
    {
        try
        {
            if (addon == null || window != (nint)addon)
                return;
            Find(addon);
            foreach (var piece in found)
                if (heights.TryGetValue(piece, out var saved) && ((AtkResNode*)piece)->Height == saved.Ours)
                    ((AtkResNode*)piece)->SetHeight(saved.Game);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "PlateMenu: putting the game's layout back failed.");
        }
        finally
        {
            Forget();
        }
    }

    // ---------- Our line ----------

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("PlateMenu.OnUpdate");
        if (!moved)
        {
            RemoveOurs();
            return;
        }
        var addon = Addon();
        if (addon == null || (nint)addon != window || !addon->IsReady || !addon->IsVisible)
            return; // closed: ours are in the window itself and hide with it
        try
        {
            if (!IsOn || CopiedLines.Unsafe(addon))
            {
                RemoveOurs();
                PutLayoutBack(addon);
                return;
            }
            if (clicked)
                plugin.PlatePictures.Copy();
            clicked = false;
            texts.NewFrame(4);
            Draw(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "PlateMenu: our line failed.");
            RemoveOurs();
            PutLayoutBack(addon);
        }
    }

    private void Draw(AtkUnitBase* addon)
    {
        var list = NodeLab.FindNode(&addon->UldManager, List);
        var place = NodeLab.FindNode(&addon->UldManager, Beside);
        var line = list == null ? null : NodeLab.ComponentOf(NodeLab.FindNode(&NodeLab.ComponentOf(list)->UldManager, FirstLine));
        var found = line == null ? null : NodeLab.FindNode(&line->UldManager, Words);
        if (found == null || found->Type != NodeType.Text || place == null || PixelSpace.Of(addon->RootNode) is not { } at)
            return;
        var sample = (AtkTextNode*)found; // for its size and color
        var windows = plugin.Configuration.ReskinWindows;
        var look = windows.Inside;
        var ours = plugin.Configuration.ReskinEnabled && windows.Enabled && !windows.Skip.Contains(Name) && look.Lines;
        var (font, bold) = ours ? (look.Font, look.Bold) : (NameplateFont.Axis, false);
        var size = ours ? BagSkin.SizeOf(sample->FontSize, false, look.SizePercent) : sample->FontSize;
        var color = SkinBoxes.ColorOf(sample) with { W = 1f };
        var outline = (sample->TextFlags & TextFlags.Edge) != 0 ? new Vector4(sample->EdgeColor.R, sample->EdgeColor.G, sample->EdgeColor.B, sample->EdgeColor.A) / 255f : Vector4.Zero;

        var (x, y, right) = (list->X, list->Y + list->Height, list->X + list->Width);
        var left = x + sample->AtkResNode.X;
        var eye = TextJobIcons.StepOf(sample);

        // At the end of the window: other plugins count the game's pieces.
        boxes.Begin(place, NodePosition.AfterAllSiblings);
        if (zone == null)
        {
            zone = new CollisionNode { Size = new Vector2(list->Width, LineHeight), IsVisible = true, ShowClickableCursor = true };
            zone.AddEvent(AtkEventType.MouseClick, (_, _, _, _, data) => clicked |= data != null && data->MouseData.ButtonId == 0);
            zone.AttachNode(place, NodePosition.AfterAllSiblings);
        }
        if (zone.Position != new Vector2(x, y))
            zone.Position = new Vector2(x, y);
        if (zone.Size != new Vector2(list->Width, LineHeight))
            zone.Size = new Vector2(list->Width, LineHeight);
        if (SkinBoxes.IsOver((AtkResNode*)zone.Node))
            boxes.Fill(at, "light", new PixelBox(at.X(x), at.Y(y), at.X(right), at.Y(y + LineHeight)), look.LineColor);
        var (w, h) = (Math.Max(4, (int)MathF.Round(eye * at.Scale.X)), Math.Max(3, (int)MathF.Round(eye * 0.7f * at.Scale.Y)));
        var (px, py) = (at.X(left), at.Y(y + 1f + (LineHeight - 1f) / 2f) - h / 2);
        boxes.Picture(at, "eye", new PixelBox(px, py, px + w, py + h), (w, h), () => PluginIcon.DrawEyeAlone(w, h, PitButtonLook.Red), PixelTint.None);
        var begin = left + eye + EyeGap;
        boxes.Label(at, "words", Lang.Of("Update plate"), new PixelBox(at.X(begin), at.Y(y + 1f), at.X(right), at.Y(y + LineHeight)), size, font, bold, color, PixelTint.None, 0f, AlignmentType.Left, outline);
        boxes.End();
    }

    private void RemoveOurs()
    {
        try
        {
            var old = zone;
            zone = null;
            old?.Dispose();
            boxes.PutBack(null); // hides no game pieces
        }
        catch (Exception ex)
        {
            LogOnce(ex, "PlateMenu: removing our line failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (logged.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
