using System;

namespace SamplePlugin;

// A soft glow around a rectangle: white, strongest at the rectangle's edge, fading out over "size" pixels. Nothing inside.
public static class GlowSheet
{
    // 4 bytes per pixel, (width + 2 x size) x (height + 2 x size).
    public static byte[] Draw(int width, int height, int size)
    {
        var fullWidth = width + 2 * size;
        var fullHeight = height + 2 * size;
        var pixels = new byte[fullWidth * fullHeight * 4];
        Array.Fill(pixels, (byte)255);
        for (var y = 0; y < fullHeight; y++)
        {
            for (var x = 0; x < fullWidth; x++)
            {
                // How far outside the rectangle this pixel is.
                var dx = MathF.Max(0f, MathF.Max(size - x, x - (size + width - 1)));
                var dy = MathF.Max(0f, MathF.Max(size - y, y - (size + height - 1)));
                var away = MathF.Sqrt(dx * dx + dy * dy);
                var strength = away <= 0f ? 0f : Math.Clamp(1f - (away - 1f) / size, 0f, 1f);
                pixels[(y * fullWidth + x) * 4 + 3] = (byte)(strength * strength * 255f);
            }
        }
        return pixels;
    }

    // How strong a pulsing glow is now, between 40% and 100%. The same clock for all, so they pulse together.
    // speed: pulses per second x 10, 0 = steady.
    public static float Pulse(int speed)
        => speed <= 0 ? 1f : 0.7f + 0.3f * MathF.Cos(Environment.TickCount64 % 600_000 / 1000f * speed / 10f * MathF.Tau);
}
