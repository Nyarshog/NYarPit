using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Overlays.UiOverlay;

namespace SamplePlugin;

// Holds one tracker, in one of KamiToolKit's own see-through game windows.
public sealed class TrackerNode(OverlayLayer layer) : OverlayNode
{
    public override OverlayLayer OverlayLayer => layer;
    protected override void OnUpdate() { }
}

// Trackers tab: icons on the screen, made of our own native pieces. No game piece is touched.
// Everything runs on the game's main thread (Framework.Update).
public sealed unsafe class Trackers : IDisposable
{
    // KamiToolKit's windows, back to front (OverlayLayer.cs in its source). It leaves them open when a plugin unloads, on
    // purpose (shared between plugins); our pieces are removed first. Opened when the first tracker is shown.
    private static readonly string[] WindowNames = ["KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private const int PicturesPerFrame = 3;
    private const int NewPerFrame = 4;
    private const int GlowRebuildMs = 300;
    private const int PreviewMs = 500;

    private sealed class Entry
    {
        public required TrackerNode Node;
        public CollisionNode? ClickZone;
        public DebuffSlot? Slot;
        public OwnPiece? Glow;
        public AntSheet.Sheet? GlowSheet;
        public string GlowSource = "";
        public long GlowMadeAt;
        public bool ClickThrough;
        public OverlayLayer Layer;

        public bool AnyGone => Slot is { AnyGone: true } || Glow is { Gone: true };
    }

    // What a tracker shows this frame.
    private readonly record struct Shown(Tracker Tracker, BarValue Value, uint Picture, bool Active, bool Glow, bool IsTest);

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly AuraIcons icons;
    private readonly Dictionary<Tracker, Entry> entries = [];
    private readonly HashSet<string> loggedErrors = [];
    private readonly Dictionary<string, uint> pictures = new(StringComparer.OrdinalIgnoreCase);
    private OverlayController? controller;
    private bool failed;

    // Not settings. Unlocked: all show, and TrackerMover lets them be dragged.
    public bool Unlocked;
    private string previewed = ""; // a tracker or group open in the settings window: always shown
    private long previewedAt;

    public Trackers(Plugin plugin)
    {
        this.plugin = plugin;
        icons = new AuraIcons(texts);
        // Registered before KamiToolKit's own listeners (made later), so our pieces are gone before the windows are.
        foreach (var name in WindowNames.Prepend("NamePlate"))
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnWindowsClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindowsClosing);
        RemoveAll();
        try
        {
            controller?.Dispose();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Trackers: closing down failed.");
        }
        icons.Dispose();
        texts.Dispose();
    }

    public bool Failed => failed;

    // Called by the settings window while it shows this tracker or group.
    public void Preview(string id) => (previewed, previewedAt) = (id, Environment.TickCount64);

    // Where X/Y 0,0 is.
    public static Vector2 ScreenMiddle
    {
        get
        {
            var stage = AtkStage.Instance();
            return stage == null ? Vector2.Zero : new Vector2(MathF.Round(stage->ScreenSize.Width / 2f), MathF.Round(stage->ScreenSize.Height / 2f));
        }
    }

    private void OnWindowsClosing(AddonEvent type, AddonArgs args) => RemoveAll();

    private void OnUpdate(IFramework framework)
    {
        var config = plugin.Configuration;
        var job = RuleEngine.CurrentJob();
        if (!config.TrackersEnabled || failed || !Plugin.KamiReady || job == "" || Plugin.ObjectTable.LocalPlayer == null)
        {
            RemoveAll();
            return;
        }

        try
        {
            texts.NewFrame(PicturesPerFrame);
            var places = new List<(Shown Shown, Vector2 Middle)>();
            foreach (var group in config.TrackerGroups)
                PlaceGroup(group, job, places);
            foreach (var tracker in config.Trackers)
            {
                // Not in a group, or in one that is gone.
                if (!config.TrackerGroups.Exists(g => g.Id == tracker.GroupId) && WhatToShow(tracker, null, job) is { } shown)
                    places.Add((shown, new Vector2(tracker.X, tracker.Y)));
            }

            var newLeft = NewPerFrame;
            var middle = ScreenMiddle;
            var wanted = new HashSet<Tracker>();
            foreach (var (shown, place) in places)
            {
                if (Show(shown, middle + place, ref newLeft))
                    wanted.Add(shown.Tracker);
            }

            foreach (var (tracker, entry) in entries.ToList())
            {
                // Hidden ones are kept for the next time, deleted ones are not.
                if (!config.Trackers.Contains(tracker))
                    Remove(tracker);
                else if (!wanted.Contains(tracker))
                    Hide(entry);
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "Trackers: update failed.");
        }
    }

    // ---------- What shows, and where ----------

    private void PlaceGroup(TrackerGroup group, string job, List<(Shown, Vector2)> places)
    {
        var members = plugin.Configuration.Trackers.Where(t => t.GroupId == group.Id).Select(t => WhatToShow(t, group, job)).Where(s => s != null).Select(s => s!.Value).ToList();
        var origin = new Vector2(group.X, group.Y);
        if (group.Layout == TrackerLayout.Free)
        {
            places.AddRange(members.Select(m => (m, origin + new Vector2(m.Tracker.X, m.Tracker.Y))));
            return;
        }

        var offsets = RowOffsets(members.Select(m => (float)m.Tracker.Look.Size).ToList(), group.Growth, group.Gap);
        for (var i = 0; i < members.Count; i++)
            places.Add((members[i], origin + offsets[i]));
    }

    // The middle of each icon of a row or column, from the group's place. Not centered: the first icon is on that place.
    public static List<Vector2> RowOffsets(List<float> sizes, DebuffGrowth growth, int gap)
    {
        var result = new List<Vector2>();
        var centered = growth is DebuffGrowth.CenteredRow or DebuffGrowth.CenteredColumn;
        var at = sizes.Count == 0 ? 0f : centered ? -MathF.Floor((sizes.Sum() + gap * (sizes.Count - 1)) / 2f) : -sizes[0] / 2f;
        foreach (var size in sizes)
        {
            var along = at + size / 2f;
            result.Add(growth switch
            {
                DebuffGrowth.Left => new Vector2(-along, 0f),
                DebuffGrowth.Up => new Vector2(0f, -along),
                DebuffGrowth.Down or DebuffGrowth.CenteredColumn => new Vector2(0f, along),
                _ => new Vector2(along, 0f),
            });
            at += size + gap;
        }
        return result;
    }

    private Shown? WhatToShow(Tracker tracker, TrackerGroup? group, string job)
    {
        var open = Unlocked || (Environment.TickCount64 - previewedAt < PreviewMs && (previewed == tracker.Id || (group != null && previewed == group.Id)));
        var runs = tracker.Enabled && group is not { Enabled: false } && JobFits(tracker, group, job);
        if (!runs && !open)
            return null;

        var picture = PictureOf(tracker);
        if (runs)
        {
            var value = plugin.RuleEngine.Measure(tracker, job);
            if (IsWanted(tracker, value) && (tracker.Conditions.Count == 0 || plugin.RuleEngine.EvaluateAll(tracker.Conditions).ShouldGlow))
            {
                var glow = tracker.Glow && (tracker.GlowConditions.Count == 0 || plugin.RuleEngine.EvaluateAll(tracker.GlowConditions).ShouldGlow);
                return new Shown(tracker, value, picture, value.Show, glow, false);
            }
        }

        // Being set up: a made-up 20 seconds.
        return open ? new Shown(tracker, HotbarBars.TestValue() with { Stacks = 2 }, picture, true, tracker.Glow, true) : null;
    }

    public static bool JobFits(Tracker tracker, TrackerGroup? group, string job)
        => (tracker.Job == "" || tracker.Job == job) && (group == null || group.Job == "" || group.Job == job);

    public static bool IsWanted(Tracker tracker, BarValue value) => tracker.ShowWhen switch
    {
        TrackerShow.Active => value.Show,
        TrackerShow.Inactive => value.Absent,
        _ => value.Show || value.Known,
    };

    // The icon number chosen by hand, or that of what it follows. 0 = none found.
    public uint PictureOf(Tracker tracker)
    {
        var wanted = tracker.Picture.Trim();
        if (wanted == "")
            return plugin.RuleEngine.PictureOf(tracker.Source);
        if (pictures.TryGetValue(wanted, out var known))
            return known;
        var icon = uint.TryParse(wanted, out var number) ? number : plugin.RuleEngine.PictureOf(wanted);
        return pictures[wanted] = icon;
    }

    // ---------- Our pieces ----------

    private bool Show(Shown shown, Vector2 middle, ref int newLeft)
    {
        var tracker = shown.Tracker;
        try
        {
            var layer = plugin.Configuration.TrackerLayer;
            if (entries.TryGetValue(tracker, out var entry) && (entry.AnyGone || entry.ClickThrough != tracker.ClickThrough || entry.Layer != layer))
            {
                Remove(tracker);
                entry = null;
            }

            if (entry == null)
            {
                if (newLeft-- <= 0)
                    return false;
                entry = Create(tracker, layer);
            }

            var look = tracker.Look;
            var size = look.Size;
            var corner = new Vector2(MathF.Round(middle.X - size / 2f), MathF.Round(middle.Y - size / 2f));
            if (entry.Node.Position != corner)
                entry.Node.Position = corner;
            if (entry.Node.Size != new Vector2(size))
                entry.Node.Size = new Vector2(size);
            entry.Node.Alpha = Math.Clamp(tracker.Opacity * (shown.Active ? 1f : tracker.InactiveOpacity), 0f, 1f);

            // Attached as soon as KamiToolKit's window is ready.
            var native = (AtkResNode*)entry.Node.Node;
            if (native == null || native->ParentNode == null)
                return true;
            entry.Slot ??= AuraIcons.NewSlot(native, NodePosition.AsLastChild, true);

            icons.LayoutSquare(entry.Slot, AsIcon(shown), Vector2.Zero, 1f, 0f, 0f, look, false);
            var time = look.ShowTime && shown.Value is { Show: true, IsTime: true } ? HotbarBars.TextOf(shown.Value, tracker.Tenths) : "";
            icons.IconText(entry.Slot.Time, time, Vector2.Zero, 1f, Vector2.Zero, new Vector2(size), look.TimeAnchor, look.TimeX, look.TimeY, look.TimeSize, look.TimeFont, look.TimeBold);
            ShowGlow(entry, native, shown);

            if (entry.ClickZone != null)
            {
                if (entry.ClickZone.Size != new Vector2(size))
                    entry.ClickZone.Size = new Vector2(size);
                if (!entry.ClickZone.IsVisible)
                    entry.ClickZone.IsVisible = true;
            }
            return true;
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"Trackers: \"{tracker.Name}\" failed.");
            return false;
        }
    }

    private static ShownDebuff AsIcon(Shown shown)
    {
        var value = shown.Value;
        // The status icon that is really there, unless a picture was chosen by hand.
        var own = shown.Tracker.Picture.Trim() != "" || value.Icon == 0;
        var first = own ? shown.Picture : value.Icon;
        // No swipe for auras without a timer, and for anything not active.
        var swipes = value.Show && (value.IsTime || shown.Tracker.Source.Type == ConditionType.Gauge);
        return new ShownDebuff(first, first, value.Stacks, own ? 0 : value.MaxStacks, swipes ? value.Value : 0f, swipes ? value.Full : 0f);
    }

    private Entry Create(Tracker tracker, OverlayLayer layer)
    {
        if (controller == null)
        {
            controller = new OverlayController();
            controller.EnableAsync().ContinueWith(t =>
            {
                if (t.Exception == null)
                    return;
                failed = true;
                Plugin.Log.Error(t.Exception, "Trackers: KamiToolKit could not open its windows.");
            });
        }

        var entry = new Entry { Node = new TrackerNode(layer) { Size = new Vector2(tracker.Look.Size) }, ClickThrough = tracker.ClickThrough, Layer = layer };
        entries[tracker] = entry; // first, so it is cleaned up if something below fails
        if (!tracker.ClickThrough)
        {
            entry.ClickZone = new CollisionNode { Size = new Vector2(tracker.Look.Size) };
            entry.ClickZone.AddEvent(AtkEventType.MouseClick, () => { }); // catches the click
            entry.ClickZone.TextTooltip = new Lumina.Text.SeStringBuilder().Append(tracker.Name).ToReadOnlySeString();
            entry.ClickZone.AttachNode(entry.Node);
        }
        controller.AddNode(entry.Node);
        return entry;
    }

    private void ShowGlow(Entry entry, AtkResNode* parent, Shown shown)
    {
        var preset = shown.Glow ? GlowPresetOf(shown.Tracker) : null;
        if (preset == null)
        {
            if (entry.Glow is { Gone: false })
                entry.Glow.IsVisible = false;
            return;
        }

        // Another image or shape: made again, but not at every step of a slider.
        var source = GlowPieces.SourceOf(preset);
        var now = Environment.TickCount64;
        if (entry.GlowSource != source && now - entry.GlowMadeAt >= GlowRebuildMs)
        {
            if (entry.Glow is { Gone: false })
                entry.Glow.Dispose();
            entry.Glow = null;
            entry.GlowSource = source;
            entry.GlowMadeAt = now;
            if (GlowPieces.MakeNode(preset) is { } made)
            {
                (entry.Glow, entry.GlowSheet) = made;
                entry.Glow.AttachNode(parent, NodePosition.AsLastChild);
            }
        }
        if (entry.Glow == null)
            return;

        // Presets are made for a 40x40 icon inside a 48x48 button.
        var size = shown.Tracker.Look.Size;
        GlowPieces.ApplyLook(entry.Glow, entry.GlowSheet, preset, new Vector2(size / 2f), size / HotbarBars.IconSize);
        entry.Glow.IsVisible = true;
    }

    // "Game ants" presets recolor the game's own ants, which a tracker does not have.
    public static bool CanGlow(AppearancePreset preset) => preset.ImageMode != GlowImageMode.GameAnts;

    private AppearancePreset? GlowPresetOf(Tracker tracker)
    {
        var presets = plugin.Configuration.Presets;
        return presets.Find(p => p.Id == tracker.GlowPresetId && CanGlow(p)) ?? presets.Find(CanGlow);
    }

    private static void Hide(Entry entry)
    {
        entry.Slot?.Hide();
        if (entry.Glow is { Gone: false })
            entry.Glow.IsVisible = false;
        if (entry.ClickZone is { IsVisible: true })
            entry.ClickZone.IsVisible = false;
    }

    private void RemoveAll()
    {
        foreach (var tracker in entries.Keys.ToList())
            Remove(tracker);
    }

    private void Remove(Tracker tracker)
    {
        if (!entries.Remove(tracker, out var entry))
            return;
        try
        {
            // Front to back: our pieces first, then what holds them.
            if (entry.Glow is { Gone: false })
                entry.Glow.Dispose();
            entry.Slot?.DisposeAll();
            entry.ClickZone?.Dispose();
            controller?.RemoveNode(entry.Node);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "Trackers: removing a tracker failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
