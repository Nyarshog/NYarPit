using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

namespace SamplePlugin;

// The plugin's own icon: a pit with an eye in it and two tentacles coming out. Only its sign is drawn here; JobSigns puts it on a square and
// makes it sharp for any size, the same way as our job icons. Only calculations.
public static class PluginIcon
{
    private const float Grid = 130f; // the sign is about 100 wide, around 65,65
    private const int Side = 320; // JobSigns works four times finer than this

    // A tentacle: where it starts, its direction there (degrees, 90 = up), its length, how thick it is at the start and the end,
    // and how much it turns at the start, halfway and at the end (degrees per unit of the grid, positive = to the left).
    private readonly record struct Tentacle(float X, float Y, float Angle, float Length, float Thick, float Thin, float Turn0, float Turn1, float Turn2);

    // From back to front.
    private static readonly Tentacle[] Tentacles =
    [
        new(67.5f, 92, 88, 116, 15f, 4f, -0.1f, 0.35f, -13f),
        new(50, 99, 122, 122, 25f, 4.5f, -2.2f, 0.9f, 9.2f),
        new(82, 99, 56, 98, 23f, 4.5f, 2.6f, -1.6f, -11f),
    ];

    private static readonly Lazy<JobSigns> sign = new(() => JobSigns.FromLight(DrawSign(false), Side, Side));
    private static readonly Lazy<JobSigns> smallSign = new(() => JobSigns.FromLight(DrawSign(true), Side, Side));
    private const int SmallUpTo = 50;

    // rounding: of the square's corners, 100 = a circle. 4 bytes per pixel: red, green, blue, alpha. The first call takes a moment.
    // Small ones have fewer details.
    public static byte[] Draw(JobIconStyle style, int side, int border, int rounding, Vector4 color)
    {
        var pixels = (side <= SmallUpTo ? smallSign : sign).Value.Draw(style, side, side, rounding > 0 ? 0 : border, color);
        if (style == JobIconStyle.Sign || rounding <= 0)
            return pixels;
        var radius = side / 2f * Math.Min(rounding, 100) / 100f;
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                // How far inside the rounded square the middle of this pixel is.
                var from = Vector2.Abs(new Vector2(x + 0.5f - side / 2f, y + 0.5f - side / 2f)) - new Vector2(side / 2f - radius);
                var inside = radius - Vector2.Max(from, Vector2.Zero).Length() - MathF.Min(MathF.Max(from.X, from.Y), 0f);
                var line = border <= 0 ? 0f : 1f - Math.Clamp(inside - border + 0.5f, 0f, 1f);
                var at = (y * side + x) * 4;
                for (var i = 0; i < 3; i++)
                    pixels[at + i] = (byte)MathF.Round(pixels[at + i] + (JobSigns.BorderShade - pixels[at + i]) * line);
                pixels[at + 3] = (byte)MathF.Round(pixels[at + 3] * Math.Clamp(inside + 0.5f, 0f, 1f));
            }
        }
        return pixels;
    }

    // No rounding, any width and height (hotbar buttons).
    public static byte[] DrawBox(JobIconStyle style, int width, int height, int border, Vector4 color)
        => (Math.Max(width, height) <= SmallUpTo ? smallSign : sign).Value.Draw(style, width, height, border, color);

    // White on black. 4 bytes per pixel: blue, green, red, alpha.
    private static byte[] DrawSign(bool small)
    {
        using var picture = new Bitmap(Side, Side, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.ScaleTransform(Side / Grid, Side / Grid);

            DrawFarRim(g, small);
            foreach (var tentacle in Tentacles)
                DrawTentacle(g, tentacle, small);
            DrawNearRim(g, small);
            DrawEye(g, small);
        }

        var pixels = new byte[Side * Side * 4];
        var data = picture.LockBits(new Rectangle(0, 0, Side, Side), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        for (var y = 0; y < Side; y++)
            Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * Side * 4, Side * 4);
        picture.UnlockBits(data);
        return pixels;
    }

    private const float PitX = 65f, PitY = 93f;

    // The pit closes a bit further around, behind the tentacles.
    private static void DrawFarRim(Graphics g, bool small)
    {
        Stone(g, small ? 180f : 193.5f, 222f, 0.98f);
        Stone(g, 318f, small ? 360f : 346.5f, 0.98f);
    }

    // Broken stones around the hole, no two alike. Angles: 0 = right, 90 = toward you.
    private static void DrawNearRim(Graphics g, bool small)
    {
        // Nothing of what is in the hole shows below the near edge.
        using (var below = new GraphicsPath())
        {
            below.AddArc(PitX - 33.5f, PitY - 15.5f, 67f, 31f, 0f, 180f);
            below.AddLine(0f, PitY, 0f, Grid);
            below.AddLine(Grid, Grid, Grid, PitY);
            below.CloseFigure();
            g.FillPath(Brushes.Black, below);
        }
        if (small)
        {
            Stone(g, -6f, 186f, 1.02f);
            return;
        }
        float[] edges = [-8, 31, 57, 88, 118, 148, 188];
        float[] outside = [1.02f, 0.96f, 1.05f, 0.98f, 1.04f, 0.97f];
        for (var i = 0; i < outside.Length; i++)
            Stone(g, edges[i] + 2.6f, edges[i + 1] - 2.6f, outside[i]);
    }

    private static void Stone(Graphics g, float first, float last, float outside)
    {
        const int steps = 24;
        var stone = new List<PointF>();
        for (var step = 0; step <= steps; step++)
            stone.Add(On(first + (last - first) * step / steps, 49f * outside, 29f * outside));
        for (var step = steps; step >= 0; step--)
            stone.Add(On(first + (last - first) * step / steps, 36.5f, 18.5f));
        g.FillPolygon(Brushes.White, stone.ToArray());

        static PointF On(float angle, float x, float y)
        {
            var (sin, cos) = MathF.SinCos(angle * MathF.PI / 180f);
            return new PointF(PitX + cos * x, PitY + sin * y);
        }
    }

    // Something looks up from the dark.
    private static void DrawEye(Graphics g, bool small)
    {
        const float x = 65f, y = 95f;
        float wide = small ? 24f : 22f, high = small ? 12f : 11f, slit = small ? 8f : 6.5f;
        using var lids = new GraphicsPath();
        lids.AddBezier(x - wide, y, x - wide * 0.45f, y - high * 1.35f, x + wide * 0.45f, y - high * 1.35f, x + wide, y);
        lids.AddBezier(x + wide, y, x + wide * 0.45f, y + high * 1.35f, x - wide * 0.45f, y + high * 1.35f, x - wide, y);
        lids.CloseFigure(); // or the dark edge stays open at the left corner
        using var dark = new Pen(Color.Black, small ? 11f : 6f) { LineJoin = LineJoin.Round };
        g.DrawPath(dark, lids);
        g.FillPath(Brushes.White, lids);
        g.FillEllipse(Brushes.Black, x - slit / 2f, y - high * 0.85f, slit, high * 1.7f);
    }

    // Only the eye, as large as fits, on nothing. 4 bytes per pixel: red, green, blue, alpha.
    public static byte[] DrawEyeAlone(int width, int height, Vector4 color)
    {
        const int finer = 4;
        using var picture = new Bitmap(width * finer, height * finer, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(picture))
        {
            g.Clear(Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            float x = width * finer / 2f, y = height * finer / 2f;
            float wide = x - finer * 0.5f, high = Math.Min(y - finer * 0.5f, wide * 0.6f); // the lids come to about high at the middle
            using var lids = new GraphicsPath();
            lids.AddBezier(x - wide, y, x - wide * 0.45f, y - high * 1.35f, x + wide * 0.45f, y - high * 1.35f, x + wide, y);
            lids.AddBezier(x + wide, y, x + wide * 0.45f, y + high * 1.35f, x - wide * 0.45f, y + high * 1.35f, x - wide, y);
            lids.CloseFigure();
            g.FillPath(Brushes.White, lids);
            var slit = wide * 0.34f;
            g.FillEllipse(Brushes.Black, x - slit / 2f, y - high * 0.85f, slit, high * 1.7f);
        }
        var pixels = new byte[width * height * 4];
        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                var light = 0;
                for (var i = 0; i < finer * finer; i++)
                    light += picture.GetPixel(column * finer + i % finer, row * finer + i / finer).R;
                var at = (row * width + column) * 4;
                (pixels[at], pixels[at + 1], pixels[at + 2]) = ((byte)(color.X * 255f), (byte)(color.Y * 255f), (byte)(color.Z * 255f));
                pixels[at + 3] = (byte)(color.W * light / (finer * finer));
            }
        }
        return pixels;
    }

    private static void DrawTentacle(Graphics g, Tentacle t, bool small)
    {
        const int steps = 400;
        var points = new (Vector2 At, float Angle, float Width)[steps + 1];
        var at = new Vector2(t.X, t.Y);
        var angle = t.Angle;
        for (var i = 0; i <= steps; i++)
        {
            var part = i / (float)steps;
            points[i] = (at, angle, t.Thick + (t.Thin - t.Thick) * MathF.Pow(part, 0.85f));
            var turn = part < 0.5f ? t.Turn0 + (t.Turn1 - t.Turn0) * part * 2f : t.Turn1 + (t.Turn2 - t.Turn1) * (part - 0.5f) * 2f;
            angle += turn * t.Length / steps;
            var (sin, cos) = MathF.SinCos(angle * MathF.PI / 180f);
            at += new Vector2(cos, -sin) * t.Length / steps;
        }

        // A dark edge first, so that it stands out from what is behind it.
        foreach (var (p, _, width) in points)
            Dot(g, Brushes.Black, p, width + (small ? 11f : 5f));
        foreach (var (p, _, width) in points)
            Dot(g, Brushes.White, p, width + (small ? 2.5f : 0f));
    }

    private static void Dot(Graphics g, Brush brush, Vector2 middle, float size)
        => g.FillEllipse(brush, middle.X - size / 2f, middle.Y - size / 2f, size, size);
}
