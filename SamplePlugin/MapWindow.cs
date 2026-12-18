using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Reskin > Map: where the big map stands, how large it is, its buttons inside the top bar, and which icons it shows.
// How it looks is MapSkin and ButtonSkin.
//
// What it writes to the game, all put back when off and in Dispose:
// - X, Y and scale of the window's top piece (WindowPlacer)
// - the window's size, with the game's own function (as in ChatSkin)
// - X, Y and scale of the buttons and the place menus (as in CharacterSkin)
// - visible or not: the zoom slider and the corner for resizing
// - a HOOK on the game's function that keeps the map in its window: it stops at the map's edge instead of its middle
// - Alpha_2 (what is really drawn) of the icons that are filtered out, never their own alpha: see ShowIcon
// - scale of the icons
public sealed unsafe class MapWindow : IDisposable
{
    // Node numbers and places from AreaMap.uld.
    private const uint Slider = 16, Corner = 50;

    // In the order of the game's column, top to bottom. #13 (world map) is in another group at the same place.
    private static readonly uint[] Row = [13, 19, 18, 20, 21, 22, 23, MapSkin.ZoomOut]; // then our own slider, and +
    private const float ButtonScale = 0.8f, ButtonStep = 20f, ButtonTop = -1.2f; // the plate, 22 of the button's 28, fits the bar of 21
    private const float RailLeft = 164f, RailLength = 60f, ButtonMiddle = ButtonTop + 14f * ButtonScale;

    // The menus and names of the place: as far to the left as the column was wide.
    private static readonly (uint Node, float X, float Y)[] Places = [(9, 4f, 24f), (10, 4f, 46f), (11, 32f, 66f), (12, 32f, 84f)];

    private const int Smallest = 200; // units
    private const int WholeMap = 512; // units, when zoomed out all the way: 2048 x 0.25

    private readonly record struct Spot(float X, float Y, float Scale);

    private delegate int IconAtDelegate(AddonAreaMap* addon, short x, short y, uint kinds, byte first);

    private readonly Plugin plugin;
    private readonly WindowPlacer placer = new();
    private readonly MapZoomBar zoomBar = new();
    private readonly MapAetherytes aetherytes = new();
    private readonly Hook<Atk2DAreaMap.Delegates.ClampPosition>? limit;
    private nint limited; // the window the hooks are for
    private readonly Hook<IconAtDelegate>? iconAt;
    private readonly delegate* unmanaged<AddonAreaMap*, uint, short, short, uint, byte> isIconAt;
    private readonly List<uint> inFrontIcons = []; // places of the aetherytes in the window's list
    private readonly Dictionary<uint, (Spot Game, Spot Ours)> moved = [];
    private readonly Dictionary<uint, nint> switchedOff = [];
    private readonly HashSet<nint> fadedIcons = [];
    private bool repaired;
    private readonly Dictionary<nint, (float Game, float Ours)> scaledIcons = [];
    private readonly SortedSet<uint> seenIcons = [];
    private readonly HashSet<string> loggedErrors = [];
    private HashSet<uint> hiddenIcons = [];
    private uint[]? hiddenIconsFrom;

    private (int W, int H)? gameSize; // before ours. In the window's own units, like the next two
    private (int W, int H) asked, last;
    private (Vector2 Mouse, int X, int Y, (short, short) Window)? pressed;
    private bool dragging;
    private long nextResize, saveAt, waitUntil;

    public IReadOnlyCollection<uint> SeenIcons => seenIcons;

    public MapWindow(Plugin plugin)
    {
        this.plugin = plugin;
        try
        {
            limit = Plugin.GameInterop.HookFromAddress<Atk2DAreaMap.Delegates.ClampPosition>((nint)Atk2DAreaMap.MemberFunctionPointers.ClampPosition, OnLimit);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "MapWindow: no hook, the map can show empty space around it.");
        }
        try
        {
            // Not in ClientStructs: read from the game's own code (2026-12-18). Which icon is at this place, and: is this icon there.
            isIconAt = (delegate* unmanaged<AddonAreaMap*, uint, short, short, uint, byte>)Plugin.SigScanner.ScanText(
                "40 53 4C 8B 91 38 04 00 00 45 0F B7 D9 41 0F B7 D8 4D 85 D2");
            iconAt = Plugin.GameInterop.HookFromSignature<IconAtDelegate>(
                "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 54 41 56 41 57 48 83 EC 30 8B B9 64 07 00 00", OnIconAt);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "MapWindow: no hook, icons over an aetheryte get its clicks.");
        }
        Plugin.Framework.Update += OnFrame;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreUpdate, MapSkin.Name, OnBeforeUpdate);
        // The game puts its icons in place in its requested update, and works out where they are drawn in the update after it:
        // a scale that comes later is never seen, the next requested update already has the game's again.
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRequestedUpdate, MapSkin.Name, OnIcons);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreUpdate, MapSkin.Name, OnIcons);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, MapSkin.Name, OnIcons);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, MapSkin.Name, OnIcons);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, MapSkin.Name, OnClosing);
    }

    // Must run on the game's main thread (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        limit?.Dispose();
        iconAt?.Dispose();
        limited = 0;
        Plugin.Framework.Update -= OnFrame;
        Plugin.AddonLifecycle.UnregisterListener(OnBeforeUpdate);
        Plugin.AddonLifecycle.UnregisterListener(OnIcons);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        RestoreAll((AtkUnitBase*)Plugin.GameGui.GetAddonByName(MapSkin.Name).Address);
        Try("removing our zoom bar", zoomBar.Dispose);
        if (saveAt != 0)
            plugin.Configuration.Save();
    }

    private MapLook? Look()
    {
        var config = plugin.Configuration;
        var windows = config.ReskinWindows;
        return config.ReskinEnabled && windows.Map.Enabled && !windows.Skip.Contains(MapSkin.Name) ? windows.Map : null;
    }

    private bool Touched => placer.Moved || gameSize != null || moved.Count > 0 || switchedOff.Count > 0 || fadedIcons.Count > 0 || scaledIcons.Count > 0;

    // Our own pieces, outside the game's own work on the window.
    private void OnFrame(IFramework framework)
    {
        var look = Look();
        Try("the hook", () => Switch(limit, look is { NoEmptySpace: true }));
        Try("the hook for clicks", () => Switch(iconAt, look is { AetherytesInFront: true }));
        if (!Plugin.KamiReady)
            return;
        if (look is not { TopBar: true })
            Try("removing our zoom bar", zoomBar.Remove);
        if (look is not { AetherytesInFront: true } and not { AetherCurrents: true })
            Try("removing our aetherytes", aetherytes.Remove);
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(MapSkin.Name).Address;
        if (look == null || addon == null || !addon->IsReady || !addon->IsVisible)
            return;
        if (look.TopBar && switchedOff.ContainsKey(Slider))
            Try("our zoom bar", () => zoomBar.Update(addon, plugin.Configuration.ReskinWindows.Inside, RailLeft, ButtonMiddle, RailLength));
        if (look.AetherytesInFront || look.AetherCurrents)
            Try("our aetherytes", () => aetherytes.MakePieces(addon));
    }

    // ---------- No empty space around the map ----------

    private static void Switch<T>(Hook<T>? hook, bool on) where T : Delegate
    {
        if (hook == null || hook.IsEnabled == on)
            return;
        if (on)
            hook.Enable();
        else
            hook.Disable();
    }

    // The game uses the same for other maps: only the big one is ours.
    private bool OnLimit(Atk2DAreaMap* map)
    {
        try
        {
            if (limited != 0 && map == &((AddonAreaMap*)limited)->AreaMap)
                Limit(map);
        }
        catch (Exception ex)
        {
            if (loggedErrors.Add("limit" + ex.Message))
                Plugin.Log.Error(ex, "MapWindow: limiting the map failed.");
        }
        return limit!.Original(map);
    }

    private void Limit(Atk2DAreaMap* map)
    {
        // The piece that cuts the map off (#53), and the map's picture in it (#9).
        var window = NodeLab.FindNode(&((AtkUnitBase*)limited)->UldManager, 53);
        var part = NodeLab.ComponentOf(window);
        var picture = part == null ? null : NodeLab.FindNode(&part->UldManager, 9);
        if (picture == null || (nint)part != (nint)map->ComponentMap || !(map->MapScale > 0.01f))
            return;
        // Width and Height are half the size the map is drawn for: its middle.
        map->MapOffsetX = Keep(map->MapOffsetX, -picture->X, window->Width - picture->X, map->Width, map->MapScale);
        map->MapOffsetY = Keep(map->MapOffsetY, -picture->Y, window->Height - picture->Y, map->Height, map->MapScale);

        // from, to: what is visible. The map is 2048 large, the offset counts from its middle.
        static float Keep(float offset, float from, float to, float middle, float zoom)
        {
            var (least, most) = ((middle - from) / zoom - 1024f, 1024f - (to - middle) / zoom);
            return least > most ? (least + most) / 2f : Math.Clamp(offset, least, most); // smaller than the window: in the middle
        }
    }

    // Before the game works out where everything is on screen, also for the mouse.
    private void OnBeforeUpdate(AddonEvent type, AddonArgs args)
    {
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null || !addon->IsReady || addon->RootNode == null)
            return;
        limited = (nint)addon;
        if (saveAt != 0 && Environment.TickCount64 > saveAt)
        {
            saveAt = 0;
            plugin.Configuration.Save();
        }
        if (Look() is not { } look)
        {
            if (Touched)
                RestoreAll(addon);
            return;
        }
        // Each on its own: a problem with one leaves the others working.
        Try("the buttons", () => Arrange(addon, look.TopBar));
        Try("the coordinates", () => PlaceCoordinates(addon, look.Coordinates));
        if (!look.OwnPlace)
        {
            Try("the game's place and size", () => PutPlaceBack(addon));
            return;
        }
        if (Environment.TickCount64 < waitUntil)
            return;
        Try("the size", () => KeepSize(addon, look));
        Try("the place", () =>
        {
            FollowMouse(addon, look);
            if (placer.Apply(addon, look.Place, new Vector2(MapSkin.Left, MapSkin.Top)))
                saveAt = Environment.TickCount64 + 500;
        });
    }

    // ---------- Size ----------

    private void KeepSize(AtkUnitBase* addon, MapLook look)
    {
        Switch(addon, Corner, look.SizeLocked || look.FitMap);
        var root = addon->RootNode;
        (int W, int H) now = (root->Width, root->Height);
        var before = last;
        last = now;
        if (!addon->IsVisible || !(root->Transform.M11 > 0.1f))
            return;
        var scale = look.Place.Filled ? look.Place.Size() : root->Transform.M11;
        const float beside = MapSkin.Left + MapSkin.Right, above = MapSkin.Top + MapSkin.Bottom;

        // The first time, or the player drags the corner.
        var dragged = !look.SizeLocked && !look.FitMap && before != default && now != before && now != asked && IsHeld();
        if (!look.SizeFilled || dragged)
        {
            look.Width = (int)MathF.Round((now.W - beside) * scale);
            look.Height = (int)MathF.Round((now.H - above) * scale);
            look.SizeFilled = true;
            saveAt = Environment.TickCount64 + 500; // not for every step of the mouse
            return;
        }

        var wanted = look.FitMap
            ? (W: (int)(WholeMap + beside), H: (int)(WholeMap + MapSkin.MapTop + MapSkin.Bottom))
            : (W: Math.Max(Smallest, (int)MathF.Round(look.Width / scale + beside)), H: Math.Max(Smallest, (int)MathF.Round(look.Height / scale + above)));
        var near = look.FitMap ? 0 : 1; // pixels and the window's units do not always come out the same
        if ((Math.Abs(now.W - wanted.W) <= near && Math.Abs(now.H - wanted.H) <= near) || (IsHeld() && !look.FitMap && !look.SizeLocked && now != before))
            return;
        var time = Environment.TickCount64;
        if (time < nextResize)
            return;
        nextResize = time + 100; // not every frame while a setting is dragged
        gameSize ??= now;
        addon->SetSizeFromConfig(wanted.W, wanted.H);
        asked = last = (root->Width, root->Height);
    }

    // ---------- Place ----------

    // The player drags the window by its top bar. The game then moves its own values, which are not where the window is now
    // that ours count: so only that it moves is taken from the game, and how far from the mouse.
    private void FollowMouse(AtkUnitBase* addon, MapLook look)
    {
        var place = look.Place;
        if (!IsHeld() || !addon->IsVisible || look.PlaceLocked || !place.Filled)
        {
            pressed = null;
            dragging = false;
            return;
        }
        ref var cursor = ref UIInputData.Instance()->CursorInputs;
        var mouse = new Vector2(cursor.PositionX, cursor.PositionY);
        var window = (addon->X, addon->Y);
        pressed ??= (mouse, place.X, place.Y, window);
        var from = pressed.Value;
        dragging |= window != from.Window;
        if (!dragging)
            return;
        // Never so far that the top bar is out of reach.
        var middle = HotbarLayout.ScreenMiddle();
        var wide = (int)(addon->RootNode->Width * place.Size());
        const int reach = 100;
        var x = Math.Clamp(from.X + (int)(mouse.X - from.Mouse.X), (int)-middle.X - wide + reach, (int)middle.X - reach);
        var y = Math.Clamp(from.Y + (int)(mouse.Y - from.Mouse.Y), (int)-middle.Y, (int)middle.Y - reach);
        if ((x, y) == (place.X, place.Y))
            return;
        (place.X, place.Y) = (x, y);
        saveAt = Environment.TickCount64 + 500;
    }

    private static bool IsHeld()
    {
        var input = UIInputData.Instance();
        return input != null && (input->CursorInputs.MouseButtonHeldFlags & MouseButtonFlags.LBUTTON) != 0;
    }

    private void PutPlaceBack(AtkUnitBase* addon)
    {
        Switch(addon, Corner, false);
        if (placer.Moved)
            placer.PutBack(addon);
        if (gameSize is { } size && addon != null)
            addon->SetSizeFromConfig(size.W, size.H);
        gameSize = null;
        asked = last = default;
        pressed = null;
        dragging = false;
    }

    // The tab's button: the game's place and size are put back, and filled in again from there.
    public void CopyFromGame()
    {
        var look = plugin.Configuration.ReskinWindows.Map;
        Try("the game's place and size", () => PutPlaceBack((AtkUnitBase*)Plugin.GameGui.GetAddonByName(MapSkin.Name).Address));
        look.Place.Filled = look.SizeFilled = false;
        waitUntil = Environment.TickCount64 + 300; // the game needs a moment to show it
    }

    // ---------- The buttons in the top bar ----------

    private void Arrange(AtkUnitBase* addon, bool on)
    {
        Switch(addon, Slider, on); // upright, and longer than the bar is high
        if (!on)
        {
            MoveBack(addon);
            return;
        }
        for (var i = 0; i < Row.Length; i++)
            Move(addon, Row[i], new Spot(i * ButtonStep, ButtonTop, ButtonScale));
        Move(addon, MapSkin.ZoomIn, new Spot(RailLeft + RailLength + 1.6f, ButtonTop, ButtonScale));
        foreach (var (node, x, y) in Places)
            Move(addon, node, new Spot(x, y, 1f));
    }

    // What the game (or another plugin) wants: whatever is not as we left it. It can change the place and leave our scale.
    private Spot GameOf(uint id, Spot now)
    {
        if (!moved.TryGetValue(id, out var known))
            return now;
        var (game, ours) = known;
        return new Spot(now.X == ours.X ? game.X : now.X, now.Y == ours.Y ? game.Y : now.Y, now.Scale == ours.Scale ? game.Scale : now.Scale);
    }

    private void Move(AtkUnitBase* addon, uint id, Spot ours)
    {
        var node = NodeLab.FindNode(&addon->UldManager, id);
        if (node == null)
            return;
        var now = Of(node);
        var game = GameOf(id, now);
        if (now != ours)
            Put(node, ours);
        moved[id] = (game, ours);
    }

    private void MoveBack(AtkUnitBase* addon)
    {
        foreach (var id in moved.Keys.Where(id => id != MapSkin.Coordinates).ToList())
            MoveBack(addon, id);
    }

    private void MoveBack(AtkUnitBase* addon, uint id)
    {
        if (!moved.Remove(id, out var known))
            return;
        var node = addon == null ? null : NodeLab.FindNode(&addon->UldManager, id);
        if (node != null && Of(node) == known.Ours)
            Put(node, known.Game);
    }

    private void PlaceCoordinates(AtkUnitBase* addon, MapCoordinates look)
    {
        if (!look.Own)
        {
            MoveBack(addon, MapSkin.Coordinates);
            return;
        }
        var node = NodeLab.FindNode(&addon->UldManager, MapSkin.Coordinates);
        var root = addon->RootNode;
        if (node == null || node->ParentNode != root || !(root->Transform.M11 > 0.1f))
            return;
        var now = Of(node);
        var game = GameOf(MapSkin.Coordinates, now);
        var scale = game.Scale * Math.Clamp(look.Size, 20, 400) / 100f;
        var (column, row) = ((int)look.Anchor % 3, (int)look.Anchor / 3);
        var pixel = 1f / root->Transform.M11;
        var left = MapSkin.Left + (root->Width - MapSkin.Left - MapSkin.Right - node->Width * scale) * column / 2f + look.X * pixel;
        var top = MapSkin.MapTop + (root->Height - MapSkin.MapTop - MapSkin.Bottom - node->Height * scale) * row / 2f + look.Y * pixel;
        // The game scales it around its origin, not its corner.
        Move(addon, MapSkin.Coordinates, new Spot(left - node->OriginX * (1f - scale), top - node->OriginY * (1f - scale), scale));
    }

    private static Spot Of(AtkResNode* node) => new(node->X, node->Y, node->ScaleX);

    private static void Put(AtkResNode* node, Spot spot)
    {
        node->SetPositionFloat(spot.X, spot.Y);
        node->SetScale(spot.Scale, spot.Scale);
    }

    // Off: not drawn and not clickable. Only switches back on what we switched off ourselves.
    private void Switch(AtkUnitBase* addon, uint id, bool off)
    {
        var node = addon == null || (!off && !switchedOff.ContainsKey(id)) ? null : NodeLab.FindNode(&addon->UldManager, id);
        if (off && node != null && node->IsVisible())
        {
            node->ToggleVisibility(false);
            switchedOff[id] = (nint)node;
        }
        else if (!off && switchedOff.Remove(id, out var known) && node != null && known == (nint)node)
            node->ToggleVisibility(true);
    }

    // ---------- Icons ----------

    // After the game's update and right before drawing.
    private void OnIcons(AddonEvent type, AddonArgs args)
    {
        var addon = (AddonAreaMap*)args.Addon.Address;
        inFrontIcons.Clear();
        if (addon == null || !addon->AtkUnitBase.IsReady || Look() is not { } look)
            return; // OnBeforeUpdate puts them back
        aetherytes.Begin();
        if (look.AetherCurrents)
            Try("the aether currents", () => ShowCurrents(addon, look.IconScale)); // first: aetherytes are in front of them
        Try("the icons", () => DoIcons(addon, look.HiddenIcons, look));
        Try("our aetherytes", aetherytes.Place);
    }

    private void ShowCurrents(AddonAreaMap* addon, int percent)
    {
        // +0x7BD: the player hides all icons with the check box in the top bar.
        var markers = addon->AreaMap.MarkerMemory;
        if (*((byte*)addon + 0x7BD) != 0 || markers == null)
            return;
        AtkResNode* any = null; // only to know what the icons are in
        for (var i = 0; any == null && i < addon->AreaMap.MarkerMemorySize; i++)
            any = NodeOf(markers[i].NodeContainer);
        aetherytes.AddCurrents(addon, any, percent);
    }

    // Which icon the mouse is on: for its tooltip and for clicks. The game takes the last one in its list, so an icon lying over
    // an aetheryte would get the click, while ours is drawn in front. Changes nothing in the game, only the answer.
    private int OnIconAt(AddonAreaMap* addon, short x, short y, uint kinds, byte first)
    {
        var found = iconAt!.Original(addon, x, y, kinds, first);
        try
        {
            // first: the game itself looks for one kind of icon first (a key is held). Mode 1 is the map of a region, with areas.
            if (first != 0 || found < 0 || addon == null || (nint)addon != limited || *(ushort*)((byte*)addon + 0x768) == 1 || inFrontIcons.Contains((uint)found))
                return found;
            var markers = addon->AreaMap.MarkerMemory;
            for (var i = inFrontIcons.Count - 1; markers != null && i >= 0; i--)
            {
                var index = inFrontIcons[i];
                // +0x32: what a click does, 0 = nothing.
                if (index < addon->AreaMap.MarkerMemorySize && *((byte*)&markers[index] + 0x32) != 0 && isIconAt(addon, index, x, y, kinds) != 0)
                    return (int)index;
            }
        }
        catch (Exception ex)
        {
            if (loggedErrors.Add("icon at" + ex.Message))
                Plugin.Log.Error(ex, "MapWindow: finding the icon under the mouse failed.");
        }
        return found;
    }

    // look: null when everything is put back.
    private void DoIcons(AddonAreaMap* addon, uint[] wanted, MapLook? look)
    {
        var inFront = look is { AetherytesInFront: true };
        if (wanted != hiddenIconsFrom)
            (hiddenIcons, hiddenIconsFrom) = ([.. wanted], wanted);
        var stage = AtkStage.Instance();
        var list = stage == null ? null : stage->GetExtendArrayData(ExtendArrayType.AreaMapSubZones);
        var markers = addon->AreaMap.MarkerMemory;
        var seen = new HashSet<nint>();
        if (list != null && list->DataArray != null && markers != null)
        {
            var count = Math.Min(list->AtkArrayData.Size, addon->AreaMap.MarkerMemorySize);
            for (var i = 0; i < count; i++)
            {
                // What the game gives the window to show, and the piece it shows it with.
                var marker = (MapMarkerBase*)list->DataArray[i];
                var node = NodeOf(markers[i].NodeContainer);
                if (node == null)
                    continue;
                var icon = marker == null ? 0 : marker->IconId;
                if (icon != 0 && node->IsVisible())
                    seenIcons.Add(icon);
                var hide = icon != 0 && hiddenIcons.Contains(icon);
                var isAetheryte = inFront && aetherytes.Is(icon);
                seen.Add((nint)node);
                if (!repaired)
                    RepairIcon(node);
                ScaleIcon(node, (byte*)&markers[i], look == null || icon == 0 ? 100 : isAetheryte && look.AetheryteOwnScale ? look.AetheryteScale : look.IconScale);
                if (isAetheryte && !hide)
                {
                    aetherytes.Add((AtkUnitBase*)addon, node, icon);
                    inFrontIcons.Add((uint)i);
                }
                if (hide)
                {
                    fadedIcons.Add((nint)node);
                    ShowIcon(node, false);
                }
                else if (fadedIcons.Remove((nint)node))
                    ShowIcon(node, true);
            }
            repaired |= seen.Count > 0;
        }
        // No longer there: forget them, never write to an old address.
        fadedIcons.IntersectWith(seen);
        foreach (var address in scaledIcons.Keys.Where(a => !seen.Contains(a)).ToList())
            scaledIcons.Remove(address);
    }

    // The game makes the map's icons again for every map, as copies of one of them. An icon that is made invisible by its own
    // alpha can be that one: then all copies are invisible too, until the game is restarted (2026-12-18). Alpha_2 is worked out
    // again by the game from that alpha, so it is safe, but must be written every frame.
    private static void ShowIcon(AtkResNode* node, bool show)
    {
        node->Alpha_2 = show ? node->Color.A : (byte)0;
        var part = NodeLab.ComponentOf(node);
        for (var i = 0; part != null && part->UldManager.NodeList != null && i < part->UldManager.NodeListCount; i++)
            if (part->UldManager.NodeList[i] is var piece && piece != null)
                piece->Alpha_2 = show ? piece->Color.A : (byte)0;
    }

    // Once: what an earlier version left invisible. In AreaMap.uld every piece of these icons has alpha 255, and no animation goes to 0.
    private static void RepairIcon(AtkResNode* node)
    {
        if (node->Color.A == 0)
            node->Color.A = 255;
        var part = NodeLab.ComponentOf(node);
        for (var i = 0; part != null && part->UldManager.NodeList != null && i < part->UldManager.NodeListCount; i++)
            if (part->UldManager.NodeList[i] is var piece && piece != null && piece->Color.A == 0)
                piece->Color.A = 255;
    }

    // The game gives an icon its scale when it puts it in its place, and turns it around its middle: so it stays there.
    // Only icons with one size at every zoom: areas and circles must keep the size of what they mark.
    private void ScaleIcon(AtkResNode* node, byte* marker, int percent)
    {
        // Not in ClientStructs: read from the game's own code that places the icons (2026-12-18).
        const uint circle = 1u << 21, withTheMap = 1u << 25;
        if (*(float*)(marker + 0x8) != 0f || (*(uint*)(marker + 0xC) & (circle | withTheMap)) != 0)
            percent = 100;
        var now = node->ScaleX;
        var game = scaledIcons.TryGetValue((nint)node, out var known) && Math.Abs(now - known.Ours) < 0.001f ? known.Game : now;
        var ours = game * Math.Clamp(percent, 20, 400) / 100f;
        if (Math.Abs(now - ours) > 0.001f)
            node->SetScale(ours, ours);
        if (percent == 100)
            scaledIcons.Remove((nint)node);
        else
            scaledIcons[(nint)node] = (game, ours);
    }

    // Not in ClientStructs: read from the game's own code for the map (2026-12-18).
    private static AtkResNode* NodeOf(MapMarkerNodeContainer* container)
    {
        var node = container == null ? null : *(AtkResNode**)((byte*)container + 0x70);
        return node != null && (ushort)node->Type >= 1000 ? node : null;
    }

    // ---------- Cleaning up ----------

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        limited = 0;
        inFrontIcons.Clear();
        Try("removing our zoom bar", zoomBar.Remove);
        Try("removing our aetherytes", aetherytes.Remove);
        placer.Forget();
        moved.Clear();
        switchedOff.Clear();
        fadedIcons.Clear();
        scaledIcons.Clear();
        gameSize = null;
        asked = last = default;
        pressed = null;
        dragging = false;
    }

    private void RestoreAll(AtkUnitBase* addon)
    {
        Try("removing our zoom bar", zoomBar.Remove);
        Try("removing our aetherytes", aetherytes.Remove);
        if (addon != null && addon->IsReady)
        {
            Try("the game's icons", () => DoIcons((AddonAreaMap*)addon, [], null));
            Try("the game's buttons", () => Arrange(addon, false));
            Try("the game's coordinates", () => MoveBack(addon, MapSkin.Coordinates));
            Try("the game's place and size", () => PutPlaceBack(addon));
        }
        // Whatever is left belongs to a window that no longer exists.
        placer.Forget();
        moved.Clear();
        switchedOff.Clear();
        fadedIcons.Clear();
        scaledIcons.Clear();
        gameSize = null;
    }

    private void Try(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            if (loggedErrors.Add(what + ex.Message))
                Plugin.Log.Error(ex, $"MapWindow: {what} failed.");
        }
    }
}
