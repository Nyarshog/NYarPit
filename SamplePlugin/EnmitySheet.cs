using System;

namespace SamplePlugin;

// The enmity sign of the enemy list: a white square with a black border and, if wanted, round corners. The white part takes
// the color of the enmity (Multiply), the border stays black.
public static class EnmitySheet
{
    public const int Detail = 2; // pixels per unit, for smooth corners

    // 4 bytes per pixel, size x Detail on each side. rounding: 0 = square, 100 = a circle.
    public static byte[] Draw(int size, int border, int rounding)
    {
        var side = size * Detail;
        var half = side / 2f;
        var line = Math.Clamp(border, 0, size / 2) * Detail;
        var radius = half * Math.Clamp(rounding, 0, 100) / 100f;
        var pixels = new byte[side * side * 4];
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                // How far inside the edge this pixel is (below 0 = outside).
                var dx = MathF.Abs(x + 0.5f - half) - (half - radius);
                var dy = MathF.Abs(y + 0.5f - half) - (half - radius);
                var outside = MathF.Sqrt(MathF.Max(0f, dx) * MathF.Max(0f, dx) + MathF.Max(0f, dy) * MathF.Max(0f, dy));
                var inside = radius - (outside + MathF.Min(0f, MathF.Max(dx, dy)));
                var at = (y * side + x) * 4;
                pixels[at] = pixels[at + 1] = pixels[at + 2] = (byte)(255f * Math.Clamp(inside - line + 0.5f, 0f, 1f));
                pixels[at + 3] = (byte)(255f * Math.Clamp(inside + 0.5f, 0f, 1f));
            }
        }
        return pixels;
    }
}
