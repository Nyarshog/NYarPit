using System;
using Newtonsoft.Json;

namespace SamplePlugin;

// Saved by number: never reorder.
public enum AuraSort { MineFirst = 0, ShortestFirst = 1, LongestFirst = 2 }

// Auras tab: how one row of buffs or debuffs looks, and which ones it shows. X/Y: from its anchor on the unit frame, or for a
// free row the middle of the first icon, from the middle of the screen.
[Serializable]
public class AuraLook : NameplateDebuffs
{
    public int PerLine { get; set; } = 8;
    public int LineGap { get; set; } = 2;
    // The next line of a row goes under it (on: above), of a column to the right (on: to the left).
    public bool LinesBackward { get; set; } = false;
    public bool HideNoTimer { get; set; } = false;
    public AuraSort Sort { get; set; } = AuraSort.MineFirst;
}

// The buffs or the debuffs of one character.
[Serializable]
public class AuraRow
{
    public bool Show { get; set; } = true;
    // On the unit frame, or free. Like the player's castbar, each has a whole set of settings of its own.
    public bool Attached { get; set; } = true;
    public AuraLook Look { get; set; } = new();
    public AuraLook? FreeLook { get; set; }

    // The settings in use. The free ones start as a copy of the attached ones (PlaceFree gives them a place).
    [JsonIgnore]
    public AuraLook Active => Attached ? Look : FreeLook ??= Copied();

    private AuraLook Copied() => JsonConvert.DeserializeObject<AuraLook>(JsonConvert.SerializeObject(Look))!;

    // The first time a row is taken off its frame: it starts above it.
    public void PlaceFree(UnitFrame frame)
    {
        if (FreeLook != null)
            return;
        FreeLook = Copied();
        FreeLook.X = frame.X - frame.Width / 2 + Look.Size / 2;
        FreeLook.Y = frame.Y - frame.Height / 2 - 2 * Look.Size;
    }
}

[Serializable]
public class UnitAuras
{
    public bool Enabled { get; set; } = true;
    public bool HideGame { get; set; } = false;
    public AuraRow Buffs { get; set; } = new();
    public AuraRow Debuffs { get; set; } = new();
    // The debuffs come right after the buffs, with their place and look.
    public bool Merge { get; set; } = false;
    // Player only. False: the free rows still have to be put left of the minimap (UnitAuraRows).
    public bool PlaceFilled { get; set; } = true;

    private static AuraLook Around(DebuffAnchor anchor, int size, int perLine, int y = 0) => new()
    {
        Anchor = anchor,
        Growth = anchor == DebuffAnchor.Left ? DebuffGrowth.Left : DebuffGrowth.Right,
        LinesBackward = anchor == DebuffAnchor.TopLeft,
        Size = size, Gap = 1, LineGap = 1, PerLine = perLine, Max = 2 * perLine, OnlyMine = false, Y = y,
    };

    private static AuraLook Free(int max) => new()
    {
        Growth = DebuffGrowth.Left, Size = 32, Gap = 4, LineGap = 4, PerLine = 10, Max = max, OnlyMine = false,
    };

    private const int CastbarRoom = 22; // under the frame

    public static UnitAuras StartPlayer() => new()
    {
        PlaceFilled = false,
        Buffs = new() { Attached = false, Look = Around(DebuffAnchor.BottomLeft, 24, 8, CastbarRoom), FreeLook = Free(30) },
        Debuffs = new() { Attached = false, Look = Around(DebuffAnchor.TopLeft, 24, 8), FreeLook = Free(20) },
    };

    public static UnitAuras StartTarget() => new()
    {
        Buffs = new() { Look = Around(DebuffAnchor.BottomLeft, 24, 8, CastbarRoom) },
        Debuffs = new() { Look = Around(DebuffAnchor.TopLeft, 24, 8) },
    };

    public static UnitAuras StartTargetOfTarget() => new()
    {
        Buffs = new() { Look = Around(DebuffAnchor.BottomLeft, 22, 5) },
        Debuffs = new() { Look = Around(DebuffAnchor.TopLeft, 22, 5) },
    };

    // The player's frame is right under the focus.
    public static UnitAuras StartFocus() => new()
    {
        Buffs = new() { Look = Around(DebuffAnchor.Left, 24, 6) },
        Debuffs = new() { Look = Around(DebuffAnchor.TopLeft, 24, 6) },
    };
}
