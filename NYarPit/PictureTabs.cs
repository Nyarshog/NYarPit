using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Lumina.Data.Files;

namespace NYarPit;

// A colored picture of the game (a tab of the Journal or the Duty Finder) as a square with our border. The colors stay: they tell
// the tabs apart. The game's round frame is cut off. From the game's own files, so texture mods do not change them.
//
// Part: where the picture is in its file, in pixels of the large (_hr1) version. Number: a small picture in the lower right
// corner (the Journal's "1" and "2"), in the same file.
public readonly record struct TabPicture(string File, int X, int Y, int Side, int Cut, (int X, int Y, int W, int H) Number = default);

public static class PictureTabs
{
    private const int Fine = 6; // samples per pixel, in both directions

    public readonly record struct Sheet(byte[] Pixels, int Width, int Height); // 4 bytes per pixel: blue, green, red, alpha

    private static readonly Dictionary<string, Task<Sheet>> sheets = [];

    // Null: the file is still being read. Throws when it cannot be.
    public static byte[]? Draw(TabPicture picture, int w, int h, int border, Vector4 line, Vector4 back)
    {
        if (!sheets.TryGetValue(picture.File, out var task))
            sheets[picture.File] = task = Task.Run(() => Read(picture.File));
        return task.IsCompleted ? Draw(task.GetAwaiter().GetResult(), picture, w, h, border, line, back) : null;
    }

    // A square button of the strategy boards: our slot, with its sign in our color. The sign is warm (red 25 above blue), the button
    // behind it gray (measured 2026-12-19), so soft edges and fine lines stay as they are. Null: not ready yet.
    public static byte[]? DrawTool(TabPicture from, int w, int h, int border, Vector4 line, Vector4 back, Vector4 color)
    {
        if (!sheets.TryGetValue(from.File, out var task))
            sheets[from.File] = task = Task.Run(() => Read(from.File));
        if (!task.IsCompleted)
            return null;
        var sheet = task.GetAwaiter().GetResult();
        var pixels = new byte[w * h * 4];
        // Cut below 0: a sign alone, half see-through in the file (138 of 255), and what is next to it there is another one.
        var alone = from.Cut < 0;
        float side = from.Side - 2 * from.Cut;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var shown = line;
                if (x >= border && y >= border && x < w - border && y < h - border)
                {
                    var sign = 0f;
                    for (var i = 0; i < Fine * Fine; i++)
                    {
                        // Of the whole button, not of what is inside our border: at 100% two pixels of the file are then exactly one.
                        float right = from.Cut + (x + (i % Fine + 0.5f) / Fine) * side / w, down = from.Cut + (y + (i / Fine + 0.5f) / Fine) * side / h;
                        if (alone && (right < 0f || down < 0f || right >= from.Side || down >= from.Side))
                            continue;
                        var one = At(sheet, from.X + right, from.Y + down);
                        sign += Math.Clamp(((one.X - one.Z) * 255f - 3f) / 18f, 0f, 1f) * (alone ? Math.Min(1f, one.W * 255f / 138f) : one.W);
                    }
                    shown = Over(back, color with { W = color.W * sign / (Fine * Fine) });
                }
                var at = (y * w + x) * 4;
                for (var c = 0; c < 4; c++)
                    pixels[at + c] = (byte)MathF.Round(255f * Math.Clamp(shown[c], 0f, 1f));
            }
        }
        return pixels;
    }

    // A whole file, on nothing. Null: not ready yet.
    public static byte[]? DrawWhole(string path, int w, int h)
    {
        if (w <= 0 || h <= 0)
            return null;
        if (!sheets.TryGetValue(path, out var task))
            sheets[path] = task = Task.Run(() => Read(path));
        if (!task.IsCompleted)
            return null;
        if (wholes.TryGetValue((path, w, h), out var known))
            return known;
        var sheet = task.GetAwaiter().GetResult();
        return wholes[(path, w, h)] = Draw(sheet, new TabPicture(path, 0, 0, Math.Min(sheet.Width, sheet.Height), 0), w, h, 0, Vector4.Zero, Vector4.Zero);
    }

    private static readonly Dictionary<(string, int, int), byte[]> wholes = [];

    private const byte ShapeShade = 95; // gray of the pictures in empty slots: clear on our dark slots, but no item
    private static readonly Dictionary<(TabPicture, int, int), byte[]> shapes = [];

    // A picture that is one dark shape (what belongs in an empty slot), in light gray on nothing. Null: not ready yet.
    public static byte[]? DrawShape(TabPicture from, int w, int h)
    {
        if (w <= 0 || h <= 0)
            return null;
        if (shapes.TryGetValue((from, w, h), out var known))
            return known;
        if (Draw(from, w, h, 0, Vector4.Zero, Vector4.Zero) is not { } pixels)
            return null;
        var most = 1;
        for (var i = 3; i < pixels.Length; i += 4)
            most = Math.Max(most, pixels[i]);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = pixels[i + 1] = pixels[i + 2] = ShapeShade;
            pixels[i + 3] = (byte)(pixels[i + 3] * 255 / most);
        }
        return shapes[(from, w, h)] = pixels;
    }

    private static Sheet Read(string path)
    {
        var file = Plugin.DataManager.GetFile<TexFile>(path) ?? throw new InvalidOperationException($"{path} not found");
        return new Sheet(file.ImageData, file.Header.Width, file.Header.Height);
    }

    // 4 bytes per pixel: red, green, blue, alpha.
    public static byte[] Draw(Sheet sheet, TabPicture picture, int w, int h, int border, Vector4 line, Vector4 back)
    {
        var pixels = new byte[w * h * 4];
        int insideW = w - 2 * border, insideH = h - 2 * border;
        float side = picture.Side - 2 * picture.Cut;
        // As large in the cut picture as it was in the whole one.
        var number = picture.Number;
        float numberW = insideW * number.W / side, numberH = insideH * number.H / side;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var color = line;
                if (x >= border && y >= border && x < w - border && y < h - border)
                {
                    var sum = Vector4.Zero;
                    for (var i = 0; i < Fine * Fine; i++)
                    {
                        var u = x - border + (i % Fine + 0.5f) / Fine;
                        var v = y - border + (i / Fine + 0.5f) / Fine;
                        var one = Over(back, At(sheet, picture.X + picture.Cut + u / insideW * side, picture.Y + picture.Cut + v / insideH * side));
                        if (number.W > 0 && u >= insideW - numberW && v >= insideH - numberH)
                            one = Over(one, At(sheet, number.X + (u - insideW + numberW) / numberW * number.W, number.Y + (v - insideH + numberH) / numberH * number.H));
                        sum += one;
                    }
                    color = sum / (Fine * Fine);
                }
                var at = (y * w + x) * 4;
                for (var c = 0; c < 4; c++)
                    pixels[at + c] = (byte)MathF.Round(255f * Math.Clamp(color[c], 0f, 1f));
            }
        }
        return pixels;
    }

    private static Vector4 At(Sheet sheet, float x, float y)
    {
        var at = (Math.Clamp((int)y, 0, sheet.Height - 1) * sheet.Width + Math.Clamp((int)x, 0, sheet.Width - 1)) * 4;
        return new Vector4(sheet.Pixels[at + 2], sheet.Pixels[at + 1], sheet.Pixels[at], sheet.Pixels[at + 3]) / 255f;
    }

    private static Vector4 Over(Vector4 under, Vector4 over)
    {
        var alpha = over.W + under.W * (1f - over.W);
        if (alpha <= 0f)
            return Vector4.Zero;
        var mixed = (new Vector3(over.X, over.Y, over.Z) * over.W + new Vector3(under.X, under.Y, under.Z) * under.W * (1f - over.W)) / alpha;
        return new Vector4(mixed, alpha);
    }
}
