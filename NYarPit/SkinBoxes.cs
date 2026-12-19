using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using static NYarPit.OwnPieces;

namespace NYarPit;

// In screen pixels, right and bottom not included.
public readonly record struct PixelBox(int Left, int Top, int Right, int Bottom)
{
    public int W => Right - Left;
    public int H => Bottom - Top;
}

// Where the container of our pieces is on screen.
public readonly record struct PixelSpace(Vector2 Screen, Vector2 Scale)
{
    public int X(float x) => (int)MathF.Round(Screen.X + x * Scale.X);
    public int Y(float y) => (int)MathF.Round(Screen.Y + y * Scale.Y);
    public Vector2 In(float x, float y) => (new Vector2(x, y) - Screen) / Scale;

    // Null: the place on screen is not known yet.
    public static unsafe PixelSpace? Of(AtkResNode* node)
    {
        if (node == null)
            return null;
        var scale = new Vector2(node->Transform.M11, node->Transform.M22);
        return scale.X > 0.1f && scale.X < 20f && scale.Y > 0.1f && scale.Y < 20f ? new PixelSpace(new Vector2(node->ScreenX, node->ScreenY), scale) : null;
    }
}

// How much the game darkens and fades a piece.
public readonly record struct PixelTint(Vector3 Multiply, float Alpha)
{
    public static readonly PixelTint None = new(Vector3.One, 1f);

    // Light added to a picture (SkinBoxes.Picture only): how the game colors plain grey ones.
    public Vector3 Add { get; init; }

    // Of the piece and everything around it, up to (not including) the container of our pieces: ours get that one's by themselves.
    public static unsafe PixelTint Of(AtkResNode* node, AtkResNode* container)
    {
        var (multiply, alpha) = (Vector3.One, 1f);
        for (var depth = 0; node != null && node != container && depth < 12; depth++, node = node->ParentNode)
        {
            multiply *= new Vector3(node->MultiplyRed, node->MultiplyGreen, node->MultiplyBlue) / 100f;
            alpha *= node->Color.A / 255f;
        }
        return new PixelTint(multiply, alpha);
    }
}

// Our boxes, texts and signs in one window of the game, and the game's pieces they replace. For the simple reskins of
// Reskin > Misc. (the chat has its own, older version of this).
//
// What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those in Replaced, like BagSkin.
public sealed unsafe class SkinBoxes(OwnTexts texts)
{
    private sealed class Plate
    {
        public OwnPiece Piece = null!;
        public object? Shown; // what its picture was drawn from
    }

    private readonly Dictionary<string, Plate> plates = [];
    private readonly Dictionary<string, OwnText> labels = [];
    private readonly Dictionary<string, (string Words, float Most, string Shown)> shortened = [];
    private readonly Dictionary<string, string> said = []; // what each label showed last
    private readonly HashSet<string> used = [];
    private readonly HashSet<nint> hidden = [];
    private OwnHolder? back, front; // boxes; texts and signs
    private nint anchor;

    public HashSet<nint> Replaced { get; } = [];

    // ---------- Every frame ----------

    // Our pieces go right in front of this game piece, or with inside: in it, behind everything else it holds.
    public void Begin(AtkResNode* place, bool inside) => Begin(place, inside ? NodePosition.AsFirstChild : NodePosition.AfterTarget);

    public void Begin(AtkResNode* place, NodePosition where)
    {
        if (anchor != 0 && (anchor != (nint)place || back is null or { Gone: true } || front is null or { Gone: true }
            || plates.Values.Any(p => p.Piece.Gone) || labels.Values.Any(t => t.AnyGone)))
            Remove();
        if (anchor == 0)
        {
            anchor = (nint)place;
            back = new OwnHolder { IsVisible = true };
            back.AttachNode(place, where);
            front = new OwnHolder { IsVisible = true };
            front.AttachNode((AtkResNode*)back.Node, NodePosition.AfterTarget);
        }
        back!.IsVisible = front!.IsVisible = true;
        used.Clear();
        Replaced.Clear();
    }

    public void End()
    {
        foreach (var (id, plate) in plates)
            if (!used.Contains("plate " + id))
                plate.Piece.IsVisible = false;
        foreach (var (id, text) in labels)
            if (!used.Contains("label " + id))
                text.Hide();
        hidden.UnionWith(Replaced);
    }

    // The window is closed. The game's pieces stay hidden, so opening it again never shows its look for a moment.
    public void HideOurs()
    {
        if (back is { Gone: false })
            back.IsVisible = false;
        if (front is { Gone: false })
            front.IsVisible = false;
    }

    public void Box(PixelSpace at, string id, PixelBox box, int border, Vector4 color, Vector4 line)
        => Picture(at, id, box, (box.W, box.H, border, color, line), () => HotbarReskin.DrawSlot(box.W, box.H, border, line, color), PixelTint.None, false);

    // One color that may change all the time, such as a highlight that fades.
    public void Fill(PixelSpace at, string id, PixelBox box, Vector4 color)
    {
        if (box.W <= 0 || box.H <= 0 || color.W <= 0f)
            return;
        var plate = PlateOf(id, false);
        Look(plate.Piece, at.In(box.Left, box.Top), new Vector2(box.W, box.H), 1f, color);
        plate.Piece.Scale = Vector2.One / at.Scale;
        plate.Piece.IsVisible = true;
        used.Add("plate " + id);
    }

    // look: everything the picture is drawn from. draw: 4 bytes per pixel (red, green, blue, alpha), as large as the box.
    public void Picture(PixelSpace at, string id, PixelBox box, object look, Func<byte[]> draw, PixelTint tint, bool inFront = true)
    {
        if (box.W <= 0 || box.H <= 0)
            return;
        var plate = PlateOf(id, inFront);
        if (!look.Equals(plate.Shown))
        {
            // A fresh texture: the piece takes it over, and frees the one it had.
            plate.Piece.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(box.W, box.H), draw(), "N'yar'pit box"));
            plate.Piece.TextureSize = new Vector2(box.W, box.H);
            plate.Shown = look;
        }
        Fit(plate.Piece, at.In(box.Left, box.Top), new Vector2(box.W, box.H) / at.Scale, box.W, box.H);
        Darken(plate.Piece, tint);
        if (plate.Piece.AddColor != tint.Add)
            plate.Piece.AddColor = tint.Add;
        plate.Piece.IsVisible = true;
        used.Add("plate " + id);
    }

    private Plate PlateOf(string id, bool inFront)
    {
        if (!plates.TryGetValue(id, out var plate))
        {
            plates[id] = plate = new Plate { Piece = NewPiece() }; // first, so it is cleaned up if attaching fails
            plate.Piece.AttachNode((inFront ? front : back)!);
        }
        return plate;
    }

    private static void Darken(OwnPiece piece, PixelTint tint)
    {
        var node = (AtkResNode*)piece.Node;
        var multiply = Vector3.Clamp(tint.Multiply, Vector3.Zero, new Vector3(2.5f)) * 100f;
        node->MultiplyRed = (byte)MathF.Round(multiply.X);
        node->MultiplyGreen = (byte)MathF.Round(multiply.Y);
        node->MultiplyBlue = (byte)MathF.Round(multiply.Z);
        piece.Alpha = Math.Clamp(tint.Alpha, 0f, 1f);
    }

    // The text's width (not in screen pixels). 0: not drawn yet, or nothing to show: the game's own should stay.
    public float Label(PixelSpace at, string id, string words, PixelBox box, int size, NameplateFont font, bool bold, Vector4 color, PixelTint tint, float gap,
        AlignmentType alignment = AlignmentType.Left, Vector4? outline = null)
    {
        if (words == "" || box.W <= 0)
            return 0f;
        if (!labels.TryGetValue(id, out var text))
        {
            labels[id] = text = NewText();
            text.AttachNode(front!);
        }
        // A number that counts (a timer) keeps its old picture until the new one is drawn, so it never blinks.
        text.KeepsOld = said.TryGetValue(id, out var before) && (before == words || WithoutDigits(before) == WithoutDigits(words));
        if (font == NameplateFont.Axis) // the game's own kind of text: its color is all there is to change
            color = new Vector4(Vector3.Clamp(new Vector3(color.X, color.Y, color.Z) * tint.Multiply, Vector3.Zero, Vector3.One), color.W * Math.Clamp(tint.Alpha, 0f, 1f));
        var most = box.W / at.Scale.X - 2f * gap;
        var shown = shortened.TryGetValue(id, out var cut) && cut.Words == words && cut.Most == most ? cut.Shown : words;
        var width = texts.Update(text, at.In(box.Left, box.Top) + new Vector2(gap, 0f), new Vector2(most, box.H / at.Scale.Y), 1f, alignment, shown,
            Math.Clamp(size, 6, 64), font, bold, color, outline ?? new Vector4(0f, 0f, 0f, 1f));
        if (width <= 0f)
            return 0f;
        said[id] = words;
        if (width > most + 1f && shown.Length > 4)
            shortened[id] = (words, most, shown[..Math.Max(3, (int)(shown.Length * most / width) - 2)].TrimEnd('.', ' ') + "...");
        if (text.Picture is { Gone: false, IsVisible: true } picture)
            Darken(picture, tint);
        used.Add("label " + id);
        return width;
    }

    public static string WithoutDigits(string words) => string.Concat(words.Where(c => !char.IsAsciiDigit(c)));

    // ---------- The game's pieces ----------

    // After the game's update (which works out Alpha_2 again) and right before drawing.
    public void HideGamePieces(AtkUnitBase* addon)
    {
        if ((Replaced.Count == 0 && hidden.Count == 0) || !FadingWindows.MayBeDrawn(addon))
            return;
        BagSkin.HideGamePieces(&addon->UldManager, Replaced, hidden, 0);
        hidden.IntersectWith(Replaced); // forget those that no longer exist
    }

    // Everything as the game had it. addon: null if the window is gone.
    public void PutBack(AtkUnitBase* addon)
    {
        Replaced.Clear();
        try
        {
            if (addon != null && hidden.Count > 0)
                BagSkin.HideGamePieces(&addon->UldManager, Replaced, hidden, 0);
        }
        finally
        {
            hidden.Clear();
            Remove();
        }
    }

    private void Remove()
    {
        anchor = 0;
        foreach (var text in labels.Values)
            text.DisposeAll();
        foreach (var plate in plates.Values)
            if (!plate.Piece.Gone)
                plate.Piece.Dispose();
        if (front is { Gone: false })
            front.Dispose();
        if (back is { Gone: false })
            back.Dispose();
        labels.Clear();
        plates.Clear();
        shortened.Clear();
        said.Clear();
        front = back = null;
    }

    // ---------- Helpers ----------

    // The game piece under the mouse is this one, or inside it.
    public static bool IsOver(AtkResNode* node)
    {
        var stage = AtkStage.Instance();
        var under = stage == null || stage->AtkCollisionManager == null ? null : (AtkResNode*)stage->AtkCollisionManager->IntersectingCollisionNode;
        for (var depth = 0; under != null && node != null && depth < 8; depth++, under = under->ParentNode)
            if (under == node)
                return true;
        return false;
    }

    // Shown by the game, with everything around it.
    public static bool IsShown(AtkResNode* node)
    {
        if (node == null)
            return false;
        for (var depth = 0; node != null && depth < 12; depth++, node = node->ParentNode)
            if (!node->IsVisible() || node->Color.A == 0)
                return false;
        return true;
    }

    public static Vector4 ColorOf(AtkTextNode* text) => new Vector4(text->TextColor.R, text->TextColor.G, text->TextColor.B, text->TextColor.A) / 255f;

    // All pieces, for the log: number, type, place, size, visible, alpha.
    public static string PiecesOf(AtkUldManager* manager, int depth = 0)
    {
        var text = "";
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null)
                continue;
            text += $" #{node->NodeId}t{(ushort)node->Type}({node->X},{node->Y} {node->Width}x{node->Height} v{(node->IsVisible() ? 1 : 0)} a{node->Color.A})";
            var part = NodeLab.ComponentOf(node);
            if (part != null && depth < 3)
                text += $" [{PiecesOf(&part->UldManager, depth + 1)} ]";
        }
        return text;
    }
}
