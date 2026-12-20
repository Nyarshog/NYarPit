using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace NYarPit;

// Saved in the settings file: never reorder, only add at the end.
// Active: the aura is there / the action is on cooldown / the resource is above 0. Inactive: the opposite.
public enum TrackerShow { Active = 0, Inactive = 1, Always = 2 }
public enum TrackerLayout { Free = 0, Row = 1 }
public enum TrackerKind { Icon = 0, Bar = 1 }
// The layers of a tracker.
public enum TrackerPart { Icon = 0, Bar = 1, Swipe = 2, Text = 3, Glow = 4, Tick = 5 }
// Where a tick is: at a time left (or an amount), or at a part of the full bar.
public enum TickUnit { Value = 0, Percent = 1 }

// Trackers tab: a place on the screen for several trackers.
[Serializable]
public class TrackerGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "New group";
    public bool Enabled { get; set; } = true;
    public bool Folded { get; set; } = false; // in the list of the settings window
    // Job abbreviation; "" = every job. Replaces the job of each tracker in it.
    public string Job { get; set; } = "";
    // From the middle of the screen, in pixels.
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    // Free: each tracker has its own place, from the group's. Row: lined up, only those showing take a place.
    public TrackerLayout Layout { get; set; } = TrackerLayout.Row;
    public DebuffGrowth Growth { get; set; } = DebuffGrowth.CenteredRow;
    public int Gap { get; set; } = 4;
}

// A line on the bar, to see a moment coming. The end of the fill touches it when that much is left.
[Serializable]
public class TrackerTick
{
    public bool Show { get; set; } = true;
    public TickUnit Unit { get; set; } = TickUnit.Value;
    public float At { get; set; } = 5f;
    public int Thickness { get; set; } = 2;
    public int LengthPercent { get; set; } = 100; // of the bar's inside, centered
    public Vector4 Color { get; set; } = new(1f, 1f, 1f, 1f);
}

// The progress bar of a tracker (kind Bar). Sizes in pixels.
[Serializable]
public class TrackerBar
{
    // The whole thing, icon included.
    public int Width { get; set; } = 200;
    public int Height { get; set; } = 24;
    public int Padding { get; set; } = 1;
    public Vector4 BackColor { get; set; } = DefaultColors.Back;
    public Vector4 FillColor { get; set; } = new(0xE9 / 255f, 0x72 / 255f, 0x72 / 255f, 1f);
    public bool FromRight { get; set; } = false;
    // Off: empties as the time runs out. On: fills up instead.
    public bool FillUp { get; set; } = false;
    // As tall as the bar, with the picture, border and swipe of the tracker.
    public bool ShowIcon { get; set; } = true;
    public bool IconRight { get; set; } = false;
    public int IconGap { get; set; } = 0;
    // Content and shortening are not used here.
    public NameplateText NameText { get; set; } = new() { Size = 12, Font = NameplateFont.Overpass, Inset = 5 };
    public BarTextPlace NamePlace { get; set; } = BarTextPlace.Left;
    public int NameX { get; set; } = 0;
    public int NameY { get; set; } = 0;
    // The time left, or the amount of a resource.
    public NameplateText TimeText { get; set; } = new() { Size = 12, Font = NameplateFont.Overpass, Inset = 5 };
    public BarTextPlace TimePlace { get; set; } = BarTextPlace.Right;
    public int TimeX { get; set; } = 0;
    public int TimeY { get; set; } = 0;
    // Off: "0" while nothing is left.
    public bool TimeHideAtZero { get; set; } = false;
    public List<TrackerTick> Ticks { get; set; } = new();
}

// One icon or progress bar on the screen that follows an aura, a cooldown or a resource.
[Serializable]
public class Tracker
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "New tracker";
    public bool Enabled { get; set; } = true;
    public string GroupId { get; set; } = ""; // "" = not in a group
    public string Job { get; set; } = "";     // "" = every job
    public TrackerKind Kind { get; set; } = TrackerKind.Icon;
    public TrackerBar Bar { get; set; } = new();
    // Back to front. An array: a list would get the saved layers added to the default ones when loading.
    public TrackerPart[] Layers { get; set; } = [.. DefaultLayers];
    private static readonly TrackerPart[] DefaultLayers = [TrackerPart.Icon, TrackerPart.Bar, TrackerPart.Tick, TrackerPart.Swipe, TrackerPart.Text, TrackerPart.Glow];

    // On the screen, in pixels.
    public Vector2 ScreenSize() => Kind == TrackerKind.Bar ? new Vector2(Math.Clamp(Bar.Width, 8, 1000), Math.Clamp(Bar.Height, 4, 200)) : new Vector2(Look.Size);

    // Each layer exactly once, whatever was saved.
    public TrackerPart[] LayerOrder()
    {
        if (Layers != null && Layers.Length == DefaultLayers.Length && DefaultLayers.All(Layers.Contains))
            return Layers;
        var order = (Layers ?? []).Where(DefaultLayers.Contains).Distinct().ToList();
        // A layer added in a later version goes right in front of the one it follows by default.
        for (var i = 0; i < DefaultLayers.Length; i++)
            if (!order.Contains(DefaultLayers[i]))
                order.Insert(i == 0 ? 0 : order.IndexOf(DefaultLayers[i - 1]) + 1, DefaultLayers[i]);
        return [.. order];
    }

    // An icon has no bar, and no ticks.
    public bool HasLayer(TrackerPart part) => part is not (TrackerPart.Bar or TrackerPart.Tick) || Kind == TrackerKind.Bar;

    // One step to the front (1) or the back (-1), past layers it does not have. False: already at the end.
    public bool MoveLayer(TrackerPart part, int step, bool really)
    {
        var order = LayerOrder().ToArray();
        var from = Array.IndexOf(order, part);
        var to = from + step;
        while (to >= 0 && to < order.Length && !HasLayer(order[to]))
            to += step;
        if (to < 0 || to >= order.Length)
            return false;
        if (really)
        {
            (order[from], order[to]) = (order[to], order[from]);
            Layers = order;
        }
        return true;
    }

    // Display. The middle of the icon, from the middle of the screen (or of its Free group).
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    // "" = automatic. Otherwise the name of an action or status, or an icon number.
    public string Picture { get; set; } = "";
    public float Opacity { get; set; } = 1f;
    // While it shows without being active (Show when: the opposite, or always).
    public float InactiveOpacity { get; set; } = 1f;
    public bool ClickThrough { get; set; } = true;
    // Size, border, swipe, time and stack number: the same options as the debuffs on nameplates. Not used here: Max,
    // OnlyMine, Anchor, Growth, Gap, X, Y, Square, MarkDispellable.
    public NameplateDebuffs Look { get; set; } = new() { Size = 40, TimeSize = 14, StackSize = 12, StackAnchor = DebuffTextAnchor.BottomRight, StackY = 0 };
    public bool Tenths { get; set; } = true;

    // Rules. Only the "which aura / cooldown / resource" fields of Source are used, not its comparisons.
    public RuleCondition Source { get; set; } = new() { Type = ConditionType.Aura, AuraOn = AuraOwner.Player, Upgraded = true };
    public TrackerShow ShowWhen { get; set; } = TrackerShow.Active;
    public float Full { get; set; } = 0f; // the value at which the swipe is full; 0 = automatic
    public List<RuleCondition> Conditions { get; set; } = new();

    // Glow: a preset of Hotbar Rules > Presets > Ants & Glows. No conditions = the whole time it shows.
    public bool Glow { get; set; } = false;
    public string GlowPresetId { get; set; } = "";
    public List<RuleCondition> GlowConditions { get; set; } = new();
}
