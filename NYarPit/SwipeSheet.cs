using System;

namespace SamplePlugin;

// The duration swipe over a debuff icon: white squares covered like a clock, colored by the piece that
// shows them. Picture 0 = nothing covered, the last one = all covered. One sheet per direction, shared by every icon.
public static class SwipeSheet
{
    public const int Frames = 101;
    public const int Side = 32;

    // Each picture has one extra pixel around it, so that its neighbors never show at the edges.
    private const int Cell = Side + 2;
    private const int Columns = 11;
    public const int Width = Columns * Cell;
    public const int Height = (Frames + Columns - 1) / Columns * Cell;

    public static (int X, int Y) Place(int frame) => (frame % Columns * Cell + 1, frame / Columns * Cell + 1);

    // covered: 0 to 1.
    public static int FrameOf(float covered) => Math.Clamp((int)MathF.Round(covered * (Frames - 1)), 0, Frames - 1);

    // 4 bytes per pixel: white, with how much of the pixel is covered as transparency.
    // clockwise: which way round the clock the covered part grows from the top.
    public static byte[] Draw(bool clockwise)
    {
        var pixels = new byte[Width * Height * 4];
        Array.Fill(pixels, (byte)255);
        for (var i = 3; i < pixels.Length; i += 4)
            pixels[i] = 0;

        const int Fine = 4; // points per pixel side, for a smooth edge
        for (var y = 0; y < Cell; y++)
        {
            for (var x = 0; x < Cell; x++)
            {
                // How far round the clock each point of this pixel is (0 to 1 from the top).
                var turns = new float[Fine * Fine];
                for (var p = 0; p < turns.Length; p++)
                {
                    var dx = x - 1 + (p % Fine + 0.5f) / Fine - Side / 2f;
                    var dy = y - 1 + (p / Fine + 0.5f) / Fine - Side / 2f;
                    var turn = MathF.Atan2(clockwise ? dx : -dx, -dy) / MathF.Tau;
                    turns[p] = turn < 0f ? turn + 1f : turn;
                }

                for (var frame = 0; frame < Frames; frame++)
                {
                    var covered = 0;
                    foreach (var turn in turns)
                        if (turn < frame / (float)(Frames - 1))
                            covered++;
                    var left = frame % Columns * Cell + x;
                    var top = frame / Columns * Cell + y;
                    pixels[(top * Width + left) * 4 + 3] = (byte)(covered * 255 / turns.Length);
                }
            }
        }
        return pixels;
    }
}
