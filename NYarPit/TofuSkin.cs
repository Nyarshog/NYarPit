using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// The list of strategy boards (the game calls the window TofuList). The frame of the list on the left is WindowSkin's, buttons, lines
// and texts are ButtonSkin's. Here: the frame around the preview on the right, and its X. The board itself is never touched.
// Follows the switches of the window frames, no settings of its own.
//
// What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those ours replace (SkinBoxes).
public sealed unsafe class TofuSkin : IDisposable
{
    public const string Name = "TofuList";
    private const string Canvas = "_TofuEditObjectCanvas", Preview = "TofuPreview";

    // All with the same frame (2026-12-19): the list, the editor, its layers, the objects to add, the settings of one, a shared board.
    public static readonly string[] Windows = [Name, Canvas, "_TofuEditObjectLayer", "_TofuObjectList", "_TofuEditObjectEdit", Preview];

    // The group with what is drawn on the board: ButtonSkin leaves it alone. 0: no board in this window.
    public static uint BoardIn(string window) => window switch { Name => 18, Canvas => 16, Preview => 8, _ => 0 };

    private const uint Cross = 16, Active = 19, Frame = 20;
    private const float Edge = 1f, Strip = 40f; // the board starts 44 below the top

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private readonly HashSet<string> loggedErrors = [];

    public TofuSkin(Plugin plugin)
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
        PutBack(Addon());
        texts.Dispose();
    }

    private static AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address;

    private bool IsOn()
    {
        var look = plugin.Configuration.ReskinWindows;
        return Plugin.KamiReady && plugin.Configuration.ReskinEnabled && look is { Enabled: true, Frame: true } && !look.Skip.Contains(Name);
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("TofuSkin.OnUpdate");
        var addon = Addon();
        if (addon == null)
            return; // everything went in OnClosing
        if (!IsOn() || CopiedLines.Unsafe(addon))
        {
            PutBack(addon);
            return;
        }
        if (!addon->IsReady || !addon->IsVisible)
            return; // closed: ours are in the window itself and hide with it
        try
        {
            Draw(addon, plugin.Configuration.ReskinWindows);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TofuSkin: update failed.");
            PutBack(addon);
        }
    }

    private void Draw(AtkUnitBase* addon, WindowLook look)
    {
        // Everything is looked up before anything of ours is added.
        var manager = &addon->UldManager;
        var frame = NodeLab.FindNode(manager, Frame);
        var active = NodeLab.FindNode(manager, Active);
        var button = NodeLab.FindNode(manager, Cross);
        var sign = MapSkin.ImageOf(button, 2);
        if (frame == null || frame->Type != NodeType.NineGrid || frame->ParentNode == null)
        {
            if (loggedErrors.Add("pieces"))
                Plugin.Log.Information($"TofuSkin: other pieces than we know, the game's look stays: {SkinBoxes.PiecesOf(manager)}");
            PutBack(addon);
            return;
        }
        if (PixelSpace.Of(frame->ParentNode) is not { } at)
            return;
        var box = new PixelBox(at.X(frame->X + Edge), at.Y(frame->Y + Edge), at.X(frame->X + frame->Width - Edge), at.Y(frame->Y + frame->Height - Edge));
        if (box.W < 60 || box.H < 60)
            return;

        boxes.Begin(frame, false);
        boxes.Replaced.Add((nint)frame);
        if (active != null && active->Type == NodeType.NineGrid)
            boxes.Replaced.Add((nint)active);
        var strip = at.Y(frame->Y + Strip);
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
            boxes.HideGamePieces((AtkUnitBase*)args.Addon.Address);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TofuSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args) => PutBack(null);

    private void PutBack(AtkUnitBase* addon)
    {
        try
        {
            boxes.PutBack(addon);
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
