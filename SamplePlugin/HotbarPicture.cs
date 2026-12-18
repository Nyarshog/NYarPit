using System;

namespace SamplePlugin;

// The marching ants and the brackets of the hotbar reskin, drawn here from simple shapes: no picture of anybody else's in the plugin.
// One sheet, 4 bytes per pixel (blue, green, red, alpha), 2 pixels per unit of the game:
// - left: the 8 pictures of the ants, 3 per row. A square line of dashes in one flat color, each picture an eighth of a dash further.
// - right: the brackets. Four corners with slanted ends, white with a thin black edge.
public static class HotbarPicture
{
    public const int Width = 432, Height = 288;
    public const int AntsSide = 96, BracketsSide = 144, BracketsLeft = 288;

    private const int AntsPictures = 8;
    private const int LineX = 5, LineY = 3, LineSide = 86, LineWidth = 5;
    private const int Dashes = 20;
    private const float DashPart = 0.62f; // of a dash and the gap after it

    private const int CornersX = 26, CornersY = 25, CornersWide = 92, CornersHigh = 90;
    private const int ArmLength = 24, ArmWidth = 8;

    public static byte[] Draw()
    {
        var pixels = new byte[Width * Height * 4];
        for (var picture = 0; picture < AntsPictures; picture++)
            DrawAnts(pixels, picture % 3 * AntsSide + LineX, picture / 3 * AntsSide + LineY, picture / (float)AntsPictures);
        DrawBrackets(pixels);
        return pixels;
    }

    private static void DrawAnts(byte[] pixels, int left, int top, float step)
    {
        const int turn = LineSide - LineWidth; // each side ends where the next one starts
        const float whole = 4f * turn / Dashes;
        for (var y = 0; y < LineSide; y++)
        {
            for (var x = 0; x < LineSide; x++)
            {
                // How far along the line, clockwise from the top left.
                int along;
                if (y < LineWidth && x < turn)
                    along = x;
                else if (x >= turn && y < turn)
                    along = turn + y;
                else if (y >= turn && x >= LineWidth)
                    along = 2 * turn + LineSide - 1 - x;
                else if (x < LineWidth && y >= LineWidth)
                    along = 3 * turn + LineSide - 1 - y;
                else
                    continue;
                var dash = (along + 0.5f) / whole + step;
                if (dash - MathF.Floor(dash) < DashPart)
                    Set(pixels, left + x, top + y, 0xE6, 0x96, 0x00);
            }
        }
    }

    private static void DrawBrackets(byte[] pixels)
    {
        for (var y = 0; y < CornersHigh; y++)
        {
            for (var x = 0; x < CornersWide; x++)
            {
                // Counted from the nearest corner: all four are the same shape.
                var (i, j) = (Math.Min(x, CornersWide - 1 - x), Math.Min(y, CornersHigh - 1 - y));
                if (!InCorner(i, j))
                    continue;
                var edge = !InCorner(i - 1, j) || !InCorner(i + 1, j) || !InCorner(i, j - 1) || !InCorner(i, j + 1);
                var shade = edge ? (byte)0 : (byte)255;
                Set(pixels, BracketsLeft + CornersX + x, CornersY + y, shade, shade, shade);
            }
        }
    }

    private static bool InCorner(int i, int j) => i >= 0 && j >= 0 && Math.Min(i, j) < ArmWidth && i + j < ArmLength;

    private static void Set(byte[] pixels, int x, int y, byte red, byte green, byte blue)
    {
        var at = (y * Width + x) * 4;
        (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = (blue, green, red, 255);
    }
}
