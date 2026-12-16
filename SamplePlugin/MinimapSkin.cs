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
    public int X { get; set; } = 0; // from the game's place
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
    public int Rounding { get; set; } = 0;  // 100 = a circle
    public int Border { get; set; } = 1;    // in screen pixels
    public Vector4 BorderColor { get; set; } = new(0.07f, 0.07f, 0.07f, 1f);
    // Place and size of the whole minimap, instead of Edit HUD's. X and Y: the middle of the map, from the middle of the screen.
    public bool OwnPlace { get; set; } = false;
    public bool PlaceFilled { get; set; } = false; // false: starts from the game's
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public int Scale { get; set; } = 100;
    public int IconScale { get; set; } = 100; // of the icons inside the map
    public MinimapSymbol ZoomIn { get; set; } = new();
    public MinimapSymbol ZoomOut { get; set; } = new();
    public MinimapSymbol NorthLock { get; set; } = new();
    public MinimapSymbol Coordinates { get; set; } = new();
    public bool CoordinatesOwnFont { get; set; } = false;
    public NameplateText CoordinatesText { get; set; } = new() { Font = NameplateFont.Overpass, Size = 12 };
    public MinimapSymbol Weather { get; set; } = new() { Show = true };
    public MinimapSymbol Compass { get; set; } = new();
    public MinimapSymbol Sun { get; set; } = new();
    // Icons inside the map that do not show, by the game's icon number. An array: saved entries would be added to a list.
    public uint[] HiddenIcons { get; set; } = [];
}

// Reskin > Minimap: a square (or rounded) map with our own border, the symbols around it, and icons inside it that do not show.
//
// How the game does it (its layout file NaviMap.uld and its program file, read 2026-12-16): the map with everything on it
// (#18) is drawn into a picture; one image piece (#17) then shows that picture, cut out by its own texture, a white circle.
// - Shape: #17 gets the parts list (= which texture) of a piece of ours with a white square. The game's texture and parts list
//   stay as they are. Put back when switched off, before the window closes, and in Dispose (Borrowed).
// - Border: the same with the game's plain ring (#15), which also gets our size and place, in whole pixels. A piece of our own
//   in front of #17 did not show in game (2026-12-16, cause unknown).
// - Coordinates in our font: the same with the picture behind the coordinates (#7); the game's text (#6) is made invisible.
// - Symbols: visibility, place and scale of the game's pieces.
// - Place and size of everything: place and scale of the window's top piece (#1). The window's own values, which Edit HUD
//   uses, are never written.
// - Icons in the map: alpha only (GameFramesHider.HideOrRestore): the game decides every frame which ones are visible.
// The window can be made again at any time (UI reload, zone), so everything is looked up and checked every frame.
public sealed unsafe class MinimapSkin : IDisposable
{
    private const string Window = "_NaviMap";
    private const uint RootId = 1, MaskId = 17, RingId = 15, FancyRingId = 13, CoordinatesId = 5, CoordinatesTextId = 6, CoordinatesBackId = 7;
    private static readonly Vector2 MapMiddle = new(21f + 88f, 18f + 88f); // of #17, in the window
    private const float IconSide = 32f;
    private const float MaskSide = 176f;
    // The game smooths the mask over its neighboring dots: with 4 dots for each screen pixel that stays within one pixel.
    private const int MaskDetail = 4;
    private const int ArrowStep = 0x30; // each icon also has an arrow at the edge of the map, in a list of its own

    private readonly record struct MaskLook(int Side, float X, float Y, float Scale, Vector4 Map, float Radius);
    private readonly record struct RingLook(int Side, int Border, float Radius, Vector4 Color);
    private readonly record struct TextKey(string Text, NameplateFont Font, int Size, bool Bold, Vector4 Color, Vector4 Outline);
    private readonly record struct Place(float X, float Y, float ScaleX, float ScaleY);

    // A game piece that shows a picture of ours, and what it had before.
    private sealed class Borrowed(uint id)
    {
        public readonly uint Id = id;
        public OwnPiece? Piece; // never in the window itself: it only holds the picture
        public nint Node;       // the game's piece while it uses ours
        public AtkUldPartsList* Parts;
        public ushort PartId, Width, Height;
        public Place Place;
        public bool Shown;
    }

    private readonly Plugin plugin;
    private readonly FontPictures fontPictures = new(System.IO.Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName ?? "", "Fonts"));
    private readonly Borrowed mask = new(MaskId), ring = new(RingId), coordinates = new(CoordinatesBackId);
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
    private TextKey textLook;
    private FontPictures.Picture? textPicture;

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

    private bool Touched => mask.Piece != null || ring.Piece != null || coordinates.Piece != null || invisible.Count > 0 || moved.Count > 0
                            || fadedIcons.Count > 0 || scaledIcons.Count > 0;

    private void OnClosing(AddonEvent type, AddonArgs args) => RestoreAll((AddonNaviMap*)args.Addon.Address);

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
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
        scaledIcons.Clear();
    }

    private static AtkResNode* Find(AddonNaviMap* addon, uint id) => NodeLab.FindNode(&addon->UldManager, id);

    // ---------- Shape and border ----------

    private void Shape(AddonNaviMap* addon, MinimapLook look)
    {
        var node = Find(addon, MaskId);
        if (node == null || node->Type != NodeType.Image || node->ParentNode == null)
            return;
        var scale = node->Transform.M11;
        if (!(scale > 0.1f && scale < 10f))
            return; // not worked out yet

        // The map on screen, in whole pixels around the middle of the game's.
        var corner = new Vector2(node->ScreenX, node->ScreenY);
        var size = MathF.Round(Math.Clamp(look.MapSize, 60, (int)MaskSide) * scale);
        var left = MathF.Round(corner.X + MaskSide / 2f * scale - size / 2f);
        var top = MathF.Round(corner.Y + MaskSide / 2f * scale - size / 2f);
        var radius = MathF.Round(size / 2f * Math.Clamp(look.Rounding, 0, 100) / 100f);
        var border = Math.Clamp(look.Border, 0, 20);

        // With a border, the map ends in the middle of its first pixel, so no gap and nothing sticking out.
        var under = border > 0 ? 0.5f : 0f;
        var wanted = new MaskLook((int)MathF.Ceiling(MaskSide * scale * MaskDetail), Short(left - corner.X), Short(top - corner.Y), Short(scale), new Vector4(size, size, under, 0), radius);
        if (mask.Piece == null || maskLook != wanted)
        {
            Load(mask, wanted.Side, wanted.Side, DrawMask(wanted.Side, wanted.X, wanted.Y, scale, size, under, radius), false);
            maskLook = wanted;
        }
        Take(addon, mask);

        if (border == 0)
        {
            GiveBack(addon, ring);
            return;
        }
        var outside = (int)size + 2 * border;
        var wantedRing = new RingLook(outside, border, radius, look.BorderColor);
        if (ring.Piece == null || ringLook != wantedRing)
        {
            Load(ring, outside, outside, Tint(DrawRing(outside, border, radius), look.BorderColor), false);
            ringLook = wantedRing;
        }
        if (Take(addon, ring))
            PutPicture((AtkResNode*)ring.Node, new Vector2(left - border, top - border), outside, outside, 1f);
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

    // True: the game's piece shows our picture.
    private static bool Take(AddonNaviMap* addon, Borrowed borrowed)
    {
        var node = (AtkImageNode*)Find(addon, borrowed.Id);
        if (node == null || node->AtkResNode.Type != NodeType.Image || borrowed.Piece == null)
            return false;
        var ours = ((AtkImageNode*)borrowed.Piece.Node)->PartsList;
        if (node->PartsList == ours)
            return true;
        // Only once our picture is really there.
        if (node->PartsList == null || ours == null || ours->PartCount == 0 || ours->Parts == null || ours->Parts[0].UldAsset == null || !ours->Parts[0].UldAsset->AtkTexture.IsTextureReady())
            return false;
        var plain = &node->AtkResNode;
        borrowed.Node = (nint)node;
        borrowed.Parts = node->PartsList;
        borrowed.PartId = node->PartId;
        borrowed.Width = plain->Width;
        borrowed.Height = plain->Height;
        borrowed.Place = PlaceOf(plain);
        borrowed.Shown = plain->IsVisible();
        node->PartId = 0; // ours has one picture
        node->PartsList = ours;
        return true;
    }

    // First the game's piece stops using our picture, then the picture goes.
    private static void GiveBack(AddonNaviMap* addon, Borrowed borrowed)
    {
        // Only if it is still the same piece of a window that exists.
        if (borrowed.Node != 0 && addon != null && (nint)Find(addon, borrowed.Id) == borrowed.Node && borrowed.Parts != null)
        {
            var node = (AtkImageNode*)borrowed.Node;
            node->PartsList = borrowed.Parts;
            node->PartId = borrowed.PartId;
            if (borrowed.Id != MaskId)
            {
                var plain = &node->AtkResNode;
                plain->SetWidth(borrowed.Width);
                plain->SetHeight(borrowed.Height);
                Put(plain, borrowed.Place);
                plain->ToggleVisibility(borrowed.Shown);
            }
        }
        borrowed.Node = 0;
        borrowed.Parts = null;
        if (borrowed.Piece is { Gone: false })
            borrowed.Piece.Dispose();
        borrowed.Piece = null;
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
        var wanted = new TextKey(shown, style.Font, Math.Clamp(style.Size, 6, 64), style.Bold, style.Color, style.OutlineColor);
        if (coordinates.Piece == null || textPicture == null || textLook != wanted)
        {
            if (!fontPictures.TryGetKept(wanted.Text, wanted.Font, wanted.Size, wanted.Bold, wanted.Color, wanted.Outline, out var drawn) || drawn == null)
                drawn = fontPictures.Draw(wanted.Text, wanted.Font, wanted.Size, wanted.Bold, wanted.Color, wanted.Outline);
            Load(coordinates, drawn.PixelWidth, drawn.PixelHeight, drawn.Pixels, true);
            (textPicture, textLook) = (drawn, wanted);
        }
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
        textPicture = null;
        if (addon != null)
            SetShown(Find(addon, CoordinatesTextId), true);
    }

    // How far a point is outside (above 0) or inside (below 0) a square with round corners. point: from its top left corner.
    private static float Distance(Vector2 point, float side, float radius)
    {
        var q = Vector2.Abs(point - new Vector2(side / 2f)) - new Vector2(side / 2f - radius);
        return Vector2.Max(q, Vector2.Zero).Length() + MathF.Min(MathF.Max(q.X, q.Y), 0f) - radius;
    }

    private static float Cover(float distance) => Math.Clamp(0.5f - distance, 0f, 1f);

    // White where the map shows, black elsewhere, like the game's. x, y: the map's corner in this picture, in screen pixels.
    public static byte[] DrawMask(int side, float x, float y, float scale, float size, float more, float radius)
    {
        var pixels = new byte[side * side * 4];
        var step = MaskSide * scale / side;
        for (var v = 0; v < side; v++)
        {
            for (var u = 0; u < side; u++)
            {
                var point = new Vector2((u + 0.5f) * step - x + more, (v + 0.5f) * step - y + more);
                var white = (byte)MathF.Round(255f * Cover(2f * Distance(point, size + 2 * more, radius > 0f ? radius + more : 0f)));
                var at = (v * side + u) * 4;
                pixels[at] = pixels[at + 1] = pixels[at + 2] = white;
                pixels[at + 3] = 255;
            }
        }
        return pixels;
    }

    // White, see-through inside and out. radius: of the map inside it.
    public static byte[] DrawRing(int side, int border, float radius)
    {
        var pixels = new byte[side * side * 4];
        for (var v = 0; v < side; v++)
        {
            for (var u = 0; u < side; u++)
            {
                var point = new Vector2(u + 0.5f, v + 0.5f);
                var outer = Cover(Distance(point, side, radius > 0f ? radius + border : 0f));
                var inner = Cover(Distance(point - new Vector2(border), side - 2 * border, radius));
                var at = (v * side + u) * 4;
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
        for (var id = 9u; id <= 12; id++)
            SetShown(Find(addon, id), look.Compass.Show);
        SetShown(Find(addon, 16), look.Sun.Show);
        // The game's rings, only while our shape is really there.
        var ours = look.Square && mask.Node != 0;
        if (ring.Node == 0) // else it is our border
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
            look.X = (int)MathF.Round(map.X);
            look.Y = (int)MathF.Round(map.Y);
            look.Scale = Math.Clamp((int)MathF.Round(root->Transform.M11 * 100f), 30, 400);
            look.PlaceFilled = true;
            plugin.Configuration.Save();
        }
        var now = PlaceOf(root);
        var game = GameOf(root, now);
        var scale = Math.Clamp(look.Scale, 30, 400) / 100f;
        var corner = middle + new Vector2(look.X, look.Y) - MapMiddle * scale;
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
        foreach (var (id, symbol) in Movable(look))
        {
            var node = Find(addon, id);
            if (node == null)
                continue;
            if (symbol is { X: 0, Y: 0, Size: 100 })
            {
                MoveBack(node);
                continue;
            }
            var now = PlaceOf(node);
            var game = GameOf(node, now);
            var size = Math.Clamp(symbol.Size, 20, 400) / 100f;
            // Around its own middle, whatever point the game scales it from.
            var middle = new Vector2(node->Width / 2f - node->OriginX, node->Height / 2f - node->OriginY) * (1f - size);
            var ours = new Place(game.X + symbol.X + middle.X * game.ScaleX, game.Y + symbol.Y + middle.Y * game.ScaleY, game.ScaleX * size, game.ScaleY * size);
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
