using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace NYarPit;

// The kinds of nameplates, each with its own tab and settings.
public enum NameplateType
{
    HostileNpc = 0,
    FriendlyNpc = 1,
    HostilePlayer = 2,
    FriendlyPlayer = 3,
    Companion = 4,
    Minion = 5,
    Object = 6, // no character: coffers, gathering points, furniture, things to click on
}

// How a kind of nameplate is shown. Saved in the settings file (like the enums below): never reorder, only add at the end.
public enum NameplateMode
{
    Nameplate = 0, // HP bar with texts and icon
    TextOnly = 1,  // name (and title), no HP bar
}

public enum NameplateTextContent
{
    Name = 0,
    Level = 1,
    HpPercent = 2,
}

public enum NameplateIconAnchor
{
    BarLeft = 0,
    BarRight = 1,
    LeftTextLeft = 2,
    LeftTextRight = 3,
    RightTextLeft = 4,
    RightTextRight = 5,
}

// Saved by number. 1 to 3 were game fonts, removed 2026-12-15: they now show as Axis.
public enum NameplateFont
{
    Axis = 0,           // the game's own
    Overpass = 4,       // ours, drawn by FontPictures (4 was Expressway until 2026-12-15)
    RobotoCondensed = 5,
}

// Nameplate > Left text / Right text.
public class NameplateText
{
    public bool Show { get; set; } = true;
    public NameplateTextContent Content { get; set; } = NameplateTextContent.Name;
    public int Size { get; set; } = 14;
    public NameplateFont Font { get; set; } = NameplateFont.Axis;
    public bool Bold { get; set; } = false;
    // Gap from its edge of the healthbar.
    public int Inset { get; set; } = 4;
    public Vector4 Color { get; set; } = new(1f, 1f, 1f, 1f);
    public Vector4 OutlineColor { get; set; } = new(0f, 0f, 0f, 1f);
    // Content = Name only. Names longer than ShortenOver letters: "Molten P.".
    public bool ShortenNames { get; set; } = false;
    public int ShortenOver { get; set; } = 12;
}

// Nameplate > Icon. Square, as tall as the healthbar at 100%, then moved by X/Y.
public class NameplateIcon
{
    public bool Show { get; set; } = true;
    public int ScalePercent { get; set; } = 100;
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public NameplateIconAnchor Anchor { get; set; } = NameplateIconAnchor.BarLeft;
}

// The whole Text only mode.
public class NameplateTextOnly
{
    // Middle of the name.
    public int X { get; set; } = 144;
    public int Y { get; set; } = 92;
    public bool FixedSize { get; set; } = true;
    public bool AlwaysInFront { get; set; } = true;
    public int Size { get; set; } = 14;
    public NameplateFont Font { get; set; } = NameplateFont.Axis;
    public bool Bold { get; set; } = false;
    public Vector4 Color { get; set; } = new(1f, 1f, 1f, 1f);
    public Vector4 OutlineColor { get; set; } = new(0f, 0f, 0f, 1f);
    // Player tabs only.
    public bool UseJobColor { get; set; } = false;
    public JobColorMode JobColorMode { get; set; } = JobColorMode.Role;
    public bool ShortenNames { get; set; } = false;
    public int ShortenOver { get; set; } = 12;

    // Player tabs only.
    public bool ShowTag { get; set; } = false;
    public bool TagBefore { get; set; } = false;
    public bool ShowTitle { get; set; } = false;
    // Friendly NPC: the icon is the quest marker, taken from above the head (off = the game's marker stays there).
    public bool ShowIcon { get; set; } = true;
    public bool IconAfter { get; set; } = false;
    // 100% = as tall as the name. X/Y move it from its place beside the name.
    public int IconScalePercent { get; set; } = 100;
    public int IconX { get; set; } = 0;
    public int IconY { get; set; } = 0;

    // Friendly NPC only: what the NPC does (shop, repairs...), beside the name or beyond the head marker.
    public bool ShowService { get; set; } = true;
    public bool ServiceAfter { get; set; } = false;
    public int ServiceScalePercent { get; set; } = 200;
    public int ServiceX { get; set; } = 5;
    public int ServiceY { get; set; } = 0;

    // Player tabs only: the online status (busy, away...) when the game shows one, between the name and the icon.
    public bool ShowStatus { get; set; } = true;
    public bool StatusAfter { get; set; } = false;
    public int StatusScalePercent { get; set; } = 130;
    public int StatusX { get; set; } = 0;
    public int StatusY { get; set; } = 0;
}

// Everything one kind of nameplate can look like (one Nameplates sub-tab).
// Positions and sizes in plate units (a plate is 288x112; the game's bar background is at (78,96) 132x16).
// Castbar under the healthbar (or under the text in Text only). Starts with the healthbar's look (MakeCastbar).
public class NameplateCastbar
{
    public bool Show { get; set; } = true;
    public int Width { get; set; } = 200;
    public int Height { get; set; } = 24;
    public int Padding { get; set; } = 2;
    // From its place: centered, right under everything else.
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public Vector4 BackColor { get; set; } = DefaultColors.Back;
    public Vector4 FillColor { get; set; } = new(1f, 0.7f, 0.2f, 1f);
    // The name of the cast and its time ("1.2 / 2.5"). Content is not used.
    public NameplateText NameText { get; set; } = new();
    public NameplateText TimeText { get; set; } = new();

    // Casts that can be interrupted.
    public bool UseInterruptColors { get; set; } = true;
    public Vector4 InterruptFillColor { get; set; } = new(0.75f, 0.35f, 1f, 1f);
    public Vector4 InterruptBackColor { get; set; } = DefaultColors.Back;
    public bool Glow { get; set; } = true;
    public Vector4 GlowColor { get; set; } = new(0.85f, 0.5f, 1f, 1f);
    public int GlowSize { get; set; } = 8;
    // Pulses per second x 10; 0 = steady.
    public int GlowPulse { get; set; } = 10;
}

// Where the debuffs sit around the healthbar (or the text). Saved as numbers: only add at the end.
public enum DebuffAnchor { Top, TopLeft, TopRight, Bottom, BottomLeft, BottomRight, Left, Right }

// Which way the next debuffs go. Centered: the whole row or column is lined up with the anchor.
public enum DebuffGrowth { CenteredRow, Right, Left, Up, Down, CenteredColumn }

// Where a text sits on its icon.
public enum DebuffTextAnchor { Below, Above, TopLeft, Top, TopRight, Left, Center, Right, BottomLeft, Bottom, BottomRight }

// Debuff icons above the healthbar (or above the text in Text only).
public class NameplateDebuffs
{
    public bool Show { get; set; } = true;
    // Off = everyone's. On for enemies, off for allies (MakeDebuffs).
    public bool OnlyMine { get; set; } = true;
    public int Max { get; set; } = 6;
    // Height of an icon, border included; the game's own debuff icons are 3 wide for 4 high.
    public int Size { get; set; } = 32;
    public int Gap { get; set; } = 2;
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public bool ShowTime { get; set; } = true;
    public int TimeSize { get; set; } = 11;
    // Square pictures without the game's frame (SquareIcons), with our own border and stack number.
    public bool Square { get; set; } = true;
    public int Border { get; set; } = 1;
    public Vector4 BorderColor { get; set; } = new(0f, 0f, 0f, 1f);
    // Debuffs that can be removed (Esuna). Not used on enemies.
    public bool MarkDispellable { get; set; } = true;
    public Vector4 DispellableColor { get; set; } = new(0f, 1f, 1f, 1f);
    public int StackSize { get; set; } = 11;
    public DebuffAnchor Anchor { get; set; } = DebuffAnchor.TopLeft;
    public DebuffGrowth Growth { get; set; } = DebuffGrowth.Right;
    public NameplateFont TimeFont { get; set; } = NameplateFont.Overpass;
    public bool TimeBold { get; set; } = false;
    public DebuffTextAnchor TimeAnchor { get; set; } = DebuffTextAnchor.Center;
    public int TimeX { get; set; } = 0;
    public int TimeY { get; set; } = 0;
    public bool ShowStacks { get; set; } = true;
    public NameplateFont StackFont { get; set; } = NameplateFont.Overpass;
    public bool StackBold { get; set; } = false;
    public DebuffTextAnchor StackAnchor { get; set; } = DebuffTextAnchor.Top;
    public int StackX { get; set; } = 0;
    public int StackY { get; set; } = -3;
    // Swipe over the picture as the time runs out (square icons only). Reversed: covered first, then uncovered.
    public bool Swipe { get; set; } = true;
    public bool SwipeReversed { get; set; } = false;
    public bool SwipeCounterClockwise { get; set; } = false;
    public Vector4 SwipeColor { get; set; } = new(0f, 0f, 0f, 0.8f);
    // Trackers only: the line on the moving side of the swipe. Also shows without the swipe.
    public bool Edge { get; set; } = false;
    public Vector4 EdgeColor { get; set; } = new(1f, 1f, 1f, 1f);
    public int EdgeWidth { get; set; } = 2;
}

public class NameplateStyle
{
    // Off = the game's own nameplate for this kind.
    public bool Enabled { get; set; } = true;

    public int X { get; set; } = 44;
    public int Y { get; set; } = 80;
    public int Width { get; set; } = 200;
    public int Height { get; set; } = 24;
    public int Padding { get; set; } = 2;
    public Vector4 BackColor { get; set; } = DefaultColors.Back;
    public Vector4 FillColor { get; set; } = new(0.35f, 1f, 0.5f, 1f);
    // Player tabs only: fill colored by the player's current role or job instead of FillColor (JobColors).
    public bool UseJobColor { get; set; } = false;
    public JobColorMode JobColorMode { get; set; } = JobColorMode.Role;
    // Hostile NPC only: fill (or text in Text only) colored by whether the enemy attacks first. No rank icon: the usual color.
    public bool UseAggroColor { get; set; } = true;
    public Vector4 AggroColor { get; set; } = new(0.95f, 0.12f, 0.12f, 1f);
    public Vector4 PassiveColor { get; set; } = new(0.95f, 0.78f, 0.1f, 1f);

    // The game's rank icons (looked at in its files, 2026-12-19): 61701-61706 blue = does not attack first,
    // 61707-61712 gold with red spikes = attacks first. Null: no such icon.
    public Vector4? AggroColorOf(int iconId) => !UseAggroColor ? null : iconId switch
    {
        >= 61701 and <= 61706 => PassiveColor,
        >= 61707 and <= 61712 => AggroColor,
        _ => null,
    };

    // Same size at any distance (the game shrinks plates far away).
    public bool FixedSize { get; set; } = true;
    // In front of walls and obstacles (the game hides untargeted plates behind them).
    public bool AlwaysInFront { get; set; } = true;

    // OLD shared text and icon settings, only copied once into the elements below (MakeElements).
    public int TextSize { get; set; } = 14;
    public int TextInset { get; set; } = 4;
    public int IconGap { get; set; } = 2;
    public Vector4 TextColor { get; set; } = new(1f, 1f, 1f, 1f);
    public Vector4 TextOutlineColor { get; set; } = new(0f, 0f, 0f, 1f);

    // Names longer than ShortenOver letters: first word kept, the others become initials ("Molten P.").
    public bool ShortenNames { get; set; } = false;
    public int ShortenOver { get; set; } = 12;

    public NameplateMode Mode { get; set; } = NameplateMode.Nameplate;
    public NameplateText LeftText { get; set; } = new() { Content = NameplateTextContent.Name };
    public NameplateText RightText { get; set; } = new() { Content = NameplateTextContent.Level };
    public NameplateIcon Icon { get; set; } = new();
    // Player tabs only: the online status (busy, away...) when the game shows one.
    public NameplateIcon Status { get; set; } = new() { Anchor = NameplateIconAnchor.LeftTextLeft };
    public NameplateTextOnly TextOnly { get; set; } = new();
    public NameplateDebuffs Debuffs { get; set; } = new();

    public NameplateCastbar Castbar { get; set; } = new();

    // Once: the castbar starts with the healthbar's size, colors and fonts; shown for enemies only. True = set.
    public bool CastbarMade { get; set; } = false;

    public bool MakeCastbar(NameplateType type)
    {
        if (CastbarMade)
            return false;
        Castbar.Show = type is NameplateType.HostileNpc or NameplateType.HostilePlayer;
        Castbar.Width = Width;
        Castbar.Height = Height;
        Castbar.Padding = Padding;
        Castbar.BackColor = Castbar.InterruptBackColor = BackColor;
        foreach (var (to, from) in new[] { (Castbar.NameText, LeftText), (Castbar.TimeText, RightText) })
        {
            to.Size = from.Size;
            to.Font = from.Font;
            to.Bold = from.Bold;
            to.Inset = from.Inset;
            to.Color = from.Color;
            to.OutlineColor = from.OutlineColor;
        }
        CastbarMade = true;
        return true;
    }

    // Once: whose debuffs to show depends on the kind of nameplate. True = set.
    public bool DebuffsMade { get; set; } = false;

    public bool MakeDebuffs(NameplateType type)
    {
        if (DebuffsMade)
            return false;
        Debuffs.OnlyMine = type is NameplateType.HostileNpc or NameplateType.HostilePlayer;
        DebuffsMade = true;
        return true;
    }

    public bool IsFixedSize() => Mode == NameplateMode.TextOnly ? TextOnly.FixedSize : FixedSize;
    public bool IsInFront() => Mode == NameplateMode.TextOnly ? TextOnly.AlwaysInFront : AlwaysInFront;

    // Gap between the icon and what it is anchored to, before the X setting.
    public const int BaseIconGap = 2;

    // Once: text and icon settings from before the separate elements (2026-12-15) go into each element. True = moved.
    public bool ElementsMade { get; set; } = false;

    public bool MakeElements()
    {
        if (ElementsMade)
            return false;

        foreach (var text in new[] { LeftText, RightText })
        {
            text.Size = TextSize;
            text.Inset = TextInset;
            text.Color = TextColor;
            text.OutlineColor = TextOutlineColor;
            text.ShortenNames = ShortenNames;
            text.ShortenOver = ShortenOver;
        }

        // The icon was IconGap left of the bar.
        Icon.X = BaseIconGap - IconGap;

        // Text only starts where the bar was.
        TextOnly.X = X + Width / 2;
        TextOnly.Y = Y + Height / 2;
        TextOnly.FixedSize = FixedSize;
        TextOnly.AlwaysInFront = AlwaysInFront;
        TextOnly.Size = TextSize;
        TextOnly.Color = TextColor;
        TextOnly.OutlineColor = TextOutlineColor;
        TextOnly.UseJobColor = UseJobColor;
        TextOnly.JobColorMode = JobColorMode;
        TextOnly.ShortenNames = ShortenNames;
        TextOnly.ShortenOver = ShortenOver;

        ElementsMade = true;
        return true;
    }
}

// Read-only: decides which kind a nameplate is.
public static class NameplateTypes
{
    // Fighting NPCs: the game's own label on the plate: enemy, or a companion (pets, chocobos, duty NPCs on our side).
    // NPCs that do not fight (quest NPCs, vendors) and summoned retainers: friendly NPC.
    // Null: not ours, the game's nameplate stays.
    // Players: the plate's "use the attack cursor" mark. Dumps: PvP enemy True, ordinary player False. The character's own
    // Hostile status mark is NOT set on PvP enemies (dump 2026-12-15); kept only as a second chance.
    public static NameplateType? Of(UIObjectKind plateKind, bool attackCursor, IGameObject owner)
    {
        if (owner is IPlayerCharacter player)
            return attackCursor || player.StatusFlags.HasFlag(StatusFlags.Hostile) ? NameplateType.HostilePlayer : NameplateType.FriendlyPlayer;

        if (owner is IBattleChara)
            return plateKind == UIObjectKind.BattleNpcEnemy ? NameplateType.HostileNpc : NameplateType.Companion;

        if (owner.ObjectKind == ObjectKind.Companion)
            return NameplateType.Minion;
        if (owner.ObjectKind is ObjectKind.EventNpc or ObjectKind.Retainer)
            return NameplateType.FriendlyNpc;
        return owner is ICharacter ? null : NameplateType.Object;
    }

    // No HP, level, debuffs or casts: only a name, and their tab has no other choice.
    public static bool IsTextOnly(NameplateType type) => type is NameplateType.FriendlyNpc or NameplateType.Minion or NameplateType.Object;

    public static string Label(NameplateType type) => type switch
    {
        NameplateType.HostileNpc => "Hostile NPC",
        NameplateType.FriendlyNpc => "Friendly NPC",
        NameplateType.HostilePlayer => "Hostile Player",
        NameplateType.Companion => "Companions",
        NameplateType.Minion => "Minions",
        NameplateType.Object => "Objects",
        _ => "Friendly Player",
    };
}
