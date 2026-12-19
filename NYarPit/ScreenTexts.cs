using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;

namespace NYarPit;

// Texts in the font of our windows for what Dalamud draws (SwitchProgress, TitleCards): where the game has no interface of its own to put pieces in.
public sealed class ScreenTexts(Plugin plugin) : IDisposable
{
    public readonly record struct Text(IDalamudTextureWrap Texture, FontPictures.Picture Picture)
    {
        public float Width => Picture.TextWidth;
    }

    private readonly FontPictures fonts = new(Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName ?? "", "Fonts"));
    private readonly Dictionary<(string, int, Vector4), Text> drawn = [];

    public void Dispose()
    {
        Forget();
        fonts.Dispose();
    }

    // Nothing is shown anymore.
    public void Forget()
    {
        foreach (var text in drawn.Values)
            text.Texture.Dispose();
        drawn.Clear();
    }

    // size: points.
    public Text Of(string words, int size, Vector4 color)
    {
        var key = (words, size, color);
        if (drawn.TryGetValue(key, out var known))
            return known;
        var inside = plugin.Configuration.ReskinWindows.Inside;
        var font = fonts.CanShow(inside.Font, words) ? inside.Font : NameplateFont.Overpass; // the game's own font is not ours to draw with
        var picture = fonts.Draw(words, font, size, inside.Bold, color, new Vector4(0f, 0f, 0f, 1f));
        var texture = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(picture.PixelWidth, picture.PixelHeight), picture.Pixels, "N'yar'pit screen text");
        return drawn[key] = new Text(texture, picture);
    }

    // y: the middle of the capital letters. k: how large.
    public static void Put(ImDrawListPtr list, Text text, float left, float y, float k)
    {
        var at = new Vector2(MathF.Round(left - text.Picture.Margin * k), MathF.Round(y - text.Picture.MiddleY * k));
        list.AddImage(text.Texture.Handle, at, at + text.Picture.Size * k);
    }
}
