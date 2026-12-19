using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;

namespace NYarPit;

// While CharacterSwitcher logs in: a box above the middle of the screen with who it is, and how far. Not with pieces in the game's interface like
// everything else: between title screen, character selection and game, the game throws its whole interface away and builds another one.
// Drawn by Dalamud in the look and font of our windows. Nothing in it can be clicked, and it never takes the mouse.
public sealed class SwitchProgress : IDisposable
{
    private const float Middle = 0.2f;  // of the screen, from the top
    private const float Wide = 460f, Side = 24f, BarHigh = 22f;
    private const int TitleSize = 16, SmallSize = 11; // points
    private const float ScreenHigh = 1440f; // the sizes above are for a screen this high

    private readonly record struct Words(string Text, int Size, Vector4 Color);

    private readonly Plugin plugin;
    private readonly FontPictures fonts = new(Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName ?? "", "Fonts"));
    private readonly Dictionary<Words, (IDalamudTextureWrap Texture, FontPictures.Picture Picture)> drawn = [];
    private bool logged;

    public SwitchProgress(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.PluginInterface.UiBuilder.Draw += Draw;
    }

    public void Dispose()
    {
        Plugin.PluginInterface.UiBuilder.Draw -= Draw;
        Forget();
        fonts.Dispose();
    }

    private void Forget()
    {
        foreach (var (texture, _) in drawn.Values)
            texture.Dispose();
        drawn.Clear();
    }

    private void Draw()
    {
        if (plugin.CharacterSwitcher.Progress is not { } progress)
        {
            if (drawn.Count > 0)
                Forget();
            return;
        }
        try
        {
            Draw(progress);
        }
        catch (Exception ex)
        {
            if (!logged)
                Plugin.Log.Error(ex, "SwitchProgress failed.");
            logged = true;
        }
    }

    private void Draw(CharacterSwitcher.State progress)
    {
        var look = plugin.Configuration.ReskinWindows;
        var view = ImGui.GetMainViewport();
        var k = Math.Max(0.6f, view.Size.Y / ScreenHigh);
        var list = ImGui.GetForegroundDrawList(view);

        // Owner's colors: the name red, the server green, all the rest white.
        const float between = 8f;
        List<(IDalamudTextureWrap Texture, FontPictures.Picture Picture)> parts =
            [Of(progress.Failed ? "Not logged in with" : "Logging in", TitleSize, Vector4.One), Of(progress.Who, TitleSize, LogInQuestion.NameColor)];
        if (progress.Server != "")
            parts.AddRange([Of("-", TitleSize, Vector4.One), Of(progress.Server, TitleSize, PitButtonLook.Green)]);
        var below = Of(progress.Words, SmallSize, Vector4.One);
        var title = parts.Sum(p => p.Picture.TextWidth) + between * (parts.Count - 1);

        var wide = MathF.Round(Math.Max(Wide, Math.Max(title, below.Picture.TextWidth) + 2f * Side) * k);
        var high = MathF.Round((progress.Failed ? 96f : 128f) * k);
        var corner = new Vector2(MathF.Round(view.Pos.X + (view.Size.X - wide) / 2f), MathF.Round(view.Pos.Y + view.Size.Y * Middle - high / 2f));
        Box(corner, new Vector2(wide, high), look.BackColor, look.BorderColor);

        var center = corner.X + wide / 2f;
        var x = center - title * k / 2f;
        foreach (var part in parts)
        {
            Put(part, x, corner.Y + 34f * k);
            x += (part.Picture.TextWidth + between) * k;
        }
        if (progress.Failed)
        {
            Put(below, center - below.Picture.TextWidth * k / 2f, corner.Y + 66f * k);
            return;
        }

        var bar = new Vector2(corner.X + MathF.Round(Side * k), corner.Y + MathF.Round(58f * k));
        var size = new Vector2(wide - 2f * MathF.Round(Side * k), MathF.Round(BarHigh * k));
        Box(bar, size, look.Inside.Color, look.Inside.BorderColor);
        var inside = size - new Vector2(2f);
        var done = Math.Clamp(progress.Step / (float)progress.Steps, 0f, 1f);
        list.AddRectFilled(bar + Vector2.One, bar + Vector2.One + new Vector2(MathF.Round(inside.X * done), inside.Y), ImGui.ColorConvertFloat4ToU32(PitButtonLook.Green with { W = 0.55f }));
        var number = Of($"{progress.Step}/{progress.Steps}", SmallSize, Vector4.One);
        Put(number, center - number.Picture.TextWidth * k / 2f, bar.Y + size.Y / 2f);
        Put(below, center - below.Picture.TextWidth * k / 2f, corner.Y + 102f * k);

        void Box(Vector2 at, Vector2 of, Vector4 back, Vector4 line)
        {
            list.AddRectFilled(at, at + of, ImGui.ColorConvertFloat4ToU32(line));
            list.AddRectFilled(at + Vector2.One, at + of - Vector2.One, ImGui.ColorConvertFloat4ToU32(back with { W = 1f }));
        }

        // y: the middle of the capital letters.
        void Put((IDalamudTextureWrap Texture, FontPictures.Picture Picture) words, float left, float y)
        {
            var at = new Vector2(MathF.Round(left - words.Picture.Margin * k), MathF.Round(y - words.Picture.MiddleY * k));
            list.AddImage(words.Texture.Handle, at, at + words.Picture.Size * k);
        }
    }

    private (IDalamudTextureWrap Texture, FontPictures.Picture Picture) Of(string text, int size, Vector4 color)
    {
        var key = new Words(text, size, color);
        if (drawn.TryGetValue(key, out var known))
            return known;
        var inside = plugin.Configuration.ReskinWindows.Inside;
        var font = fonts.CanShow(inside.Font, text) ? inside.Font : NameplateFont.Overpass; // the game's own font is not ours to draw with
        var picture = fonts.Draw(text, font, size, inside.Bold, color, new Vector4(0f, 0f, 0f, 1f));
        var texture = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(picture.PixelWidth, picture.PixelHeight), picture.Pixels, "N'yar'pit switch text");
        return drawn[key] = (texture, picture);
    }
}
