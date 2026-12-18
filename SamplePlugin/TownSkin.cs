using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Reskin > Map > Aethernet window.
[Serializable]
public class TownLook
{
    public bool Enabled { get; set; } = true;
    public bool Frame { get; set; } = true; // around the map, and both X
    public bool Texts { get; set; } = true; // and the list: ButtonSkin
    public bool NoEmptySpace { get; set; } = true;
}

// The window of an aethernet shard (TelepotTown, TeleportTown.uld): a list on the left, a map on the right. The frame of the left
// half is an ordinary one (WindowSkin), the map's is the same as that of the big map. Texts and list: ButtonSkin (AdjustTown).
// Lifestream only reads the values the game gives this window and answers for it, not its pieces (read in its file, 2026-12-18).
//
// What it writes to game pieces: ONLY Alpha_2 of the replaced ones, like SkinBoxes everywhere. And the hook of MapLimits.
public sealed unsafe class TownSkin : IDisposable
{
    public const string Name = "TelepotTown";

    // Node numbers (TeleportTown.uld).
    public const uint List = 9, MouseText = 12, SmallList = 18;
    private const uint ListCross = 2, MouseBack = 13, MapCross = 19, Frame = 20, Map = 21;

    // From the edge of the map's frame to the map. The map also goes on under the top strip, which ends at Strip.
    private const float Side = 10f, Top = 6f, Bottom = 10f, Strip = 27f, MapTop = 10f;

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes frame, cross; // around the map; the X of the list
    private readonly HashSet<string> loggedErrors = [];

    public TownSkin(Plugin plugin)
    {
        this.plugin = plugin;
        frame = new SkinBoxes(texts);
        cross = new SkinBoxes(texts);
        // Before the game puts the map in its place: in its requested update, and while it is dragged.
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreRequestedUpdate, Name, OnBefore);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreUpdate, Name, OnBefore);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, Name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Name, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnBefore);
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        plugin.MapLimits.Remove(Name);
        PutBack(Addon());
        texts.Dispose();
    }

    private static AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address;

    private TownLook? Look()
    {
        var config = plugin.Configuration;
        return config.ReskinEnabled && config.ReskinWindows.Town.Enabled && !config.ReskinWindows.Skip.Contains(Name) ? config.ReskinWindows.Town : null;
    }

    private void OnBefore(AddonEvent type, AddonArgs args)
    {
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon != null && Look() is { NoEmptySpace: true })
                plugin.MapLimits.Set(Name, addon, &((AddonTeleportTown*)addon)->AreaMap, Map, Strip - MapTop);
            else
                plugin.MapLimits.Remove(Name);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TownSkin: limiting the map failed.");
        }
    }

    private void OnUpdate(IFramework framework)
    {
        var addon = Addon();
        var look = plugin.Configuration.ReskinWindows;
        if (!Plugin.KamiReady || !look.Enabled || Look() is not { Frame: true } || CopiedLines.Unsafe(addon))
        {
            PutBack(addon);
            return;
        }
        if (addon == null || !addon->IsReady || !addon->IsVisible)
            return; // closed: ours are in the window itself and hide with it
        try
        {
            DrawFrame(addon, look);
            DrawListCross(addon, look);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TownSkin: update failed.");
            PutBack(addon);
        }
    }

    private void DrawFrame(AtkUnitBase* addon, WindowLook look)
    {
        var node = NodeLab.FindNode(&addon->UldManager, Frame);
        if (node == null || node->Type != NodeType.NineGrid || node->ParentNode == null || PixelSpace.Of(node->ParentNode) is not { } at)
            return;
        // Everything is looked up before anything of ours is added.
        var button = NodeLab.FindNode(&addon->UldManager, MapCross);
        var sign = MapSkin.ImageOf(button, 2);
        var ring = MapSkin.ImageOf(button, 3);
        var mouse = NodeLab.FindNode(&addon->UldManager, MouseBack);
        var box = new PixelBox(at.X(node->X + Side), at.Y(node->Y + Top), at.X(node->X + node->Width - Side), at.Y(node->Y + node->Height - Bottom));
        if (box.W < 60 || box.H < 60)
            return;

        frame.Begin(node, false);
        frame.Replaced.Add((nint)node);
        if (SkinBoxes.IsShown(node))
        {
            MapSkin.DrawAround(frame, at, box, at.Y(node->Y + Strip), look, PixelTint.Of(node, node->ParentNode));
            if (mouse != null)
                frame.Replaced.Add((nint)mouse); // a soft shade behind the place of the mouse: our strip is dark enough
        }
        MapSkin.DrawCross(frame, at, node->ParentNode, sign, ring, button, look);
        frame.End();
    }

    private void DrawListCross(AtkUnitBase* addon, WindowLook look)
    {
        var button = NodeLab.FindNode(&addon->UldManager, ListCross);
        var sign = MapSkin.ImageOf(button, 2);
        if (sign == null || PixelSpace.Of(button->ParentNode) is not { } at)
            return;
        cross.Begin(button, false);
        MapSkin.DrawCross(cross, at, button->ParentNode, sign, null, button, look);
        cross.End();
    }

    // After the game's update and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            frame.HideGamePieces(addon);
            cross.HideGamePieces(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TownSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        plugin.MapLimits.Remove(Name);
        PutBack(null);
    }

    private void PutBack(AtkUnitBase* addon)
    {
        foreach (var boxes in (ReadOnlySpan<SkinBoxes>)[frame, cross])
        {
            try
            {
                boxes.PutBack(addon);
            }
            catch (Exception ex)
            {
                LogOnce(ex, "TownSkin: putting the game's pieces back failed.");
            }
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
