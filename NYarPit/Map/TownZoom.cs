using System;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;

namespace NYarPit;

// Zoom for the map of the Aethernet window, which the game does not have: the mouse wheel, and - bar + in the top strip.
// And another height for that map (SetHeight), with the steps the game takes when the big map changes its size.
//
// What it writes to the game (the owner's OK, 2026-12-18), only when the zoom changes, and the same steps as the game's own when it
// opens the window: the zoom of the window's map (three numbers and SetMapScale), its place (SetPosition), then the icons are
// placed again. The game's zoom is put back when off and in Dispose; a window that opens again starts with the game's.
public sealed unsafe class TownZoom : IDisposable
{
    private const float Most = 2f, LeastWithEmptySpace = 0.25f, MapSide = 2048f; // 1 = the map's picture at its full size
    private const float WheelStep = 1.15f, ButtonStep = 1.3f;

    // In the window's units, in the top strip, left.
    private const float Left = 517f, Gap = 4f, RailLength = 60f;
    public const float Side = 17f, Margin = 3f; // of the buttons, and from the edge of the map to them

    private readonly OwnTexts texts = new();
    private readonly SkinBoxes signs;
    private readonly MapZoomBar bar = new();
    private readonly CollisionNode?[] zones = new CollisionNode?[2];
    private static readonly delegate* unmanaged<Atk2DAreaMap*, void> placeIcons = FindPlaceIcons();
    private float? game;   // the game's zoom, once ours counts
    private float? wanted; // from the bar or a button, done in the window's next update

    public TownZoom() => signs = new SkinBoxes(texts);

    private static delegate* unmanaged<Atk2DAreaMap*, void> FindPlaceIcons()
    {
        try
        {
            // Not in ClientStructs: read from the game's own code (2026-12-18). Puts every icon in its place for the zoom.
            return (delegate* unmanaged<Atk2DAreaMap*, void>)Dependencies.Find("48 8B C4 48 89 58 18 56 48 81 EC 80 00 00 00 0F 29 70 E8 33 F6 48 8B D9 0F 29", "place the icons");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "TownZoom: the game's function was not found, no zoom in the Aethernet window, and the fishing map keeps its height.");
            return null;
        }
    }

    public void Dispose()
    {
        RemoveBar();
        bar.Dispose();
        texts.Dispose();
    }

    // The window is gone.
    public void Forget() => game = wanted = null;

    public void PutBack(AddonTeleportTown* addon)
    {
        if (game is { } zoom && addon != null && addon->AtkUnitBase.IsReady)
            Set(addon, zoom, null);
        Forget();
    }

    // Right before the window's own update. map: the piece that cuts the map off. covered: how much of its top is under the strip.
    public void Update(AddonTeleportTown* addon, AtkResNode* map, float covered, bool noEmptySpace)
    {
        if (map == null || placeIcons == null || !addon->AtkUnitBase.IsVisible)
            return;
        ref var area = ref addon->AreaMap;
        // +0x5A8: it is dragged, +0x5B1: it moves to a place by itself. The game then writes the place every frame.
        if (!(area.MapScale > 0.01f) || *((byte*)addon + 0x5A8) != 0 || *((byte*)addon + 0x5B1) != 0)
            return;
        var zoom = wanted;
        Vector2? under = null;
        wanted = null;
        ref var cursor = ref UIInputData.Instance()->CursorInputs;
        if (zoom == null && cursor.MouseWheel != 0 && SkinBoxes.IsOver(map) && PixelSpace.Of(map) is { } at)
        {
            zoom = area.MapScale * (cursor.MouseWheel > 0 ? WheelStep : 1f / WheelStep);
            under = at.In(cursor.PositionX, cursor.PositionY);
        }
        if (zoom == null && game == null)
            return;
        var value = Math.Clamp(zoom ?? area.MapScale, // also when the map became higher: no empty space
            Least(map, covered, noEmptySpace), Most);
        if (MathF.Abs(value - area.MapScale) < 0.0001f)
            return;
        game ??= area.MapScale;
        Set(addon, value, under);
    }

    // So far out that the map just fills the window.
    private static float Least(AtkResNode* map, float covered, bool noEmptySpace)
        => noEmptySpace ? Math.Max(map->Width, map->Height - covered) / MapSide : LeastWithEmptySpace;

    // under: stays where it is on screen (the mouse). Null: the middle does.
    private void Set(AddonTeleportTown* addon, float zoom, Vector2? under)
    {
        var map = &addon->AreaMap;
        if (placeIcons == null || map->ComponentMap == null || !(map->MapScale > 0.01f))
            return;
        var place = new Vector2(map->MapOffsetX, map->MapOffsetY);
        if (under is { } point) // Width and Height are half the size the map is drawn for: its middle
            place += (point - new Vector2(map->Width, map->Height)) * (1f / map->MapScale - 1f / zoom);
        map->MapScale = map->MarkerPositionScaling = zoom;
        map->DragSpeed = 1f / zoom; // so it stays under the mouse
        map->ComponentMap->SetMapScale(zoom);
        map->SetPosition(place.X, place.Y); // also keeps it in its window (MapLimits)
        placeIcons(map);
    }

    // So many units higher, or lower. Not simply the piece's height: the fishing log counts with that of the frame around its map.
    // False: not now. The place on the map stays, as far as its edge allows.
    public static bool ChangeHeight(Atk2DAreaMap* map, AtkResNode* node, int change)
    {
        if (placeIcons == null || node == null || map->ComponentMap == null || (nint)NodeLab.ComponentOf(node) != (nint)map->ComponentMap || node->Height + change < 100)
            return false;
        var height = (ushort)(node->Height + change);
        node->SetHeight(height);
        var zone = NodeLab.FindNode(&map->ComponentMap->UldManager, 12); // where the mouse counts
        if (zone != null)
            zone->SetHeight(height);
        map->Height = (ushort)(map->Height + change / 2);
        map->SetPosition(map->MapOffsetX, map->MapOffsetY);
        map->ComponentMap->SetMapSize(map->ComponentMap->MapWidth, map->ComponentMap->MapHeight + change);
        placeIcons(map);
        return true;
    }

    // ---------- The bar ----------

    // anchor: what moves the window lies over the top strip, so ours go in front of it. middle: of the strip's height.
    public void DrawBar(AddonTeleportTown* addon, AtkResNode* anchor, float middle, AtkResNode* map, float covered, bool noEmptySpace, WindowButtonLook look)
    {
        if (placeIcons == null || anchor == null || map == null || PixelSpace.Of(anchor->ParentNode) is not { } at)
        {
            RemoveBar();
            return;
        }
        signs.Begin(anchor, false);
        for (var i = 0; i < zones.Length; i++)
        {
            var bigger = i == 1;
            var left = bigger ? Left + Side + Gap + RailLength + Gap : Left;
            if (zones[i] == null)
            {
                var zone = zones[i] = new CollisionNode { Size = new Vector2(Side), IsVisible = true, ShowClickableCursor = true };
                zone.AddEvent(AtkEventType.MouseDown, (_, _, _, _, data) =>
                {
                    var open = (AddonTeleportTown*)Plugin.GameGui.GetAddonByName(TownSkin.Name).Address;
                    if (open != null && data != null && data->MouseData.ButtonId == 0)
                        wanted = open->AreaMap.MapScale * (bigger ? ButtonStep : 1f / ButtonStep);
                });
                zone.AttachNode(anchor, NodePosition.AfterTarget);
            }
            zones[i]!.Position = new Vector2(left, middle - Side / 2f);
            var side = Math.Max(6, (int)MathF.Round(Side * at.Scale.Y));
            var (x, y) = (at.X(left), at.Y(middle - Side / 2f));
            var border = Math.Clamp(look.Border, 0, 6);
            var sign = bigger ? MinimapButton.ZoomIn : MinimapButton.ZoomOut;
            signs.Picture(at, bigger ? "more" : "less", new PixelBox(x, y, x + side, y + side), (sign, side, border, look.SignColor, look.Color, look.BorderColor),
                () => MinimapIcons.DrawButton(sign, side, border, 0, look.SignColor, look.Color, look.BorderColor), PixelTint.None);
        }
        signs.End();

        // Every step of the bar makes the map as much larger as the one before.
        var least = Least(map, covered, noEmptySpace);
        var range = MathF.Log(Most / least);
        bar.Run(anchor, at, look, Left + Side + Gap, middle, RailLength, MathF.Log(Math.Max(addon->AreaMap.MapScale, 0.01f) / least) / range, part =>
        {
            wanted = least * MathF.Exp(part * range);
            return part;
        });
    }

    public void RemoveBar()
    {
        bar.Remove();
        for (var i = 0; i < zones.Length; i++)
        {
            var old = zones[i];
            zones[i] = null;
            old?.Dispose();
        }
        signs.PutBack(null);
    }
}
