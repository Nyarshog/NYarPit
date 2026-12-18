using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;

namespace SamplePlugin;

// A part of a text in one color. \n = a new line.
public readonly record struct RichRun(string Text, Vector4 Color);

// Where and how a text is drawn, all in screen pixels. Column: 0 left, 1 middle, 2 right. Row: 0 top, 1 middle, 2 bottom.
// Pitch: from one line to the next. FirstLine: height of the first. MostLines: how many the game needs for the same text.
// MostWidth: how wide a line may be; the game lets some stick out of their place.
public readonly record struct RichPlace(int Width, int Height, int Column, int Row, float Pitch, float FirstLine, int MostLines, bool Wrap, int MostWidth);

// Left, Top: from the corner of the text's place to that of the picture. 4 bytes per pixel: blue, green, red, alpha.
public sealed record RichPicture(byte[] Pixels, int Width, int Height, int Left, int Top, int LineCount);

// Texts of several lines and colors in one of our fonts, such as the descriptions in tooltips. Drawn pixel for pixel. Our letters
// are wider than the game's: a text that would need more room than there is gets smaller ones. No game access in this file.
public static class RichPictures
{
    private const float Smallest = 0.72f, Step = 0.04f;
    private const int MostHeight = 2400;

    private readonly record struct Line(int Start, int Length, float Width);

    public static RichPicture Draw(IReadOnlyList<RichRun> runs, FontFamily family, FontStyle style, float em, bool thick, float outlineWidth, Vector4 outline, RichPlace place)
    {
        using var format = new StringFormat(StringFormat.GenericTypographic);
        format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        using var one = new Bitmap(1, 1);
        using var ruler = Graphics.FromImage(one);
        ruler.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias; // the same widths as when drawn

        var text = "";
        var colors = new List<int>(); // run of each letter
        for (var i = 0; i < runs.Count; i++)
        {
            text += runs[i].Text;
            for (var c = 0; c < runs[i].Text.Length; c++)
                colors.Add(i);
        }

        float WidthOf(string s, Font font)
            => s.Length == 0 ? 0f : ruler.MeasureString(s, font, int.MaxValue, format).Width + (thick ? s.Length * font.Size * 0.054f : 0f);

        // As large as fits.
        List<Line> lines;
        for (var part = 1f; ; part -= Step)
        {
            using var font = new Font(family, em * part, style, GraphicsUnit.Pixel);
            lines = Break(text, place, s => WidthOf(s, font));
            var widest = 0f;
            foreach (var line in lines)
                widest = Math.Max(widest, line.Width);
            if ((lines.Count <= place.MostLines && widest <= place.MostWidth + 1f) || part - Step < Smallest)
            {
                em *= part;
                break;
            }
        }
        var thicken = thick ? em * 0.045f : 0f;
        using var used = new Font(family, em, style, GraphicsUnit.Pixel);

        // Capital H: gives the middle of the letters.
        using var capital = new GraphicsPath();
        capital.AddString("H", family, (int)style, em, new PointF(0, 0), format);
        var box = capital.GetBounds();
        var capitalMiddle = box.Top + box.Height / 2f;

        var whole = place.FirstLine + (lines.Count - 1) * place.Pitch;
        var top = place.Row switch { 0 => 0f, 1 => (place.Height - whole) / 2f, _ => place.Height - whole };
        var around = (int)MathF.Ceiling(outlineWidth + thicken) + 2;
        var (left, right) = (0f, 1f);
        var placed = new List<(Line Line, float X, float Y)>();
        for (var i = 0; i < lines.Count; i++)
        {
            var x = place.Column switch { 0 => 0f, 1 => (place.Width - lines[i].Width) / 2f, _ => place.Width - lines[i].Width };
            // Whole pixels: the lines look the same wherever they are.
            placed.Add((lines[i], MathF.Round(x), MathF.Round(top + place.FirstLine / 2f + i * place.Pitch - capitalMiddle)));
            left = Math.Min(left, x);
            right = Math.Max(right, x + lines[i].Width);
        }
        var cornerX = (int)MathF.Floor(left) - around;
        var cornerY = (int)MathF.Floor(Math.Min(0f, top)) - around;
        var width = Math.Clamp((int)MathF.Ceiling(right) + around - cornerX, 1, 4096);
        var height = Math.Clamp((int)MathF.Ceiling(Math.Max(place.Height, top + whole)) + around - cornerY, 1, MostHeight);

        var paths = new GraphicsPath?[runs.Count];
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        try
        {
            foreach (var (line, x, y) in placed)
            {
                for (var from = 0; from < line.Length;)
                {
                    var run = colors[line.Start + from];
                    var to = from + 1;
                    while (to < line.Length && colors[line.Start + to] == run)
                        to++;
                    var path = paths[run] ??= new GraphicsPath(FillMode.Winding);
                    // Thicker letters one by one, with a little more room between them.
                    var step = thick ? 1 : to - from;
                    for (var i = from; i < to; i += step)
                        path.AddString(text.Substring(line.Start + i, step), family, (int)style, em,
                            new PointF(x - cornerX + WidthOf(text.Substring(line.Start, i), used), y - cornerY), format);
                    from = to;
                }
            }

            using var g = Graphics.FromImage(bitmap);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (outline.W > 0f)
            {
                using var pen = new Pen(Argb(outline), 2f * outlineWidth + thicken) { LineJoin = LineJoin.Round };
                foreach (var path in paths)
                    if (path != null)
                        g.DrawPath(pen, path);
            }
            for (var i = 0; i < paths.Length; i++)
            {
                if (paths[i] is not { } path)
                    continue;
                if (thicken > 0f)
                {
                    using var pen = new Pen(Argb(runs[i].Color), thicken) { LineJoin = LineJoin.Round };
                    g.DrawPath(pen, path);
                }
                using var brush = new SolidBrush(Argb(runs[i].Color));
                g.FillPath(brush, path);
            }
        }
        finally
        {
            foreach (var path in paths)
                path?.Dispose();
        }

        var pixels = new byte[width * height * 4];
        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var row = 0; row < height; row++)
                Marshal.Copy(data.Scan0 + row * data.Stride, pixels, row * width * 4, width * 4);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return new RichPicture(pixels, width, height, cornerX, cornerY, lines.Count);
    }

    private static List<Line> Break(string text, RichPlace place, Func<string, float> widthOf)
    {
        var lines = new List<Line>();
        var start = 0;
        while (start <= text.Length)
        {
            var end = text.IndexOf('\n', start);
            if (end < 0)
                end = text.Length;
            while (true)
            {
                var length = end - start;
                var width = widthOf(text.Substring(start, length).TrimEnd(' '));
                // The last space where it still fits. A word that is too long alone stays whole.
                var cut = -1;
                if (place.Wrap && width > place.Width)
                {
                    for (var i = start < end ? text.IndexOf(' ', start + 1) : -1; i >= 0 && i < end; i = text.IndexOf(' ', i + 1))
                    {
                        if (cut >= 0 && widthOf(text[start..i]) > place.Width)
                            break;
                        cut = i;
                    }
                }
                if (cut < 0)
                {
                    lines.Add(new Line(start, length, width));
                    break;
                }
                lines.Add(new Line(start, cut - start, widthOf(text[start..cut])));
                start = cut + 1;
            }
            start = end + 1;
        }
        return lines;
    }

    private static Color Argb(Vector4 c) => Color.FromArgb(Byte(c.W), Byte(c.X), Byte(c.Y), Byte(c.Z));

    private static int Byte(float v) => (int)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);
}
