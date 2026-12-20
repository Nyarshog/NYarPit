using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Data.Files;

namespace NYarPit;

// Reskin > Map.
[Serializable]
public class MapLook
{
    public bool Enabled { get; set; } = true;
    public bool Frame { get; set; } = true;   // border, background, title strip, X and the corner for resizing
    public bool Buttons { get; set; } = true; // and the zoom bar
    public bool Texts { get; set; } = true;   // ButtonSkin

    // The rest is MapWindow.
    public bool TopBar { get; set; } = true;  // the buttons side by side in the top bar
    public uint[] HiddenIcons { get; set; } = [];
    public int IconScale { get; set; } = 100; // percent, of the icons on the map
    public bool AetherytesInFront { get; set; } = true;
    public bool AetheryteOwnScale { get; set; } = false; // else they follow IconScale
    public int AetheryteScale { get; set; } = 100;
    public bool AetherCurrents { get; set; } = true; // those you do not have yet
    public bool NoEmptySpace { get; set; } = true;
    public MapCoordinates Coordinates { get; set; } = new();
    public bool OwnPlace { get; set; } = true; // off: place and size are the game's
    public SkinPlace Place { get; set; } = new(); // of the top left corner, inside the border
    public bool PlaceLocked { get; set; } = false;
    public bool SizeLocked { get; set; } = false;
    public bool FitMap { get; set; } = false;     // as large as the whole map, instead of Width and Height
    public bool SizeFilled { get; set; } = false; // false: starts from the game's
    public int Width { get; set; } = 500;         // pixels, with the top bar, without the border
    public int Height { get; set; } = 400;
}

// Your own coordinates (X, Y, Z), under the map at first: where the game has them.
[Serializable]
public class MapCoordinates
{
    public bool Own { get; set; } = true; // off: the game's place and size
    // This corner or side of the text sits on the same one of the map. X and Y: from there, in screen pixels.
    public UnitTextPlace Anchor { get; set; } = UnitTextPlace.Bottom;
    public int X { get; set; } = 0;
    public int Y { get; set; } = 25;
    public int Size { get; set; } = 100;
}

// The big map (window AreaMap). Its frame is not the one of other windows, so WindowSkin leaves it alone. The buttons, texts
// and menus are done by ButtonSkin (AdjustMap there).
//
// What it writes to game pieces: ONLY Alpha_2 of the replaced ones, like SkinBoxes everywhere.
public sealed unsafe class MapSkin : IDisposable
{
    public const string Name = "AreaMap";

    // Node numbers (AreaMap.uld).
    public const uint ZoomIn = 17, ZoomOut = 15;
    public static readonly uint[] Buttons = [13, ZoomOut, ZoomIn, 18, 19, 20, 21, 22, 23];
    public const uint MouseText = 46, Coordinates = 42, CoordinatesText = 43;
    public const uint Frame = 51;
    public const int SheetParts = 21; // how many pictures the map's own sheet has
    private const uint Title = 2, TitleBack = 4, Slider = 16, MousePlace = 45, MouseBack = 47, Cross = 49, Corner = 50, Window = 54;

    // From the edge of the game's frame to the map, and to the top of the visible frame (measured on its picture).
    public const float Left = 9f, Right = 9f, Top = 6f, Bottom = 11f, MapTop = 27f;

    // The middle of the top strip, from the top of the game's frame. Both maps have the same one.
    public const float StripMiddle = (Top + MapTop - 1f) / 2f;

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes behind, frame, zoom; // behind the map, around it, the zoom bar
    private readonly HashSet<string> loggedErrors = [];

    public MapSkin(Plugin plugin)
    {
        this.plugin = plugin;
        behind = new SkinBoxes(texts);
        frame = new SkinBoxes(texts);
        zoom = new SkinBoxes(texts);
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
        var addon = Addon();
        PutBack(behind, addon);
        PutBack(frame, addon);
        PutBack(zoom, addon);
        texts.Dispose();
    }

    private static AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address;

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("MapSkin.OnUpdate");
        var addon = Addon();
        var look = plugin.Configuration.ReskinWindows;
        var on = Plugin.KamiReady && plugin.Configuration.ReskinEnabled && look.Enabled && look.Map.Enabled && !look.Skip.Contains(Name);
        if (!on || !look.Map.Frame)
        {
            PutBack(behind, addon);
            PutBack(frame, addon);
        }
        if (!on || !look.Map.Buttons)
            PutBack(zoom, addon);
        if (!on || addon == null || !addon->IsReady || !addon->IsVisible)
            return; // closed: ours are in the window itself and hide with it
        try
        {
            if (look.Map.Frame)
            {
                DrawBehind(addon, look);
                DrawFrame(addon, look);
            }
            if (look.Map.Buttons)
                DrawZoom(addon, look.Inside);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "MapSkin: update failed.");
            PutBack(behind, addon);
            PutBack(frame, addon);
            PutBack(zoom, addon);
        }
    }

    // ---------- The frame ----------

    // Where the map does not reach. In front of the game's dark background.
    private void DrawBehind(AtkUnitBase* addon, WindowLook look)
    {
        var window = NodeLab.FindNode(&addon->UldManager, Window);
        var frameNode = NodeLab.FindNode(&addon->UldManager, Frame);
        var part = NodeLab.ComponentOf(window);
        var back = part == null ? null : NodeLab.FindNode(&part->UldManager, 2);
        if (back == null || back->Type != NodeType.NineGrid || frameNode == null || PixelSpace.Of(window->ParentNode) is not { } at || Inside(frameNode) is not { } box)
            return;
        behind.Begin(window, false);
        behind.Replaced.Add((nint)back);
        if (SkinBoxes.IsShown(window) && back->IsVisible())
            Plain(behind, at, "back", box, 0, look.BackColor, look.BorderColor, PixelTint.Of(back, window->ParentNode));
        behind.End();
    }

    private void DrawFrame(AtkUnitBase* addon, WindowLook look)
    {
        var node = NodeLab.FindNode(&addon->UldManager, Frame);
        if (node == null || node->Type != NodeType.NineGrid || node->ParentNode == null || PixelSpace.Of(node->ParentNode) is not { } at || Inside(node) is not { } box)
            return;
        // Everything is looked up before anything of ours is added.
        var cross = ImageOf(addon, Cross, 2);
        var ring = ImageOf(addon, Cross, 3);
        var corner = ImageOf(addon, Corner, 2);
        var title = NodeLab.FindNode(&addon->UldManager, TitleBack);
        var mouse = NodeLab.FindNode(&addon->UldManager, MouseBack);
        var crossButton = NodeLab.FindNode(&addon->UldManager, Cross);

        frame.Begin(node, false);
        frame.Replaced.Add((nint)node);
        var tint = PixelTint.Of(node, node->ParentNode);
        var border = Math.Clamp(look.Border, 1, 10);
        if (SkinBoxes.IsShown(node))
        {
            var strip = at.Y(node->Y + MapTop);
            DrawAround(frame, at, box, at.Y(node->Y + MapTop), look, tint);
            if (mouse != null)
                frame.Replaced.Add((nint)mouse); // a soft shade behind the place of the mouse: our strip is dark enough
        }

        DrawCross(frame, at, node->ParentNode, cross, ring, crossButton, look);

        if (corner != null && SkinBoxes.IsShown(corner))
        {
            var side = Math.Max(6, (int)MathF.Round(12f * at.Scale.Y));
            var color = SkinBoxes.IsOver(NodeLab.FindNode(&addon->UldManager, Corner)) ? look.CloseHighlight : look.CloseColor;
            frame.Picture(at, "corner", new PixelBox(box.Right - side - 1, box.Bottom - side - 1, box.Right - 1, box.Bottom - 1), (side, color), () => DrawCorner(side, color), PixelTint.Of(corner, node->ParentNode));
            frame.Replaced.Add((nint)corner);
        }

        // Some maps have a title above the window, on a blue shine.
        if (title != null && title->Type == NodeType.NineGrid && SkinBoxes.IsShown(title) && PixelSpace.Of(title->ParentNode) is { } over)
        {
            Plain(frame, at, "name", new PixelBox(box.Left - border, over.Y(title->Y + 6f), box.Right + border, box.Top), border, look.TitleColor, look.BorderColor, PixelTint.Of(title, title->ParentNode));
            frame.Replaced.Add((nint)title);
        }
        frame.End();
    }

    // Title strip and border. strip: where the strip ends and the map starts.
    internal static void DrawAround(SkinBoxes boxes, PixelSpace at, PixelBox box, int strip, WindowLook look, PixelTint tint, bool hasTitle = true)
    {
        var border = Math.Clamp(look.Border, 1, 10);
        if (hasTitle)
        {
            Plain(boxes, at, "title", box with { Bottom = strip - 1 }, 0, look.TitleColor, look.BorderColor, tint);
            Plain(boxes, at, "line", box with { Top = strip - 1, Bottom = strip }, 1, look.BorderColor, look.BorderColor, tint);
        }
        Plain(boxes, at, "above", new PixelBox(box.Left - border, box.Top - border, box.Right + border, box.Top), 0, look.BorderColor, look.BorderColor, tint);
        Plain(boxes, at, "below", new PixelBox(box.Left - border, box.Bottom, box.Right + border, box.Bottom + border), 0, look.BorderColor, look.BorderColor, tint);
        Plain(boxes, at, "left", new PixelBox(box.Left - border, box.Top, box.Left, box.Bottom), 0, look.BorderColor, look.BorderColor, tint);
        Plain(boxes, at, "right", new PixelBox(box.Right, box.Top, box.Right + border, box.Bottom), 0, look.BorderColor, look.BorderColor, tint);
    }

    // Our X, not larger than most. container: what our pieces are in. cross: the game's picture of 28 x 28, ring: the one behind it, or null.
    internal static void DrawCross(SkinBoxes boxes, PixelSpace at, AtkResNode* container, AtkResNode* cross, AtkResNode* ring, AtkResNode* button, WindowLook look, float most = 28f)
    {
        if (!look.Close || cross == null || !SkinBoxes.IsShown(cross) || PixelSpace.Of(cross->ParentNode) is not { } there)
            return;
        var wanted = Math.Min(Math.Clamp(look.CloseSize, 10, 28), most);
        var side = Math.Max(4, (int)MathF.Round(wanted * there.Scale.Y));
        var (left, top) = (there.X(cross->X + (28f - wanted) / 2f), there.Y(cross->Y + (28f - wanted) / 2f));
        var sign = SkinBoxes.IsOver(button) ? look.CloseHighlight : look.CloseColor;
        var edge = Math.Clamp(look.CloseBorder, 0, 6);
        boxes.Picture(at, "cross", new PixelBox(left, top, left + side, top + side), (side, edge, look.CloseRounding, sign, look.CloseBack, look.CloseBorderColor),
            () => MinimapIcons.DrawButton(MinimapButton.Close, side, edge, look.CloseRounding, sign, look.CloseBack, look.CloseBorderColor), PixelTint.Of(cross, container));
        boxes.Replaced.Add((nint)cross);
        if (ring != null)
            boxes.Replaced.Add((nint)ring);
    }

    // Inside the border, title strip included. Null: too small, or its place on screen is not known yet.
    private static PixelBox? Inside(AtkResNode* frame)
    {
        if (PixelSpace.Of(frame->ParentNode) is not { } at)
            return null;
        var box = new PixelBox(at.X(frame->X + Left), at.Y(frame->Y + Top), at.X(frame->X + frame->Width - Right), at.Y(frame->Y + frame->Height - Bottom));
        return box.W < 60 || box.H < 60 ? null : box;
    }

    // ---------- The zoom bar ----------

    // #3 = the rail, #2 = the knob, both buttons with one picture.
    private void DrawZoom(AtkUnitBase* addon, WindowButtonLook look)
    {
        var slider = NodeLab.FindNode(&addon->UldManager, Slider);
        var part = NodeLab.ComponentOf(slider);
        if (part == null || PixelSpace.Of(slider->ParentNode) is not { } at)
            return;
        var rail = ImageOf(NodeLab.FindNode(&part->UldManager, 3), 2);
        var knob = ImageOf(NodeLab.FindNode(&part->UldManager, 2), 2);
        if (rail == null || knob == null || PixelSpace.Of(rail->ParentNode) is not { } railAt || PixelSpace.Of(knob->ParentNode) is not { } knobAt)
            return;
        zoom.Begin(slider, false);
        if (SkinBoxes.IsShown(rail) && SkinBoxes.IsShown(knob))
        {
            var border = Math.Clamp(look.Border, 0, 6);
            var middle = railAt.X(rail->X + rail->Width / 2f);
            var half = Math.Max(2, (int)MathF.Round(3f * railAt.Scale.X));
            Plain(zoom, at, "rail", new PixelBox(middle - half, railAt.Y(rail->Y + 3f), middle + half, railAt.Y(rail->Y + rail->Height - 3f)), border, look.Color, look.BorderColor, PixelTint.Of(rail, slider->ParentNode));
            var wide = Math.Max(4, (int)MathF.Round(9f * knobAt.Scale.X));
            var top = knobAt.Y(knob->Y + 9f);
            var tall = Math.Max(5, (int)MathF.Round(10f * knobAt.Scale.Y));
            Plain(zoom, at, "knob", new PixelBox(middle - wide, top, middle + wide, top + tall), border, look.SignColor, look.BorderColor, PixelTint.Of(knob, slider->ParentNode));
            zoom.Replaced.Add((nint)rail);
            zoom.Replaced.Add((nint)knob);
        }
        zoom.End();
    }

    // ---------- Pictures ----------

    internal static void Plain(SkinBoxes boxes, PixelSpace at, string id, PixelBox box, int border, Vector4 color, Vector4 line, PixelTint tint)
        => boxes.Picture(at, id, box, (box.W, box.H, border, color, line), () => HotbarReskin.DrawSlot(box.W, box.H, border, line, color), tint, false);

    // Slanted lines in the bottom right corner.
    private static byte[] DrawCorner(int side, Vector4 color)
    {
        var pixels = new byte[side * side * 4];
        var step = Math.Max(3, side / 3);
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                var from = 2 * side - 2 - x - y; // 0 in the corner
                if (from >= side || from % step >= Math.Max(1, step / 2))
                    continue;
                var at = (y * side + x) * 4;
                pixels[at] = (byte)(255f * Math.Clamp(color.X, 0f, 1f));
                pixels[at + 1] = (byte)(255f * Math.Clamp(color.Y, 0f, 1f));
                pixels[at + 2] = (byte)(255f * Math.Clamp(color.Z, 0f, 1f));
                pixels[at + 3] = (byte)(255f * Math.Clamp(color.W, 0f, 1f));
            }
        }
        return pixels;
    }

    // The dark sign of one of the map's buttons, without the golden plate. From the game's own file, twice as fine as the numbers.
    public static JobSigns ReadSign(int u, int v)
    {
        const int size = 56;
        var file = Plugin.DataManager.GetFile<TexFile>("ui/uld/AreaMap_hr1.tex") ?? throw new InvalidOperationException("AreaMap_hr1.tex not found");
        var pixels = file.ImageData; // blue, green, red, alpha
        var one = new byte[size * size * 4];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var from = ((v * 2 + y) * file.Header.Width + u * 2 + x) * 4;
                var to = (y * size + x) * 4;
                var light = (pixels[from] * 0.114f + pixels[from + 1] * 0.587f + pixels[from + 2] * 0.299f) / 255f;
                var outside = MathF.Abs(x - 27.5f) > 13.5f || MathF.Abs(y - 27.5f) > 13.5f || pixels[from + 3] < 200;
                one[to] = one[to + 1] = one[to + 2] = outside ? (byte)0 : (byte)(255f * Math.Clamp((0.3f - light) / 0.2f, 0f, 1f));
                one[to + 3] = 255;
            }
        }
        return JobSigns.FromLight(one, size, size);
    }

    // ---------- Helpers ----------

    private static AtkResNode* ImageOf(AtkUnitBase* addon, uint id, uint image) => ImageOf(NodeLab.FindNode(&addon->UldManager, id), image);

    internal static AtkResNode* ImageOf(AtkResNode* owner, uint image)
    {
        var part = NodeLab.ComponentOf(owner);
        var node = part == null ? null : NodeLab.FindNode(&part->UldManager, image);
        return node != null && node->Type == NodeType.Image && node->ParentNode != null ? node : null;
    }

    // ---------- The game's pieces ----------

    // After the game's update and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("MapSkin.OnWindow");
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            behind.HideGamePieces(addon);
            frame.HideGamePieces(addon);
            zoom.HideGamePieces(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "MapSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        PutBack(behind, null);
        PutBack(frame, null);
        PutBack(zoom, null);
    }

    private void PutBack(SkinBoxes boxes, AtkUnitBase* addon)
    {
        try
        {
            boxes.PutBack(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "MapSkin: putting the game's pieces back failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
