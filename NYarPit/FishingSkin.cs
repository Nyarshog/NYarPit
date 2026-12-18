using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// The fishing log (FishingNoteBook.uld): lists on the left, a map on the right, built like the Aethernet window (TownSkin). The
// frame of the left half is an ordinary one (WindowSkin), buttons, lists and texts are ButtonSkin's. Here: the frame around the
// map, both X, and the map as high as the left half. Follows the switches of the window frames, no settings of its own.
//
// What it writes to game pieces: Alpha_2 of the replaced ones, place of the map's half, its X and the fish below the map, and the
// height of the map. All put back when off and in Dispose.
public sealed unsafe class FishingSkin : IDisposable
{
    public const string Name = "FishingNote";

    private const uint ListCross = 3, Half = 15, MapCross = 16, Frame = 17, Fish = 22, Map = 38, MapBack = 39;

    // The same as in the Aethernet window: the same picture, the same sizes.
    private const float Side = 10f, Top = 6f, Bottom = 10f, Strip = 27f, HalfY = 0f;
    private const int Shorter = 8;
    private static readonly uint[] Shortened = [Frame, MapBack];

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes frame, cross; // around the map; the X of the lists
    private readonly MovedPieces moved = new();
    private bool shorter;
    private readonly HashSet<string> loggedErrors = [];

    public FishingSkin(Plugin plugin)
    {
        this.plugin = plugin;
        frame = new SkinBoxes(texts);
        cross = new SkinBoxes(texts);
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
        RestorePlaces(Addon());
        PutBack(Addon());
        texts.Dispose();
    }

    private static AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address;

    private bool IsOn()
    {
        var look = plugin.Configuration.ReskinWindows;
        return Plugin.KamiReady && plugin.Configuration.ReskinEnabled && look is { Enabled: true, Frame: true } && !look.Skip.Contains(Name);
    }

    // ---------- Places ----------

    private void OnBefore(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("FishingSkin.OnBefore");
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null || !addon->IsReady)
            return;
        if (!IsOn())
        {
            RestorePlaces(addon);
            return;
        }
        try
        {
            SetShorter(addon, true);
            if (shorter && NodeLab.FindNode(&addon->UldManager, Half) is var half && half != null)
                moved.Move(half, Half, new MapWindow.Spot(half->X, HalfY, half->ScaleX));
            if (shorter && NodeLab.FindNode(&addon->UldManager, Fish) is var fish && fish != null)
                moved.Move(fish, Fish, new MapWindow.Spot(fish->X, moved.GameOf(fish, Fish).Y - Shorter, fish->ScaleX));
            PlaceCross(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "FishingSkin: placing the map failed.");
        }
    }

    // The whole button, so clicks go along. The middle of its sign is at 20, 19.
    private void PlaceCross(AtkUnitBase* addon)
    {
        var node = NodeLab.FindNode(&addon->UldManager, MapCross);
        var around = NodeLab.FindNode(&addon->UldManager, Frame);
        if (!plugin.Configuration.ReskinWindows.Close || node == null || around == null || node->ParentNode != around->ParentNode)
        {
            moved.Back(addon, MapCross);
            return;
        }
        var (x, y) = (around->X + around->Width - Side - TownZoom.Margin - TownZoom.Side / 2f, around->Y + MapSkin.StripMiddle);
        moved.Move(node, MapCross, new MapWindow.Spot(x - 20f, y - 19f, moved.GameOf(node, MapCross).Scale));
    }

    private void SetShorter(AtkUnitBase* addon, bool on)
    {
        if (on == shorter)
            return;
        var area = &((AddonFishingNote*)addon)->Atk2DAreaMap;
        var map = NodeLab.FindNode(&addon->UldManager, Map);
        // Only if this is the map we know: the game keeps half the height of the frame in there (322 of 644).
        var around = NodeLab.FindNode(&addon->UldManager, Frame);
        if (map == null || around == null || Math.Abs(area->Height * 2 - around->Height) > 2)
        {
            if (map != null && around != null && loggedErrors.Add("height"))
                Plugin.Log.Information($"FishingSkin: the map keeps its height, {around->Height} and {area->Height} do not fit.");
            return;
        }
        var change = on ? -Shorter : Shorter;
        if (!TownZoom.ChangeHeight(area, map, change))
            return;
        shorter = on;
        foreach (var id in Shortened)
            if (NodeLab.FindNode(&addon->UldManager, id) is var node && node != null)
                node->SetHeight((ushort)(node->Height + change));
    }

    private void RestorePlaces(AtkUnitBase* addon)
    {
        try
        {
            foreach (var id in (ReadOnlySpan<uint>)[MapCross, Fish, Half])
                moved.Back(addon, id);
            if (shorter && addon != null && addon->IsReady)
                SetShorter(addon, false);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "FishingSkin: putting the game's places back failed.");
        }
    }

    // ---------- Ours ----------

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("FishingSkin.OnUpdate");
        var addon = Addon();
        if (!IsOn() || CopiedLines.Unsafe(addon))
        {
            PutBack(addon);
            return;
        }
        if (addon == null || !addon->IsReady || !addon->IsVisible)
            return; // closed: ours are in the window itself and hide with it
        try
        {
            DrawFrame(addon, plugin.Configuration.ReskinWindows);
            DrawListCross(addon, plugin.Configuration.ReskinWindows);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "FishingSkin: update failed.");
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
        var box = new PixelBox(at.X(node->X + Side), at.Y(node->Y + Top), at.X(node->X + node->Width - Side), at.Y(node->Y + node->Height - Bottom));
        if (box.W < 60 || box.H < 60)
            return;
        frame.Begin(node, false);
        frame.Replaced.Add((nint)node);
        if (SkinBoxes.IsShown(node))
            MapSkin.DrawAround(frame, at, box, at.Y(node->Y + Strip), look, PixelTint.Of(node, node->ParentNode));
        MapSkin.DrawCross(frame, at, node->ParentNode, sign, ring, button, look, TownZoom.Side);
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
        using var measured = SpeedTest.Of("FishingSkin.OnWindow");
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            frame.HideGamePieces(addon);
            cross.HideGamePieces(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "FishingSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        moved.Clear();
        shorter = false;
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
                LogOnce(ex, "FishingSkin: putting the game's pieces back failed.");
            }
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
