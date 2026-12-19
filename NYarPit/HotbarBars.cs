using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using static NYarPit.OwnPieces;

namespace NYarPit;

// Hotbar Rules > Bars and > Texts: progress bars (background, fill, text) and texts inside hotbar slots, made of our own pieces.
// They sit where our own glow sits (GlowPieces): in the slot's ants holder, slot -> #3 -> #2 -> Res #12.
// Only ever adds, changes and removes OUR pieces, on the game's main thread (Framework.Update).
public sealed unsafe class HotbarBars : IDisposable
{
    // The middle of the 40x40 icon inside the 48x48 holder (our 44x44 glow fits with a nudge of (0,-1)).
    public static readonly Vector2 IconMiddle = new(24f, 23f);
    public const float IconSize = 40f;
    private const int PicturesPerFrame = 2;

    private sealed class Entry
    {
        // Bars only.
        public OwnPiece? Back;
        public OwnPiece? Fill;
        public required OwnText Text;
        public nint Holder;
        public long GlowStamp;
        // Counts up with each new entry. Texts remember the newest bar below them.
        public long Stamp;
        public long BarStamp;

        public bool AnyGone => Back is { Gone: true } || Fill is { Gone: true } || Text.AnyGone;
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly Dictionary<(BarRule Rule, int Hotbar, uint Slot), Entry> shown = new();
    private readonly HashSet<string> loggedErrors = new();

    private long stamps;

    // Not settings: every bar (or text) of the current job runs on a made-up 20 seconds.
    public bool Test;
    public bool TestTexts;

    public HotbarBars(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        foreach (var key in new List<(BarRule, int, uint)>(shown.Keys))
            Remove(key);
        texts.Dispose();
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("HotbarBars.OnUpdate");
        if (!Plugin.KamiReady)
            return;

        var wanted = new HashSet<(BarRule Rule, int Hotbar, uint Slot)>();
        try
        {
            texts.NewFrame(PicturesPerFrame);
            var config = plugin.Configuration;
            var job = RuleEngine.CurrentJob();
            if (job != "" && config.HotbarsEnabled)
            {
                foreach (var rule in config.Bars)
                {
                    var look = config.BarPresets.Find(p => p.Id == rule.PresetId) ?? (config.BarPresets.Count > 0 ? config.BarPresets[0] : new BarPreset());
                    ShowRule(rule, job, Test, wanted, look, null);
                }
                // After the bars, so texts are in front of them.
                foreach (var rule in config.Texts)
                {
                    var look = config.TextPresets.Find(p => p.Id == rule.PresetId) ?? (config.TextPresets.Count > 0 ? config.TextPresets[0] : new TextPreset());
                    ShowRule(rule, job, TestTexts, wanted, null, look);
                }
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "HotbarBars: update failed.");
        }

        List<(BarRule, int, uint)>? stale = null;
        foreach (var key in shown.Keys)
        {
            if (!wanted.Contains(key))
                (stale ??= []).Add(key);
        }
        foreach (var key in stale ?? [])
            Remove(key);
    }

    // On every button of one bar or text (one of the two looks is given).
    private void ShowRule(BarRule rule, string job, bool test, HashSet<(BarRule Rule, int Hotbar, uint Slot)> wanted, BarPreset? barLook, TextPreset? textLook)
    {
        if (rule.Actions == "" || !HotbarRules.Runs(rule, plugin.Configuration, job))
            return;

        var value = test ? TestValue() : plugin.RuleEngine.Measure(rule);
        if (!value.Show)
            return;

        foreach (var (hotbar, slot) in plugin.SlotLocator.Find(plugin.RuleEngine.ActionIdsOf(rule.Actions), true))
        {
            var key = (rule, hotbar, slot);
            if (Show(key, value, barLook, textLook))
                wanted.Add(key);
        }
    }

    public static BarValue TestValue()
    {
        const float Full = 20f;
        return new BarValue(true, Full - Environment.TickCount64 % 20_000 / 1000f, Full, true, "Test.");
    }

    private bool Show((BarRule Rule, int Hotbar, uint Slot) key, BarValue value, BarPreset? barLook, TextPreset? textLook)
    {
        try
        {
            var holder = GlowPieces.FindHolder(key.Hotbar, key.Slot);
            if (holder == null)
                return false;

            // Start over if the game rebuilt the slot, or if a glow was added after us (it would cover us), or a bar after a text.
            var glow = plugin.GlowPieces.StampOf(key.Hotbar, key.Slot);
            var bar = textLook != null ? NewestBar(key.Hotbar, key.Slot) : 0;
            if (shown.TryGetValue(key, out var entry) && (entry.AnyGone || entry.Holder != (nint)holder || glow > entry.GlowStamp || bar > entry.BarStamp))
            {
                Remove(key);
                entry = null;
            }

            if (entry == null)
            {
                entry = new Entry { Text = NewText(), Holder = (nint)holder, GlowStamp = glow, BarStamp = bar, Stamp = ++stamps };
                entry.Text.KeepsOld = true; // a timer: better the last number for a moment than nothing
                shown[key] = entry;         // first, so it is cleaned up if attaching fails
                if (barLook != null)
                {
                    entry.Back = NewPiece();
                    entry.Fill = NewPiece();
                    entry.Back.AttachNode(holder);
                    entry.Fill.AttachNode(holder);
                }
                entry.Text.AttachNode(holder);
            }

            var fix = plugin.HotbarLayout.TextFix(key.Hotbar);
            if (barLook != null)
                LayoutBar(entry, value, barLook, fix);
            else if (textLook != null)
                LayoutText(entry, value, textLook, fix);
            return true;
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"HotbarBars: failed on hotbar {key.Hotbar} slot node {key.Slot}.");
            return false; // removed by the caller
        }
    }

    // The newest bar or text on a button; 0 = none. HotbarCooldowns uses it to stay in front.
    public long StampOf(int hotbar, uint slot)
    {
        var newest = 0L;
        foreach (var (key, entry) in shown)
        {
            if (key.Hotbar == hotbar && key.Slot == slot)
                newest = Math.Max(newest, entry.Stamp);
        }
        return newest;
    }

    private long NewestBar(int hotbar, uint slot)
    {
        var newest = 0L;
        foreach (var (key, entry) in shown)
        {
            if (key.Hotbar == hotbar && key.Slot == slot && entry.Back != null)
                newest = Math.Max(newest, entry.Stamp);
        }
        return newest;
    }

    private void LayoutText(Entry entry, BarValue value, TextPreset look, Vector2 fix)
    {
        var text = TextOf(value, look.Tenths);
        if (text == "")
        {
            entry.Text.Hide();
            return;
        }

        // A line across the icon, about as high as the letters.
        var h = MathF.Round(Math.Clamp(look.Size, 6, 64) * 1.2f);
        var corner = new Vector2(IconMiddle.X - IconSize / 2f + look.X, MathF.Round(TopOf(look.Anchor, h) + look.Y));
        var color = look.UseJobColor && Plugin.PlayerState.IsLoaded
            ? JobColors.Of(Plugin.PlayerState.ClassJob.RowId, look.JobColorMode) ?? look.Color
            : look.Color;
        entry.Text.Unstretch = fix;
        texts.Update(entry.Text, corner, new Vector2(IconSize, h), 1f, AlignmentOf(look.Place), text, look.Size, look.Font, look.Bold, color, look.OutlineColor);
    }

    public static float TopOf(BarAnchor anchor, float height) => anchor switch
    {
        BarAnchor.Top => IconMiddle.Y - IconSize / 2f,
        BarAnchor.Bottom => IconMiddle.Y + IconSize / 2f - height,
        _ => IconMiddle.Y - height / 2f,
    };

    public static AlignmentType AlignmentOf(BarTextPlace place) => place switch
    {
        BarTextPlace.Left => AlignmentType.Left,
        BarTextPlace.Right => AlignmentType.Right,
        _ => AlignmentType.Center,
    };

    private void LayoutBar(Entry entry, BarValue value, BarPreset look, Vector2 fix)
    {
        var back = entry.Back!;
        var fillPiece = entry.Fill!;
        var w = Math.Clamp(look.Width, 2, 200);
        var h = Math.Clamp(look.Height, 2, 100);
        var pad = Math.Clamp(look.Padding, 0, (Math.Min(w, h) - 1) / 2);
        var corner = new Vector2(MathF.Round(IconMiddle.X - w / 2f + look.X), MathF.Round(TopOf(look.Anchor, h) + look.Y));

        Look(back, corner, new Vector2(w, h), 1f, look.BackColor);
        back.IsVisible = true;

        var part = value.Full > 0f ? Math.Clamp(value.Value / value.Full, 0f, 1f) : 1f;
        if (look.FillUp && value.IsTime)
            part = 1f - part;
        var inner = w - 2 * pad;
        var fill = inner * part;
        Look(fillPiece, corner + new Vector2(pad + (look.FromRight ? inner - fill : 0f), pad), new Vector2(MathF.Max(fill, 0.1f), h - 2 * pad), 1f, look.FillColor);
        fillPiece.IsVisible = fill >= 0.1f;

        var text = look.Text;
        var shownText = TextOf(value, look.Tenths);
        if (!text.Show || shownText == "")
        {
            entry.Text.Hide();
            return;
        }

        var inset = look.TextPlace == BarTextPlace.Center ? 0 : Math.Clamp(text.Inset, 0, w / 2);
        entry.Text.Unstretch = fix;
        texts.Update(entry.Text, corner + new Vector2(inset + look.TextX, look.TextY), new Vector2(MathF.Max(1f, w - 2 * inset), h), 1f, AlignmentOf(look.TextPlace), shownText,
            text.Size, text.Font, text.Bold, text.Color, text.OutlineColor);
    }

    // "" = nothing to count.
    public static string TextOf(BarValue value, bool tenths)
    {
        if (value.IsTime)
            return tenths && value.Value < 10f
                ? (MathF.Floor(value.Value * 10f) / 10f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)
                : DebuffReader.TimeText(value.Value);
        // An aura without a timer: nothing to count.
        return value is { Value: 1f, Full: 1f } ? "" : $"{(int)value.Value}";
    }

    private void Remove((BarRule Rule, int Hotbar, uint Slot) key)
    {
        if (!shown.Remove(key, out var entry))
            return;
        try
        {
            entry.Text.DisposeAll();
            if (entry.Fill is { Gone: false }) entry.Fill.Dispose();
            if (entry.Back is { Gone: false }) entry.Back.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "HotbarBars: removing a bar failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
