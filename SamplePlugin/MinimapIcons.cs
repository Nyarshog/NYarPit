using System;
using System.Numerics;

namespace SamplePlugin;

public enum MinimapButton { ZoomIn, ZoomOut, Cog, Close }

// Our own pictures for the minimap's buttons and sun, drawn for the exact size in screen pixels.
// 4 bytes per pixel: red, green, blue, alpha.
public static class MinimapIcons
{
    private const int Fine = 4; // samples per pixel, in both directions

    // A small plate with a border, and the sign on it.
    public static byte[] DrawButton(MinimapButton button, int side, int border, int rounding, Vector4 sign, Vector4 back, Vector4 line)
    {
        var pixels = new byte[side * side * 4];
        var radius = MathF.Round(side / 2f * Math.Clamp(rounding, 0, 100) / 100f);
        var inside = side - 2 * border;
        // As even or odd as the plate, so the sign is exactly in the middle and its edges are sharp.
        var thick = Fit(side * 0.12f, side);
        var length = Fit(side * 0.52f, side);
        for (var v = 0; v < side; v++)
        {
            for (var u = 0; u < side; u++)
            {
                var point = new Vector2(u + 0.5f, v + 0.5f);
                var outer = Cover(Distance(point, side, radius));
                var inner = inside > 0 ? Cover(Distance(point - new Vector2(border), inside, MathF.Max(radius - border, 0f))) : 0f;
                var from = point - new Vector2(side / 2f);
                var amount = button == MinimapButton.Close ? Cross(from, side * 0.22f, MathF.Max(1.6f, side * 0.11f)) : button == MinimapButton.Cog ? Cog(from, side * 0.36f)
                    : Bar(from, length, thick) || (button == MinimapButton.ZoomIn && Bar(from, thick, length)) ? 1f : 0f;

                var mixed = Over(Over(Over(Vector4.Zero, back, inner), line, outer - inner), sign, amount);
                Write(pixels, (v * side + u) * 4, mixed);
            }
        }
        return pixels;
    }

    // A round sun with eight short rays and a thin outline.
    public static byte[] DrawSun(int side, Vector4 color, Vector4 outline)
    {
        var pixels = new byte[side * side * 4];
        var line = MathF.Max(1f, side * 0.045f);
        var radius = side / 2f - line - 0.5f;
        for (var v = 0; v < side; v++)
        {
            for (var u = 0; u < side; u++)
            {
                var point = new Vector2(u + 0.5f - side / 2f, v + 0.5f - side / 2f);
                var distance = point.Length() - radius * 0.52f;
                for (var i = 0; i < 8; i++)
                {
                    var (sin, cos) = MathF.SinCos(i * MathF.PI / 4f);
                    var direction = new Vector2(cos, sin);
                    var along = Math.Clamp(Vector2.Dot(point, direction), radius * 0.76f, radius * 0.91f);
                    distance = MathF.Min(distance, (point - direction * along).Length() - radius * 0.09f);
                }
                Write(pixels, (v * side + u) * 4, Over(Over(Vector4.Zero, outline, Cover(distance - line)), color, Cover(distance)));
            }
        }
        return pixels;
    }

    private static int Fit(float wanted, int side)
    {
        var whole = Math.Max(1, (int)MathF.Round(wanted));
        return whole % 2 == side % 2 ? whole : whole + 1;
    }

    private static bool Bar(Vector2 from, int width, int height) => MathF.Abs(from.X) < width / 2f && MathF.Abs(from.Y) < height / 2f;

    // Two diagonal strokes. reach: from the middle to the ends, to the side and up.
    private static float Cross(Vector2 from, float reach, float thick)
    {
        var point = Vector2.Abs(from); // the same in all four quarters
        var along = Math.Clamp((point.X + point.Y) / 2f, 0f, reach);
        return Cover((point - new Vector2(along)).Length() - thick / 2f);
    }

    // How much of this pixel is cog.
    private static float Cog(Vector2 middle, float radius)
    {
        const int teeth = 8;
        var count = 0;
        for (var y = 0; y < Fine; y++)
        {
            for (var x = 0; x < Fine; x++)
            {
                var point = middle + new Vector2((x + 0.5f) / Fine - 0.5f, (y + 0.5f) / Fine - 0.5f);
                var length = point.Length() / radius;
                if (length is < 0.34f or > 1f)
                    continue;
                // From the middle of the nearest tooth.
                var turn = MathF.Atan2(point.Y, point.X) / MathF.Tau * teeth;
                var aside = MathF.Abs(MathF.Sin((turn - MathF.Round(turn)) * MathF.Tau / teeth)) * length;
                if (length < 0.74f || aside < 0.17f)
                    count++;
            }
        }
        return count / (float)(Fine * Fine);
    }

    // Colors here are multiplied with their alpha.
    private static Vector4 Over(Vector4 below, Vector4 color, float amount)
    {
        var alpha = Math.Clamp(color.W, 0f, 1f) * Math.Clamp(amount, 0f, 1f);
        return below * (1f - alpha) + new Vector4(color.X, color.Y, color.Z, 1f) * alpha;
    }

    private static void Write(byte[] pixels, int at, Vector4 mixed)
    {
        if (mixed.W <= 0f)
            return;
        pixels[at] = Byte(mixed.X / mixed.W);
        pixels[at + 1] = Byte(mixed.Y / mixed.W);
        pixels[at + 2] = Byte(mixed.Z / mixed.W);
        pixels[at + 3] = Byte(mixed.W);
    }

    private static byte Byte(float value) => (byte)MathF.Round(255f * Math.Clamp(value, 0f, 1f));

    // To the edge of a rounded square, below 0 = inside.
    private static float Distance(Vector2 point, float side, float radius)
    {
        var q = Vector2.Abs(point - new Vector2(side / 2f)) - new Vector2(side / 2f - radius);
        return Vector2.Max(q, Vector2.Zero).Length() + MathF.Min(MathF.Max(q.X, q.Y), 0f) - radius;
    }

    private static float Cover(float distance) => Math.Clamp(0.5f - distance, 0f, 1f);
}
