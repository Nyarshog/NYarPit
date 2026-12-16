using System;
using System.Numerics;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// Our pieces for one aura icon: the game's icon, or our square (border behind, picture, swipe, stack number), and the time left.
public sealed class DebuffSlot
{
    public OwnIcon? Icon;
    public OwnPiece? Border;
    public OwnPiece? Square;
    public (uint Icon, int MaxStacks) SquareShows;
    public bool HasPicture;
    public OwnPiece? Swipe;
    public int SwipeSheetShown = -1;
    public int SwipeFrame = -1;
    public OwnPiece? Edge; // made when first needed
    public int EdgeWidth;
    public int EdgeFrame = -1;
    public OwnText? Stacks;
    public required OwnText Time;

    public bool AnyGone => Icon is { Gone: true } || Border is { Gone: true } || Square is { Gone: true } || Swipe is { Gone: true } || Edge is { Gone: true } || Stacks is { AnyGone: true } || Time.AnyGone;

    public void Hide()
    {
        if (Icon is { Gone: false }) Icon.IsVisible = false;
        if (Border is { Gone: false }) Border.IsVisible = false;
        if (Square is { Gone: false }) Square.IsVisible = false;
        if (Swipe is { Gone: false }) Swipe.IsVisible = false;
        if (Edge is { Gone: false }) Edge.IsVisible = false;
        Stacks?.Hide();
        Time.Hide();
    }

    public void DisposeAll()
    {
        if (Icon is { Gone: false }) Icon.Dispose();
        if (Border is { Gone: false }) Border.Dispose();
        if (Square is { Gone: false }) Square.Dispose();
        if (Edge is { Gone: false }) Edge.Dispose();
        if (Swipe is { Gone: false }) Swipe.Dispose();
        Stacks?.DisposeAll();
        Time.DisposeAll();
    }
}

// The icons of one list. Square: which kind of pieces they are.
public sealed class DebuffList : System.Collections.Generic.List<DebuffSlot>
{
    public bool Square;
}

// Draws aura icons with our own pieces. Shared by the debuffs on nameplates, those on the enemy list and the Trackers tab, so they look the same.
public sealed unsafe class AuraIcons(OwnTexts texts) : IDisposable
{
    private static readonly Vector4 White = new(1f, 1f, 1f, 1f), Black = new(0f, 0f, 0f, 1f);
    private readonly IDalamudTextureWrap?[] swipeSheets = new IDalamudTextureWrap?[2]; // 0: grows clockwise, 1: the other way
    private readonly System.Collections.Generic.Dictionary<int, IDalamudTextureWrap> edgeSheets = []; // per thickness
    private readonly SquareIcons squareIcons = new(icon => Plugin.DataManager.GetFile<Lumina.Data.Files.TexFile>($"ui/icon/{icon / 1000 * 1000:D6}/{icon:D6}_hr1.tex")?.ImageData);

    public void Dispose()
    {
        foreach (var sheet in swipeSheets)
            sheet?.Dispose();
        Array.Clear(swipeSheets);
        foreach (var sheet in edgeSheets.Values)
            sheet.Dispose();
        edgeSheets.Clear();
    }

    private static Vector2 Place(Vector2 c, float k, float dx, float dy) => new(c.X + dx * k, c.Y + dy * k);

    public static float TextHeight(int textSize) => MathF.Round(textSize * 1.4f);

    // A short text on or around an icon.
    public void IconText(OwnText node, string text, Vector2 c, float k, Vector2 icon, Vector2 size, DebuffTextAnchor anchor, int moveX, int moveY, int textSize, NameplateFont font, bool bold)
    {
        if (text == "")
        {
            node.Hide();
            return;
        }

        const float Box = 60f; // wider than the text, which is lined up inside it
        var height = TextHeight(textSize);
        var (x, alignment) = anchor switch
        {
            DebuffTextAnchor.TopLeft or DebuffTextAnchor.Left or DebuffTextAnchor.BottomLeft => (0f, AlignmentType.Left),
            DebuffTextAnchor.TopRight or DebuffTextAnchor.Right or DebuffTextAnchor.BottomRight => (size.X + 1f - Box, AlignmentType.Right),
            _ => ((size.X - Box) / 2f, AlignmentType.Center),
        };
        var y = anchor switch
        {
            DebuffTextAnchor.Above => -height,
            DebuffTextAnchor.Below => size.Y,
            DebuffTextAnchor.TopLeft or DebuffTextAnchor.Top or DebuffTextAnchor.TopRight => -3f,
            DebuffTextAnchor.BottomLeft or DebuffTextAnchor.Bottom or DebuffTextAnchor.BottomRight => size.Y - height + 3f,
            _ => (size.Y - height) / 2f,
        };
        texts.Update(node, Place(c, k, icon.X + x + moveX, icon.Y + y + moveY), new Vector2(Box, height), k, alignment, text, textSize, font, bold, White, Black);
    }

    // A row or column of debuffs around the box from min to max. middle: its middle from left to right. corner: something that is on
    // a whole pixel. c and k: the middle and scale of a nameplate (none: zero and 1). New pieces go to target, as many as needed.
    public void LayoutList(DebuffList slots, System.Collections.Generic.List<ShownDebuff> shown, NameplateDebuffs style, bool markDispellable, Vector2 min, Vector2 max, float middle, Vector2 corner, Vector2 c, float k, AtkResNode* target, NodePosition where, bool free = false, int mostNew = int.MaxValue)
    {
        // Switched between the game's icons and our squares: start over with the other kind of pieces.
        if (slots.Count > 0 && slots.Square != style.Square)
        {
            foreach (var old in slots)
                old.DisposeAll();
            slots.Clear();
        }
        slots.Square = style.Square;

        var count = shown.Count;
        while (slots.Count < count && target != null && mostNew-- > 0)
            slots.Add(NewSlot(target, where, style.Square));

        var size = IconSize(style);
        var (cell, above) = CellOf(style);
        var places = PlacesOf(min, max, middle, corner, style, cell, count, free);
        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            if (i >= count)
            {
                slot.Hide();
                continue;
            }

            var debuff = shown[i];
            var at = places[i] + new Vector2(0f, above);
            if (style.Square)
                LayoutSquare(slot, debuff, c, k, at.X, at.Y, style, markDispellable);
            else
                NameplateBars.UpdateIcon(slot.Icon!, (int)debuff.IconId, Place(c, k, at.X, at.Y), size, k);

            var time = style.ShowTime ? DebuffReader.TimeText(debuff.SecondsLeft) : "";
            IconText(slot.Time, time, c, k, at, size, style.TimeAnchor, style.TimeX, style.TimeY, style.TimeSize, style.TimeFont, style.TimeBold);
        }
    }

    private static Vector2 IconSize(NameplateDebuffs style) => new(style.Square ? style.Size : MathF.Round(style.Size * 0.75f), style.Size);

    // The room one icon takes. A time above or below it needs that much more (Above: how far the icon itself is moved down).
    public static (Vector2 Cell, float Above) CellOf(NameplateDebuffs style)
    {
        var size = IconSize(style);
        var timeHeight = TextHeight(style.TimeSize);
        var above = style.ShowTime && style.TimeAnchor == DebuffTextAnchor.Above ? timeHeight : 0f;
        var below = style.ShowTime && style.TimeAnchor == DebuffTextAnchor.Below ? timeHeight : 0f;
        return (new Vector2(size.X, size.Y + above + below), above);
    }

    public static bool IsColumn(DebuffGrowth growth) => growth is DebuffGrowth.Up or DebuffGrowth.Down or DebuffGrowth.CenteredColumn;

    // The top left corner of each icon. Auras tab (AuraLook): in lines of so many, each lined up like the first one.
    public static System.Collections.Generic.List<Vector2> PlacesOf(Vector2 min, Vector2 max, float middle, Vector2 corner, NameplateDebuffs style, Vector2 cell, int count, bool free = false)
    {
        var places = new System.Collections.Generic.List<Vector2>(count);
        var lines = style as AuraLook;
        var perLine = lines != null ? Math.Max(1, lines.PerLine) : Math.Max(1, count);
        var nextLine = lines == null ? Vector2.Zero
            : (lines.LinesBackward ? -1f : 1f) * (IsColumn(style.Growth) ? new Vector2(cell.X + lines.LineGap, 0f) : new Vector2(0f, cell.Y + lines.LineGap));
        for (var line = 0; line * perLine < count; line++)
        {
            var inLine = Math.Min(perLine, count - line * perLine);
            var (start, step) = PlacesAround(min, max, middle, corner, style, cell, inLine, free);
            for (var i = 0; i < inLine; i++)
                places.Add(start + i * step + line * nextLine);
        }
        return places;
    }

    // Top left corner of the first debuff, and the way to the next one (on nameplates: before the size correction).
    // free: not around anything, the middle of the first one (or of the line, when centered) is on min.
    private static (Vector2 Start, Vector2 Step) PlacesAround(Vector2 min, Vector2 max, float middle, Vector2 corner, NameplateDebuffs style, Vector2 cell, int count, bool free)
    {
        var step = style.Growth switch
        {
            DebuffGrowth.Left => new Vector2(-cell.X - style.Gap, 0f),
            DebuffGrowth.Up => new Vector2(0f, -cell.Y - style.Gap),
            DebuffGrowth.Down or DebuffGrowth.CenteredColumn => new Vector2(0f, cell.Y + style.Gap),
            _ => new Vector2(cell.X + style.Gap, 0f),
        };

        // What is lined up with the anchor: the whole row or column when centered, else only the first debuff.
        var block = cell;
        if (style.Growth is DebuffGrowth.CenteredRow or DebuffGrowth.CenteredColumn && count > 1)
            block += (count - 1) * step;

        const float Away = NameplateStyle.BaseIconGap;
        var x = style.Anchor switch
        {
            DebuffAnchor.TopLeft or DebuffAnchor.BottomLeft => min.X,
            DebuffAnchor.TopRight or DebuffAnchor.BottomRight => max.X - block.X,
            DebuffAnchor.Left => min.X - Away - block.X,
            DebuffAnchor.Right => max.X + Away,
            _ => middle - block.X / 2f,
        };
        var y = style.Anchor switch
        {
            DebuffAnchor.Left or DebuffAnchor.Right => (min.Y + max.Y) / 2f - block.Y / 2f,
            DebuffAnchor.Bottom or DebuffAnchor.BottomLeft or DebuffAnchor.BottomRight => max.Y + Away,
            _ => min.Y - Away - block.Y,
        };

        if (free)
            (x, y) = (min.X - block.X / 2f, min.Y - block.Y / 2f);

        // Whole steps from the corner, so every edge falls on a whole pixel.
        return (new Vector2(MathF.Round(x + style.X - corner.X) + corner.X, MathF.Round(y + style.Y - corner.Y) + corner.Y), step);
    }

    // swipe, text: other holders for those pieces (Trackers: layers in any order). None = all in target.
    public static DebuffSlot NewSlot(AtkResNode* target, NodePosition where, bool square, AtkResNode* swipe = null, AtkResNode* text = null)
    {
        var slot = new DebuffSlot { Time = NewText() };
        slot.Time.KeepsOld = true;
        // Back to front.
        if (square)
        {
            slot.Border = NewPiece();
            slot.Square = NewPiece();
            slot.Swipe = NewPiece();
            slot.Stacks = NewText();
            slot.Border.IsVisible = slot.Square.IsVisible = slot.Swipe.IsVisible = false;
            slot.Border.AttachNode(target, where);
            slot.Square.AttachNode(target, where);
            slot.Swipe.AttachNode(swipe != null ? swipe : target, where);
            slot.Stacks.AttachNode(text != null ? text : target, where);
        }
        else
        {
            slot.Icon = new OwnIcon { IsVisible = false, TextureSize = new Vector2(24, 32), FitTexture = true };
            slot.Icon.AttachNode(target, where);
        }
        slot.Time.AttachNode(text != null ? text : target, where);
        return slot;
    }

    public void LayoutSquare(DebuffSlot slot, ShownDebuff debuff, Vector2 c, float k, float x, float y, NameplateDebuffs style, bool markDispellable, int otherSize = 0)
    {
        var side = otherSize > 0 ? otherSize : style.Size;
        var border = Math.Clamp(style.Border, 0, side / 2 - 1);
        Look(slot.Border!, Place(c, k, x, y), new Vector2(side, side), k, markDispellable && style.MarkDispellable && debuff.CanDispel ? style.DispellableColor : style.BorderColor);
        slot.Border!.IsVisible = border > 0;

        var square = slot.Square!;
        var wanted = (debuff.FirstIcon, debuff.MaxStacks);
        if (slot.SquareShows != wanted)
        {
            slot.SquareShows = wanted;
            // A fresh texture each time: the piece takes it over, and frees the one it had.
            slot.HasPicture = false;
            if (squareIcons.Get(debuff.FirstIcon, debuff.MaxStacks) is { } pixels)
            {
                var pixelSide = (int)MathF.Round(MathF.Sqrt(pixels.Length / 4f));
                square.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(pixelSide, pixelSide), pixels, "N'yar'pit debuff"));
                square.TextureSize = new Vector2(pixelSide, pixelSide);
                slot.HasPicture = true;
            }
        }

        var place = Place(c, k, x + border, y + border);
        var inside = new Vector2(side - 2 * border, side - 2 * border);
        if (square.Position != place)
            square.Position = place;
        if (square.Size != inside)
            square.Size = inside;
        if (square.Scale != new Vector2(k, k))
            square.Scale = new Vector2(k, k);
        square.IsVisible = slot.HasPicture;

        LayoutSwipe(slot, debuff, place, inside, k, style);
        LayoutEdge(slot, debuff, place, inside, k, style);

        IconText(slot.Stacks!, debuff.Stacks == 0 || !style.ShowStacks ? "" : debuff.Stacks.ToString(), c, k, new Vector2(x, y), new Vector2(side, side), style.StackAnchor, style.StackX, style.StackY, style.StackSize, style.StackFont, style.StackBold);
    }

    private void LayoutSwipe(DebuffSlot slot, ShownDebuff debuff, Vector2 place, Vector2 size, float k, NameplateDebuffs style)
    {
        var swipe = slot.Swipe!;
        if (!style.Swipe || debuff.FullSeconds <= 0f)
        {
            swipe.IsVisible = false;
            return;
        }

        // The edge always moves in the chosen direction. Reversed covers the time still LEFT, so there the covered part lies
        // on the other side of the edge: the sheet that grows the other way, played backwards.
        var sheet = style.SwipeCounterClockwise != style.SwipeReversed ? 1 : 0;
        if (slot.SwipeSheetShown != sheet)
        {
            // One sheet for all icons: each piece only gets (and frees) its own reference to it.
            var shared = swipeSheets[sheet] ??= Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(SwipeSheet.Width, SwipeSheet.Height), SwipeSheet.Draw(sheet == 0), "N'yar'pit swipe");
            swipe.LoadTexture(shared.CreateWrapSharingLowLevelResource());
            swipe.TextureSize = new Vector2(SwipeSheet.Side, SwipeSheet.Side);
            slot.SwipeSheetShown = sheet;
            slot.SwipeFrame = -1;
        }

        var gone = 1f - Math.Clamp(debuff.SecondsLeft / debuff.FullSeconds, 0f, 1f);
        var frame = SwipeSheet.FrameOf(gone);
        if (style.SwipeReversed)
            frame = SwipeSheet.Frames - 1 - frame;
        if (slot.SwipeFrame != frame)
        {
            var (u, v) = SwipeSheet.Place(frame);
            swipe.TextureCoordinates = new Vector2(u, v);
            slot.SwipeFrame = frame;
        }
        Look(swipe, place, size, k, style.SwipeColor);
        swipe.IsVisible = true;
    }

    private void LayoutEdge(DebuffSlot slot, ShownDebuff debuff, Vector2 place, Vector2 size, float k, NameplateDebuffs style)
    {
        if (!style.Edge || debuff.FullSeconds <= 0f || debuff.SecondsLeft <= 0f)
        {
            if (slot.Edge != null)
                slot.Edge.IsVisible = false;
            return;
        }

        if (slot.Edge == null)
        {
            slot.Edge = NewPiece();
            slot.Edge.IsVisible = false;
            slot.Edge.AttachNode((AtkResNode*)slot.Swipe!.Node, NodePosition.AfterTarget); // right in front of the swipe
        }
        var width = Math.Clamp(style.EdgeWidth, 1, 8);
        if (slot.EdgeWidth != width)
        {
            if (!edgeSheets.TryGetValue(width, out var shared))
                edgeSheets[width] = shared = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(EdgeSheet.Width, EdgeSheet.Height), EdgeSheet.Draw(width), "N'yar'pit swipe edge");
            slot.Edge.LoadTexture(shared.CreateWrapSharingLowLevelResource());
            slot.Edge.TextureSize = new Vector2(EdgeSheet.Side, EdgeSheet.Side);
            slot.EdgeWidth = width;
            slot.EdgeFrame = -1;
        }
        var frame = EdgeFrameOf(debuff.SecondsLeft / debuff.FullSeconds, style.SwipeCounterClockwise);
        if (slot.EdgeFrame != frame)
        {
            var (u, v) = EdgeSheet.Place(frame);
            slot.Edge.TextureCoordinates = new Vector2(u, v);
            slot.EdgeFrame = frame;
        }
        Look(slot.Edge, place, size, k, style.EdgeColor);
        slot.Edge.IsVisible = true;
    }

    // The same for a normal and a reversed swipe: only the covered side differs.
    public static int EdgeFrameOf(float left, bool counterClockwise)
    {
        var gone = 1f - Math.Clamp(left, 0f, 1f);
        return SwipeSheet.FrameOf(counterClockwise ? 1f - gone : gone);
    }
}
