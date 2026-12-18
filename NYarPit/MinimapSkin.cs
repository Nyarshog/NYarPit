using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using MapSymbol = Lumina.Excel.Sheets.MapSymbol;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// One symbol around the minimap. X, Y and Size only for those that can be moved.
[Serializable]
public class MinimapSymbol
{
    public bool Show { get; set; } = false;
    // This corner or side of the symbol sits on the same one of the map, border included. X and Y: from there, in screen pixels.
    public UnitTextPlace Anchor { get; set; } = UnitTextPlace.Center;
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public int Size { get; set; } = 100;
}

// Reskin > Minimap. What shows at first is what the owner had in Simple Tweaks (2026-12-16): only the weather.
[Serializable]
public class MinimapLook
{
    public bool Enabled { get; set; } = true;
    public bool Square { get; set; } = true;
    public int MapSize { get; set; } = 166; // of the window's units; the game draws the map 176 large and shows a circle of 156
    public float MapWidth { get; set; } = 0f; // old, in the same units. 0: MapSize, the one setting there was before
    public float MapHeight { get; set; } = 0f;
    // On screen, whatever Scale is. 0: the old ones, which follow the scale.
    public int PixelWidth { get; set; } = 0;
    public int PixelHeight { get; set; } = 0;

    private const float GameCircle = 156f;

    public const int LeastPixels = 60, MostPixels = 704; // the game's 176 at the largest scale, 400%

    // Own place only. The game draws the map 176 large, so a larger one needs a larger scale than the one that was set.
    public float DrawnScale()
        => Math.Clamp(MathF.Max(Scale / 100f, Square ? Math.Max(PixelWidth, PixelHeight) / Largest : 0f), 0.3f, 4f);

    // The map's size on screen. zoom: screen pixels for one unit of the window.
    public Vector2 Pixels(float zoom)
    {
        if (!Square)
            return new Vector2(GameCircle * zoom);
        float Side(int pixels, float units) => MathF.Min(pixels > 0 ? Math.Max(pixels, LeastPixels) : units * zoom, Largest * zoom);
        return new Vector2(Side(PixelWidth, ShownWidth()), Side(PixelHeight, ShownHeight()));
    }

    // The same in the window's units.
    public Vector2 Units(float zoom) => Pixels(zoom) / zoom;

    // From the old sizes, once the scale is known. From then on Scale does not change them.
    public void FillPixels()
    {
        if (!OwnPlace || !PlaceFilled)
            return;
        var scale = Math.Clamp(Scale, 30, 400) / 100f;
        if (PixelWidth <= 0)
            PixelWidth = (int)MathF.Round(ShownWidth() * scale);
        if (PixelHeight <= 0)
            PixelHeight = (int)MathF.Round(ShownHeight() * scale);
    }

    // -1 = left or top, 0 = middle, 1 = right or bottom.
    public static Vector2 Direction(UnitTextPlace place) => new((int)place % 3 - 1, (int)place / 3 - 1);

    // From X and Y to the middle of the map, in screen pixels.
    public Vector2 ToMiddle() => -Direction(Anchor) * Pixels(DrawnScale()) / 2f;

    // Where the game has each symbol in its window, how large that piece is, and the middle of what shows in it (NaviMap.uld).
    public (uint Id, MinimapSymbol Symbol, Vector2 Game, Vector2 Piece, Vector2 Middle)[] Symbols() =>
    [
        (2, ZoomIn, new(174f, 75f), new(28f, 28f), new(14f, 12f)), (3, ZoomOut, new(174f, 111f), new(28f, 28f), new(14f, 12f)),
        (4, NorthLock, new(170f, 132f), new(32f, 32f), new(15f, 15f)), (5, Coordinates, new(44f, 194f), new(130f, 28f), new(65f, 9f)),
        (14, Weather, new(158f, 24f), new(36f, 36f), new(18f, 17f)),
    ];

    // Whole pixels. A hair less, so that exactly a half always goes the same way.
    public static int Whole(float value) => (int)MathF.Round(value - 0.001f);

    // How large a symbol shows on screen. textWidth: of the coordinates, at scale 1.
    public Vector2 SymbolPixels(MinimapSymbol symbol, float zoom, float textWidth = 100f)
    {
        var scale = zoom * Math.Clamp(symbol.Size, 20, 400) / 100f;
        if (symbol == Coordinates)
            return new Vector2(Whole(textWidth * scale), Whole((CoordinatesOwnFont ? CoordinatesText.Size * 14f / 12f : 14f) * scale));
        if (symbol != Weather)
            return new Vector2(Math.Max(8, Whole(18f * scale)));
        return new Vector2(WeatherOwnBorder ? Math.Max(8, Whole(30f * scale)) + 2 * Math.Clamp(WeatherBorder, 0, 20) : Whole(32f * scale));
    }

    // Top left corner of a symbol on screen. map: its top left corner and size in whole pixels, without the border.
    public Vector2 SymbolCorner(MinimapSymbol symbol, Vector2 mapCorner, Vector2 mapSize, Vector2 pixels)
    {
        var border = new Vector2(Square ? Math.Clamp(Border, 0, 20) : 0f);
        var place = mapCorner - border + (Direction(symbol.Anchor) + Vector2.One) / 2f * (mapSize + 2f * border - pixels) + new Vector2(symbol.X, symbol.Y);
        return new Vector2(Whole(place.X), Whole(place.Y));
    }

    // Once, when the scale is known: X and Y were from the game's place, in the window's units. Nothing moves on screen.
    public void MakeSymbolPixels(float zoom)
    {
        if (SymbolPixelsMade)
            return;
        SymbolPixelsMade = true;
        var map = Pixels(zoom);
        var units = Units(zoom);
        foreach (var (_, symbol, game, piece, middle) in Symbols())
        {
            var size = Math.Clamp(symbol.Size, 20, 400) / 100f;
            var pixels = SymbolPixels(symbol, zoom);
            var at = game + new Vector2(symbol.X, symbol.Y) + Along(symbol.Anchor, units) + piece / 2f * (1f - size) + middle * size - new Vector2(109f, 106f);
            (symbol.X, symbol.Y) = (0, 0);
            var move = at * zoom - pixels / 2f - SymbolCorner(symbol, -map / 2f, map, pixels);
            (symbol.X, symbol.Y) = ((int)MathF.Round(move.X), (int)MathF.Round(move.Y));
        }
    }

    // Until 2026-12-17: how far a symbol goes along with its corner or side, compared with the game's own circle.
    private static Vector2 Along(UnitTextPlace anchor, Vector2 units) => Direction(anchor) * (units - new Vector2(GameCircle)) / 2f;

    // Another anchor: nothing moves on screen.
    public void SetAnchor(UnitTextPlace anchor)
    {
        var before = ToMiddle();
        Anchor = anchor;
        var move = before - ToMiddle();
        X += (int)MathF.Round(move.X);
        Y += (int)MathF.Round(move.Y);
    }

    private static void SetAnchor(MinimapSymbol symbol, UnitTextPlace anchor, Vector2 units)
    {
        var move = Along(symbol.Anchor, units) - Along(anchor, units);
        symbol.Anchor = anchor;
        symbol.X += (int)MathF.Round(move.X);
        symbol.Y += (int)MathF.Round(move.Y);
    }

    // Once: each symbol gets the corner or side it is at. Looked at with the old single size, which it was placed for.
    public void MakeAnchors()
    {
        if (AnchorsMade)
            return;
        AnchorsMade = true;
        var units = Square ? new Vector2(Math.Clamp(MapSize, 60, 176)) : new Vector2(GameCircle);
        // Where the game has their middle, from the middle of the map (NaviMap.uld). The zoom buttons stay together.
        var zoom = (new Vector2(79f + ZoomIn.X, -17f + ZoomIn.Y) + new Vector2(79f + ZoomOut.X, 19f + ZoomOut.Y)) / 2f;
        SetAnchor(ZoomIn, Nearest(zoom, units), units);
        SetAnchor(ZoomOut, Nearest(zoom, units), units);
        SetAnchor(NorthLock, Nearest(new Vector2(77f + NorthLock.X, 42f + NorthLock.Y), units), units);
        SetAnchor(Coordinates, Nearest(new Vector2(Coordinates.X, 102f + Coordinates.Y), units), units);
        SetAnchor(Weather, Nearest(new Vector2(67f + Weather.X, -64f + Weather.Y), units), units);
    }

    private static UnitTextPlace Nearest(Vector2 place, Vector2 units)
    {
        int Side(float at, float size) => at < -size / 4f ? 0 : at > size / 4f ? 2 : 1;
        return (UnitTextPlace)(Side(place.Y, units.Y) * 3 + Side(place.X, units.X));
    }

    private const float Smallest = 60f, Largest = 176f;
    private float ShownWidth() => Math.Clamp(MapWidth > 0f ? MapWidth : MapSize, Smallest, Largest);
    private float ShownHeight() => Math.Clamp(MapHeight > 0f ? MapHeight : MapSize, Smallest, Largest);
    public int Rounding { get; set; } = 0;  // 100 = a circle
    public int Border { get; set; } = 1;    // in screen pixels
    public Vector4 BorderColor { get; set; } = DefaultColors.Border;
    // Place and size of the whole minimap, instead of Edit HUD's. X and Y: the map's anchor, from the middle of the screen.
    public bool OwnPlace { get; set; } = false;
    public bool PlaceFilled { get; set; } = false; // false: starts from the game's
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public int Scale { get; set; } = 100;
    public UnitTextPlace Anchor { get; set; } = UnitTextPlace.Center; // this corner or side stays where it is when the size changes
    public bool AnchorsMade { get; set; } = false;
    public bool SymbolPixelsMade { get; set; } = false;
    public int IconScale { get; set; } = 100; // of the icons inside the map
    public MinimapSymbol ZoomIn { get; set; } = new();
    public MinimapSymbol ZoomOut { get; set; } = new();
    public MinimapSymbol NorthLock { get; set; } = new();
    public MinimapSymbol Coordinates { get; set; } = new();
    public bool CoordinatesOwnFont { get; set; } = false;
    public NameplateText CoordinatesText { get; set; } = new() { Font = NameplateFont.Overpass, Size = 12 };
    public MinimapSymbol Weather { get; set; } = new() { Show = true };
    public bool WeatherOwnBorder { get; set; } = true;
    public int WeatherBorder { get; set; } = 2; // in screen pixels
    public Vector4 WeatherBorderColor { get; set; } = DefaultColors.Border;
    public int WeatherZoom { get; set; } = 115; // 100 = the whole icon, with its own dark edge
    public MinimapSymbol Compass { get; set; } = new();
    public NameplateText CompassText { get; set; } = new() { Font = NameplateFont.Overpass, Size = 16 }; // Axis: the game's letters
    public bool CompassNorthOwnColor { get; set; } = true;
    public Vector4 CompassNorthColor { get; set; } = new(0.9f, 0.3f, 0.2f, 1f);
    public int CompassOffset { get; set; } = 12; // middle of the letters, outside the border
    public MinimapSymbol Sun { get; set; } = new(); // Show and Size (only of our own sun)
    public bool SunSnap { get; set; } = true;        // false: on the game's circle
    public int SunOffset { get; set; } = 0;          // its middle, outside the border
    public bool SunOwnIcon { get; set; } = true;
    public Vector4 SunColor { get; set; } = new(1f, 0.8f, 0.32f, 1f);
    public Vector4 SunOutline { get; set; } = DefaultColors.Border;
    // The zoom buttons and the cog, all three the same look.
    public bool ButtonsOwnIcons { get; set; } = true;
    public int ButtonRounding { get; set; } = 0; // 100 = a circle
    public int ButtonBorder { get; set; } = 1;   // in screen pixels
    public Vector4 ButtonColor { get; set; } = new(0.88f, 0.88f, 0.88f, 1f);
    public Vector4 ButtonHighlight { get; set; } = new(1f, 0.8f, 0.32f, 1f); // under the mouse, and the cog while it is on
    public Vector4 ButtonBack { get; set; } = new(0.16f, 0.16f, 0.16f, 0.9f);
    public Vector4 ButtonBorderColor { get; set; } = DefaultColors.Border;
    // Icons inside the map that do not show, by the game's icon number. An array: saved entries would be added to a list.
    public uint[] HiddenIcons { get; set; } = [];
}

// Reskin > Minimap: a square (or rounded) map with our own border, the symbols around it, and icons inside it that do not show.
//
// How the game does it (its layout file NaviMap.uld and its program file, read 2026-12-16): the map with everything on it
// (#18) is drawn into a picture; one image piece (#17) then shows that picture, cut out by its own texture, a white circle.
// - Shape: #17 gets the parts list (= which texture) of a piece of ours with a white square. The game's texture and parts list
//   stay as they are. Put back when switched off, before the window closes, and in Dispose (Borrowed).
// - Border: the same with the sun's piece (#16), and the sun is shown by the game's plain ring (#15), which is drawn after it:
//   so the sun is in front of the border. A piece of our own in front of #17 did not show in game (2026-12-16, cause unknown).
// - Compass letters (#9 to #12) and the weather's bronze ring (#2 inside #14) show our pictures too. Only their place ON SCREEN
//   is written, every frame after the game's update; their own X, Y and rotation stay the game's, so we can read the angle.
// - Zoom buttons and cog: the sign inside each button (#2 in #2, #3, #4) shows our picture (MinimapIcons.cs). The game still
//   colors and moves that piece while pressed or unavailable. The shadow, and the cog's ring, are hidden by alpha.
// - Coordinates in our font: the same with the picture behind the coordinates (#7); the game's text (#6) is made invisible.
// - Symbols: visibility, place and scale of the game's pieces.
// - Place and size of everything: place and scale of the window's top piece (#1). The window's own values, which Edit HUD
//   uses, are never written.
// - Icons in the map: alpha only (GameFramesHider.HideOrRestore): the game decides every frame which ones are visible.
// The window can be made again at any time (UI reload, zone), so everything is looked up and checked every frame.
public sealed unsafe class MinimapSkin : IDisposable
{
    private const string Window = "_NaviMap";
    private const uint RootId = 1, MaskId = 17, RingId = 15, SunId = 16, WeatherId = 14, WeatherFrameId = 2, WeatherIconId = 3, WeatherBackId = 4,
         FancyRingId = 13, CoordinatesId = 5, CoordinatesTextId = 6, CoordinatesBackId = 7;
    private static readonly Vector2 MapMiddle = new(21f + 88f, 18f + 88f); // of #17, in the window
    private const float IconSide = 32f;
    private const float MaskSide = 176f;
    // The game smooths the mask over its neighboring dots: with 4 dots for each screen pixel that stays within one pixel.
    private const int MaskDetail = 4;
    private const ushort SunPart = 2;   // of the window's pictures (NaviMap.uld)
    private const float SunSide = 36f;
    private const float OwnSunSide = 26f, ButtonSide = 18f;
    // The game's button, the middle of its click zone in it, and its other pictures (NaviMap.uld).
    private static readonly (uint Id, MinimapButton Button, Vector2 Middle, uint Zone, uint[] Others)[] Buttons =
    [
        (2, MinimapButton.ZoomIn, new(14f, 12f), 4, [3]), (3, MinimapButton.ZoomOut, new(14f, 12f), 4, [3]),
        (4, MinimapButton.Cog, new(15f, 15f), 5, [3, 4]),
    ];
    private static readonly Vector2 WeatherMiddle = new(18f, 17f); // of its icon, in #14
    private const float WeatherSide = 30f;
    private const float WeatherDisc = 27.5f; // all 98 weather icons (64x64) are round with a radius of 29, the last bit soft
    // Letter, piece, and where the game has it at rest, from the middle of the map (NaviMap.uld).
    private static readonly (uint Id, string Letter, Vector2 Game, Vector2 Straight)[] Letters =
    [
        (9, "N", new(-1f, -79f), new(0f, -1f)), (10, "W", new(-86f, -1f), new(-1f, 0f)),
        (11, "S", new(0f, 79f), new(0f, 1f)), (12, "E", new(80f, -1f), new(1f, 0f)),
    ];
    private const int ArrowStep = 0x30; // each icon also has an arrow at the edge of the map, in a list of its own

    private readonly record struct MaskLook(int Side, float X, float Y, float Scale, Vector4 Map, float Radius);
    private readonly record struct RingLook(int Width, int Height, int Border, float Radius, Vector4 Color);
    private readonly record struct TextKey(string Text, NameplateFont Font, int Size, bool Bold, Vector4 Color, Vector4 Outline);
    private readonly record struct Place(float X, float Y, float ScaleX, float ScaleY);
    private readonly record struct SunLook(int Side, Vector4 Color, Vector4 Outline);
    private readonly record struct ButtonLook(int Side, int Border, int Rounding, Vector4 Sign, Vector4 Back, Vector4 Line);
    private readonly record struct WeatherLook(uint Icon, int Side, int Border, Vector4 Color, int Zoom);
    // The map on screen, without its border.
    private readonly record struct MapShape(float Left, float Top, Vector2 Size, float Radius, float Scale);

    // A game piece that shows a picture of ours, and what it had before.
    private sealed class Borrowed(uint id, uint inside = 0, bool placed = true)
    {
        public readonly uint Id = id, Inside = inside; // inside: the part of the window it is in
        public readonly bool Placed = placed;          // false: X, Y and scale are left alone
        public TextKey Text;
        public FontPictures.Picture? Drawn;
        public OwnPiece? Piece; // never in the window itself: it only holds the picture
        public nint Node;       // the game's piece while it uses ours
        public AtkUldPartsList* Parts;
        public ushort PartId, Width, Height;
        public Place Place;
        public bool Shown;
    }

    private readonly Plugin plugin;
    private readonly FontPictures fontPictures = new(System.IO.Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName ?? "", "Fonts"));
    private readonly Borrowed mask = new(MaskId), ring = new(SunId, 0, false), sun = new(RingId, 0, false), coordinates = new(CoordinatesBackId), weather = new(WeatherFrameId, WeatherId, false);
    private readonly Borrowed[] compass = Letters.Select(l => new Borrowed(l.Id, 0, false)).ToArray();
    private readonly Borrowed gameSun = new(SunId, 0, false); // our sun without our border
    private readonly Borrowed[] buttons = Buttons.Select(b => new Borrowed(2, b.Id, false)).ToArray();
    private readonly ButtonLook[] buttonLooks = new ButtonLook[Buttons.Length];
    private readonly Dictionary<nint, (byte, byte)> fadedButtons = [];
    private readonly Dictionary<uint, byte[]?> weatherIcons = [];
    private readonly Dictionary<nint, (Vector2 Origin, Vector2 Scale, float Ours)> scaledIcons = [];
    private readonly HashSet<nint> invisible = [];                        // pieces we made invisible
    private readonly Dictionary<nint, (Place Game, Place Ours)> moved = [];
    private readonly Dictionary<nint, (byte, byte)> fadedIcons = [];
    private readonly HashSet<string> loggedErrors = [];
    private readonly SortedSet<uint> seenIcons = [];
    private HashSet<uint> hiddenIcons = [];
    private uint[]? hiddenIconsFrom;

    private MaskLook maskLook;
    private RingLook ringLook;
    private WeatherLook weatherLook;
    private SunLook sunLook, gameSunLook;
    private float sunAngle;

    // Not a setting: off again after a reload. TrackerMover draws the handle.
    public bool Unlocked;

    public MinimapSkin(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreUpdate, Window, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, Window, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Window, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Window, OnClosing);
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        RestoreAll((AddonNaviMap*)Plugin.GameGui.GetAddonByName(Window).Address);
        fontPictures.Dispose();
    }

    // Icons the minimap showed since the plugin started.
    public IReadOnlyCollection<uint> SeenIcons => seenIcons;

    // The game's list of map symbols: icon number and name. Several with the same icon count as one.
    public static List<(uint Icon, string Name)> KnownIcons()
        => Plugin.DataManager.GetExcelSheet<MapSymbol>()
            .Select(s => (Icon: (uint)s.Icon, Name: s.PlaceName.ValueNullable?.Name.ExtractText() ?? ""))
            .Where(s => s.Icon != 0 && s.Name != "")
            .GroupBy(s => s.Icon)
            .Select(g => (g.Key, string.Join(", ", g.Select(s => s.Name).Distinct())))
            .OrderBy(s => s.Item2, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private MinimapLook? Look()
    {
        var config = plugin.Configuration;
        return config.ReskinEnabled && config.ReskinMinimap.Enabled ? config.ReskinMinimap : null;
    }

    private bool Touched => mask.Piece != null || ring.Piece != null || coordinates.Piece != null || weather.Piece != null || compass.Any(c => c.Piece != null)
                            || gameSun.Piece != null || fadedButtons.Count > 0 || buttons.Any(b => b.Piece != null) || invisible.Count > 0 || moved.Count > 0
                            || fadedIcons.Count > 0 || scaledIcons.Count > 0;

    private void OnClosing(AddonEvent type, AddonArgs args) => RestoreAll((AddonNaviMap*)args.Addon.Address);

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("MinimapSkin.OnWindow");
        var addon = (AddonNaviMap*)args.Addon.Address;
        if (addon == null)
            return;
        if (Look() is not { } look)
        {
            if (Touched)
                RestoreAll(addon);
            return;
        }
        // Each on its own: a problem with one leaves the others working.
        if (type == AddonEvent.PreUpdate)
        {
            // Before the game works out where everything is on screen, also for the mouse.
            Try("the place", () => PlaceWindow(addon, look));
            Try("moving the symbols", () => MoveSymbols(addon, look));
            Try("the size of the icons", () => ScaleIcons(addon, look.IconScale));
            return;
        }
        Try("the symbols", () => ShowSymbols(addon, look));
        Try("the icons", () => HideIcons(addon, look));
        if (type != AddonEvent.PostUpdate)
            return;
        Try("the coordinates", () => ShowCoordinates(addon, look));
        try
        {
            if (look.Square && Plugin.KamiReady)
                Shape(addon, look);
            else
                RestoreShape(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "the shape");
            Try("the game's shape", () => RestoreShape(addon));
        }
        Try("the sun", () => ShowGameSun(addon, look));
        Try("the buttons", () => ShowButtons(addon, look));
        Try("the compass", () => ShowCompass(addon, look));
        Try("the weather", () => ShowWeather(addon, look));
    }

    private void Try(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            LogOnce(ex, what);
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, $"MinimapSkin: {what} failed.");
    }

    private void RestoreAll(AddonNaviMap* addon)
    {
        Try("the game's shape", () => RestoreShape(addon));
        Try("the game's coordinates", () => RestoreCoordinates(addon));
        Try("the game's sun", () => GiveBack(addon, gameSun));
        Try("the game's buttons", () =>
        {
            for (var i = 0; i < Buttons.Length; i++)
                RestoreButton(addon, i);
        });
        Try("the game's weather", () => RestoreWeather(addon));
        Try("the game's compass", () => RestoreCompass(addon));
        if (addon != null)
        {
            Try("the game's icon size", () => ScaleIcons(addon, 100));
            Try("the game's symbols", () =>
            {
                for (var i = 0; i < addon->UldManager.NodeListCount; i++)
                {
                    var node = addon->UldManager.NodeList[i];
                    if (node == null)
                        continue;
                    SetShown(node, true);
                    MoveBack(node);
                }
            });
            Try("the game's icons", () => HideIcons(addon, null));
        }
        // Whatever is left belongs to a window that no longer exists.
        invisible.Clear();
        moved.Clear();
        fadedIcons.Clear();
        fadedButtons.Clear();
        scaledIcons.Clear();
    }

    private static AtkResNode* Find(AddonNaviMap* addon, uint id) => NodeLab.FindNode(&addon->UldManager, id);

    // ---------- Shape and border ----------

    // False: not worked out yet.
    private static bool ShapeOf(AddonNaviMap* addon, MinimapLook look, out MapShape shape)
    {
        shape = default;
        var node = Find(addon, MaskId);
        if (node == null || node->Type != NodeType.Image || node->ParentNode == null)
            return false;
        var scale = node->Transform.M11;
        if (!(scale > 0.1f && scale < 10f))
            return false;
        var (corner, size) = MapBox(look, new Vector2(node->ScreenX, node->ScreenY) + new Vector2(MaskSide / 2f * scale), scale);
        var half = MathF.Min(size.X, size.Y) / 2f;
        shape = new MapShape(corner.X, corner.Y, size,
            look.Square ? MathF.Round(half * Math.Clamp(look.Rounding, 0, 100) / 100f) : half, scale);
        return true;
    }

    // In whole pixels, without the border. gameMiddle: of the game's map, on screen. The game's own: a circle of 156.
    private static (Vector2 Corner, Vector2 Size) MapBox(MinimapLook look, Vector2 gameMiddle, float scale)
    {
        var pixels = look.Pixels(scale);
        var size = new Vector2(MathF.Round(pixels.X), MathF.Round(pixels.Y));
        var corner = gameMiddle - size / 2f;
        // The anchored side exactly where the settings have it, or it would jump by a pixel while the size changes.
        if (look is { OwnPlace: true, PlaceFilled: true })
            corner = HotbarLayout.ScreenMiddle() + new Vector2(look.X, look.Y) - size * (MinimapLook.Direction(look.Anchor) + Vector2.One) / 2f;
        return (new Vector2(MinimapLook.Whole(corner.X), MinimapLook.Whole(corner.Y)), size);
    }

    private void Shape(AddonNaviMap* addon, MinimapLook look)
    {
        if (!ShapeOf(addon, look, out var shape))
            return;
        var node = Find(addon, MaskId);
        var (left, top, size, radius, scale) = shape;
        var corner = new Vector2(node->ScreenX, node->ScreenY);
        var border = Math.Clamp(look.Border, 0, 20);

        // With a border, the map ends in the middle of its first pixel, so no gap and nothing sticking out.
        var under = border > 0 ? 0.5f : 0f;
        var wanted = new MaskLook((int)MathF.Ceiling(MaskSide * scale * MaskDetail), Short(left - corner.X), Short(top - corner.Y), Short(scale), new Vector4(size.X, size.Y, under, 0), radius);
        if (mask.Piece == null || maskLook != wanted)
        {
            Load(mask, wanted.Side, wanted.Side, DrawMask(wanted.Side, wanted.X, wanted.Y, scale, size, under, radius), false);
            maskLook = wanted;
        }
        Take(addon, mask);

        // Without a border the same with an empty picture: the sun works the same way then.
        GiveBack(addon, gameSun);
        int wide = (int)size.X + 2 * border, high = (int)size.Y + 2 * border;
        var wantedRing = new RingLook(wide, high, border, radius, look.BorderColor);
        if (ring.Piece == null || ringLook != wantedRing)
        {
            Load(ring, wide, high, Tint(DrawRing(wide, high, border, radius), look.BorderColor), false);
            ringLook = wantedRing;
        }
        if (!Take(addon, ring))
            return;
        // Where the game has its sun, read before our border goes on that piece.
        var sunNode = (AtkResNode*)ring.Node;
        var gamePlace = GameScreen(sunNode);
        PutOnScreen(sunNode, new Vector2(left - border, top - border), wide, high, Matrix3x2.Identity);
        if (look.Sun.Show && ring.Shown)
            PutSun(addon, look, shape, border, sun, ref sunLook, gamePlace, ring.Parts);
        else
            GiveBack(addon, sun);
    }

    // ---------- Sun ----------

    // Our sun while the game's own piece is free, so without our border.
    private void ShowGameSun(AddonNaviMap* addon, MinimapLook look)
    {
        if (ring.Node != 0)
            return;
        var node = Find(addon, SunId);
        if (!look.Sun.Show || !Plugin.KamiReady || !(look.SunOwnIcon || look.SunSnap) || node == null || node->ParentNode == null
            || (gameSun.Node == 0 && !node->IsVisible() && !invisible.Contains((nint)node)) || !ShapeOf(addon, look, out var shape))
        {
            GiveBack(addon, gameSun);
            return;
        }
        var image = (AtkImageNode*)node;
        var parts = gameSun.Node == (nint)node ? gameSun.Parts : image->PartsList;
        PutSun(addon, look, shape, 0, gameSun, ref gameSunLook, GameScreen(node), parts);
    }

    private void PutSun(AddonNaviMap* addon, MinimapLook look, MapShape shape, int border, Borrowed piece, ref SunLook drawn,
        (Vector2 Corner, Matrix3x2 Turn) game, AtkUldPartsList* gameParts)
    {
        var place = game.Corner + Vector2.Transform(new Vector2(SunSide / 2f), game.Turn);
        var middle = new Vector2(shape.Left, shape.Top) + shape.Size / 2f;
        var from = place - middle;
        var angle = MathF.Atan2(from.Y, from.X);
        var still = MathF.Abs(angle - sunAngle) < 0.0005f;
        sunAngle = angle;
        if (look.SunSnap && from.LengthSquared() > 1f)
            place = middle + OnEdge(Vector2.Normalize(from), shape.Size, shape.Radius, border / 2f + look.SunOffset * shape.Scale);

        if (!look.SunOwnIcon)
        {
            if (Take(addon, piece, gameParts, SunPart))
                PutOnScreen((AtkResNode*)piece.Node, place - Vector2.Transform(new Vector2(SunSide / 2f), game.Turn), (int)SunSide, (int)SunSide, game.Turn);
            return;
        }
        var side = Math.Max(8, (int)MathF.Round(OwnSunSide * shape.Scale * Math.Clamp(look.Sun.Size, 20, 400) / 100f));
        var wanted = new SunLook(side, look.SunColor, look.SunOutline);
        if (piece.Piece == null || drawn != wanted)
        {
            Load(piece, side, side, MinimapIcons.DrawSun(side, wanted.Color, wanted.Outline), false);
            drawn = wanted;
        }
        if (!Take(addon, piece))
            return;
        var corner = place - new Vector2(side / 2f);
        // Sharp when it stands still; in between pixels while the map turns, or it would shake.
        if (still)
            corner = new Vector2(MathF.Round(corner.X), MathF.Round(corner.Y));
        PutOnScreen((AtkResNode*)piece.Node, corner, side, side, Matrix3x2.Identity);
    }

    // ---------- Zoom buttons and cog ----------

    private void ShowButtons(AddonNaviMap* addon, MinimapLook look)
    {
        var stage = AtkStage.Instance();
        var under = stage == null || stage->AtkCollisionManager == null ? null : (AtkResNode*)stage->AtkCollisionManager->IntersectingCollisionNode;
        for (var i = 0; i < Buttons.Length; i++)
        {
            var (id, button, middle, zone, others) = Buttons[i];
            var show = button switch { MinimapButton.ZoomIn => look.ZoomIn.Show, MinimapButton.ZoomOut => look.ZoomOut.Show, _ => look.NorthLock.Show };
            var part = NodeLab.ComponentOf(Find(addon, id));
            var sign = part == null ? null : NodeLab.FindNode(&part->UldManager, 2);
            if (!look.ButtonsOwnIcons || !show || !Plugin.KamiReady || sign == null || sign->ParentNode == null)
            {
                RestoreButton(addon, i);
                continue;
            }
            var (corner, turn) = GameScreen(sign);
            if (!(turn.M11 > 0.1f && turn.M11 < 20f))
                continue; // not worked out yet
            var lit = under != null && under == NodeLab.FindNode(&part->UldManager, zone)
                      || button == MinimapButton.Cog && ((AtkComponentCheckBox*)part)->IsChecked;
            var side = Math.Max(8, MinimapLook.Whole(ButtonSide * turn.M11));
            var wanted = new ButtonLook(side, Math.Clamp(look.ButtonBorder, 0, 10), look.ButtonRounding, lit ? look.ButtonHighlight : look.ButtonColor, look.ButtonBack, look.ButtonBorderColor);
            if (buttons[i].Piece == null || buttonLooks[i] != wanted)
            {
                Load(buttons[i], side, side, MinimapIcons.DrawButton(button, side, wanted.Border, wanted.Rounding, wanted.Sign, wanted.Back, wanted.Line), false);
                buttonLooks[i] = wanted;
            }
            if (!Take(addon, buttons[i]))
                continue;
            var place = corner + Vector2.Transform(middle, turn) - new Vector2(side / 2f);
            PutOnScreen((AtkResNode*)buttons[i].Node, new Vector2(MathF.Round(place.X), MathF.Round(place.Y)), side, side, Matrix3x2.Identity);
            FadeOthers(part, others, true);
        }
    }

    private void RestoreButton(AddonNaviMap* addon, int i)
    {
        if (buttons[i].Piece == null)
            return;
        GiveBack(addon, buttons[i]);
        var part = addon == null ? null : NodeLab.ComponentOf(Find(addon, Buttons[i].Id));
        if (part != null)
            FadeOthers(part, Buttons[i].Others, false);
    }

    // By alpha: the game itself shows and hides the cog's ring.
    private void FadeOthers(AtkComponentBase* part, uint[] others, bool hide)
    {
        var seen = new HashSet<nint>();
        foreach (var id in others)
        {
            var node = NodeLab.FindNode(&part->UldManager, id);
            if (node != null)
                GameFramesHider.HideOrRestore(node, hide, fadedButtons, seen, 0);
        }
    }

    // Small changes of a moving or fading window are not worth a new picture.
    private static float Short(float value) => MathF.Round(value * 50f) / 50f;

    public static byte[] Tint(byte[] white, Vector4 color)
    {
        for (var i = 0; i < white.Length; i += 4)
        {
            white[i] = (byte)(255f * Math.Clamp(color.X, 0f, 1f));
            white[i + 1] = (byte)(255f * Math.Clamp(color.Y, 0f, 1f));
            white[i + 2] = (byte)(255f * Math.Clamp(color.Z, 0f, 1f));
            white[i + 3] = (byte)(white[i + 3] * Math.Clamp(color.W, 0f, 1f));
        }
        return white;
    }

    private void RestoreShape(AddonNaviMap* addon)
    {
        GiveBack(addon, mask);
        GiveBack(addon, sun);
        GiveBack(addon, ring);
    }

    // ---------- The game's pieces with our pictures ----------

    private static void Load(Borrowed borrowed, int width, int height, byte[] pixels, bool bgra)
    {
        borrowed.Piece ??= new OwnPiece { WrapMode = WrapMode.Stretch, TextureCoordinates = Vector2.Zero };
        var format = bgra ? RawImageSpecification.Bgra32(width, height) : RawImageSpecification.Rgba32(width, height);
        borrowed.Piece.LoadTexture(Plugin.TextureProvider.CreateFromRaw(format, pixels, "N'yar'pit minimap"));
        borrowed.Piece.TextureSize = new Vector2(width, height);
    }

    private static AtkImageNode* PieceOf(AddonNaviMap* addon, Borrowed borrowed)
    {
        var node = Find(addon, borrowed.Inside == 0 ? borrowed.Id : borrowed.Inside);
        if (borrowed.Inside != 0)
        {
            var part = NodeLab.ComponentOf(node);
            node = part == null ? null : NodeLab.FindNode(&part->UldManager, borrowed.Id);
        }
        return node == null || node->Type != NodeType.Image ? null : (AtkImageNode*)node;
    }

    // True: the game's piece shows our picture. others: one of the game's own pictures instead.
    private bool Take(AddonNaviMap* addon, Borrowed borrowed, AtkUldPartsList* others = null, ushort part = 0)
    {
        var node = PieceOf(addon, borrowed);
        if (node == null)
            return false;
        var ours = others;
        if (ours == null)
        {
            // Only once our picture is really there.
            ours = borrowed.Piece == null ? null : ((AtkImageNode*)borrowed.Piece.Node)->PartsList;
            if (ours == null || ours->PartCount == 0 || ours->Parts == null || ours->Parts[0].UldAsset == null || !ours->Parts[0].UldAsset->AtkTexture.IsTextureReady())
                return false;
        }
        if (part >= ours->PartCount)
            return false;
        if (borrowed.Node != (nint)node)
        {
            if (node->PartsList == null)
                return false;
            var plain = &node->AtkResNode;
            borrowed.Node = (nint)node;
            borrowed.Parts = node->PartsList;
            borrowed.PartId = node->PartId;
            borrowed.Width = plain->Width;
            borrowed.Height = plain->Height;
            borrowed.Place = PlaceOf(plain);
            borrowed.Shown = plain->IsVisible() || invisible.Contains((nint)node);
            invisible.Remove((nint)node); // from now on it shows or hides here
        }
        if (node->PartsList != ours || node->PartId != part)
        {
            // Never a number the list does not have, not even for a moment.
            node->PartId = 0;
            node->PartsList = ours;
            node->PartId = part;
        }
        return true;
    }

    // First the game's piece stops using our picture, then the picture goes.
    private static void GiveBack(AddonNaviMap* addon, Borrowed borrowed)
    {
        // Only if it is still the same piece of a window that exists.
        if (borrowed.Node != 0 && addon != null && (nint)PieceOf(addon, borrowed) == borrowed.Node && borrowed.Parts != null)
        {
            var node = (AtkImageNode*)borrowed.Node;
            node->PartId = 0;
            node->PartsList = borrowed.Parts;
            node->PartId = borrowed.PartId;
            if (borrowed.Id != MaskId)
            {
                var plain = &node->AtkResNode;
                plain->SetWidth(borrowed.Width);
                plain->SetHeight(borrowed.Height);
                var place = borrowed.Placed ? borrowed.Place : PlaceOf(plain);
                // Moved and moved back: the game works out its place on screen again.
                Put(plain, place with { X = place.X + 1f });
                Put(plain, place);
                plain->ToggleVisibility(borrowed.Shown);
            }
        }
        borrowed.Node = 0;
        borrowed.Parts = null;
        borrowed.Drawn = null;
        if (borrowed.Piece is { Gone: false })
            borrowed.Piece.Dispose();
        borrowed.Piece = null;
    }

    private static Matrix3x2 TurnOf(AtkResNode* node)
        => new(node->Transform.M11, node->Transform.M12, node->Transform.M21, node->Transform.M22, 0f, 0f);

    // Where the game has a piece on screen (its top left corner, and how it is turned and scaled), worked out from its own
    // X, Y, scale and rotation: what it says about the screen may be ours.
    private static (Vector2 Corner, Matrix3x2 Turn) GameScreen(AtkResNode* node)
    {
        var around = TurnOf(node->ParentNode);
        var (corner, turn) = InsidePlace(new Vector2(node->X, node->Y), new Vector2(node->OriginX, node->OriginY), new Vector2(node->ScaleX, node->ScaleY), node->Rotation);
        return (new Vector2(node->ParentNode->ScreenX, node->ParentNode->ScreenY) + Vector2.Transform(corner, around), turn * around);
    }

    // A piece turns and grows around its origin.
    public static (Vector2 Corner, Matrix3x2 Turn) InsidePlace(Vector2 position, Vector2 origin, Vector2 scale, float rotation)
    {
        var turn = Matrix3x2.CreateScale(scale) * Matrix3x2.CreateRotation(rotation);
        return (position + origin - Vector2.Transform(origin, turn), turn);
    }

    // Only the place on screen, after the game's update. Its own X, Y and rotation stay the game's.
    private static void PutOnScreen(AtkResNode* node, Vector2 corner, int width, int height, Matrix3x2 turn)
    {
        if (node->Width != width)
            node->SetWidth((ushort)width);
        if (node->Height != height)
            node->SetHeight((ushort)height);
        if (!node->IsVisible())
            node->ToggleVisibility(true);
        node->Transform.M11 = turn.M11;
        node->Transform.M12 = turn.M12;
        node->Transform.M21 = turn.M21;
        node->Transform.M22 = turn.M22;
        node->ScreenX = corner.X;
        node->ScreenY = corner.Y;
    }

    // Our font's picture of a text, loaded into a borrowed piece. Drawn again only when something changed.
    private FontPictures.Picture LoadText(Borrowed borrowed, string text, NameplateText style, Vector4 color)
    {
        var wanted = new TextKey(text, style.Font, Math.Clamp(style.Size, 6, 64), style.Bold, color, style.OutlineColor);
        if (borrowed.Piece != null && borrowed.Drawn != null && borrowed.Text == wanted)
            return borrowed.Drawn;
        if (!fontPictures.TryGetKept(wanted.Text, wanted.Font, wanted.Size, wanted.Bold, wanted.Color, wanted.Outline, out var drawn) || drawn == null)
            drawn = fontPictures.Draw(wanted.Text, wanted.Font, wanted.Size, wanted.Bold, wanted.Color, wanted.Outline);
        Load(borrowed, drawn.PixelWidth, drawn.PixelHeight, drawn.Pixels, true);
        (borrowed.Drawn, borrowed.Text) = (drawn, wanted);
        return drawn;
    }

    // ---------- Compass letters ----------

    private void ShowCompass(AddonNaviMap* addon, MinimapLook look)
    {
        var style = look.CompassText;
        if (!look.Compass.Show || !Plugin.KamiReady || !fontPictures.CanShow(style.Font, "N"))
        {
            RestoreCompass(addon);
            return;
        }
        if (!ShapeOf(addon, look, out var shape))
            return;
        var border = look.Square ? Math.Clamp(look.Border, 0, 20) : 0;
        var middle = new Vector2(shape.Left, shape.Top) + shape.Size / 2f;
        for (var i = 0; i < Letters.Length; i++)
        {
            var (_, letter, rest, straight) = Letters[i];
            var picture = LoadText(compass[i], letter, style, i == 0 && look.CompassNorthOwnColor ? look.CompassNorthColor : style.Color);
            if (!Take(addon, compass[i]))
                continue;
            var node = (AtkResNode*)compass[i].Node;
            if (node->ParentNode == null)
                continue;
            var (corner, turn) = GameScreen(node);
            var game = corner + Vector2.Transform(new Vector2(compass[i].Width, compass[i].Height) / 2f, turn) - middle;
            // The game's letters are a little off their exact direction, even when north is up.
            var angle = MathF.Atan2(game.Y, game.X) - MathF.Atan2(rest.Y, rest.X) + MathF.Atan2(straight.Y, straight.X);
            var at = middle + OnEdge(new Vector2(MathF.Cos(angle), MathF.Sin(angle)), shape.Size, shape.Radius, border + look.CompassOffset * shape.Scale);

            var pixel = picture.Size.X / picture.PixelWidth * shape.Scale;
            var place = at - new Vector2(picture.Margin + picture.TextWidth / 2f, picture.MiddleY) * shape.Scale;
            // Sharp when it stands still; in between pixels while it turns, or it would shake.
            if (MathF.Abs(MathF.Sin(2f * angle)) < 0.01f)
                place = new Vector2(MathF.Round(place.X), MathF.Round(place.Y));
            PutOnScreen(node, place, picture.PixelWidth, picture.PixelHeight, Matrix3x2.CreateScale(pixel));
        }
    }

    // From the middle of the map in this direction, until `outside` pixels past its edge (below 0: inside it).
    public static Vector2 OnEdge(Vector2 direction, Vector2 size, float radius, float outside)
    {
        var (near, far) = (0f, size.Length() * 2f + MathF.Abs(outside) * 2f);
        for (var i = 0; i < 24; i++)
        {
            var half = (near + far) / 2f;
            if (Distance(size / 2f + direction * half, size, radius) < outside)
                near = half;
            else
                far = half;
        }
        return direction * near;
    }

    private void RestoreCompass(AddonNaviMap* addon)
    {
        foreach (var letter in compass)
            GiveBack(addon, letter);
    }

    // ---------- Weather ----------

    // One picture for all: the weather's icon, cut round, with our border. It goes on the game's bronze ring; the game's icon
    // and the disc behind it are invisible meanwhile.
    private void ShowWeather(AddonNaviMap* addon, MinimapLook look)
    {
        var whole = Find(addon, WeatherId);
        var part = NodeLab.ComponentOf(whole);
        var manager = FFXIVClientStructs.FFXIV.Client.Game.WeatherManager.Instance();
        var scale = whole == null ? 0f : whole->Transform.M11;
        var icon = look.Weather.Show && look.WeatherOwnBorder && Plugin.KamiReady && part != null && manager != null && scale > 0.1f && scale < 20f
            ? WeatherIcon(manager->GetCurrentWeather()) : (0, null);
        if (icon.Pixels == null || part == null)
        {
            RestoreWeather(addon);
            return;
        }
        var border = Math.Clamp(look.WeatherBorder, 0, 20);
        var side = Math.Max(8, MinimapLook.Whole(WeatherSide * scale));
        var wanted = new WeatherLook(icon.Icon, side, border, look.WeatherBorderColor, Math.Clamp(look.WeatherZoom, 100, 300));
        if (weather.Piece == null || weatherLook != wanted)
        {
            Load(weather, side + 2 * border, side + 2 * border, DrawWeather(icon.Pixels, side, border, wanted.Color, wanted.Zoom), false);
            weatherLook = wanted;
        }
        if (!Take(addon, weather))
            return;
        var corner = new Vector2(whole->ScreenX, whole->ScreenY) + WeatherMiddle * scale - new Vector2(side / 2f + border);
        PutOnScreen((AtkResNode*)weather.Node, new Vector2(MathF.Round(corner.X), MathF.Round(corner.Y)), side + 2 * border, side + 2 * border, Matrix3x2.Identity);
        SetShown(NodeLab.FindNode(&part->UldManager, WeatherIconId), false);
        SetShown(NodeLab.FindNode(&part->UldManager, WeatherBackId), false);
    }

    private void RestoreWeather(AddonNaviMap* addon)
    {
        if (weather.Piece == null)
            return;
        GiveBack(addon, weather);
        var part = addon == null ? null : NodeLab.ComponentOf(Find(addon, WeatherId));
        if (part == null)
            return;
        SetShown(NodeLab.FindNode(&part->UldManager, WeatherIconId), true);
        SetShown(NodeLab.FindNode(&part->UldManager, WeatherBackId), true);
    }

    // The large version, 64x64, straight from the game's files: blue, green, red, alpha.
    private (uint Icon, byte[]? Pixels) WeatherIcon(byte id)
    {
        var icon = (uint)(Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Weather>().GetRowOrDefault(id)?.Icon ?? 0);
        if (icon == 0)
            return (0, null);
        if (!weatherIcons.TryGetValue(icon, out var pixels))
        {
            var file = Plugin.DataManager.GetFile<Lumina.Data.Files.TexFile>($"ui/icon/{icon / 1000 * 1000:D6}/{icon:D6}_hr1.tex");
            weatherIcons[icon] = pixels = file is { Header: { Width: 64, Height: 64 } } ? file.ImageData : null;
        }
        return (icon, pixels);
    }

    // side: of the icon, the border comes outside of it.
    public static byte[] DrawWeather(byte[] icon, int side, int border, Vector4 color, int zoom)
    {
        const int fine = 4; // samples per pixel, in both directions
        var whole = side + 2 * border;
        var pixels = new byte[whole * whole * 4];
        var step = WeatherDisc / (zoom / 100f) / (side / 2f);
        for (var v = 0; v < whole; v++)
        {
            for (var u = 0; u < whole; u++)
            {
                var middle = new Vector2(u + 0.5f, v + 0.5f);
                var outer = Cover(Distance(middle, whole, whole / 2f));
                var inner = Cover(Distance(middle - new Vector2(border), side, side / 2f));
                var line = border > 0 ? Math.Clamp(outer - inner, 0f, 1f) * Math.Clamp(color.W, 0f, 1f) : 0f;
                var sum = Vector4.Zero; // color times alpha, and alpha
                for (var y = 0; y < fine; y++)
                {
                    for (var x = 0; x < fine; x++)
                    {
                        var from = (new Vector2(u + (x + 0.5f) / fine, v + (y + 0.5f) / fine) - new Vector2(whole / 2f)) * step + new Vector2(32f);
                        sum += Sample(icon, from.X, from.Y);
                    }
                }
                // Half a pixel under the border, so nothing shines through between them.
                sum *= (border > 0 ? Cover(Distance(middle - new Vector2(border), side, side / 2f) - 0.5f) : inner) / (fine * fine);
                // Our border over the icon.
                var mixed = sum * (1f - line) + new Vector4(color.X, color.Y, color.Z, 1f) * line;
                var at = (v * whole + u) * 4;
                if (mixed.W <= 0f)
                    continue;
                pixels[at] = (byte)MathF.Round(255f * Math.Clamp(mixed.X / mixed.W, 0f, 1f));
                pixels[at + 1] = (byte)MathF.Round(255f * Math.Clamp(mixed.Y / mixed.W, 0f, 1f));
                pixels[at + 2] = (byte)MathF.Round(255f * Math.Clamp(mixed.Z / mixed.W, 0f, 1f));
                pixels[at + 3] = (byte)MathF.Round(255f * Math.Clamp(mixed.W, 0f, 1f));
            }
        }
        return pixels;
    }

    // Between the four nearest dots of a 64x64 icon.
    private static Vector4 Sample(byte[] icon, float x, float y)
    {
        var (left, top) = (MathF.Floor(x - 0.5f), MathF.Floor(y - 0.5f));
        var (right, down) = (x - 0.5f - left, y - 0.5f - top);
        return Vector4.Lerp(Vector4.Lerp(Dot(icon, (int)left, (int)top), Dot(icon, (int)left + 1, (int)top), right),
            Vector4.Lerp(Dot(icon, (int)left, (int)top + 1), Dot(icon, (int)left + 1, (int)top + 1), right), down);
    }

    private static Vector4 Dot(byte[] icon, int x, int y)
    {
        var at = (Math.Clamp(y, 0, 63) * 64 + Math.Clamp(x, 0, 63)) * 4;
        var alpha = icon[at + 3] / 255f;
        return new Vector4(icon[at + 2] / 255f * alpha, icon[at + 1] / 255f * alpha, icon[at] / 255f * alpha, alpha);
    }

    // corner: on screen. pixel: how large one pixel of the picture is on screen.
    private static void PutPicture(AtkResNode* node, Vector2 corner, int width, int height, float pixel)
    {
        var around = node->ParentNode;
        if (around == null || !(around->Transform.M11 > 0.05f) || !(around->Transform.M22 > 0.05f))
            return;
        if (node->Width != width)
            node->SetWidth((ushort)width);
        if (node->Height != height)
            node->SetHeight((ushort)height);
        var scale = new Vector2(pixel) / new Vector2(around->Transform.M11, around->Transform.M22);
        var inside = (corner - new Vector2(around->ScreenX, around->ScreenY)) / new Vector2(around->Transform.M11, around->Transform.M22);
        var place = new Place(inside.X - node->OriginX * (1f - scale.X), inside.Y - node->OriginY * (1f - scale.Y), scale.X, scale.Y);
        if (PlaceOf(node) != place)
            Put(node, place);
        if (!node->IsVisible())
            node->ToggleVisibility(true);
        // The game has already worked out this frame's places on screen.
        node->Transform.M11 = pixel;
        node->Transform.M22 = pixel;
        node->ScreenX = corner.X;
        node->ScreenY = corner.Y;
    }

    // ---------- Coordinates in our font ----------

    private void ShowCoordinates(AddonNaviMap* addon, MinimapLook look)
    {
        var group = Find(addon, CoordinatesId);
        var text = (AtkTextNode*)Find(addon, CoordinatesTextId);
        var style = look.CoordinatesText;
        var shown = look.CoordinatesOwnFont && look.Coordinates.Show && Plugin.KamiReady && group != null && text != null && text->AtkResNode.Type == NodeType.Text
            ? PlainText(text->NodeText.ToString()) : "";
        if (shown == "" || !fontPictures.CanShow(style.Font, shown))
        {
            RestoreCoordinates(addon);
            return;
        }
        var textPicture = LoadText(coordinates, shown, style, style.Color);
        if (!Take(addon, coordinates))
            return;
        var zoom = group->Transform.M11;
        var pixel = textPicture.Size.X / textPicture.PixelWidth * zoom;
        // In the middle of the game's text.
        var middle = new Vector2(text->AtkResNode.X + text->AtkResNode.Width / 2f, text->AtkResNode.Y + text->AtkResNode.Height / 2f);
        var at = middle - new Vector2(textPicture.Margin + textPicture.TextWidth / 2f, textPicture.MiddleY);
        var corner = new Vector2(group->ScreenX, group->ScreenY) + at * zoom;
        PutPicture((AtkResNode*)coordinates.Node, new Vector2(MathF.Round(corner.X), MathF.Round(corner.Y)), textPicture.PixelWidth, textPicture.PixelHeight, pixel);
        SetShown(&text->AtkResNode, false);
    }

    // The game writes the decimals with a dot of its own (U+E03F) and small digits (U+2080 to U+2089): Addon sheet, row 1630.
    public static string PlainText(string game)
        => string.Concat(game.Trim().Select(c => c == '\uE03F' ? '.' : c is >= '\u2080' and <= '\u2089' ? (char)('0' + (c - '\u2080')) : c));

    private void RestoreCoordinates(AddonNaviMap* addon)
    {
        if (coordinates.Piece == null)
            return;
        GiveBack(addon, coordinates);
        if (addon != null)
            SetShown(Find(addon, CoordinatesTextId), true);
    }

    private static float Distance(Vector2 point, float side, float radius) => Distance(point, new Vector2(side), radius);

    // How far a point is outside (above 0) or inside (below 0) a box with round corners. point: from its top left corner.
    private static float Distance(Vector2 point, Vector2 size, float radius)
    {
        var q = Vector2.Abs(point - size / 2f) - (size / 2f - new Vector2(radius));
        return Vector2.Max(q, Vector2.Zero).Length() + MathF.Min(MathF.Max(q.X, q.Y), 0f) - radius;
    }

    private static float Cover(float distance) => Math.Clamp(0.5f - distance, 0f, 1f);

    // White where the map shows, black elsewhere, like the game's. x, y: the map's corner in this picture, in screen pixels.
    public static byte[] DrawMask(int side, float x, float y, float scale, Vector2 size, float more, float radius)
    {
        var pixels = new byte[side * side * 4];
        var step = MaskSide * scale / side;
        for (var v = 0; v < side; v++)
        {
            for (var u = 0; u < side; u++)
            {
                var point = new Vector2((u + 0.5f) * step - x + more, (v + 0.5f) * step - y + more);
                var white = (byte)MathF.Round(255f * Cover(2f * Distance(point, size + new Vector2(2f * more), radius > 0f ? radius + more : 0f)));
                var at = (v * side + u) * 4;
                pixels[at] = pixels[at + 1] = pixels[at + 2] = white;
                pixels[at + 3] = 255;
            }
        }
        return pixels;
    }

    // White, see-through inside and out. radius: of the map inside it.
    public static byte[] DrawRing(int w, int h, int border, float radius)
    {
        var pixels = new byte[w * h * 4];
        var size = new Vector2(w, h);
        for (var v = 0; v < h; v++)
        {
            for (var u = 0; u < w; u++)
            {
                var point = new Vector2(u + 0.5f, v + 0.5f);
                var outer = Cover(Distance(point, size, radius > 0f ? radius + border : 0f));
                var inner = Cover(Distance(point - new Vector2(border), size - new Vector2(2f * border), radius));
                var at = (v * w + u) * 4;
                pixels[at] = pixels[at + 1] = pixels[at + 2] = 255;
                pixels[at + 3] = (byte)MathF.Round(255f * Math.Clamp(outer - inner, 0f, 1f));
            }
        }
        return pixels;
    }

    // ---------- Symbols ----------

    private static IEnumerable<(uint Id, MinimapSymbol Symbol)> Movable(MinimapLook look) =>
        [(2, look.ZoomIn), (3, look.ZoomOut), (4, look.NorthLock), (5, look.Coordinates), (14, look.Weather)];

    private void ShowSymbols(AddonNaviMap* addon, MinimapLook look)
    {
        foreach (var (id, symbol) in Movable(look))
            SetShown(Find(addon, id), symbol.Show);
        for (var i = 0; i < Letters.Length; i++)
            if (compass[i].Node == 0) // else it is our letter
                SetShown(Find(addon, Letters[i].Id), look.Compass.Show);
        if (ring.Node == 0 && gameSun.Node == 0) // else it is our border or our sun
            SetShown(Find(addon, SunId), look.Sun.Show);
        // The game's rings, only while our shape is really there.
        var ours = look.Square && mask.Node != 0;
        if (sun.Node == 0) // else it is the sun
            SetShown(Find(addon, RingId), !ours);
        SetShown(Find(addon, FancyRingId), !ours);
    }

    // Only brings back what we made invisible ourselves.
    private void SetShown(AtkResNode* node, bool show)
    {
        if (node == null)
            return;
        if (!show && node->IsVisible())
        {
            invisible.Add((nint)node);
            node->ToggleVisibility(false);
        }
        else if (show && invisible.Remove((nint)node) && !node->IsVisible())
        {
            node->ToggleVisibility(true);
        }
    }

    // How many screen pixels one unit of the window is now.
    public float ScaleNow()
    {
        var look = plugin.Configuration.ReskinMinimap;
        if (look is { OwnPlace: true, PlaceFilled: true })
            return look.DrawnScale();
        var addon = (AddonNaviMap*)Plugin.GameGui.GetAddonByName(Window).Address;
        var root = addon == null ? null : Find(addon, RootId);
        return root != null && root->Transform.M11 is > 0.1f and < 10f ? root->Transform.M11 : 1f;
    }

    // Top left corner of the map (its box), from the middle of the screen. Null: not on screen. Only reads.
    public Vector2? MapCorner()
    {
        var addon = (AddonNaviMap*)Plugin.GameGui.GetAddonByName("_NaviMap").Address;
        if (addon == null || !addon->IsVisible)
            return null;
        var root = Find(addon, RootId);
        if (root == null || !(root->Transform.M11 > 0.1f))
            return null;
        return new Vector2(root->ScreenX, root->ScreenY) + (MapMiddle - new Vector2(MaskSide / 2f)) * root->Transform.M11 - HotbarLayout.ScreenMiddle();
    }

    private static readonly MinimapLook gameMap = new() { Square = false }; // the game's own round map

    // Where something of ours goes on the map, on screen and in whole pixels (PitButton). size: of that, in screen pixels.
    // Null: the map is not on screen. Only reads.
    public Vector2? PlaceOnMap(MinimapSymbol symbol, Vector2 size)
    {
        var addon = (AddonNaviMap*)Plugin.GameGui.GetAddonByName(Window).Address;
        var root = addon == null || !addon->IsVisible ? null : Find(addon, RootId);
        if (root == null || !root->IsVisible() || !(root->Transform.M11 is > 0.1f and < 10f))
            return null;
        var config = plugin.Configuration;
        var look = config.ReskinEnabled && config.ReskinMinimap.Enabled ? config.ReskinMinimap : gameMap;
        var zoom = root->Transform.M11;
        var (corner, map) = MapBox(look, new Vector2(root->ScreenX, root->ScreenY) + MapMiddle * zoom, zoom);
        return look.SymbolCorner(symbol, corner, map, size);
    }

    private void PlaceWindow(AddonNaviMap* addon, MinimapLook look)
    {
        var root = Find(addon, RootId);
        if (root == null)
            return;
        if (!look.OwnPlace)
        {
            MoveBack(root);
            return;
        }
        var middle = HotbarLayout.ScreenMiddle();
        if (!look.PlaceFilled)
        {
            if (!(root->Transform.M11 > 0.1f) || !addon->IsVisible)
                return; // as soon as the window shows
            var map = new Vector2(root->ScreenX, root->ScreenY) + MapMiddle * root->Transform.M11 - middle;
            look.Scale = Math.Clamp((int)MathF.Round(root->Transform.M11 * 100f), 30, 400);
            look.PlaceFilled = true;
            look.FillPixels();
            map -= look.ToMiddle();
            look.X = (int)MathF.Round(map.X);
            look.Y = (int)MathF.Round(map.Y);
            plugin.Configuration.Save();
        }
        var now = PlaceOf(root);
        var game = GameOf(root, now);
        var scale = look.DrawnScale();
        var corner = middle + new Vector2(look.X, look.Y) + look.ToMiddle() - MapMiddle * scale;
        var ours = new Place(MathF.Round(corner.X) - root->OriginX * (1f - scale), MathF.Round(corner.Y) - root->OriginY * (1f - scale), scale, scale);
        if (now != ours)
            Put(root, ours);
        moved[(nint)root] = (game, PlaceOf(root));
    }

    // Values that are not ours any more were written by the game.
    private Place GameOf(AtkResNode* node, Place now)
        => moved.TryGetValue((nint)node, out var known)
            ? new Place(now.X != known.Ours.X ? now.X : known.Game.X, now.Y != known.Ours.Y ? now.Y : known.Game.Y,
                now.ScaleX != known.Ours.ScaleX ? now.ScaleX : known.Game.ScaleX, now.ScaleY != known.Ours.ScaleY ? now.ScaleY : known.Game.ScaleY)
            : now;

    private void MoveSymbols(AddonNaviMap* addon, MinimapLook look)
    {
        var root = Find(addon, RootId);
        if (root == null || !(root->ScaleX > 0.1f) || !(root->Transform.M11 > 0.1f))
            return;
        // PlaceWindow was just before this: its place on screen is only worked out later.
        var own = look is { OwnPlace: true, PlaceFilled: true };
        var zoom = ScaleNow();
        var start = own ? new Vector2(root->X + root->OriginX * (1f - root->ScaleX), root->Y + root->OriginY * (1f - root->ScaleY)) : new Vector2(root->ScreenX, root->ScreenY);
        if (!look.SymbolPixelsMade)
        {
            look.MakeSymbolPixels(zoom);
            plugin.Configuration.Save();
        }
        var (mapCorner, mapSize) = MapBox(look, start + MapMiddle * zoom, zoom);
        foreach (var (id, symbol, _, _, middle) in look.Symbols())
        {
            var node = Find(addon, id);
            if (node == null)
                continue;
            var now = PlaceOf(node);
            var game = GameOf(node, now);
            var size = Math.Clamp(symbol.Size, 20, 400) / 100f;
            var pixels = look.SymbolPixels(symbol, zoom, coordinates.Drawn?.TextWidth ?? 100f);
            var at = (look.SymbolCorner(symbol, mapCorner, mapSize, pixels) + pixels / 2f - start) / zoom;
            // The game scales a piece around its origin.
            var origin = new Vector2(node->OriginX, node->OriginY);
            at -= origin * (1f - size) + middle * size;
            var ours = new Place(at.X, at.Y, size, size);
            if (now != ours)
                Put(node, ours);
            moved[(nint)node] = (game, PlaceOf(node));
        }
    }

    private void MoveBack(AtkResNode* node)
    {
        if (!moved.ContainsKey((nint)node))
            return;
        Put(node, GameOf(node, PlaceOf(node)));
        moved.Remove((nint)node);
    }

    private static Place PlaceOf(AtkResNode* node) => new(node->X, node->Y, node->ScaleX, node->ScaleY);

    private static void Put(AtkResNode* node, Place place)
    {
        node->SetPositionFloat(place.X, place.Y);
        node->SetScale(place.ScaleX, place.ScaleY);
    }

    // ---------- Icons inside the map ----------

    // Only the normal icons. Those with an area around them (a radius) must keep the size of that area, and the arrows
    // at the edge turn around the middle of the map, so scaling would move them.
    private void ScaleIcons(AddonNaviMap* addon, int percent)
    {
        var ours = Math.Clamp(percent, 30, 300) / 100f;
        if (percent == 100 && scaledIcons.Count == 0)
            return;
        var markers = addon->NaviMap.NaviMapMarkers;
        var seen = new HashSet<nint>();
        for (var i = 0; i < markers.Length; i++)
        {
            var node = (AtkResNode*)markers[i].ComponentNode;
            if (node == null || !seen.Add((nint)node))
                continue;
            float radius;
            fixed (void* marker = &markers[i])
                radius = *(float*)((byte*)marker + 0x1C);
            var known = scaledIcons.TryGetValue((nint)node, out var before);
            var mine = known && node->ScaleX == before.Ours && node->ScaleY == before.Ours;
            if (percent == 100 || radius > 0f || node->Width != IconSide || node->Height != IconSide)
            {
                if (!known)
                    continue;
                if (mine)
                    node->SetScale(before.Scale.X, before.Scale.Y);
                node->SetOrigin(before.Origin.X, before.Origin.Y);
                scaledIcons.Remove((nint)node);
                continue;
            }
            if (!known)
                before = (new Vector2(node->OriginX, node->OriginY), new Vector2(node->ScaleX, node->ScaleY), ours);
            // Around its own middle.
            if (node->OriginX != IconSide / 2f || node->OriginY != IconSide / 2f)
                node->SetOrigin(IconSide / 2f, IconSide / 2f);
            if (node->ScaleX != ours || node->ScaleY != ours)
                node->SetScale(ours, ours);
            scaledIcons[(nint)node] = before with { Ours = ours };
        }
        foreach (var address in scaledIcons.Keys.Where(a => !seen.Contains(a)).ToList())
            scaledIcons.Remove(address);
    }

    // look null: put everything back.
    private void HideIcons(AddonNaviMap* addon, MinimapLook? look)
    {
        var wanted = look?.HiddenIcons ?? [];
        if (wanted != hiddenIconsFrom)
            (hiddenIcons, hiddenIconsFrom) = ([.. wanted], wanted);

        var markers = addon->NaviMap.NaviMapMarkers;
        // The arrows are in the list right before the picture the map is drawn into, one for each icon.
        var arrows = (byte*)&addon->RenderTexture - markers.Length * ArrowStep;
        var seen = new HashSet<nint>();
        for (var i = 0; i < markers.Length; i++)
        {
            var icon = markers[i].IconId;
            var node = (AtkResNode*)markers[i].ComponentNode;
            var arrow = *(AtkResNode**)(arrows + i * ArrowStep);
            if (icon != 0 && node != null && node->IsVisible())
                seenIcons.Add(icon);
            var hide = icon != 0 && hiddenIcons.Contains(icon);
            foreach (var address in new[] { (nint)node, (nint)arrow })
                if (address != 0 && (hide || fadedIcons.ContainsKey(address)))
                    GameFramesHider.HideOrRestore((AtkResNode*)address, hide, fadedIcons, seen, 0);
        }
        foreach (var address in fadedIcons.Keys.Where(a => !seen.Contains(a)).ToList())
            fadedIcons.Remove(address);
    }
}
