using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// Hotbars > Bars: progress bars (background, fill, text) inside hotbar slots, made of our own pieces.
// They sit where our own glow sits (GlowPieces): in the slot's ants holder, slot -> #3 -> #2 -> Res #12.
// Only ever adds, changes and removes OUR pieces, on the game's main thread (Framework.Update).
public sealed unsafe class HotbarBars : IDisposable
{
    // The middle of the 40x40 icon inside the 48x48 holder (our 44x44 glow fits with a nudge of (0,-1)).
    private static readonly Vector2 IconMiddle = new(24f, 23f);
    private const float IconSize = 40f;
    private const int PicturesPerFrame = 2;

    private sealed class Entry
    {
        public required OwnPiece Back;
        public required OwnPiece Fill;
        public required OwnText Text;
        public nint Holder;
        public long GlowStamp;

        public bool AnyGone => Back.Gone || Fill.Gone || Text.AnyGone;
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly Dictionary<(BarRule Rule, int Hotbar, uint Slot), Entry> shown = new();
    private readonly HashSet<string> loggedErrors = new();

    // Not a setting: every bar of the current job runs on a made-up 20 seconds.
    public bool Test;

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
                    if (!rule.Enabled || rule.Job != job || rule.Actions == "")
                        continue;

                    var value = Test ? TestValue() : plugin.RuleEngine.Measure(rule);
                    if (!value.Show)
                        continue;

                    var look = config.BarPresets.Find(p => p.Id == rule.PresetId) ?? (config.BarPresets.Count > 0 ? config.BarPresets[0] : new BarPreset());
                    foreach (var (hotbar, slot) in plugin.SlotLocator.Find(plugin.RuleEngine.ActionIdsOf(rule.Actions), true))
                    {
                        var key = (rule, hotbar, slot);
                        if (Show(key, value, look))
                            wanted.Add(key);
                    }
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

    private static BarValue TestValue()
    {
        const float Full = 20f;
        return new BarValue(true, Full - Environment.TickCount64 % 20_000 / 1000f, Full, true, "Test.");
    }

    private bool Show((BarRule Rule, int Hotbar, uint Slot) key, BarValue value, BarPreset look)
    {
        try
        {
            var holder = GlowPieces.FindHolder(key.Hotbar, key.Slot);
            if (holder == null)
                return false;

            // Start over if the game rebuilt the slot, or if a glow was added after us (it would cover the bar).
            var glow = plugin.GlowPieces.StampOf(key.Hotbar, key.Slot);
            if (shown.TryGetValue(key, out var entry) && (entry.AnyGone || entry.Holder != (nint)holder || glow > entry.GlowStamp))
            {
                Remove(key);
                entry = null;
            }

            if (entry == null)
            {
                entry = new Entry { Back = NewPiece(), Fill = NewPiece(), Text = NewText(), Holder = (nint)holder, GlowStamp = glow };
                entry.Text.KeepsOld = true; // a timer: better the last number for a moment than nothing
                shown[key] = entry;         // first, so it is cleaned up if attaching fails
                entry.Back.AttachNode(holder);
                entry.Fill.AttachNode(holder);
                entry.Text.AttachNode(holder);
            }

            Layout(entry, value, look);
            return true;
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"HotbarBars: failed on hotbar {key.Hotbar} slot node {key.Slot}.");
            return false; // removed by the caller
        }
    }

    private void Layout(Entry entry, BarValue value, BarPreset look)
    {
        var w = Math.Clamp(look.Width, 2, 200);
        var h = Math.Clamp(look.Height, 2, 100);
        var pad = Math.Clamp(look.Padding, 0, (Math.Min(w, h) - 1) / 2);
        var top = look.Anchor switch
        {
            BarAnchor.Top => IconMiddle.Y - IconSize / 2f,
            BarAnchor.Bottom => IconMiddle.Y + IconSize / 2f - h,
            _ => IconMiddle.Y - h / 2f,
        };
        var corner = new Vector2(MathF.Round(IconMiddle.X - w / 2f + look.X), MathF.Round(top + look.Y));

        Look(entry.Back, corner, new Vector2(w, h), 1f, look.BackColor);
        entry.Back.IsVisible = true;

        var part = value.Full > 0f ? Math.Clamp(value.Value / value.Full, 0f, 1f) : 1f;
        if (look.FillUp && value.IsTime)
            part = 1f - part;
        var inner = w - 2 * pad;
        var fill = inner * part;
        Look(entry.Fill, corner + new Vector2(pad + (look.FromRight ? inner - fill : 0f), pad), new Vector2(MathF.Max(fill, 0.1f), h - 2 * pad), 1f, look.FillColor);
        entry.Fill.IsVisible = fill >= 0.1f;

        var text = look.Text;
        var shownText = TextOf(value, look);
        if (!text.Show || shownText == "")
        {
            entry.Text.Hide();
            return;
        }

        var alignment = look.TextPlace switch
        {
            BarTextPlace.Left => AlignmentType.Left,
            BarTextPlace.Right => AlignmentType.Right,
            _ => AlignmentType.Center,
        };
        var inset = look.TextPlace == BarTextPlace.Center ? 0 : Math.Clamp(text.Inset, 0, w / 2);
        texts.Update(entry.Text, corner + new Vector2(inset + look.TextX, look.TextY), new Vector2(MathF.Max(1f, w - 2 * inset), h), 1f, alignment, shownText,
            text.Size, text.Font, text.Bold, text.Color, text.OutlineColor);
    }

    private static string TextOf(BarValue value, BarPreset look)
    {
        if (value.IsTime)
            return look.Tenths && value.Value < 10f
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
            if (!entry.Fill.Gone) entry.Fill.Dispose();
            if (!entry.Back.Gone) entry.Back.Dispose();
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
