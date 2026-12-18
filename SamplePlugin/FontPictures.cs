using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;

namespace SamplePlugin;

// Our own fonts. The game's text pieces only accept the game's fonts, so a text in one of our fonts is drawn here into a
// small picture (letters + outline), which a picture piece then shows. No game access in this file.
public sealed class FontPictures : IDisposable
{
    // Drawn at twice the size and shown at half: stays sharp when the nameplate is between two pixels.
    private const int Detail = 2;
    private const float OutlineWidth = 1.25f;
    private const int MaxKept = 1200;

    public sealed class Picture
    {
        public required byte[] Pixels; // BGRA, 4 bytes per pixel
        public required int PixelWidth;
        public required int PixelHeight;
        // All in normal size (not doubled):
        public required float TextWidth;   // letters only, without the outline
        public required float Margin;      // empty + outline space left of the letters
        public required float MiddleY;     // middle of the capital letters, from the top of the picture
        public Vector2 Size => new((float)PixelWidth / Detail, (float)PixelHeight / Detail);
    }

    private sealed class FontFile : IDisposable
    {
        private readonly PrivateFontCollection collection = new();
        public readonly FontFamily Family;
        public readonly FontStyle Style;

        public FontFile(string path, bool bold)
        {
            collection.AddFontFile(path);
            Family = collection.Families[0];
            var wanted = bold ? FontStyle.Bold : FontStyle.Regular;
            Style = Family.IsStyleAvailable(wanted) ? wanted : Family.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold;
        }

        public void Dispose()
        {
            Family.Dispose();
            collection.Dispose();
        }
    }

    private readonly record struct Key(string Text, NameplateFont Font, int Size, bool Bold, int Color, int Outline);

    private readonly string folder;
    private readonly Dictionary<(NameplateFont, bool), FontFile?> files = new();
    private readonly Dictionary<Key, Picture> kept = new();

    // The fonts are read and used once here, while the plugin loads: the first text takes far longer than the next ones.
    public FontPictures(string folder)
    {
        this.folder = folder;
        try
        {
            foreach (var font in Enum.GetValues<NameplateFont>())
                foreach (var bold in (ReadOnlySpan<bool>)[false, true])
                    if (IsInstalled(font) && Load(font, bold) is { } file)
                        DrawNow("Ag", file, 28f, 0f, Color.White, Color.Black);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "FontPictures: no head start, the fonts are read when the first text is drawn.");
        }
    }

    public static string FileName(NameplateFont font, bool bold) => font switch
    {
        // Its Bold is as heavy as a normal Expressway (which it replaces); its Regular is too thin on nameplates.
        // There is no file for our Bold: the letters are made thicker.
        NameplateFont.Overpass => bold ? "Overpass-ExtraBold.ttf" : "Overpass-Bold.ttf",
        NameplateFont.RobotoCondensed => bold ? "RobotoCondensed-Bold.ttf" : "RobotoCondensed-Regular.ttf",
        _ => "",
    };

    // Our font, its file is there, and it can show this text. Otherwise the caller uses Axis.
    public bool CanShow(NameplateFont font, string text)
    {
        if (!IsInstalled(font))
            return false;
        foreach (var c in text)
        {
            // Japanese/Chinese/Korean letters and the game's own symbols only exist in the game's font.
            if (c >= '\u2E80')
                return false;
        }
        return true;
    }

    public bool IsInstalled(NameplateFont font) => FileName(font, false) != "" && Load(font, false) != null;

    private FontFile? Load(NameplateFont font, bool bold)
    {
        if (files.TryGetValue((font, bold), out var file))
            return file;

        var path = Path.Combine(folder, FileName(font, bold));
        try
        {
            file = File.Exists(path) ? new FontFile(path, bold) : null;
        }
        catch (Exception)
        {
            file = null; // unreadable font file: same as missing (the tab shows it)
        }
        files[(font, bold)] = file;
        return file;
    }

    public bool TryGetKept(string text, NameplateFont font, int size, bool bold, Vector4 color, Vector4 outline, out Picture? picture)
        => kept.TryGetValue(new Key(text, font, size, bold, Argb(color).ToArgb(), Argb(outline).ToArgb()), out picture);

    public Picture Draw(string text, NameplateFont font, int size, bool bold, Vector4 color, Vector4 outline)
    {
        var key = new Key(text, font, size, bold, Argb(color).ToArgb(), Argb(outline).ToArgb());
        if (kept.TryGetValue(key, out var picture))
            return picture;

        if (kept.Count >= MaxKept)
            kept.Clear();

        // The game counts text size in points: 14 = 18.7 pixels. Same here, so the fonts match in size.
        var em = size * 4f / 3f * Detail;

        // A real bold file if there is one, otherwise the normal letters made thicker.
        var boldFile = bold ? Load(font, true) : null;
        var file = boldFile ?? Load(font, false) ?? throw new FileNotFoundException(FileName(font, false));
        var thicken = bold && boldFile == null ? em * 0.045f : 0f;

        picture = DrawNow(text, file, em, thicken, Argb(color), Argb(outline));
        kept[key] = picture;
        return picture;
    }

    // Several lines and colors (RichPictures). size in points, as in Draw. Null: no such font, or the text is not in it.
    public RichPicture? DrawRich(IReadOnlyList<RichRun> runs, NameplateFont font, float size, bool bold, float outlineWidth, Vector4 outline, RichPlace place)
    {
        foreach (var run in runs)
            if (!CanShow(font, run.Text))
                return null;
        var boldFile = bold ? Load(font, true) : null;
        return (boldFile ?? Load(font, false)) is { } file
            ? RichPictures.Draw(runs, file.Family, file.Style, size * 4f / 3f, bold && boldFile == null, outlineWidth, outline, place) : null;
    }

    private static Picture DrawNow(string text, FontFile file, float em, float thicken, Color color, Color outline)
    {
        using var format = new StringFormat(StringFormat.GenericTypographic);
        format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;

        // Capital H: gives the middle of the letters, so every text sits at the same height whatever its letters.
        using var capital = new GraphicsPath();
        capital.AddString("H", file.Family, (int)file.Style, em, new PointF(0, 0), format);
        var capitalBox = capital.GetBounds();

        using var letters = new GraphicsPath(FillMode.Winding);
        if (thicken > 0f)
            AddSpaced(letters, text, file, em, thicken * 1.2f, format);
        else
            letters.AddString(text, file.Family, (int)file.Style, em, new PointF(0, 0), format);
        var box = letters.PointCount > 0 ? letters.GetBounds() : new RectangleF(0, 0, 1, 1);

        var around = (int)MathF.Ceiling(OutlineWidth * Detail + thicken / 2f) + Detail;
        var width = Math.Clamp((int)MathF.Ceiling(box.Width) + 2 * around, 1, 4096);
        var height = Math.Clamp((int)MathF.Ceiling(em * 1.5f) + 2 * around, 1, 1024);
        var middle = height / 2f;

        using var move = new Matrix();
        move.Translate(around - box.Left, middle - (capitalBox.Top + capitalBox.Height / 2f));
        letters.Transform(move);

        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            if (outline.A > 0)
            {
                using var pen = new Pen(outline, 2f * OutlineWidth * Detail + thicken) { LineJoin = LineJoin.Round };
                g.DrawPath(pen, letters);
            }
            if (thicken > 0f)
            {
                using var pen = new Pen(color, thicken) { LineJoin = LineJoin.Round };
                g.DrawPath(pen, letters);
            }
            using var brush = new SolidBrush(color);
            g.FillPath(brush, letters);
        }

        var pixels = new byte[width * height * 4];
        var data = bitmap.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (var y = 0; y < height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * width * 4, width * 4);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        // Empty pixels are black: give them the outline's color (still invisible) so no dark rim shows when shrunk.
        var rim = outline.A > 0 ? outline : color;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] != 0)
                continue;
            pixels[i] = rim.B;
            pixels[i + 1] = rim.G;
            pixels[i + 2] = rim.R;
        }

        return new Picture
        {
            Pixels = pixels,
            PixelWidth = width,
            PixelHeight = height,
            TextWidth = box.Width / Detail,
            Margin = (float)around / Detail,
            MiddleY = middle / Detail,
        };
    }

    // Letter by letter, with a little more room between them (thicker letters would run into each other).
    private static void AddSpaced(GraphicsPath path, string text, FontFile file, float em, float extra, StringFormat format)
    {
        using var bitmap = new Bitmap(1, 1);
        using var g = Graphics.FromImage(bitmap);
        using var font = new Font(file.Family, em, file.Style, GraphicsUnit.Pixel);
        for (var i = 0; i < text.Length; i++)
        {
            var x = i == 0 ? 0f : g.MeasureString(text[..i], font, int.MaxValue, format).Width + i * extra;
            path.AddString(text[i].ToString(), file.Family, (int)file.Style, em, new PointF(x, 0), format);
        }
    }

    private static Color Argb(Vector4 c) => Color.FromArgb(Byte(c.W), Byte(c.X), Byte(c.Y), Byte(c.Z));

    private static int Byte(float v) => (int)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);

    public void Dispose()
    {
        kept.Clear();
        foreach (var file in files.Values)
            file?.Dispose();
        files.Clear();
    }
}
