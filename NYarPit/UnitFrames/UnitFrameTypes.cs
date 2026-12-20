using System;
using System.Numerics;
using Newtonsoft.Json;

namespace NYarPit;

// The frames, each with its own tab.
public enum UnitKind { Player, Target, TargetOfTarget, Focus, Party, Alliance, Enemies }

public enum GroupDirection { Down = 0, Right = 1, Up = 2, Left = 3 }

// Saved by number: never reorder.
public enum UnitTextContent
{
    Name = 0,
    HpPercentAndShort = 1, // 100% | 184K
    HpPercent = 2,
    HpAmount = 3,          // 184,213
    HpShort = 4,           // 184K
    ManaAmount = 5,
    ManaPercent = 6,
    Level = 7,
}

public enum UnitTextPlace { TopLeft = 0, Top = 1, TopRight = 2, Left = 3, Center = 4, Right = 5, BottomLeft = 6, Bottom = 7, BottomRight = 8 }

// One text on a unit frame, placed inside the health bar.
[Serializable]
public class UnitText
{
    public UnitTextContent Content { get; set; } = UnitTextContent.Name;
    public UnitTextPlace Place { get; set; } = UnitTextPlace.TopLeft;
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public NameplateText Look { get; set; } = new() { Size = 9, Font = NameplateFont.Overpass };
}

// Unit Frames: one frame. The default look is measured on the owner's screenshot (2026-12-15).
[Serializable]
public class UnitFrame
{
    public bool Enabled { get; set; } = true;
    public bool HideGameFrame { get; set; } = true;
    public bool HideGameCastbar { get; set; } = true;
    // Left click targets, right click opens the game's menu. Off: clicks go through the frame.
    public bool Clickable { get; set; } = true;
    // The middle of the frame, from the middle of the screen, in pixels.
    public int X { get; set; } = -431;
    public int Y { get; set; } = 162;
    public int Width { get; set; } = 205;  // with the border
    public int Height { get; set; } = 49;
    public int Border { get; set; } = 1;   // also between health and mana
    public Vector4 BorderColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 BackColor { get; set; } = DefaultColors.Back; // where health or mana is missing
    public int ShadePercent { get; set; } = 100;
    public bool UseJobColor { get; set; } = true;
    public JobColorMode JobColorMode { get; set; } = JobColorMode.Job;
    public Vector4 HealthColor { get; set; } = new(0.35f, 0.75f, 0.35f, 1f);
    public Vector4 HostileColor { get; set; } = new(0.95f, 0.3f, 0.25f, 1f); // enemies
    public bool ShowMana { get; set; } = true;
    public int ManaHeight { get; set; } = 5;
    public Vector4 ManaColor { get; set; } = new(0f, 0.636f, 0.988f, 1f);
    // An array, not a list: saved entries would be added to a list's default ones.
    public UnitText[] Texts { get; set; } =
    [
        new() { Content = UnitTextContent.Name, Place = UnitTextPlace.TopLeft },
        new() { Content = UnitTextContent.HpPercentAndShort, Place = UnitTextPlace.BottomLeft },
        new() { Content = UnitTextContent.ManaAmount, Place = UnitTextPlace.BottomRight },
    ];
    // X/Y from its place: centered, right under the frame.
    public NameplateCastbar Castbar { get; set; } = CastbarOf(205, 18);
    // Player only. Off: CastbarFree is used, a whole set of settings of its own, with X/Y from the middle of the screen.
    public bool CastbarAttached { get; set; } = true;
    public NameplateCastbar? CastbarFree { get; set; }
    // Where it was before CastbarFree had its own settings (2026-12-15), only used to make it.
    public int CastbarFreeX { get; set; } = 0;
    public int CastbarFreeY { get; set; } = 200;

    // The castbar settings in use. The free one starts as a copy of the attached one.
    [JsonIgnore]
    public NameplateCastbar ActiveCastbar
    {
        get
        {
            if (CastbarAttached)
                return Castbar;
            if (CastbarFree == null)
            {
                CastbarFree = JsonConvert.DeserializeObject<NameplateCastbar>(JsonConvert.SerializeObject(Castbar))!;
                (CastbarFree.X, CastbarFree.Y) = (CastbarFreeX, CastbarFreeY);
            }
            return CastbarFree;
        }
    }

    protected static NameplateCastbar CastbarOf(int width, int height) => new()
    {
        Width = width,
        Height = height,
        Padding = 1,
        BackColor = DefaultColors.Back,
        InterruptBackColor = DefaultColors.Back,
        NameText = new() { Size = 9, Font = NameplateFont.Overpass },
        TimeText = new() { Size = 9, Font = NameplateFont.Overpass },
    };

    // The first settings of the other frames, around the player's.
    public static UnitFrame StartTarget() => new()
    {
        X = 431,
        Texts =
        [
            new() { Content = UnitTextContent.Name, Place = UnitTextPlace.TopLeft },
            new() { Content = UnitTextContent.HpPercentAndShort, Place = UnitTextPlace.BottomLeft },
            new() { Content = UnitTextContent.Level, Place = UnitTextPlace.BottomRight },
        ],
    };

    public static UnitFrame StartTargetOfTarget()
    {
        var frame = new UnitFrame
        {
            X = 600, Y = 151, Width = 120, Height = 26, ShowMana = false,
            Texts = [new() { Content = UnitTextContent.Name, Place = UnitTextPlace.Left }],
            Castbar = CastbarOf(120, 16),
        };
        frame.Texts[0].Look.ShortenNames = true;
        frame.Castbar.Show = false;
        frame.Castbar.TimeText.Show = false;
        return frame;
    }

    public static UnitFrame StartFocus()
    {
        var frame = new UnitFrame
        {
            X = -458, Y = 92, Width = 151, Height = 30, ShowMana = false,
            Texts =
            [
                new() { Content = UnitTextContent.Name, Place = UnitTextPlace.Left },
                new() { Content = UnitTextContent.HpPercent, Place = UnitTextPlace.Right },
            ],
            Castbar = CastbarOf(151, 16),
        };
        frame.Texts[0].Look.ShortenNames = true;
        return frame;
    }
}

// Where an icon goes: 0 to 8 inside (same as UnitTextPlace), the others just outside. Saved by number: never reorder.
public enum UnitIconPlace
{
    TopLeft = 0, Top = 1, TopRight = 2, Left = 3, Center = 4, Right = 5, BottomLeft = 6, Bottom = 7, BottomRight = 8,
    OutsideLeft = 9, OutsideRight = 10,
    AboveLeft = 11, Above = 12, AboveRight = 13, BelowLeft = 14, Below = 15, BelowRight = 16,
}

// An icon on a group frame.
[Serializable]
public class UnitIcon
{
    private const float Margin = 2f;

    public bool Show { get; set; } = true;
    public UnitIconPlace Place { get; set; } = UnitIconPlace.Left;
    public int Size { get; set; } = 24; // pixels
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;

    // Top left corner, from the top left corner of what it belongs to. Whole pixels.
    public Vector2 PlaceOn(Vector2 box)
    {
        var (left, middle, right) = (Margin, (box.X - Size) / 2f, box.X - Size - Margin);
        var (top, center, bottom) = (Margin, (box.Y - Size) / 2f, box.Y - Size - Margin);
        var (above, below) = (-Size - Margin, box.Y + Margin);
        var (x, y) = Place switch
        {
            UnitIconPlace.TopLeft => (left, top),
            UnitIconPlace.Top => (middle, top),
            UnitIconPlace.TopRight => (right, top),
            UnitIconPlace.Center => (middle, center),
            UnitIconPlace.Right => (right, center),
            UnitIconPlace.BottomLeft => (left, bottom),
            UnitIconPlace.Bottom => (middle, bottom),
            UnitIconPlace.BottomRight => (right, bottom),
            UnitIconPlace.OutsideLeft => (-Size - Margin, center),
            UnitIconPlace.OutsideRight => (box.X + Margin, center),
            UnitIconPlace.AboveLeft => (0f, above),
            UnitIconPlace.Above => (middle, above),
            UnitIconPlace.AboveRight => (box.X - Size, above),
            UnitIconPlace.BelowLeft => (0f, below),
            UnitIconPlace.Below => (middle, below),
            UnitIconPlace.BelowRight => (box.X - Size, below),
            _ => (left, center),
        };
        return new Vector2(MathF.Floor(x) + X, MathF.Floor(y) + Y);
    }
}

// Unit Frames: the party, the other alliances, or the enemy list. All members share one look; X/Y is the middle of the first frame.
[Serializable]
public class GroupFrame : UnitFrame
{
    public GroupDirection Direction { get; set; } = GroupDirection.Down; // where the next member goes
    public int Gap { get; set; } = 4;     // between members
    public int LineGap { get; set; } = 4; // between lines
    public int PerLine { get; set; } = 8; // in the party, or in each alliance
    public bool ShowMe { get; set; } = true;
    public bool ShowAlone { get; set; } = false;
    public bool ShowChocobo { get; set; } = true; // party only: your own
    public bool HealerManaOnly { get; set; } = false;
    // Party only: shields, a see-through strip along the top of the health bar.
    public bool ShowShield { get; set; } = true;
    public int ShieldHeight { get; set; } = 12; // pixels, at most the whole bar
    public Vector4 ShieldColor { get; set; } = new(1f, 1f, 1f, 0.35f);
    public UnitIcon JobIcon { get; set; } = new();
    // Alliance only: A, B or C, on the whole block of each alliance.
    public UnitIcon LetterIcon { get; set; } = new() { Place = UnitIconPlace.Above, Size = 32 };
    // Alliance only: the middle of the first frame of the second alliance. Filled in by PlaceSecond.
    public int? SecondX { get; set; }
    public int? SecondY { get; set; }

    // Enemy list only: the game's sign for how much the enemy is after you.
    public UnitIcon EnmityIcon { get; set; } = new() { Place = UnitIconPlace.OutsideLeft };
    // Our own square, only its color changes: from calm to attacking you (the game's green, yellow, orange, red).
    public Vector4[] EnmityColors { get; set; } = [new(0.25f, 0.8f, 0.3f, 1f), new(1f, 0.85f, 0.2f, 1f), new(1f, 0.5f, 0.1f, 1f), new(0.9f, 0.15f, 0.15f, 1f)];
    public int EnmityBorder { get; set; } = 1;   // black, pixels
    public int EnmityRounding { get; set; } = 0; // %: 0 = square, 100 = a circle

    // Enemy list only: their debuffs, the same options as on nameplates.
    public NameplateDebuffs Debuffs { get; set; } = new() { Anchor = DebuffAnchor.Left, Growth = DebuffGrowth.Left };

    // Enemy list only: brackets on your target, and on the enemy under the mouse (in the list, its nameplate or itself).
    public NameplateCorners TargetedCorners { get; set; } = new() { Size = 8 };
    public NameplateCorners HoveredCorners { get; set; } = new() { Size = 8 };

    private bool IsColumn => Direction is GroupDirection.Down or GroupDirection.Up;
    private int Sign => Direction is GroupDirection.Up or GroupDirection.Left ? -1 : 1;

    // Until it has a place of its own: where it was when both alliances were one block (2026-12-15).
    public void PlaceSecond()
    {
        var next = PerLine >= 8 ? PlaceOf(1, 0) : IsColumn ? PlaceOf((8 + PerLine - 1) / PerLine, 0) : PlaceOf(0, PerLine);
        SecondX ??= X + (int)next.X;
        SecondY ??= Y + (int)next.Y;
    }

    // From the first frame of the first alliance to the first frame of this one. More than two (groups of four): behind those.
    public Vector2 BlockPlace(int block)
    {
        var second = block % 2 == 0 ? Vector2.Zero : new Vector2((SecondX ?? X) - X, (SecondY ?? Y) - Y);
        return second + (block / 2 * Sign) * (IsColumn ? new Vector2(0f, 4 * (Height + Gap) + LineGap) : new Vector2(4 * (Width + Gap) + LineGap, 0f));
    }

    // From the first frame to this one. The next line goes to the right of a column, and under a row.
    public Vector2 PlaceOf(int line, int index)
        => IsColumn
            ? new Vector2(line * (Width + LineGap), index * Sign * (Height + Gap))
            : new Vector2(index * Sign * (Width + Gap), line * (Height + LineGap));

    // What the debuffs go around: the frame, and the enmity sign if that is beside it.
    public (Vector2 Min, Vector2 Max) DebuffRoom(Vector2 size)
    {
        var (min, max) = (Vector2.Zero, size);
        if (!EnmityIcon.Show)
            return (min, max);
        var sign = EnmityIcon.PlaceOn(size).X;
        if (EnmityIcon.Place == UnitIconPlace.OutsideLeft && Debuffs.Anchor == DebuffAnchor.Left)
            min.X = MathF.Min(min.X, sign);
        if (EnmityIcon.Place == UnitIconPlace.OutsideRight && Debuffs.Anchor == DebuffAnchor.Right)
            max.X = MathF.Max(max.X, sign + EnmityIcon.Size);
        return (min, max);
    }

    // A whole block of so many lines: its top left corner (from the first frame's), and its size.
    public (Vector2 Corner, Vector2 Size) BoxOf(int lines, int perLine)
    {
        var last = PlaceOf(lines - 1, perLine - 1);
        return (Vector2.Min(Vector2.Zero, last), Vector2.Abs(last) + new Vector2(Width, Height));
    }

    // The game's lists show more than ours for now: they stay until the owner hides them.
    public static GroupFrame StartParty() => new() { HideGameFrame = false, X = -800, Y = -150, Width = 150, Height = 34, ManaHeight = 4, Texts = [] };

    public static GroupFrame StartAlliance() => new() { HideGameFrame = false, X = 700, Y = -150, Width = 110, Height = 20, Gap = 3, ShowMana = false, Texts = [], JobIcon = new() { Size = 16 } };

    // Room for a castbar under each one.
    public static GroupFrame StartEnemies()
    {
        var frame = new GroupFrame
        {
            HideGameFrame = false, X = 500, Y = -260, Width = 160, Height = 28, Gap = 18, ShowMana = false,
            Texts =
            [
                new() { Content = UnitTextContent.Name, Place = UnitTextPlace.Left },
                new() { Content = UnitTextContent.HpPercent, Place = UnitTextPlace.Right },
            ],
            Castbar = CastbarOf(160, 14),
        };
        frame.Texts[0].Look.ShortenNames = true;
        return frame;
    }
}
