using System;
using System.Collections.Generic;

namespace SamplePlugin;

// Saved in the settings file: never reorder, only add at the end.
// Active: the aura is there / the action is on cooldown / the resource is above 0. Inactive: the opposite.
public enum TrackerShow { Active = 0, Inactive = 1, Always = 2 }
public enum TrackerLayout { Free = 0, Row = 1 }

// Trackers tab: a place on the screen for several trackers.
[Serializable]
public class TrackerGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "New group";
    public bool Enabled { get; set; } = true;
    // Job abbreviation; "" = every job. Comes on top of each tracker's own job.
    public string Job { get; set; } = "";
    // From the middle of the screen, in pixels.
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    // Free: each tracker has its own place, from the group's. Row: lined up, only those showing take a place.
    public TrackerLayout Layout { get; set; } = TrackerLayout.Row;
    public DebuffGrowth Growth { get; set; } = DebuffGrowth.CenteredRow;
    public int Gap { get; set; } = 4;
}

// One icon on the screen that follows an aura, a cooldown or a resource.
[Serializable]
public class Tracker
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "New aura";
    public bool Enabled { get; set; } = true;
    public string GroupId { get; set; } = ""; // "" = not in a group
    public string Job { get; set; } = "";     // "" = every job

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

    // Glow: a preset of Hotbars > Ants & Glows. No conditions = the whole time it shows.
    public bool Glow { get; set; } = false;
    public string GlowPresetId { get; set; } = "";
    public List<RuleCondition> GlowConditions { get; set; } = new();
}
