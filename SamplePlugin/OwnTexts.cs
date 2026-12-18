using System;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;

namespace SamplePlugin;

// Making and placing our own pieces. Shared by nameplates and hotbar bars.
public static class OwnPieces
{
    public static void Look(OwnPiece piece, Vector2 position, Vector2 size, float k, Vector4 color)
    {
        if (piece.Position != position)
            piece.Position = position;
        if (piece.Size != size)
            piece.Size = size;
        if (piece.Scale != new Vector2(k, k))
            piece.Scale = new Vector2(k, k);
        piece.MultiplyColor = Vector3.Zero;
        piece.AddColor = new Vector3(color.X, color.Y, color.Z);
        piece.Alpha = Math.Clamp(color.W, 0f, 1f);
    }

    // A picture drawn for exactly w x h screen pixels. size: the same in the units around it. The game keeps a piece's width and
    // height as whole numbers, so size itself would be cut off at a scale such as 80% (42.5 became 42: right and bottom edges
    // not sharp). Hence the size in pixels, and a scale that makes up for the one around it.
    public static void Fit(OwnPiece piece, Vector2 position, Vector2 size, int w, int h)
    {
        if (piece.Position != position)
            piece.Position = position;
        var pixels = new Vector2(Math.Max(1, w), Math.Max(1, h));
        if (piece.Size != pixels)
            piece.Size = pixels;
        if (piece.Scale != size / pixels)
            piece.Scale = size / pixels;
    }

    public static OwnText NewText()
        => new() { IsVisible = false, TextFlags = TextFlags.Edge };

    public static OwnPiece NewPiece()
    {
        // A fresh texture per piece: the node takes it over and frees it with itself.
        var pixels = new byte[4 * 4 * 4];
        Array.Fill(pixels, (byte)255);
        var white = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(4, 4), pixels, "N'yar'pit white");

        var node = new OwnPiece { Size = new Vector2(4, 4) };
        node.WrapMode = WrapMode.Stretch;
        node.LoadTexture(white);
        node.TextureSize = new Vector2(4, 4);
        node.TextureCoordinates = Vector2.Zero;
        return node;
    }

    // The color the game adds to everything inside parent: the saddlebag and retainer windows are tinted a bit blue.
    public static unsafe Vector3 TintAround(AtkResNode* parent)
    {
        var tint = Vector3.Zero;
        for (var depth = 0; parent != null && depth < 8; depth++, parent = parent->ParentNode)
            tint += new Vector3(parent->AddRed, parent->AddGreen, parent->AddBlue);
        return tint;
    }

    // Takes that away again, so our piece shows the color of the settings. After its own colors are set.
    public static unsafe void WithoutTint(OwnPiece piece, Vector3 tint)
    {
        if (tint == Vector3.Zero)
            return;
        var node = (AtkResNode*)piece.Node;
        node->AddRed = (short)(node->AddRed - tint.X);
        node->AddGreen = (short)(node->AddGreen - tint.Y);
        node->AddBlue = (short)(node->AddBlue - tint.Z);
    }
}

// Fills our own text pieces, in the game's font or one of ours. Only ever changes OUR pieces.
public sealed unsafe class OwnTexts : IDisposable
{
    private readonly FontPictures fontPictures = new(System.IO.Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName ?? "", "Fonts"));
    private int picturesLeft;
    private long timeLeft;

    public bool IsFontInstalled(NameplateFont font) => FontPictures.FileName(font, false) == "" || fontPictures.IsInstalled(font);

    // Every frame: how many new texts in our fonts may be drawn.
    // milliseconds: more than that number as long as they took less time than this together (windows full of texts).
    public void NewFrame(int newPictures, int milliseconds = 0)
    {
        picturesLeft = newPictures;
        timeLeft = milliseconds * Stopwatch.Frequency / 1000;
    }

    public void Dispose() => fontPictures.Dispose();

    // Returns the text's drawn width (before our size correction k).
    // One of our fonts: a picture of the text (FontPictures). Axis, the game's font: the game's own text piece.
    public float Update(OwnText node, Vector2 position, Vector2 size, float k, AlignmentType alignment, string text, int textSize, NameplateFont font, bool bold, Vector4 color, Vector4 outline)
    {
        if (font != NameplateFont.Axis)
        {
            // The game's title marks are not in our fonts: the similar FC tag marks are.
            var ours = text.Replace('《', '«').Replace('》', '»');
            if (ours != "" && fontPictures.CanShow(font, ours))
                return ShowPicture(node, position, size, k, alignment, new PictureLook(ours, font, Math.Clamp(textSize, 6, 64), bold, color, outline));
        }

        node.HidePicture();
        node.Waited = 0;
        return SetText(node, position, size, k, alignment, text, textSize, TextFlags.Edge, color, outline);
    }

    private float ShowPicture(OwnText node, Vector2 position, Vector2 size, float k, AlignmentType alignment, PictureLook look)
    {
        if (!node.Gone)
            node.IsVisible = false;

        if (node.Picture == null || node.PictureLook != look)
        {
            // Drawing a new text takes 0.5 to 0.9 ms, so only a few per frame; texts seen before are kept and cost nothing.
            if (!fontPictures.TryGetKept(look.Text, look.Font, look.Size, look.Bold, look.Color, look.Outline, out var drawn) && (picturesLeft > 0 || timeLeft > 0))
            {
                picturesLeft--;
                var started = Stopwatch.GetTimestamp();
                drawn = fontPictures.Draw(look.Text, look.Font, look.Size, look.Bold, look.Color, look.Outline);
                timeLeft -= Stopwatch.GetTimestamp() - started;
            }

            if (drawn != null)
            {
                // A fresh texture each time: the piece takes it over, and frees the one it had.
                var texture = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(drawn.PixelWidth, drawn.PixelHeight), drawn.Pixels, "N'yar'pit text");
                if (node.Picture == null)
                {
                    node.Picture = new OwnPiece { WrapMode = WrapMode.Stretch, TextureCoordinates = Vector2.Zero };
                    node.Picture.LoadTexture(texture);
                    node.Picture.AttachNode((AtkResNode*)node.Node, NodePosition.AfterAllSiblings);
                }
                else
                {
                    node.Picture.LoadTexture(texture);
                }
                node.Picture.TextureSize = new Vector2(drawn.PixelWidth, drawn.PixelHeight);
                node.Picture.Size = drawn.Size;
                node.Drawn = drawn;
                node.PictureLook = look;
            }
            else if (node.Picture == null || node.Drawn == null || (node.PictureLook.Text != look.Text && !node.KeepsOld))
            {
                // Its turn comes in one of the next frames. Never show another character's text meanwhile.
                node.HidePicture();
                node.Waited++;
                return 0f;
            }
        }
        node.Waited = 0;

        var picture = node.Drawn!;
        var fix = node.Unstretch;
        var left = alignment switch
        {
            AlignmentType.Right => size.X - picture.TextWidth * fix.X,
            AlignmentType.Center => (size.X - picture.TextWidth * fix.X) / 2f,
            _ => 0f,
        };
        var place = position + new Vector2(left - picture.Margin * fix.X, size.Y / 2f - picture.MiddleY * fix.Y) * k;
        if (node.Picture!.Position != place)
            node.Picture.Position = place;
        if (node.Picture.Scale != fix * k)
            node.Picture.Scale = fix * k;
        node.Picture.IsVisible = true;
        return picture.TextWidth;
    }

    // The game's own font (Axis). No bold: the game ignores its own Bold flag here.
    private static float SetText(OwnText node, Vector2 position, Vector2 size, float k, AlignmentType alignment, string text, int textSize, TextFlags flags, Vector4 color, Vector4 outline)
    {
        var fix = node.Unstretch;
        var side = alignment switch { AlignmentType.Right => 1f, AlignmentType.Center => 0.5f, _ => 0f };
        position += size * (Vector2.One - fix) * new Vector2(side, 0.5f) * k;
        if (node.Position != position)
            node.Position = position;
        if (node.Size != size)
            node.Size = size;
        if (node.Scale != fix * k)
            node.Scale = fix * k;
        if (node.AlignmentType != alignment)
            node.AlignmentType = alignment;
        node.TextColor = color;
        node.TextOutlineColor = outline;

        var fontSize = (uint)Math.Clamp(textSize, 6, 64);
        var changed = node.FontSize != fontSize;
        if (changed)
            node.FontSize = fontSize;
        if (node.TextFlags != flags)
        {
            node.TextFlags = flags;
            changed = true;
        }
        if (node.Shown != text)
        {
            node.String = new Lumina.Text.SeStringBuilder().Append(text).ToReadOnlySeString();
            node.Shown = text;
            changed = true;
        }
        // Measuring asks the game, so only when the text or its size changed.
        if (changed)
            node.ShownWidth = node.GetTextDrawSize(false).X;
        node.IsVisible = true;
        return node.ShownWidth;
    }

}
