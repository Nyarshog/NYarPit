using System;
using System.Numerics;

namespace SamplePlugin;

// Saved in the settings file: never reorder, only add at the end.
public enum JobIconStyle
{
    Sign = 0,       // Job 1: the sign alone, with a thin dark outline
    DarkSquare = 1, // Job 2: a colored sign on a dark square
    ColorSquare = 2 // Job 3: a light sign on a colored square
}

// The sign of one job, lifted from the game's light gearset icon (a dark sign on a light square), and our own icons drawn
// with it for an exact size in pixels. Only calculations: nothing of the game is touched here.
public sealed class JobSigns
{
    private const int Fine = 4; // steps per pixel of the game's icon, in both directions
    private const float SignPart = 0.72f; // of a square
    public const byte BorderShade = 18; // of Ink
    private static readonly Vector3 Ink = new(BorderShade / 255f), Dark = new(41 / 255f), Light = new(236 / 255f);

    private readonly int side;         // of the square around the sign, in steps
    private readonly bool[] sign;
    private readonly float[] distance; // to the sign, in steps

    // pixels: 4 bytes each (blue, green, red, alpha).
    public JobSigns(byte[] pixels, int width, int height) : this(DarkParts(pixels, width, height), width, height)
    {
    }

    // The same for a light sign with nothing around it. Its dark lines stay open.
    public static JobSigns FromLight(byte[] pixels, int width, int height)
    {
        var light = new float[width * height];
        for (var i = 0; i < light.Length; i++)
            light[i] = Math.Clamp((Brightness(pixels, i) - 0.1f) / 0.36f, 0f, 1f);
        return new JobSigns(light, width, height);
    }

    private static float[] DarkParts(byte[] pixels, int width, int height)
    {
        // How much darker than the square at that height: the square gets darker downwards.
        var dark = new float[width * height];
        int near = width / 16, far = width - 1 - width / 16;
        for (var y = 0; y < height; y++)
        {
            var ground = MathF.Max(Brightness(pixels, y * width + near), Brightness(pixels, y * width + far));
            for (var x = near; x <= far && ground > 0.1f && y >= height / 16 && y < height - height / 16; x++)
                dark[y * width + x] = Math.Clamp((ground - Brightness(pixels, y * width + x)) / MathF.Max(ground - 0.2f, 0.1f), 0f, 1f);
        }
        return dark;
    }

    // dark: how much of each pixel is sign, 0 to 1.
    private JobSigns(float[] dark, int width, int height)
    {
        int w = width * Fine, h = height * Fine;
        var large = new bool[w * h];
        int left = w, top = h, right = -1, bottom = -1;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (Smooth(dark, width, height, (x + 0.5f) / Fine - 0.5f, (y + 0.5f) / Fine - 0.5f) < 0.5f)
                    continue;
                large[y * w + x] = true;
                (left, right) = (Math.Min(left, x), Math.Max(right, x));
                (top, bottom) = (Math.Min(top, y), Math.Max(bottom, y));
            }
        }
        if (right < 0)
        {
            side = 1;
            sign = new bool[1];
            distance = [float.MaxValue];
            return;
        }

        // A square around it, with room for the outline.
        var longest = Math.Max(right - left, bottom - top) + 1;
        side = longest + longest / 5;
        int fromX = (left + right + 1 - side) / 2, fromY = (top + bottom + 1 - side) / 2;
        sign = new bool[side * side];
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
                if (x + fromX is var u && y + fromY is var v && u >= 0 && v >= 0 && u < w && v < h)
                    sign[y * side + x] = large[v * w + u];
        Longest = longest;
        distance = Distances(sign, side);
    }

    private int Longest { get; } = 1;

    // 4 bytes per pixel: red, green, blue, alpha.
    public byte[] Draw(JobIconStyle style, int width, int height, int border, Vector4 color)
    {
        var result = new byte[width * height * 4];
        var small = Math.Min(width, height);
        var line = style == JobIconStyle.Sign ? MathF.Max(1f, small / 32f) : 0f;
        var size = style == JobIconStyle.Sign ? small - 2f * line : small * SignPart;
        var step = Longest / MathF.Max(size, 1f); // steps per pixel
        var tint = new Vector3(color.X, color.Y, color.Z);
        // Only on nearly white colors: all the role colors get a light sign (owner, 2026-12-16).
        var bright = Vector3.Dot(tint, new Vector3(0.299f, 0.587f, 0.114f)) > 0.8f;
        var front = style == JobIconStyle.ColorSquare ? bright ? Ink : Light : tint;
        var back = style == JobIconStyle.ColorSquare ? tint : Dark;
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var (inside, around) = Amount((x - width / 2f) * step + side / 2f, (y - height / 2f) * step + side / 2f, step, line * step);
                Vector3 mixed;
                var alpha = 1f;
                if (style == JobIconStyle.Sign)
                {
                    alpha = around;
                    mixed = around <= 0f ? Vector3.Zero : Vector3.Lerp(Ink, front, inside / around);
                }
                else
                {
                    var edge = x < border || y < border || x >= width - border || y >= height - border;
                    mixed = edge ? Ink : Vector3.Lerp(back, front, inside);
                }
                var at = (y * width + x) * 4;
                result[at] = Byte(mixed.X);
                result[at + 1] = Byte(mixed.Y);
                result[at + 2] = Byte(mixed.Z);
                result[at + 3] = Byte(alpha * Math.Clamp(color.W, 0f, 1f));
            }
        }
        return result;
    }

    // How much of a pixel is sign, and how much is sign or outline.
    private (float Inside, float Around) Amount(float x, float y, float step, float line)
    {
        const int least = 4;
        var samples = Math.Max(least, (int)MathF.Ceiling(step));
        int inside = 0, around = 0;
        for (var j = 0; j < samples; j++)
        {
            for (var i = 0; i < samples; i++)
            {
                var u = (int)MathF.Floor(x + (i + 0.5f) / samples * step);
                var v = (int)MathF.Floor(y + (j + 0.5f) / samples * step);
                if (u < 0 || v < 0 || u >= side || v >= side)
                    continue;
                var at = v * side + u;
                if (sign[at])
                    inside++;
                if (distance[at] <= line)
                    around++;
            }
        }
        return (inside / (float)(samples * samples), Math.Max(inside, around) / (float)(samples * samples));
    }

    private static float Brightness(byte[] pixels, int index)
        => (pixels[index * 4] * 0.114f + pixels[index * 4 + 1] * 0.587f + pixels[index * 4 + 2] * 0.299f) * pixels[index * 4 + 3] / (255f * 255f);

    // Between the pixels, without steps (Catmull-Rom).
    private static float Smooth(float[] values, int width, int height, float x, float y)
    {
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0, sum = 0f;
        for (var j = -1; j <= 2; j++)
        {
            var row = 0f;
            var line = Math.Clamp(y0 + j, 0, height - 1) * width;
            for (var i = -1; i <= 2; i++)
                row += values[line + Math.Clamp(x0 + i, 0, width - 1)] * Weight(i - fx);
            sum += row * Weight(j - fy);
        }
        return sum;
    }

    private static float Weight(float t)
    {
        t = MathF.Abs(t);
        return t < 1f ? 1.5f * t * t * t - 2.5f * t * t + 1f : t < 2f ? -0.5f * t * t * t + 2.5f * t * t - 4f * t + 2f : 0f;
    }

    // Close enough for a thin line: straight steps count 1, diagonal ones the square root of 2.
    private static float[] Distances(bool[] inside, int side)
    {
        const float diagonal = 1.41421356f;
        var d = new float[side * side];
        for (var i = 0; i < d.Length; i++)
            d[i] = inside[i] ? 0f : 1e6f;
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
                Nearer(x, y, -1);
        for (var y = side - 1; y >= 0; y--)
            for (var x = side - 1; x >= 0; x--)
                Nearer(x, y, 1);
        return d;

        void Nearer(int x, int y, int way)
        {
            var at = y * side + x;
            Try(x + way, y, 1f);
            Try(x, y + way, 1f);
            Try(x + way, y + way, diagonal);
            Try(x - way, y + way, diagonal);

            void Try(int u, int v, float cost)
            {
                if (u >= 0 && v >= 0 && u < side && v < side)
                    d[at] = MathF.Min(d[at], d[v * side + u] + cost);
            }
        }
    }

    private static byte Byte(float value) => (byte)MathF.Round(255f * Math.Clamp(value, 0f, 1f));
}
