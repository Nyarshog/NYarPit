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

// Draws aura icons with our own pieces. Shared by the debuffs on nameplates and the Trackers tab, so they look the same.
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
