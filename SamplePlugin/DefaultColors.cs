using System;
using System.Linq;
using System.Numerics;

namespace SamplePlugin;

// The colors our pieces start with (owner, 2026-12-18). Also written out in DefaultSettings.json.
public static class DefaultColors
{
    public static Vector4 Border => new(0f, 0f, 0f, 1f);                                        // #000000FF
    public static Vector4 Back => new(0x0D / 255f, 0x0D / 255f, 0x0D / 255f, 0xB2 / 255f);      // #0D0D0DB2: slots and bars

    // Once, for settings saved before that: only a color that still was the old default. One the player picked stays.
    public static void Renew(Configuration config)
    {
        Vector4 black = Grey(0f, 1f), dark = Grey(0.08f, 1f), panel = Grey(0.12f, 1f), edge = Grey(0.07f, 1f);

        foreach (var slot in config.ReskinSlotPresets.Append(config.ReskinHotbar))
        {
            slot.BorderColor = New(slot.BorderColor, Border, edge);
            slot.BackColor = New(slot.BackColor, Back, Grey(0.137f, 0.73f), Grey(0.07f, 0.6f));
        }
        var map = config.ReskinMinimap;
        map.BorderColor = New(map.BorderColor, Border, edge);
        map.WeatherBorderColor = New(map.WeatherBorderColor, Border, edge);
        map.ButtonBorderColor = New(map.ButtonBorderColor, Border, edge);
        map.SunOutline = New(map.SunOutline, Border, edge);

        foreach (var bar in config.BarPresets)
            bar.BackColor = New(bar.BackColor, Back, black);
        foreach (var tracker in config.Trackers)
            tracker.Bar.BackColor = New(tracker.Bar.BackColor, Back, Grey(0f, 0.85f));
        config.Meter.BackColor = New(config.Meter.BackColor, Back, Grey(0.08f, 0.7f));
        config.Meter.TimerColor = New(config.Meter.TimerColor, Back, Grey(0.08f, 0.7f));
        config.ReskinLimitBreak.BackColor = New(config.ReskinLimitBreak.BackColor, Back, Grey(0.12f, 0.8f));
        config.ReskinXpBar.BackColor = New(config.ReskinXpBar.BackColor, Back, Grey(0.12f, 0.8f));
        config.ReskinWindows.Character.BackColor = New(config.ReskinWindows.Character.BackColor, Back, panel);
        Castbar(config.MiscBossCasts.Castbar);

        config.NameplateBarBackColor = New(config.NameplateBarBackColor, Back, dark, Grey(0.08f, 0.85f));
        foreach (var type in Enum.GetValues<NameplateType>())
        {
            var style = config.NameplateStyleOf(type);
            style.BackColor = New(style.BackColor, Back, dark, Grey(0.08f, 0.85f));
            Castbar(style.Castbar);
        }
        foreach (var frame in new[] { config.UnitFramePlayer, config.UnitFrameTarget, config.UnitFrameTargetOfTarget, config.UnitFrameFocus, config.UnitFrameParty, config.UnitFrameAlliance, config.UnitFrameEnemies })
        {
            frame.BackColor = New(frame.BackColor, Back, panel);
            Castbar(frame.Castbar);
            if (frame.CastbarFree != null)
                Castbar(frame.CastbarFree);
        }

        void Castbar(NameplateCastbar bar)
        {
            bar.BackColor = New(bar.BackColor, Back, black, dark, Grey(0.08f, 0.85f));
            bar.InterruptBackColor = New(bar.InterruptBackColor, Back, black, dark, Grey(0.08f, 0.85f));
        }
    }

    private static Vector4 Grey(float shade, float alpha) => new(shade, shade, shade, alpha);

    private static Vector4 New(Vector4 now, Vector4 wanted, params Vector4[] old)
        => old.Any(o => Vector4.Abs(now - o) is var d && Math.Max(Math.Max(d.X, d.Y), Math.Max(d.Z, d.W)) < 0.004f) ? wanted : now;
}
