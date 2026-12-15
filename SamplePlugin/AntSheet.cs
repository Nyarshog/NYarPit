using System;
using System.Collections.Generic;

namespace SamplePlugin;

// Draws "built-in ants" around a rounded (or square) outline, as a sheet of animation frames (white + transparency).
// Styles: dashes, dots, or a soft glow with travelling bright sparks.
// Each frame shifts the pattern a little further, so flicking through the frames makes it move.
// Pure math on a byte array: nothing here touches the game.
public static class AntSheet
{
    public const int Frames = 24;
    public const int Columns = 6;
    private const int FrameWidth = 128; // texture pixels per frame, wider than on screen so it stays crisp
    public const int MostSize = 1024, MostSegments = 400; // around a tracker's bar

    public readonly record struct Key(
        int Width, int Height, float Thickness, int Segments, float Corner, float DashShare, AntStyle Style, bool Clockwise, float GlowBase);

    public sealed class Sheet
    {
        public byte[] Pixels = Array.Empty<byte>();
        public int SheetWidth, SheetHeight, FrameW, FrameH;
    }

    private static readonly Dictionary<Key, Sheet> Cache = new();

    public static Key KeyOf(AppearancePreset p)
        => new(Math.Clamp(p.PieceWidth, 8, MostSize),
               Math.Clamp(p.PieceHeight, 8, MostSize),
               Quarter(Math.Clamp(p.AntThickness, 0.5f, 12f)),
               Math.Clamp(p.AntSegments, 1, MostSegments),
               Quarter(Math.Clamp(p.AntCornerRadius, 0f, 40f)),
               MathF.Round(Math.Clamp(p.AntDashLength, 0.05f, 0.95f) * 100f) / 100f,
               p.AntStyle,
               // Only the glow's sparks have a front and a tail, so only they depend on the direction.
               p.AntStyle == AntStyle.Glow && p.AntClockwise,
               // Only matters for the glow; other styles share one value so they share drawn sheets.
               p.AntStyle == AntStyle.Glow ? MathF.Round(Math.Clamp(p.AntGlowBase, 0f, 1f) * 20f) / 20f : 0f);

    private static float Quarter(float v) => MathF.Round(v * 4f) / 4f;

    public static Sheet Get(Key key)
    {
        if (Cache.TryGetValue(key, out var sheet))
            return sheet;

        if (Cache.Count > 16)
            Cache.Clear();

        sheet = Generate(key);
        Cache[key] = sheet;
        return sheet;
    }

    // Which frame to show right now. All slots share the same clock, so they move in step.
    public static int CurrentFrame(float speed, bool clockwise)
    {
        if (speed <= 0f)
            return 0;

        var seconds = Environment.TickCount64 / 1000.0;
        var index = (int)((long)Math.Floor(seconds * speed * Frames) % Frames);
        // Frames go counter-clockwise when played forwards; backwards = clockwise.
        return clockwise ? (Frames - index) % Frames : index;
    }

    public static (int U, int V) FrameOrigin(Sheet sheet, int frame)
        => (frame % Columns * sheet.FrameW, frame / Columns * sheet.FrameH);

    private static Sheet Generate(Key key)
    {
        // Wide shapes (bars) get more pixels, within reason: 24 frames of it are kept in one picture.
        var fw = key.Width <= 128 ? FrameWidth : Math.Clamp(key.Width * 2, FrameWidth, 512);
        if (key.Width > 128 && fw * key.Height / key.Width > 256)
            fw = Math.Max(32, 256 * key.Width / key.Height);
        var fh = Math.Max(8, (int)MathF.Round(fw * key.Height / (float)key.Width));
        var scale = fw / (float)key.Width; // texture pixels per on-screen pixel
        var t = Math.Max(1f, key.Thickness * scale);

        var rows = (Frames + Columns - 1) / Columns;
        var sheet = new Sheet { FrameW = fw, FrameH = fh, SheetWidth = fw * Columns, SheetHeight = fh * rows };
        sheet.Pixels = new byte[sheet.SheetWidth * sheet.SheetHeight * 4];

        // How far the drawing reaches from the outline (the glow fades out further than a stroke).
        var extent = key.Style == AntStyle.Glow ? t * 2f : t / 2f;
        var sigma = t * 0.8f;
        var coreHalf = Math.Max(0.75f, t * 0.3f); // the glow's bright center line

        // The outline: half sizes a/b, corner radius r, straight half lengths hx/hy.
        var a = Math.Max(2f, fw / 2f - extent - 1f);
        var b = Math.Max(2f, fh / 2f - extent - 1f);
        var r = Math.Clamp(key.Corner * scale, 0f, Math.Min(a, b));
        var square = r < 0.5f;
        if (square)
            r = 0f;
        var hx = a - r;
        var hy = b - r;
        var quarter = MathF.PI * r / 2f;
        var perimeter = 4f * hx + 4f * hy + 4f * quarter;
        var period = perimeter / key.Segments;
        var share = key.DashShare;

        for (var y = 0; y < fh; y++)
        {
            for (var x = 0; x < fw; x++)
            {
                var px = x + 0.5f - fw / 2f;
                var py = y + 0.5f - fh / 2f;

                // Signed distance to the outline (negative inside).
                var qx = Math.Abs(px) - hx;
                var qy = Math.Abs(py) - hy;
                float d;
                if (square)
                {
                    d = Math.Max(qx, qy); // sharp corners
                }
                else
                {
                    var outside = MathF.Sqrt(MathF.Pow(Math.Max(qx, 0f), 2) + MathF.Pow(Math.Max(qy, 0f), 2));
                    d = outside + Math.Min(Math.Max(qx, qy), 0f) - r;
                }

                if (Math.Abs(d) > extent + 1f)
                    continue;

                var s = PositionAlongOutline(px, py, hx, hy, r, quarter);

                // Coverage across the outline, for the styles that don't depend on the frame.
                var stroke = Math.Clamp(t / 2f - Math.Abs(d) + 0.5f, 0f, 1f);
                var halo = MathF.Exp(-(d / sigma) * (d / sigma));
                var core = Math.Clamp(coreHalf - Math.Abs(d) + 0.5f, 0f, 1f);

                for (var f = 0; f < Frames; f++)
                {
                    var u = s / period + f / (float)Frames;
                    var frac = u - MathF.Floor(u);

                    float alpha;
                    switch (key.Style)
                    {
                        case AntStyle.Dots:
                        {
                            // Round dots centered where frac = 0.
                            var along = Math.Min(frac, 1f - frac) * period;
                            var dist = MathF.Sqrt(along * along + d * d);
                            alpha = Math.Clamp(t / 2f - dist + 0.5f, 0f, 1f);
                            break;
                        }

                        case AntStyle.Glow:
                        {
                            // A soft glow all around, plus bright sparks: sharp front, fading tail behind it.
                            var x01 = key.Clockwise ? 1f - frac : frac;
                            var spark = x01 < share ? MathF.Pow(1f - x01 / share, 2f) : 0f;
                            // Strongest style: solid bright center line + wide halo, both boosted by the sparks.
                            alpha = core * (Math.Min(1f, 0.25f + key.GlowBase) + 0.25f * spark) + halo * (key.GlowBase + 0.75f * spark);
                            break;
                        }

                        default:
                        {
                            // Dashes with soft (anti-aliased) ends.
                            float along;
                            if (frac < share)
                                along = Math.Clamp(Math.Min(frac, share - frac) * period + 0.5f, 0f, 1f);
                            else
                                along = Math.Clamp(0.5f - Math.Min(frac - share, 1f - frac) * period, 0f, 1f);
                            alpha = stroke * along;
                            break;
                        }
                    }

                    if (alpha <= 0.002f)
                        continue;

                    var (ox, oy) = (f % Columns * fw, f / Columns * fh);
                    var i = ((oy + y) * sheet.SheetWidth + ox + x) * 4;
                    sheet.Pixels[i] = 255;
                    sheet.Pixels[i + 1] = 255;
                    sheet.Pixels[i + 2] = 255;
                    sheet.Pixels[i + 3] = (byte)MathF.Round(Math.Clamp(alpha, 0f, 1f) * 255f);
                }
            }
        }

        return sheet;
    }

    // Distance along the outline, starting at the top middle and going clockwise on screen (y points down).
    private static float PositionAlongOutline(float px, float py, float hx, float hy, float r, float quarter)
    {
        var cx = Math.Clamp(px, -hx, hx);
        var cy = Math.Clamp(py, -hy, hy);
        var vx = px - cx;
        var vy = py - cy;

        if (vx == 0f && vy == 0f)
        {
            // Inside the straight part: snap to the nearest side.
            if (hx - Math.Abs(px) < hy - Math.Abs(py))
                vx = px >= 0f ? 1f : -1f;
            else
                vy = py >= 0f ? 1f : -1f;
        }

        var startC1 = hx;                 // top-right corner
        var startL2 = startC1 + quarter;  // right side
        var startC2 = startL2 + 2f * hy;  // bottom-right corner
        var startL3 = startC2 + quarter;  // bottom side
        var startC3 = startL3 + 2f * hx;  // bottom-left corner
        var startL4 = startC3 + quarter;  // left side
        var startC4 = startL4 + 2f * hy;  // top-left corner
        var startL5 = startC4 + quarter;  // top side, left half

        if (vx != 0f && vy != 0f)
        {
            // On a round corner, position follows the arc. On a square corner (r = 0) the corner block gets the corner point's position.
            var angle = MathF.Atan2(vy, vx);
            var arc = r > 0f ? r : 0f;
            if (vx > 0f && vy < 0f) return startC1 + arc * (angle + MathF.PI / 2f);
            if (vx > 0f && vy > 0f) return startC2 + arc * angle;
            if (vx < 0f && vy > 0f) return startC3 + arc * (angle - MathF.PI / 2f);
            return startC4 + arc * (angle + MathF.PI);
        }

        if (vy < 0f) return cx >= 0f ? cx : startL5 + (cx + hx);
        if (vx > 0f) return startL2 + (cy + hy);
        if (vy > 0f) return startL3 + (hx - cx);
        return startL4 + (hy - cy);
    }
}
