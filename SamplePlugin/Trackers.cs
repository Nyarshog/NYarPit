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
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// Holds one tracker, in one of KamiToolKit's own see-through game windows.
public sealed class TrackerNode(OverlayLayer layer) : OverlayNode
{
    public override OverlayLayer OverlayLayer => layer;
    protected override void OnUpdate() { }
}

// Trackers tab: icons and progress bars on the screen, made of our own native pieces. No game piece is touched.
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
        public OwnPiece? Back, Fill; // bars only, like the name
        public OwnText? Name;
        public readonly List<OwnPiece> Ticks = [];
        // One see-through holder per layer, attached back to front.
        public readonly Dictionary<TrackerPart, ResNode> Holders = [];
        // What cannot change on existing pieces: made again if any of it does.
        public (bool ClickThrough, OverlayLayer Layer, TrackerKind Kind, int Order) Made;

        public bool AnyGone => Slot is { AnyGone: true } || Glow is { Gone: true } || Back is { Gone: true } || Fill is { Gone: true } || Name is { AnyGone: true } || Ticks.Exists(t => t.Gone);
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

        var offsets = RowOffsets(members.Select(m => IsColumn(group.Growth) ? m.Tracker.ScreenSize().Y : m.Tracker.ScreenSize().X).ToList(), group.Growth, group.Gap);
        for (var i = 0; i < members.Count; i++)
            places.Add((members[i], origin + offsets[i]));
    }

    private static bool IsColumn(DebuffGrowth growth) => growth is DebuffGrowth.Up or DebuffGrowth.Down or DebuffGrowth.CenteredColumn;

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
        var value = BarValue.No("");
        if (runs)
        {
            value = plugin.RuleEngine.Measure(tracker, job);
            if (IsWanted(tracker, value) && (tracker.Conditions.Count == 0 || plugin.RuleEngine.EvaluateAll(tracker.Conditions).ShouldGlow))
            {
                var glow = tracker.Glow && (tracker.GlowConditions.Count == 0 || plugin.RuleEngine.EvaluateAll(tracker.GlowConditions).ShouldGlow);
                return new Shown(tracker, value, picture, value.Show, glow, false);
            }
        }

        // Being set up: a made-up value.
        return open ? new Shown(tracker, Example(tracker, value), picture, true, tracker.Glow, true) : null;
    }

    // Runs over the real full time or amount if that is known, so ticks are where they will be.
    public static BarValue Example(Tracker tracker, BarValue measured)
    {
        var isAmount = tracker.Source.Type == ConditionType.Gauge && !measured.IsTime;
        var full = tracker.Full > 0f ? tracker.Full : measured.Full > 0f ? measured.Full : isAmount ? 100f : 20f;
        var seconds = isAmount ? 20f : full;
        var left = 1f - (float)(Environment.TickCount64 / 1000.0 % seconds / seconds);
        return new BarValue(true, full * left, full, !isAmount, "Example.", Stacks: isAmount ? (int)(full * left) : 2);
    }

    // The time or amount on a bar: "0" while nothing is there, unless that is switched off.
    public static string BarTextOf(BarValue value, bool tenths, bool hideAtZero)
    {
        var isZero = !value.Show || (!value.IsTime && (int)value.Value == 0);
        return !isZero ? HotbarBars.TextOf(value, tenths) : hideAtZero ? "" : "0";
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
            var order = tracker.LayerOrder();
            var made = (tracker.ClickThrough, plugin.Configuration.TrackerLayer, tracker.Kind, order.Aggregate(0, (sum, part) => sum * 8 + (int)part));
            if (entries.TryGetValue(tracker, out var entry) && (entry.AnyGone || entry.Made != made))
            {
                Remove(tracker);
                entry = null;
            }

            if (entry == null)
            {
                if (newLeft-- <= 0)
                    return false;
                entry = Create(tracker, made);
            }

            var look = tracker.Look;
            var size = tracker.ScreenSize();
            var corner = new Vector2(MathF.Round(middle.X - size.X / 2f), MathF.Round(middle.Y - size.Y / 2f));
            if (entry.Node.Position != corner)
                entry.Node.Position = corner;
            if (entry.Node.Size != size)
                entry.Node.Size = size;
            entry.Node.Alpha = Math.Clamp(tracker.Opacity * (shown.Active ? 1f : tracker.InactiveOpacity), 0f, 1f);

            // Attached as soon as KamiToolKit's window is ready.
            var native = (AtkResNode*)entry.Node.Node;
            if (native == null || native->ParentNode == null)
                return true;
            if (entry.Slot == null)
                MakePieces(entry, tracker.Kind, order);

            if (tracker.Kind == TrackerKind.Bar)
            {
                LayoutBar(entry, shown, size);
            }
            else
            {
                icons.LayoutSquare(entry.Slot!, AsIcon(shown), Vector2.Zero, 1f, 0f, 0f, look, false);
                var time = look.ShowTime && shown.Value is { Show: true, IsTime: true } ? HotbarBars.TextOf(shown.Value, tracker.Tenths) : "";
                icons.IconText(entry.Slot!.Time, time, Vector2.Zero, 1f, Vector2.Zero, size, look.TimeAnchor, look.TimeX, look.TimeY, look.TimeSize, look.TimeFont, look.TimeBold);
            }
            ShowGlow(entry, shown, size);

            if (entry.ClickZone != null)
            {
                if (entry.ClickZone.Size != size)
                    entry.ClickZone.Size = size;
                if (!entry.ClickZone.IsVisible)
                    entry.ClickZone.IsVisible = true;
            }
            return true;
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"Trackers: \"{tracker.Name}\" failed.");
            if (entries.TryGetValue(tracker, out var broken) && broken.Slot == null)
                Remove(tracker); // half made: start over
            return false;
        }
    }

    private static void MakePieces(Entry entry, TrackerKind kind, TrackerPart[] order)
    {
        foreach (var part in order)
        {
            var holder = new ResNode { IsVisible = true };
            entry.Holders[part] = holder;
            holder.AttachNode(entry.Node);
        }

        if (kind == TrackerKind.Bar)
        {
            entry.Back = NewPiece();
            entry.Fill = NewPiece();
            entry.Name = NewText();
            entry.Back.IsVisible = entry.Fill.IsVisible = false;
            entry.Back.AttachNode(HolderOf(entry, TrackerPart.Bar), NodePosition.AsLastChild);
            entry.Fill.AttachNode(HolderOf(entry, TrackerPart.Bar), NodePosition.AsLastChild);
            entry.Name.AttachNode(HolderOf(entry, TrackerPart.Text), NodePosition.AsLastChild);
        }
        entry.Slot = AuraIcons.NewSlot(HolderOf(entry, TrackerPart.Icon), NodePosition.AsLastChild, true, HolderOf(entry, TrackerPart.Swipe), HolderOf(entry, TrackerPart.Text));
    }

    private static AtkResNode* HolderOf(Entry entry, TrackerPart part) => (AtkResNode*)entry.Holders[part].Node;

    // Left to right: where the icon (0 = none) and the bar start, and how wide the bar is.
    public static (float IconX, float BarX, float BarWidth) BarPlaces(TrackerBar bar, Vector2 size)
    {
        if (!bar.ShowIcon)
            return (0f, 0f, size.X);
        var taken = MathF.Min(size.Y + Math.Max(0, bar.IconGap), size.X - 2f);
        return bar.IconRight ? (size.X - size.Y, 0f, size.X - taken) : (0f, taken, size.X - taken);
    }

    // How much of the bar is filled, 0 to 1. Nothing active: empty. An aura without a timer: full.
    public static float PartFilled(BarValue value, bool fillUp)
    {
        if (!value.Show)
            return 0f;
        var part = value.Full > 0f ? Math.Clamp(value.Value / value.Full, 0f, 1f) : 1f;
        return fillUp && value.IsTime ? 1f - part : part;
    }

    // Where a tick is from the left of the bar's inside, 0 to 1, following the end of the fill. Null: not on this bar.
    public static float? TickPlace(TrackerTick tick, Tracker tracker, BarValue value)
    {
        var bar = tracker.Bar;
        float part;
        if (tick.Unit == TickUnit.Percent)
        {
            part = tick.At / 100f;
        }
        else
        {
            // An aura without a timer has no seconds.
            if (value.Show && !value.IsTime && tracker.Source.Type == ConditionType.Aura)
                return null;
            var full = value.Full > 0f ? value.Full : tracker.Full;
            if (full <= 0f)
                return null;
            part = tick.At / full;
        }
        if (part is < 0f or > 1f)
            return null;
        if (bar.FillUp && value.IsTime)
            part = 1f - part;
        return bar.FromRight ? 1f - part : part;
    }

    private static void LayoutTicks(Entry entry, Tracker tracker, BarValue value, Vector2 corner, Vector2 inside)
    {
        var ticks = tracker.Bar.Ticks;
        for (var i = 0; i < Math.Max(ticks.Count, entry.Ticks.Count); i++)
        {
            var place = i < ticks.Count && ticks[i].Show ? TickPlace(ticks[i], tracker, value) : null;
            if (place == null)
            {
                if (i < entry.Ticks.Count)
                    entry.Ticks[i].IsVisible = false;
                continue;
            }

            while (entry.Ticks.Count <= i)
            {
                var piece = NewPiece();
                entry.Ticks.Add(piece); // first, so it is cleaned up if attaching fails
                piece.IsVisible = false;
                piece.AttachNode(HolderOf(entry, TrackerPart.Tick), NodePosition.AsLastChild);
            }
            var tick = ticks[i];
            var wide = Math.Clamp(tick.Thickness, 1, Math.Max(1, (int)inside.X));
            var tall = MathF.Max(1f, MathF.Round(inside.Y * Math.Clamp(tick.LengthPercent, 1, 100) / 100f));
            // Whole pixels, and never sticking out of the bar.
            var x = Math.Clamp(MathF.Round(inside.X * place.Value - wide / 2f), 0f, MathF.Max(0f, inside.X - wide));
            Look(entry.Ticks[i], corner + new Vector2(x, MathF.Floor((inside.Y - tall) / 2f)), new Vector2(wide, tall), 1f, tick.Color);
            entry.Ticks[i].IsVisible = true;
        }
    }

    private void LayoutBar(Entry entry, Shown shown, Vector2 size)
    {
        var (tracker, bar, look, value, slot) = (shown.Tracker, shown.Tracker.Bar, shown.Tracker.Look, shown.Value, entry.Slot!);
        var (iconX, barX, width) = BarPlaces(bar, size);

        // The amount of a resource is the bar's own text already.
        var icon = AsIcon(shown);
        if (tracker.Source.Type == ConditionType.Gauge)
            icon = icon with { Stacks = 0 };
        if (bar.ShowIcon)
        {
            icons.LayoutSquare(slot, icon, Vector2.Zero, 1f, iconX, 0f, look, false, (int)size.Y);
        }
        else
        {
            slot.Border!.IsVisible = slot.Square!.IsVisible = slot.Swipe!.IsVisible = false;
            icons.IconText(slot.Stacks!, icon.Stacks == 0 || !look.ShowStacks ? "" : icon.Stacks.ToString(), Vector2.Zero, 1f, Vector2.Zero, size, look.StackAnchor, look.StackX, look.StackY, look.StackSize, look.StackFont, look.StackBold);
        }

        Look(entry.Back!, new Vector2(barX, 0f), new Vector2(width, size.Y), 1f, bar.BackColor);
        entry.Back!.IsVisible = true;
        var pad = Math.Clamp(bar.Padding, 0, (int)(MathF.Min(width, size.Y) - 1f) / 2);
        var inner = width - 2 * pad;
        var fill = inner * PartFilled(value, bar.FillUp);
        Look(entry.Fill!, new Vector2(barX + pad + (bar.FromRight ? inner - fill : 0f), pad), new Vector2(MathF.Max(fill, 0.1f), size.Y - 2 * pad), 1f, bar.FillColor);
        entry.Fill!.IsVisible = fill >= 0.1f;
        LayoutTicks(entry, tracker, value, new Vector2(barX + pad, pad), new Vector2(inner, size.Y - 2 * pad));

        BarText(entry.Name!, bar.NameText, bar.NamePlace, bar.NameX, bar.NameY, tracker.Name);
        BarText(slot.Time, bar.TimeText, bar.TimePlace, bar.TimeX, bar.TimeY, BarTextOf(value, tracker.Tenths, bar.TimeHideAtZero));

        void BarText(OwnText node, NameplateText text, BarTextPlace place, int x, int y, string words)
        {
            if (!text.Show || words == "")
            {
                node.Hide();
                return;
            }
            var inset = place == BarTextPlace.Center ? 0f : Math.Clamp(text.Inset, 0, (int)width / 2);
            texts.Update(node, new Vector2(barX + inset + x, y), new Vector2(MathF.Max(1f, width - 2 * inset), size.Y), 1f, HotbarBars.AlignmentOf(place), words,
                text.Size, text.Font, text.Bold, text.Color, text.OutlineColor);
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

    private Entry Create(Tracker tracker, (bool ClickThrough, OverlayLayer Layer, TrackerKind Kind, int Order) made)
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

        var entry = new Entry { Node = new TrackerNode(made.Layer) { Size = tracker.ScreenSize() }, Made = made };
        entries[tracker] = entry; // first, so it is cleaned up if something below fails
        if (!tracker.ClickThrough)
        {
            entry.ClickZone = new CollisionNode { Size = tracker.ScreenSize() };
            entry.ClickZone.AddEvent(AtkEventType.MouseClick, () => { }); // catches the click
            entry.ClickZone.TextTooltip = new Lumina.Text.SeStringBuilder().Append(tracker.Name).ToReadOnlySeString();
            entry.ClickZone.AttachNode(entry.Node);
        }
        controller.AddNode(entry.Node);
        return entry;
    }

    private void ShowGlow(Entry entry, Shown shown, Vector2 size)
    {
        var preset = shown.Glow ? GlowPresetOf(shown.Tracker) : null;
        var isBar = shown.Tracker.Kind == TrackerKind.Bar;
        if (isBar)
            preset = preset?.Around((int)size.X, (int)size.Y);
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
                entry.Glow.AttachNode(HolderOf(entry, TrackerPart.Glow), NodePosition.AsLastChild);
            }
        }
        if (entry.Glow == null)
            return;

        // Presets are made for a 40x40 icon inside a 48x48 button: larger with the icon, but not thicker around a bar.
        GlowPieces.ApplyLook(entry.Glow, entry.GlowSheet, preset, size / 2f, isBar ? 1f : size.X / HotbarBars.IconSize);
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
        entry.Name?.Hide();
        foreach (var tick in entry.Ticks)
            if (!tick.Gone)
                tick.IsVisible = false;
        if (entry.Back is { Gone: false })
            entry.Back.IsVisible = false;
        if (entry.Fill is { Gone: false })
            entry.Fill.IsVisible = false;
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
            entry.Name?.DisposeAll();
            foreach (var tick in entry.Ticks)
                if (!tick.Gone)
                    tick.Dispose();
            if (entry.Fill is { Gone: false })
                entry.Fill.Dispose();
            if (entry.Back is { Gone: false })
                entry.Back.Dispose();
            foreach (var holder in entry.Holders.Values)
                holder.Dispose();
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
