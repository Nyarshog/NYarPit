using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace SamplePlugin;

// The four kinds of nameplates, each with its own tab and settings.
public enum NameplateType
{
    HostileNpc = 0,
    FriendlyNpc = 1,
    HostilePlayer = 2,
    FriendlyPlayer = 3,
}

// Everything one kind of nameplate can look like (one Nameplates sub-tab).
// Positions and sizes in plate units (a plate is 288x112; the game's bar background is at (78,96) 132x16).
public class NameplateStyle
{
    // Off = the game's own nameplate for this kind.
    public bool Enabled { get; set; } = true;

    public int X { get; set; } = 44;
    public int Y { get; set; } = 80;
    public int Width { get; set; } = 200;
    public int Height { get; set; } = 24;
    public int Padding { get; set; } = 2;
    public Vector4 BackColor { get; set; } = new(0.08f, 0.08f, 0.08f, 0.85f);
    public Vector4 FillColor { get; set; } = new(0.35f, 1f, 0.5f, 1f);
    // Player tabs only: fill colored by the player's current role or job instead of FillColor (JobColors).
    public bool UseJobColor { get; set; } = false;
    public JobColorMode JobColorMode { get; set; } = JobColorMode.Role;

    // Same size at any distance (the game shrinks plates far away).
    public bool FixedSize { get; set; } = true;
    // In front of walls and obstacles (the game hides untargeted plates behind them).
    public bool AlwaysInFront { get; set; } = true;

    public int TextSize { get; set; } = 14;
    public int TextInset { get; set; } = 4;
    public int IconGap { get; set; } = 2;
    public Vector4 TextColor { get; set; } = new(1f, 1f, 1f, 1f);
    public Vector4 TextOutlineColor { get; set; } = new(0f, 0f, 0f, 1f);

    // Names longer than ShortenOver letters: first word kept, the others become initials ("Molten P.").
    public bool ShortenNames { get; set; } = false;
    public int ShortenOver { get; set; } = 12;
}

// Read-only: decides which kind a nameplate is.
public static class NameplateTypes
{
    // NPCs: the game's own label on the plate (enemy or not). Pets, chocobos and duty companions count as friendly NPCs.
    // Players: the plate's "use the attack cursor" mark. Dumps: PvP enemy True, ordinary player False. The character's own
    // Hostile status mark is NOT set on PvP enemies (dump 2026-12-15); kept only as a second chance.
    public static NameplateType Of(UIObjectKind plateKind, bool attackCursor, IBattleChara owner)
    {
        if (owner is IPlayerCharacter)
            return attackCursor || owner.StatusFlags.HasFlag(StatusFlags.Hostile) ? NameplateType.HostilePlayer : NameplateType.FriendlyPlayer;

        return plateKind == UIObjectKind.BattleNpcEnemy ? NameplateType.HostileNpc : NameplateType.FriendlyNpc;
    }

    public static string Label(NameplateType type) => type switch
    {
        NameplateType.HostileNpc => "Hostile NPC",
        NameplateType.FriendlyNpc => "Friendly NPC",
        NameplateType.HostilePlayer => "Hostile Player",
        _ => "Friendly Player",
    };
}
