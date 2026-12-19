using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;

namespace NYarPit;

// Our own flat signs for the main menu's buttons, after the shapes on the game's golden ones. Drawn for the exact size in pixels.
public static class MenuSigns
{
    public const int Count = 7; // the game's pictures 1 to 7
    public const int Check = 8; // not on a button: the channel in use, in the chat's menu
    public const int Moon = 9, Swords = 10; // beside the XP bar
    public const int Coffer = 14; // Duty Finder: LootWindow
    public const int House = 11, CompanyHouse = 12, Apartment = 13; // Teleport window
    private const float Grid = 24f;

    // sign: 1 character, 2 duty, 3 logs, 4 travel, 5 party, 6 social, 7 system. 4 bytes per pixel: red, green, blue, alpha.
    public static byte[] Draw(int sign, int side, Vector4 color)
    {
        using var picture = new Bitmap(side, side, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(picture))
        using (var fill = new SolidBrush(Color.White))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.ScaleTransform(side / Grid, side / Grid);
            DrawSign(g, fill, sign);
        }

        var pixels = new byte[side * side * 4];
        var data = picture.LockBits(new Rectangle(0, 0, side, side), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        for (var y = 0; y < side; y++)
            Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * side * 4, side * 4);
        picture.UnlockBits(data);
        for (var at = 0; at < pixels.Length; at += 4)
        {
            pixels[at] = Byte(color.X);
            pixels[at + 1] = Byte(color.Y);
            pixels[at + 2] = Byte(color.Z);
            pixels[at + 3] = (byte)MathF.Round(pixels[at + 3] * Math.Clamp(color.W, 0f, 1f));
        }
        return pixels;
    }

    private static byte Byte(float value) => (byte)MathF.Round(255f * Math.Clamp(value, 0f, 1f));

    private static void DrawSign(Graphics g, Brush fill, int sign)
    {
        switch (sign)
        {
            case 1: // lines and a person
                for (var i = 0; i < 4; i++)
                    g.FillRectangle(fill, 1, 4 + i * 5, 8, 2.4f);
                g.FillEllipse(fill, 13.2f, 3, 7.6f, 7.6f);
                using (var body = new GraphicsPath())
                {
                    body.AddArc(11, 12, 12, 12, 180, 180);
                    body.AddLine(23, 18, 23, 21.4f);
                    body.AddLine(23, 21.4f, 11, 21.4f);
                    body.CloseFigure();
                    g.FillPath(fill, body);
                }
                break;
            case 2: // exclamation mark
                g.FillPolygon(fill, [new PointF(10, 2), new PointF(17, 2), new PointF(13.6f, 15.4f), new PointF(9.8f, 15.4f)]);
                g.FillEllipse(fill, 7.8f, 17.4f, 5f, 5f);
                break;
            case 3: // book
                g.FillPolygon(fill, [new PointF(8, 2.5f), new PointF(22, 5), new PointF(17, 17), new PointF(3, 14.2f)]);
                using (var pen = new Pen(Color.White, 1.8f) { LineJoin = LineJoin.Miter })
                    g.DrawLines(pen, [new PointF(2.6f, 15), new PointF(2.6f, 19), new PointF(16.8f, 21.8f), new PointF(22.2f, 9)]);
                break;
            case 4: // folded map
                g.FillPolygon(fill, [new PointF(2, 5), new PointF(8, 2.5f), new PointF(8, 19), new PointF(2, 21.5f)]);
                g.FillPolygon(fill, [new PointF(9.4f, 2.5f), new PointF(14.6f, 5), new PointF(14.6f, 21.5f), new PointF(9.4f, 19)]);
                g.FillPolygon(fill, [new PointF(16, 5), new PointF(22, 2.5f), new PointF(22, 19), new PointF(16, 21.5f)]);
                break;
            case 5: // pennant and lines
                g.FillRectangle(fill, 2, 2, 2.6f, 20);
                g.FillPolygon(fill, [new PointF(4.6f, 2), new PointF(18, 8.2f), new PointF(4.6f, 14.4f)]);
                g.FillRectangle(fill, 11, 15.4f, 11, 2.4f);
                g.FillRectangle(fill, 11, 19.6f, 11, 2.4f);
                break;
            case 6: // two faces
                Face(g, 1, 1.5f, 14, true);
                // A gap around the front one.
                g.CompositingMode = CompositingMode.SourceCopy;
                using (var nothing = new SolidBrush(Color.Transparent))
                    g.FillEllipse(nothing, 9.4f, 9, 14.4f, 14.4f);
                g.CompositingMode = CompositingMode.SourceOver;
                Face(g, 10.8f, 10.4f, 12, false);
                break;
            case Check:
                DrawCheck(g);
                break;
            case Moon: // a disc with a bite out of its top left
                g.FillEllipse(fill, 2, 2, 20, 20);
                g.CompositingMode = CompositingMode.SourceCopy;
                using (var nothing = new SolidBrush(Color.Transparent))
                    g.FillEllipse(nothing, -1.5f, -1.5f, 17f, 17f);
                g.CompositingMode = CompositingMode.SourceOver;
                break;
            case Swords: // two, with the points down and together
                g.FillPolygon(fill, [new PointF(4.4f, 8), new PointF(8, 7), new PointF(11, 22)]);
                g.FillPolygon(fill, [new PointF(19.6f, 8), new PointF(16, 7), new PointF(13, 22)]);
                using (var pen = new Pen(Color.White, 2.2f))
                {
                    g.DrawLine(pen, 2.2f, 8.4f, 9.8f, 6.2f);
                    g.DrawLine(pen, 21.8f, 8.4f, 14.2f, 6.2f);
                    g.DrawLine(pen, 5.6f, 7, 4.6f, 2);
                    g.DrawLine(pen, 18.4f, 7, 19.4f, 2);
                }
                break;
            case Coffer: // lid, body with a lock
                using (var coffer = new GraphicsPath(FillMode.Alternate))
                {
                    coffer.AddPolygon([new PointF(1.5f, 10), new PointF(1.5f, 7.5f), new PointF(5, 4), new PointF(19, 4), new PointF(22.5f, 7.5f), new PointF(22.5f, 10)]);
                    coffer.AddRectangle(new RectangleF(1.5f, 11.5f, 21, 9.5f));
                    coffer.AddRectangle(new RectangleF(10, 11.5f, 4, 4.5f));
                    g.FillPath(fill, coffer);
                }
                break;
            case House:
                DrawHouse(g, fill, 12, 2, 11, 10, 9.5f, 4.4f);
                break;
            case CompanyHouse: // smaller, beside a flag
                DrawHouse(g, fill, 8.8f, 8, 8.6f, 7.4f, 7, 3.4f);
                g.FillRectangle(fill, 20.4f, 1, 2.2f, 21.8f);
                g.FillPolygon(fill, [new PointF(20.4f, 1), new PointF(20.4f, 9), new PointF(11, 5)]);
                break;
            case Apartment: // a tall building: the windows and the door are holes
                using (var building = new GraphicsPath(FillMode.Alternate))
                {
                    building.AddRectangle(new RectangleF(4.5f, 1, 15, 22));
                    for (var row = 0; row < 3; row++)
                    {
                        building.AddRectangle(new RectangleF(7.4f, 4 + row * 4.8f, 3.2f, 2.8f));
                        building.AddRectangle(new RectangleF(13.4f, 4 + row * 4.8f, 3.2f, 2.8f));
                    }
                    building.AddRectangle(new RectangleF(10, 18.4f, 4, 4.6f));
                    g.FillPath(fill, building);
                }
                break;
            case 7: // XIV
                using (var pen = new Pen(Color.White, 2.2f))
                {
                    g.DrawLine(pen, 1.5f, 6, 8.5f, 18);
                    g.DrawLine(pen, 8.5f, 6, 1.5f, 18);
                    g.DrawLine(pen, 12, 3, 12, 21);
                    g.DrawLines(pen, [new PointF(15.4f, 6), new PointF(19, 17), new PointF(22.6f, 6)]);
                }
                break;
        }
    }

    // middle, top: the point of the roof. The walls are a bit narrower, with a hole for the door.
    private static void DrawHouse(Graphics g, Brush fill, float middle, float top, float half, float roof, float walls, float door)
    {
        g.FillPolygon(fill, [new PointF(middle, top), new PointF(middle + half, top + roof), new PointF(middle - half, top + roof)]);
        var (from, wide, high) = (top + roof + 1.2f, half - 2.6f, walls);
        using var body = new GraphicsPath(FillMode.Alternate);
        body.AddRectangle(new RectangleF(middle - wide, from, 2 * wide, high));
        body.AddRectangle(new RectangleF(middle - door / 2, from + high * 0.3f, door, high * 0.7f));
        g.FillPath(fill, body);
    }

    private static void DrawCheck(Graphics g)
    {
        using var pen = new Pen(Color.White, 3.4f);
        g.DrawLines(pen, [new PointF(3, 12), new PointF(9.4f, 18.4f), new PointF(21, 5.6f)]);
    }

    private static void Face(Graphics g, float x, float y, float size, bool happy)
    {
        using var face = new GraphicsPath(FillMode.Alternate); // eyes and mouth are holes
        face.AddEllipse(x, y, size, size);
        face.AddEllipse(x + size * 0.27f, y + size * 0.25f, size * 0.15f, size * 0.24f);
        face.AddEllipse(x + size * 0.58f, y + size * 0.25f, size * 0.15f, size * 0.24f);
        using (var mouth = new GraphicsPath())
        {
            mouth.AddArc(x + size * 0.25f, y + size * (happy ? 0.35f : 0.64f), size * 0.5f, size * 0.42f, happy ? 20 : 200, 140);
            using var pen = new Pen(Color.White, size * 0.11f);
            mouth.Widen(pen);
            face.AddPath(mouth, false);
        }
        g.FillPath(Brushes.White, face);
    }
}
