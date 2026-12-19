using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace NYarPit;

// While CharacterSwitcher logs in: a box above the middle of the screen with who it is, and how far. NativeProgress shows it with native pieces;
// this is the same box drawn by Dalamud, for when that one cannot: the moment in which the game has no windows (logging out), or KamiToolKit did
// not start. Both must look the same to the pixel, or it shows when they take turns.
// Nothing in it can be clicked, and it never takes the mouse.
public sealed class SwitchProgress : IDisposable
{
    // Shared with NativeProgress.
    public const float Middle = 0.2f;  // of the screen, from the top
    public const float Wide = 460f, Side = 24f, BarHigh = 22f;
    public const int TitleSize = 16, SmallSize = 11; // points
    public const float ScreenHigh = 1440f; // the sizes above are for a screen this high
    private const int WaitMs = 500;        // how long the native one gets to appear

    private readonly Plugin plugin;
    private readonly ScreenTexts texts;
    private long since;
    private bool shown;
    private bool logged;

    public SwitchProgress(Plugin plugin)
    {
        this.plugin = plugin;
        texts = new ScreenTexts(plugin);
        Plugin.PluginInterface.UiBuilder.Draw += Draw;
    }

    public void Dispose()
    {
        Plugin.PluginInterface.UiBuilder.Draw -= Draw;
        texts.Dispose();
    }

    private void Draw()
    {
        var now = Environment.TickCount64;
        var state = plugin.CharacterSwitcher.Progress;
        if (state == null)
            since = 0;
        else if (since == 0)
            since = now;
        if (state is not { } progress || plugin.NativeProgress.Shows || (Plugin.KamiReady && !plugin.NativeProgress.WasThere && now - since < WaitMs))
        {
            if (shown)
                texts.Forget();
            shown = false;
            return;
        }
        try
        {
            if (!shown)
                Plugin.Log.Information("SwitchProgress: the native box is not there, drawn by Dalamud.");
            shown = true;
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
        var between = 8f * k;
        var (large, small) = ((int)MathF.Round(TitleSize * k), (int)MathF.Round(SmallSize * k));
        List<ScreenTexts.Text> parts =
            [texts.Of(progress.Failed ? "Not logged in with" : "Logging in", large, Vector4.One), texts.Of(progress.Who, large, LogInQuestion.NameColor)];
        if (progress.Server != "")
            parts.AddRange([texts.Of("-", large, Vector4.One), texts.Of(progress.Server, large, PitButtonLook.Green)]);
        var below = texts.Of(progress.Words, small, Vector4.One);
        var title = parts.Sum(p => p.Width) + between * (parts.Count - 1);

        var wide = MathF.Round(Math.Max(Wide * k, Math.Max(title, below.Width) + 2f * Side * k));
        var high = MathF.Round((progress.Failed ? 96f : 128f) * k);
        var corner = view.Pos + new Vector2(((int)view.Size.X - (int)wide) / 2, MathF.Round(view.Size.Y * Middle - high / 2f));
        Box(corner, new Vector2(wide, high), look.BackColor, look.BorderColor);

        var center = corner.X + wide / 2f;
        var x = center - title / 2f;
        foreach (var part in parts)
        {
            Put(part, x, corner.Y + 34f * k);
            x += part.Width + between;
        }
        if (progress.Failed)
        {
            Put(below, center - below.Width / 2f, corner.Y + 66f * k);
            return;
        }

        var bar = new Vector2(corner.X + MathF.Round(Side * k), corner.Y + MathF.Round(58f * k));
        var size = new Vector2(wide - 2f * MathF.Round(Side * k), MathF.Round(BarHigh * k));
        Box(bar, size, look.Inside.Color, look.Inside.BorderColor);
        var inside = size - new Vector2(2f);
        var done = Math.Clamp(progress.Step / (float)progress.Steps, 0f, 1f);
        list.AddRectFilled(bar + Vector2.One, bar + Vector2.One + new Vector2(MathF.Round(inside.X * done), inside.Y), ImGui.ColorConvertFloat4ToU32(PitButtonLook.Green with { W = 0.55f }));
        var number = texts.Of($"{progress.Step}/{progress.Steps}", small, Vector4.One);
        Put(number, center - number.Width / 2f, bar.Y + size.Y / 2f);
        Put(below, center - below.Width / 2f, corner.Y + 102f * k);

        void Box(Vector2 at, Vector2 of, Vector4 back, Vector4 line)
        {
            list.AddRectFilled(at, at + of, ImGui.ColorConvertFloat4ToU32(line));
            list.AddRectFilled(at + Vector2.One, at + of - Vector2.One, ImGui.ColorConvertFloat4ToU32(back with { W = 1f }));
        }

        void Put(ScreenTexts.Text words, float left, float y) => ScreenTexts.Put(list, words, left, y, 1f);
    }
}
