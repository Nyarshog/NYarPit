using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

namespace SamplePlugin;

// The plugin's own icon: a pit with tentacles coming out of it. Only its sign is drawn here; JobSigns puts it on a square and
// makes it sharp for any size, the same way as our job icons. Only calculations.
public static class PluginIcon
{
    private const float Grid = 130f; // the sign is about 100 wide, around 65,65
    private const int Side = 320; // JobSigns works four times finer than this

    // A tentacle: where it starts, its direction there (degrees, 90 = up), its length, how thick it is at the start and the end,
    // and how much it turns at the start, halfway and at the end (degrees per unit of the grid, positive = to the left).
    private readonly record struct Tentacle(float X, float Y, float Angle, float Length, float Thick, float Thin, float Turn0, float Turn1, float Turn2);

    // From back to front. The last one creeps over the edge.
    private static readonly Tentacle[] Tentacles =
    [
        new(60, 84, 112, 112, 17f, 3.4f, -1.6f, 0.6f, 9.5f),
        new(86, 90, 74, 92, 15f, 3.2f, 1.6f, -1.5f, -11f),
    ];
    private static readonly Tentacle Creeping = new(54, 99, 128, 80, 15f, 3.2f, -0.2f, 4.6f, -11f), Short = new(84, 99, 44, 60, 13f, 3f, 1.6f, -2.6f, -13f);

    private static readonly Lazy<JobSigns> sign = new(() => JobSigns.FromLight(DrawSign(false), Side, Side));
    private static readonly Lazy<JobSigns> smallSign = new(() => JobSigns.FromLight(DrawSign(true), Side, Side));
    private const int SmallUpTo = 50;

    // 4 bytes per pixel: red, green, blue, alpha. The first call takes a moment. Small ones have fewer details.
    public static byte[] Draw(JobIconStyle style, int side, int border, Vector4 color)
        => (side <= SmallUpTo ? smallSign : sign).Value.Draw(style, side, side, border, color);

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

            foreach (var tentacle in Tentacles)
                DrawTentacle(g, tentacle, small);
            DrawNearRim(g, small);
            DrawTentacle(g, Short, small);
            DrawTentacle(g, Creeping, small);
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

    // Broken stones around the hole, no two alike. Angles: 0 = right, 90 = toward you.
    private static void DrawNearRim(Graphics g, bool small)
    {
        // Nothing of what is in the hole shows below the near edge.
        using (var below = new GraphicsPath())
        {
            below.AddArc(PitX - 37f, PitY - 19f, 74f, 38f, 0f, 180f);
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
        const float x = 67f, y = 97f;
        float wide = small ? 20f : 17f, high = small ? 10f : 8.5f, slit = small ? 7.5f : 5.2f;
        using var lids = new GraphicsPath();
        lids.AddBezier(x - wide, y, x - wide * 0.45f, y - high * 1.35f, x + wide * 0.45f, y - high * 1.35f, x + wide, y);
        lids.AddBezier(x + wide, y, x + wide * 0.45f, y + high * 1.35f, x - wide * 0.45f, y + high * 1.35f, x - wide, y);
        using var dark = new Pen(Color.Black, small ? 11f : 6f);
        g.DrawPath(dark, lids);
        g.FillPath(Brushes.White, lids);
        g.FillEllipse(Brushes.Black, x - slit / 2f, y - high * 0.85f, slit, high * 1.7f);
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
        if (small)
            return;

        // Suckers along the side it curls to.
        var side = MathF.Sign(t.Turn2);
        var next = 0.16f * t.Length;
        for (var i = 0; i <= steps * 0.62f; i++)
        {
            if (i * t.Length / steps < next)
                continue;
            var (p, a, width) = points[i];
            var (sin, cos) = MathF.SinCos((a + 90f * side) * MathF.PI / 180f);
            var size = width * 0.4f;
            Dot(g, Brushes.Black, p + new Vector2(cos, -sin) * width * 0.2f, size);
            next += size * 2.1f + 0.8f;
        }
    }

    private static void Dot(Graphics g, Brush brush, Vector2 middle, float size)
        => g.FillEllipse(brush, middle.X - size / 2f, middle.Y - size / 2f, size, size);
}
