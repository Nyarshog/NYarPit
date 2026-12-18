using System;

namespace SamplePlugin;

// The line on the moving side of the cooldown swipe: white pictures of a clock hand, from the middle to the border.
// Same number of steps as SwipeSheet. Picture 0 and the last one point up; they go round clockwise.
public static class EdgeSheet
{
    public const int Side = 64;
    private const int Cell = Side + 2; // one extra pixel around, so that neighbors never show
    private const int Columns = 11;
    public const int Width = Columns * Cell;
    public const int Height = (SwipeSheet.Frames + Columns - 1) / Columns * Cell;

    public static (int X, int Y) Place(int frame) => (frame % Columns * Cell + 1, frame / Columns * Cell + 1);

    // thickness: in hotbar units, for a 40 wide icon.
    public static byte[] Draw(int thickness)
    {
        var pixels = new byte[Width * Height * 4];
        Array.Fill(pixels, (byte)255);
        for (var i = 3; i < pixels.Length; i += 4)
            pixels[i] = 0;

        var half = thickness * Side / 40f / 2f;
        for (var frame = 0; frame < SwipeSheet.Frames; frame++)
        {
            var (sin, cos) = MathF.SinCos(frame / (float)(SwipeSheet.Frames - 1) * MathF.Tau);
            var left = frame % Columns * Cell;
            var top = frame / Columns * Cell;
            for (var y = 0; y < Cell; y++)
            {
                for (var x = 0; x < Cell; x++)
                {
                    var dx = x - 0.5f - Side / 2f;
                    var dy = y - 0.5f - Side / 2f;
                    var along = dx * sin - dy * cos;
                    var away = along > 0f ? MathF.Abs(dx * cos + dy * sin) : MathF.Sqrt(dx * dx + dy * dy);
                    pixels[((top + y) * Width + left + x) * 4 + 3] = (byte)(Math.Clamp(half + 0.5f - away, 0f, 1f) * 255f);
                }
            }
        }
        return pixels;
    }
}
