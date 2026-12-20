using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// The strategy boards (the game calls them Tofu). The frame of a window is WindowSkin's, buttons, lines and texts are ButtonSkin's.
// Here: the second frame, around the preview on the right, and its X, in the three windows that have one. The board itself is never
// touched.
// Follows the switches of the window frames, no settings of its own.
//
// What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those ours replace (SkinBoxes).
public sealed unsafe class TofuSkin : IDisposable
{
    public const string Name = "TofuList";
    private const string Canvas = "_TofuEditObjectCanvas", Preview = "TofuPreview", Presets = "TofuPreset", Links = "TofuObjectLinkSetting";
    // Share codes: another frame, dark like ours, so their letters are light.
    public const string Import = "TofuImport", Export = "TofuExport";

    // All with the same frame (2026-12-19): the list, the editor, its layers, the objects to add, the settings of one, a shared board.
    // The small ones from their layout files: presets, linked objects, saving, the style of objects. The layouts of the last three are
    // not known; with another frame they are treated like any other window.
    public static readonly string[] Windows = [Name, Canvas, "_TofuEditObjectLayer", "_TofuObjectList", "_TofuEditObjectEdit", Preview,
        Presets, Links, "TofuSaveDialog", "TofuStyleSetting", "TofuConfig", "TofuGroupSetting", "TofuInputString"];

    // The group with what is drawn on the board: ButtonSkin leaves it alone. 0: no board in this window.
    public static uint BoardIn(string window) => window switch { Name => 18, Canvas => 16, Preview => 8, Presets => 3, Links => 12, _ => 0 };

    // The second frame. Frames: back to front, all of the same size. Strip: how high its title is (the board starts right below).
    private sealed class Side(string name, uint cross, uint[] frames, float strip, OwnTexts texts)
    {
        public readonly string Name = name;
        public readonly uint Cross = cross;
        public readonly uint[] Frames = frames;
        public readonly float Strip = strip;
        public readonly SkinBoxes Boxes = new(texts);
    }

    private const float Edge = 1f;

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly Side[] sides;
    private readonly HashSet<string> loggedErrors = [];

    public TofuSkin(Plugin plugin)
    {
        this.plugin = plugin;
        sides = [new Side(Name, 16, [20, 19], 40f, texts), new Side(Presets, 4, [7, 6, 5], 34f, texts), new Side(Links, 10, [14, 13], 40f, texts)];
        foreach (var side in sides)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, side.Name, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, side.Name, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, side.Name, OnClosing);
        }
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        foreach (var side in sides)
            PutBack(side, Addon(side.Name));
        texts.Dispose();
    }

    private static AtkUnitBase* Addon(string name) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;

    private bool IsOn(string name)
    {
        var look = plugin.Configuration.ReskinWindows;
        return Plugin.KamiReady && plugin.Configuration.ReskinEnabled && look is { Enabled: true, Frame: true } && !look.Skip.Contains(name);
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("TofuSkin.OnUpdate");
        foreach (var side in sides)
        {
            var addon = Addon(side.Name);
            if (addon == null)
                continue; // everything went in OnClosing
            if (!IsOn(side.Name) || CopiedLines.Unsafe(addon))
            {
                PutBack(side, addon);
                continue;
            }
            if (!addon->IsReady || !addon->IsVisible)
                continue; // closed: ours are in the window itself and hide with it
            try
            {
                Draw(side, addon, plugin.Configuration.ReskinWindows);
            }
            catch (Exception ex)
            {
                LogOnce(ex, $"TofuSkin: updating {side.Name} failed.");
                PutBack(side, addon);
            }
        }
    }

    private void Draw(Side side, AtkUnitBase* addon, WindowLook look)
    {
        // Everything is looked up before anything of ours is added.
        var boxes = side.Boxes;
        var manager = &addon->UldManager;
        var frame = NodeLab.FindNode(manager, side.Frames[0]);
        var button = NodeLab.FindNode(manager, side.Cross);
        var sign = MapSkin.ImageOf(button, 2);
        if (frame == null || frame->Type != NodeType.NineGrid || frame->ParentNode == null)
        {
            if (loggedErrors.Add("pieces" + side.Name))
                Plugin.Log.Information($"TofuSkin: other pieces in {side.Name} than we know, the game's look stays: {SkinBoxes.PiecesOf(manager)}");
            PutBack(side, addon);
            return;
        }
        if (PixelSpace.Of(frame->ParentNode) is not { } at)
            return;
        var box = new PixelBox(at.X(frame->X + Edge), at.Y(frame->Y + Edge), at.X(frame->X + frame->Width - Edge), at.Y(frame->Y + frame->Height - Edge));
        if (box.W < 60 || box.H < 60)
            return;

        boxes.Begin(frame, false);
        foreach (var id in side.Frames)
            if (NodeLab.FindNode(manager, id) is var piece && piece != null && piece->Type == NodeType.NineGrid)
                boxes.Replaced.Add((nint)piece);
        var strip = at.Y(frame->Y + side.Strip);
        MapSkin.Plain(boxes, at, "back", box with { Top = strip }, 0, look.BackColor, look.BorderColor, PixelTint.None);
        MapSkin.DrawAround(boxes, at, box, strip, look, PixelTint.None);
        MapSkin.DrawCross(boxes, at, frame->ParentNode, sign, null, button, look);
        boxes.End();
    }

    // After the game's update and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("TofuSkin.OnWindow");
        try
        {
            if (Array.Find(sides, s => s.Name == args.AddonName) is { } side)
                side.Boxes.HideGamePieces((AtkUnitBase*)args.Addon.Address);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TofuSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (Array.Find(sides, s => s.Name == args.AddonName) is { } side)
            PutBack(side, null);
    }

    private void PutBack(Side side, AtkUnitBase* addon)
    {
        try
        {
            side.Boxes.PutBack(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TofuSkin: putting the game's pieces back failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
