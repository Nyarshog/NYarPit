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
    public bool Zoom { get; set; } = true; // TownZoom
    public bool SameHeight { get; set; } = true; // the map as high as the list, only with Frame
    public MapCoordinates Coordinates { get; set; } = new() { Y = 32 }; // where the game has them

    // TownIcons.
    public bool RingOnShard { get; set; } = true; // the crosshair on the shard picked in the list, instead of in the middle
    public uint[] HiddenIcons { get; set; } = [];
    public int IconScale { get; set; } = 100; // percent
    public bool ShardsInFront { get; set; } = true; // aetherytes and aethernet shards
    public bool ShardOwnScale { get; set; } = true; // else they follow IconScale. Only with ShardsInFront
    public int ShardScale { get; set; } = 100;
}

// The window of an aethernet shard (TelepotTown, TeleportTown.uld): a list on the left, a map on the right. The frame of the left
// half is an ordinary one (WindowSkin), the map's is the same as that of the big map. Texts and list: ButtonSkin (AdjustTown).
// Lifestream only reads the values the game gives this window and answers for it, not its pieces (read in its file, 2026-12-18).
//
// What it writes to game pieces: Alpha_2 of the replaced ones, like SkinBoxes everywhere, place and scale of your
// coordinates and of the map's X, and place and height of the map. And the hook of MapLimits, the zoom of TownZoom
// and the icons of TownIcons. All put back when off and in Dispose.
public sealed unsafe class TownSkin : IDisposable
{
    public const string Name = "TelepotTown";

    // Node numbers (TeleportTown.uld).
    public const uint List = 9, MouseText = 12, CoordinatesText = 15, SmallList = 18, Frame = 20;
    private const uint ListCross = 2, Header = 3, MouseBack = 13, Half = 10, Coordinates = 14, MapCross = 19, Map = 21, MapBack = 22;

    // From the edge of the map's frame to the map. The map also goes on under the top strip, which ends at Strip.
    private const float Side = 10f, Top = 6f, Bottom = 10f, Strip = 27f, MapTop = 10f;

    // The map's half starts 4 above the list's and ends 4 below it (WindowSkin: its frame is 6 and 14 inside 640).
    private const float HalfY = 0f;
    private const int Shorter = 8;
    private static readonly uint[] Shortened = [Frame, MapBack];

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes frame, cross; // around the map; the X of the list
    private readonly TownZoom zoom = new();
    private readonly TownIcons icons = new();
    private readonly Dictionary<uint, (MapWindow.Spot Game, MapWindow.Spot Ours)> moved = [];
    private bool shorter;
    private readonly HashSet<string> loggedErrors = [];

    public TownSkin(Plugin plugin)
    {
        this.plugin = plugin;
        frame = new SkinBoxes(texts);
        cross = new SkinBoxes(texts);
        // Before the game puts the map in its place: in its requested update, and while it is dragged.
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreRequestedUpdate, Name, OnBefore);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreUpdate, Name, OnBefore);
        // The game has just placed its icons, and works out where they are drawn in the update after it.
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRequestedUpdate, Name, OnIcons);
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
        Plugin.AddonLifecycle.UnregisterListener(OnIcons);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        RestoreMap(Addon());
        icons.Dispose();
        zoom.Dispose();
        PutBack(Addon());
        texts.Dispose();
    }

    public IReadOnlyCollection<uint> SeenIcons => icons.SeenIcons;

    private static AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address;

    private TownLook? Look()
    {
        var config = plugin.Configuration;
        return config.ReskinEnabled && config.ReskinWindows.Town.Enabled && !config.ReskinWindows.Skip.Contains(Name) ? config.ReskinWindows.Town : null;
    }

    private void OnBefore(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("TownSkin.OnBefore");
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon == null || Look() is not { } look)
            {
                RestoreMap(addon);
                return;
            }
            var town = (AddonTeleportTown*)addon;
            if (look.NoEmptySpace)
                plugin.MapLimits.Set(Name, addon, &town->AreaMap, Map, Strip - MapTop);
            else
                plugin.MapLimits.Remove(Name);
            if (type != AddonEvent.PreUpdate || !addon->IsReady)
                return;
            var windows = plugin.Configuration.ReskinWindows;
            var framed = windows.Enabled && look.Frame;
            SetShorter(addon, framed && look.SameHeight);
            PlaceCross(addon, framed && windows.Close);
            PlaceCoordinates(addon, look.Coordinates);
            if (look.Zoom)
                zoom.Update(town, NodeLab.FindNode(&addon->UldManager, Map), Strip - MapTop, look.NoEmptySpace);
            else
                zoom.PutBack(town);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TownSkin: placing the map failed.");
        }
        if (type == AddonEvent.PreUpdate)
            OnIcons(type, args); // after the zoom, which places them again
    }

    private void OnIcons(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("TownSkin.OnIcons");
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon != null && addon->IsReady && Look() is { } look)
                icons.Run((AddonTeleportTown*)addon, look);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TownSkin: the icons failed.");
        }
    }

    private void PlaceCoordinates(AtkUnitBase* addon, MapCoordinates look)
    {
        var node = NodeLab.FindNode(&addon->UldManager, Coordinates);
        var around = NodeLab.FindNode(&addon->UldManager, Frame);
        var root = addon->RootNode;
        if (!look.Own || node == null || around == null || node->ParentNode != around->ParentNode || root == null || !(root->Transform.M11 > 0.1f))
        {
            MoveBack(addon, Coordinates);
            return;
        }
        Move(node, Coordinates, MapWindow.CoordinatesSpot(node, GameOf(node, Coordinates).Scale, look, new Vector2(around->X + Side, around->Y + Strip),
            new Vector2(around->Width - 2f * Side, around->Height - Strip - Bottom), 1f / root->Transform.M11));
    }

    // In the top strip, as far from the right as the zoom buttons are from the left. The whole button, so clicks go along.
    private void PlaceCross(AtkUnitBase* addon, bool on)
    {
        var node = NodeLab.FindNode(&addon->UldManager, MapCross);
        var around = NodeLab.FindNode(&addon->UldManager, Frame);
        if (!on || node == null || around == null || node->ParentNode != around->ParentNode)
        {
            MoveBack(addon, MapCross);
            return;
        }
        // The middle of its sign is at 20, 19.
        var (x, y) = (around->X + around->Width - Side - TownZoom.Margin - TownZoom.Side / 2f, around->Y + MapSkin.StripMiddle);
        Move(node, MapCross, new MapWindow.Spot(x - 20f, y - 19f, GameOf(node, MapCross).Scale));
    }

    // The map's half as high as the list's, top and bottom.
    private void SetShorter(AtkUnitBase* addon, bool on)
    {
        if (on)
        {
            var half = NodeLab.FindNode(&addon->UldManager, Half);
            if (half != null)
                Move(half, Half, new MapWindow.Spot(half->X, HalfY, half->ScaleX));
        }
        else
        {
            MoveBack(addon, Half);
        }
        if (on == shorter)
            return;
        var change = on ? -Shorter : Shorter;
        var map = NodeLab.FindNode(&addon->UldManager, Map);
        if (map == null || !zoom.SetHeight((AddonTeleportTown*)addon, map, map->Height + change))
            return;
        shorter = on;
        foreach (var id in Shortened)
            if (NodeLab.FindNode(&addon->UldManager, id) is var node && node != null)
                node->SetHeight((ushort)(node->Height + change));
    }

    // Whatever is not as we left it comes from the game.
    private MapWindow.Spot GameOf(AtkResNode* node, uint id)
    {
        var now = MapWindow.Of(node);
        return !moved.TryGetValue(id, out var known) ? now
            : new MapWindow.Spot(now.X == known.Ours.X ? known.Game.X : now.X, now.Y == known.Ours.Y ? known.Game.Y : now.Y, now.Scale == known.Ours.Scale ? known.Game.Scale : now.Scale);
    }

    private void Move(AtkResNode* node, uint id, MapWindow.Spot ours)
    {
        moved[id] = (GameOf(node, id), ours);
        if (MapWindow.Of(node) != ours)
            MapWindow.Put(node, ours);
    }

    private void MoveBack(AtkUnitBase* addon, uint id)
    {
        if (!moved.Remove(id, out var known))
            return;
        var node = addon == null ? null : NodeLab.FindNode(&addon->UldManager, id);
        if (node != null && MapWindow.Of(node) == known.Ours)
            MapWindow.Put(node, known.Game);
    }

    // The game's zoom and place again. Each on its own: a problem with one leaves the others working.
    private void RestoreMap(AtkUnitBase* addon)
    {
        plugin.MapLimits.Remove(Name);
        try
        {
            icons.PutBack((AddonTeleportTown*)addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TownSkin: putting the game's icons back failed.");
        }
        try
        {
            foreach (var id in (ReadOnlySpan<uint>)[Coordinates, MapCross, Half])
                MoveBack(addon, id);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TownSkin: putting the game's places back failed.");
        }
        try
        {
            zoom.PutBack((AddonTeleportTown*)addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TownSkin: putting the game's zoom back failed.");
        }
        try
        {
            if (shorter && addon != null && addon->IsReady)
                SetShorter(addon, false);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TownSkin: putting the game's height back failed.");
        }
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("TownSkin.OnUpdate");
        var addon = Addon();
        var look = plugin.Configuration.ReskinWindows;
        UpdateBar(addon, look);
        UpdateIcons(addon);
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

    private void UpdateIcons(AtkUnitBase* addon)
    {
        try
        {
            if (!Plugin.KamiReady || Look() is not { } town || CopiedLines.Unsafe(addon))
                icons.RemovePieces();
            else if (addon != null && addon->IsReady && addon->IsVisible)
                icons.MakePieces(addon, town);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TownSkin: our own icons failed.");
            icons.RemovePieces();
        }
    }

    private void UpdateBar(AtkUnitBase* addon, WindowLook look)
    {
        try
        {
            if (!Plugin.KamiReady || Look() is not { Zoom: true } town || CopiedLines.Unsafe(addon))
                zoom.RemoveBar();
            else if (addon != null && addon->IsReady && addon->IsVisible && NodeLab.FindNode(&addon->UldManager, Frame) is var around && around != null && around->ParentNode != null)
                zoom.DrawBar((AddonTeleportTown*)addon, NodeLab.FindNode(&addon->UldManager, Header), around->ParentNode->Y + around->Y + MapSkin.StripMiddle, NodeLab.FindNode(&addon->UldManager, Map), Strip - MapTop, town.NoEmptySpace, look.Inside);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TownSkin: the zoom bar failed.");
            zoom.RemoveBar();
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
        using var measured = SpeedTest.Of("TownSkin.OnWindow");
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
        OnIcons(type, args);
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        plugin.MapLimits.Remove(Name);
        icons.Forget();
        icons.RemovePieces();
        zoom.Forget();
        zoom.RemoveBar();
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
