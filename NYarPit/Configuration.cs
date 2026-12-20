using Dalamud.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace NYarPit;

// Condition kinds. The numbers are saved in the settings file: never reorder, only add at the end.
public enum ConditionType
{
    Aura = 0,      // was "target status missing or about to expire"
    Cooldown = 1,  // was "action off cooldown"
    Gauge = 2,     // was "Reaper Soul gauge at least"
    Group = 3,     // several conditions read together, like brackets (no groups inside groups)
    Combat = 4,
    Enemies = 5,   // how many are close
    Health = 6,    // in percent
}

public enum ConditionJoin { And, Or }
public enum Compare { Less, LessOrEqual, Equal, GreaterOrEqual, Greater }
public enum AuraOwner { Target, Player }
public enum TargetKind { Hostile, Friendly, Any }
public enum AuraState { Present, Missing }
public enum CooldownState { OffCooldown, OnCooldown }
public enum CombatState { InCombat, OutOfCombat }

// Job gauge values. Saved as numbers: only add at the end.
public enum GaugeType
{
    ReaperSoul = 0,
    ReaperShroud = 1,
    ReaperLemureShroud = 2,
    ReaperVoidShroud = 3,
    ReaperEnshroudSecondsLeft = 4,
}
public enum GlowMode
{
    Overlay,
    GameHighlight,
}

[Serializable]
public class RuleCondition
{
    public ConditionType Type { get; set; } = ConditionType.Cooldown;

    // How this condition joins the one before it. AND binds first: "A and B or C" = (A and B) or C.
    public ConditionJoin Join { get; set; } = ConditionJoin.And;

    // Aura
    public string StatusName { get; set; } = "";
    public uint StatusId { get; set; } = 0;                 // 0 = find by name
    public AuraOwner AuraOn { get; set; } = AuraOwner.Target;
    public TargetKind TargetKind { get; set; } = TargetKind.Hostile;
    public bool OnlyMine { get; set; } = true;              // only count the aura if I applied it
    public AuraState AuraState { get; set; } = AuraState.Present;
    public bool CheckAuraTime { get; set; } = false;
    public Compare AuraTimeCompare { get; set; } = Compare.LessOrEqual;
    public float AuraSeconds { get; set; } = 30f;
    public bool MissingCountsAsTrue { get; set; } = false;  // with a time check: a missing aura also counts as true

    // Cooldown
    public string ActionName { get; set; } = "";
    public uint ActionId { get; set; } = 0;                 // 0 = find by name
    public bool FollowActionChanges { get; set; } = false;  // check the form the action currently has (Blood Stalk -> Unveiled Gibbet)
    public CooldownState CooldownState { get; set; } = CooldownState.OffCooldown;
    public bool CheckRemaining { get; set; } = false;
    public Compare RemainingCompare { get; set; } = Compare.LessOrEqual;
    public float RemainingSeconds { get; set; } = 5f;
    public bool CheckCharges { get; set; } = false;
    public Compare ChargesCompare { get; set; } = Compare.GreaterOrEqual;
    public float Charges { get; set; } = 1f;               // can be fractional: 0.5 = half a charge recovered

    // Gauge
    public string GaugeField { get; set; } = "";            // name of the gauge value in Dalamud's job gauge (e.g. "Soul"), any job
    public GaugeType Gauge { get; set; } = GaugeType.ReaperSoul;    // old: Reaper-only list, moved to GaugeField once
    public Compare GaugeCompare { get; set; } = Compare.GreaterOrEqual;
    public float GaugeAmount { get; set; } = 50f;

    // Combat
    public CombatState CombatState { get; set; } = CombatState.InCombat;

    // Enemies
    public AuraOwner EnemiesAround { get; set; } = AuraOwner.Player;
    public float EnemyRange { get; set; } = 5f;             // in yalms
    public bool OnlyFighting { get; set; } = false;         // only enemies that are in combat
    public Compare EnemyCompare { get; set; } = Compare.GreaterOrEqual;
    public int EnemyCount { get; set; } = 3;

    // Health, in percent. Whose: AuraOn and TargetKind, as for auras.
    public Compare HealthCompare { get; set; } = Compare.LessOrEqual;
    public float HealthPercent { get; set; } = 50f;

    // Group: its own conditions, joined by their own AND/OR.
    public List<RuleCondition> Conditions { get; set; } = new();

    // Old fields (before the Aura/Cooldown/Gauge rework): only read once by Configuration.UpgradeConditions.
    public float Threshold { get; set; } = 30f;
    public bool Upgraded { get; set; } = false;             // new conditions are created with true

    public static RuleCondition New() => new() { Upgraded = true };
    public static RuleCondition NewGroup(params RuleCondition[] conditions) => new() { Type = ConditionType.Group, Upgraded = true, Conditions = [.. conditions] };
}

[Serializable]
public class GlowRule : IHotbarRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string GroupId { get; set; } = "";
    public int Order { get; set; } = 0;
    public string Name { get; set; } = "New rule";
    public bool Enabled { get; set; } = true;
    public string Job { get; set; } = "RPR";
    // Joined by each condition's AND/OR.
    public List<RuleCondition> Conditions { get; set; } = new();

    // Old single condition (before the Conditions list). Only read once, to fill Conditions.
    public ConditionType Condition { get; set; } = ConditionType.Cooldown;
    public string StatusName { get; set; } = "";
    public string ActionName { get; set; } = "";
    public float Threshold { get; set; } = 30f;
    public bool OldConditionMoved { get; set; } = false;
    public int Hotbar { get; set; } = 1;
    public int SlotNodeId { get; set; } = 0;
    public GlowMode Mode { get; set; } = GlowMode.Overlay;
    public string HighlightActionName { get; set; } = "";
    public bool ReplaceGameHighlight { get; set; } = false;
    public string PresetId { get; set; } = "";
    public int Priority { get; set; } = 0;
    public bool AutoFindSlot { get; set; } = true;
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;

    public string NamesLanguage { get; set; } = ""; // the language of the names in rules and trackers (GameLanguage), "" = from before 0.69.0.6
    public string TextLanguage { get; set; } = ""; // of our own texts (Lang), "" = the language of the game

    public List<GlowRule> Rules { get; set; } = new();
    public List<AppearancePreset> Presets { get; set; } = new();
    public bool BuiltInAntPresetsAdded { get; set; } = false;

    // Hotbar Rules > Bars: progress bars on hotbar buttons (HotbarBars), and their looks.
    public List<BarRule> Bars { get; set; } = new();
    public List<BarPreset> BarPresets { get; set; } = new();
    // Hotbar Rules > Texts: the same rules, shown as a number only.
    public List<BarRule> Texts { get; set; } = new();
    // The groups of the list in Hotbar Rules > Rules: glows, bars and texts together (HotbarRules).
    public List<HotbarRuleGroup> HotbarGroups { get; set; } = new();
    public List<TextPreset> TextPresets { get; set; } = new();

    // Hotbar Rules on/off (off = no rules, no ants changes).
    public bool HotbarsEnabled { get; set; } = true;

    // Inspector: write down every window that opens and is not ours yet (WindowCollector, development copy only).
    public bool CollectWindows { get; set; } = true;

    // Hotbar Rules > Misc.: hide the game's own marching ants everywhere (rules that force ants still show them).
    public bool DisableGameAnts { get; set; } = false;

    // Hotbar Rules > Misc.: hide the cost number in the bottom-left of hotbar slots (CostHider).
    public bool HideResourceCost { get; set; } = false;

    // Hotbar Rules > Misc.: our own cooldown swipe, cooldown text and charges text instead of the game's (HotbarCooldowns).
    public CooldownSwipeLook CooldownSwipe { get; set; } = new();
    public SlotTextLook CooldownText { get; set; } = new() { Enabled = true, Size = 12, Y = 1 };
    public SlotTextLook ChargesText { get; set; } = new() { Enabled = true, Anchor = BarAnchor.Bottom, Place = BarTextPlace.Right, X = -3, Y = -1, Size = 12 };

    // Hotbar Rules > Misc.: the key written on hotbar buttons, hidden or in our font (HotbarCooldowns).
    public bool HideShortcutText { get; set; } = false;
    public SlotTextLook ShortcutText { get; set; } = new() { Enabled = true, Anchor = BarAnchor.Top, Place = BarTextPlace.Left, X = 2, Y = 1, Size = 12 };

    // Hotbar Rules > Misc.: a see-through color over icons whose target is out of range (HotbarCooldowns).
    public bool OutOfRangeOverlay { get; set; } = true;
    public Vector4 OutOfRangeColor { get; set; } = new(0.9f, 0.05f, 0.05f, 0.45f);

    // Hotbar Rules > Ants & Glows: no glow on actions above your current level (level sync).
    public bool BlockGlowAboveLevel { get; set; } = true;

    // Auras tab: the module switch, and the buffs and debuffs of each character (UnitAuraRows).
    public bool AurasEnabled { get; set; } = true;
    public UnitAuras AuraPlayer { get; set; } = UnitAuras.StartPlayer();
    public UnitAuras AuraTarget { get; set; } = UnitAuras.StartTarget();
    public bool AuraTargetHideGameMade { get; set; } = false; // the game's are hidden from now on, switched on once (owner, 2026-12-17)
    public UnitAuras AuraTargetOfTarget { get; set; } = UnitAuras.StartTargetOfTarget();
    public UnitAuras AuraFocus { get; set; } = UnitAuras.StartFocus();

    public UnitAuras AurasOf(UnitKind kind) => kind switch
    {
        UnitKind.Target => AuraTarget,
        UnitKind.TargetOfTarget => AuraTargetOfTarget,
        UnitKind.Focus => AuraFocus,
        _ => AuraPlayer,
    };

    // Unit Frames tab: the module switch, and one set of settings per frame (UnitFrames).
    public bool UnitFramesEnabled { get; set; } = true;
    public UnitFrame UnitFramePlayer { get; set; } = new();
    public UnitFrame UnitFrameTarget { get; set; } = UnitFrame.StartTarget();
    public UnitFrame UnitFrameTargetOfTarget { get; set; } = UnitFrame.StartTargetOfTarget();
    public UnitFrame UnitFrameFocus { get; set; } = UnitFrame.StartFocus();
    public GroupFrame UnitFrameParty { get; set; } = GroupFrame.StartParty();
    public GroupFrame UnitFrameAlliance { get; set; } = GroupFrame.StartAlliance();
    public GroupFrame UnitFrameEnemies { get; set; } = GroupFrame.StartEnemies();

    public UnitFrame UnitFrameOf(UnitKind kind) => kind switch
    {
        UnitKind.Target => UnitFrameTarget,
        UnitKind.TargetOfTarget => UnitFrameTargetOfTarget,
        UnitKind.Focus => UnitFrameFocus,
        UnitKind.Party => UnitFrameParty,
        UnitKind.Alliance => UnitFrameAlliance,
        UnitKind.Enemies => UnitFrameEnemies,
        _ => UnitFramePlayer,
    };

    // Every feature has a switch of its own since 2026-12-19 (Features.cs): see SplitSwitches. ReskinEnabled and MiscEnabled were the
    // switches of two whole tabs, and are always on now.
    public bool SwitchesMade { get; set; } = false;
    public float WindowListWidth { get; set; } = 230f; // of the list in Hotbar Rules and Trackers
    // HUD > Hotbars: the look and places of hotbars, and their cooldowns and texts.
    public bool HotbarLooksEnabled { get; set; } = true;
    [Newtonsoft.Json.JsonIgnore] public bool PitButtons => MiscMinimapButton.Enabled || MiscSystemMenuLine;

    // Our own look for parts of the game's interface.
    public bool ReskinEnabled { get; set; } = true;
    public HotbarSkin ReskinHotbar { get; set; } = new() { Id = "" }; // the first version, only copied once into the presets
    public List<HotbarSkin> ReskinSlotPresets { get; set; } = new(); // at least one, see EnsureDefaults
    public SlotSkinChoice ReskinHotbars { get; set; } = new();
    public SlotSkinChoice ReskinCrossHotbars { get; set; } = new();
    public SlotSkinChoice ReskinQolBar { get; set; } = new(); // the buttons of the plugin QoL Bar (QolBarSkin)
    public LimitBreakLook ReskinLimitBreak { get; set; } = new();
    public XpBarLook ReskinXpBar { get; set; } = new();
    public MinimapLook ReskinMinimap { get; set; } = new();
    public CurrencyLook ReskinCurrency { get; set; } = new();
    public BagLook ReskinBags { get; set; } = new();
    public WindowLook ReskinWindows { get; set; } = new();
    public bool ReskinWindowsMade { get; set; } = false;
    public bool ReskinWindowButtonsMade { get; set; } = false;
    public ChatLook ReskinChat { get; set; } = new();
    public MenuLook ReskinMainMenu { get; set; } = new();
    public ScenarioLook ReskinScenario { get; set; } = new();
    public LootLook MiscLoot { get; set; } = new(); // LootWindow
    public ClickMenuLook ReskinClickMenus { get; set; } = new();
    public PopupLook ReskinPopups { get; set; } = new();
    public DutyListLook ReskinDutyList { get; set; } = new();
    public IconSkins ReskinIcons { get; set; } = new();
    // Position and size of hotbars 1 to 10 (HotbarLayout).
    public HotbarPlace[] ReskinHotbarPlaces { get; set; } = NewHotbarPlaces();
    private static HotbarPlace[] NewHotbarPlaces() => [new(), new(), new(), new(), new(), new(), new(), new(), new(), new()];

    // Meter: damage and healing of the group (MeterReader counts, MeterBars shows).
    public bool MeterEnabled { get; set; } = true;
    public MeterLook Meter { get; set; } = new();

    // Only on with default settings that were just put in: ScreenFit does it once and switches it off.
    public bool FitPlacesToScreen { get; set; } = false;

    // Only on after a fresh install, until the first-time setup is finished or skipped (SetupWindow). Never part of a profile.
    public bool SetupWanted { get; set; } = false;

    // Misc. tab: the module switch, and actions on the character under the mouse (MouseoverCast).
    public bool MiscEnabled { get; set; } = true;
    public bool MiscMouseoverCast { get; set; } = false;
    public BossCastLook MiscBossCasts { get; set; } = new(); // BossCastbars
    public PitButtonLook MiscMinimapButton { get; set; } = new(); // PitButton
    public bool MiscSystemMenuLine { get; set; } = true; // SystemMenuLine
    public CharacterListLook MiscCharacters { get; set; } = new(); // CharacterMenu
    public AoeMarkerLook AoeMarkers { get; set; } = new(); // Experimental: AoeMarkers
    public bool AoeInspectorOn { get; set; } = false; // development copy only: goes on after a reload
    public PopotoLook PopotoScaler { get; set; } = new(); // Nonsense: PopotoScaler
    public bool MiscHideInventoryGrid { get; set; } = false; // GameFramesHider
    public bool MiscHideJobGauges { get; set; } = false;

    // Misc.: the plugins (internal names) that are off while the game's UI is reloaded (UiReloader). An array: a saved list would be added to the default.
    public string[] MiscReloadPlugins { get; set; } = ["WayneQoLBar"];

    // Trackers tab: the module switch, the list, and how far in front they are.
    public bool TrackersEnabled { get; set; } = true;
    public List<TrackerGroup> TrackerGroups { get; set; } = new();
    public List<Tracker> Trackers { get; set; } = new();
    public KamiToolKit.Core.Enums.OverlayLayer TrackerLayer { get; set; } = KamiToolKit.Core.Enums.OverlayLayer.BehindUserInterface;

    // Hotbar Rules > Misc.: show the action ID after the name in action tooltips (TooltipActionId).
    public bool ShowActionIdInTooltip { get; set; } = false;

    // Nameplates: one full set of settings per kind (one sub-tab each).
    public NameplateStyle NameplateHostileNpc { get; set; } = new();
    public NameplateStyle NameplateFriendlyNpc { get; set; } = new();
    public NameplateStyle NameplateHostilePlayer { get; set; } = new();
    public NameplateStyle NameplateFriendlyPlayer { get; set; } = new();
    public NameplateStyle NameplateCompanion { get; set; } = new();
    public NameplateStyle NameplateMinion { get; set; } = new();
    public NameplateStyle NameplateObject { get; set; } = new();
    // Nameplates > Targeted/Hovered: corners around the nameplate (CornerPieces).
    public NameplateCorners NameplateTargeted { get; set; } = new();
    public NameplateCorners NameplateHovered { get; set; } = new();
    public bool CompanionsSplit { get; set; } = false;
    public bool NameplateStylesMade { get; set; } = false;
    public bool NameplateNpcTitlesMade { get; set; } = false;
    public bool NameplateObjectsMade { get; set; } = false; // MakeObjectNameplates
    public bool DefaultColorsMade { get; set; } = false; // DefaultColors.Renew

    public NameplateStyle NameplateStyleOf(NameplateType type) => type switch
    {
        NameplateType.HostileNpc => NameplateHostileNpc,
        NameplateType.FriendlyNpc => NameplateFriendlyNpc,
        NameplateType.HostilePlayer => NameplateHostilePlayer,
        NameplateType.Companion => NameplateCompanion,
        NameplateType.Minion => NameplateMinion,
        NameplateType.Object => NameplateObject,
        _ => NameplateFriendlyPlayer,
    };

    // OLD single set of nameplate settings, copied once into the four kinds above (MakeNameplateStyles).
    // Only NameplateSimple (the module switch) is still used.
    // Nameplates: our own HP bar (NameplateBars). Positions and sizes in plate units (a plate is 288x112; the game's
    // bar background is at (78,96) 132x16, its fill inset by 4).
    public bool NameplateBarEnabled { get; set; } = false;
    public bool NameplateHideGameBar { get; set; } = false;
    public int NameplateBarX { get; set; } = 44;
    public int NameplateBarY { get; set; } = 80;
    public int NameplateBarWidth { get; set; } = 200;
    public int NameplateBarHeight { get; set; } = 24;
    public int NameplateBarPadding { get; set; } = 2;
    public System.Numerics.Vector4 NameplateBarBackColor { get; set; } = DefaultColors.Back;
    public System.Numerics.Vector4 NameplateBarFillColor { get; set; } = new(0.35f, 1f, 0.5f, 1f);

    // Nameplates: "Simple nameplate" (our bar as a rectangle + name left + level right inside, icon left of it,
    // game name/icon/bar hidden, click zone fitted to the rectangle).
    public bool NameplateSimple { get; set; } = false;
    public int NameplateTextSize { get; set; } = 14;
    public int NameplateTextInset { get; set; } = 4;
    public int NameplateIconGap { get; set; } = 2;
    // Simple nameplate: shorten names longer than this many letters: first word kept, the others become initials
    // ("Molten Phoebad" -> "Molten P.", "A B C" -> "A B.C.").
    public bool NameplateShortenNames { get; set; } = false;
    public int NameplateShortenOver { get; set; } = 12;
    // Nameplates: keep our nameplate the same size at any distance (the game shrinks plates far away).
    public bool NameplateFixedSize { get; set; } = true;
    // Nameplates: draw ours in front of walls and obstacles (the game hides untargeted plates behind them).
    public bool NameplateAlwaysInFront { get; set; } = true;
    public System.Numerics.Vector4 NameplateTextColor { get; set; } = new(1f, 1f, 1f, 1f);
    public System.Numerics.Vector4 NameplateTextOutlineColor { get; set; } = new(0f, 0f, 0f, 1f);

    // Once (2026-12-16): the X of the bags, as the owner set it, is now the X of every window.
    private void MakeWindows()
    {
        if (ReskinWindowsMade)
            return;
        ReskinWindows.Close = ReskinBags.Close;
        ReskinWindows.CloseSize = ReskinBags.CloseSize;
        ReskinWindows.CloseBorder = ReskinBags.CloseBorder;
        ReskinWindows.CloseRounding = ReskinBags.CloseRounding;
        ReskinWindows.CloseColor = ReskinBags.CloseColor;
        ReskinWindows.CloseHighlight = ReskinBags.CloseHighlight;
        ReskinWindows.CloseBack = ReskinBags.CloseBack;
        ReskinWindows.CloseBorderColor = ReskinBags.CloseBorderColor;
        ReskinWindowsMade = true;
        Save();
    }

    // Once (2026-12-17): the buttons and texts inside windows start like those of the bags.
    private void MakeWindowButtons()
    {
        if (ReskinWindowButtonsMade)
            return;
        static NameplateCorners Copy(NameplateCorners from)
            => new() { Show = from.Show, Color = from.Color, Size = from.Size, Thickness = from.Thickness, Distance = from.Distance };
        var inside = ReskinWindows.Inside;
        inside.Border = ReskinBags.TabBorder;
        inside.Color = ReskinBags.TabColor;
        inside.BorderColor = ReskinBags.TabBorderColor;
        inside.SelectedCorners = Copy(ReskinBags.TabSelectedCorners);
        inside.HoverCorners = Copy(ReskinBags.TabHoverCorners);
        inside.Font = ReskinBags.Font;
        inside.Bold = ReskinBags.Bold;
        inside.SizePercent = ReskinBags.SizePercent;
        ReskinWindowButtonsMade = true;
        Save();
    }

    // Once: the four kinds start as copies of the single set the owner had before the sub-tabs (2026-12-15).
    private void MakeNameplateStyles()
    {
        if (NameplateStylesMade)
            return;

        NameplateStyle Copy() => new()
        {
            X = NameplateBarX,
            Y = NameplateBarY,
            Width = NameplateBarWidth,
            Height = NameplateBarHeight,
            Padding = NameplateBarPadding,
            BackColor = NameplateBarBackColor,
            FillColor = NameplateBarFillColor,
            FixedSize = NameplateFixedSize,
            AlwaysInFront = NameplateAlwaysInFront,
            TextSize = NameplateTextSize,
            TextInset = NameplateTextInset,
            IconGap = NameplateIconGap,
            TextColor = NameplateTextColor,
            TextOutlineColor = NameplateTextOutlineColor,
            ShortenNames = NameplateShortenNames,
            ShortenOver = NameplateShortenOver,
        };

        NameplateHostileNpc = Copy();
        NameplateFriendlyNpc = Copy();
        NameplateHostilePlayer = Copy();
        NameplateFriendlyPlayer = Copy();
        NameplateStylesMade = true;
        Save();
    }

    // Once (2026-12-15): what was "Friendly NPC" (pets, chocobos...) is now "Companions" and keeps its settings. The new
    // Friendly NPC (quest NPCs, vendors) starts with the same look, as text.
    private bool SplitCompanions()
    {
        if (CompanionsSplit)
            return false;

        NameplateCompanion = NameplateFriendlyNpc;
        var json = Newtonsoft.Json.JsonConvert.SerializeObject(NameplateFriendlyNpc);
        NameplateFriendlyNpc = Newtonsoft.Json.JsonConvert.DeserializeObject<NameplateStyle>(json) ?? new NameplateStyle();
        NameplateFriendlyNpc.Enabled = true;
        NameplateFriendlyNpc.Mode = NameplateMode.TextOnly;
        // Head Marker defaults (the owner's values).
        NameplateFriendlyNpc.TextOnly.ShowIcon = true;
        NameplateFriendlyNpc.TextOnly.IconAfter = false;
        NameplateFriendlyNpc.TextOnly.IconScalePercent = 250;
        NameplateFriendlyNpc.TextOnly.IconX = 5;
        NameplateFriendlyNpc.TextOnly.IconY = 0;
        CompanionsSplit = true;
        return true;
    }

    // Once (2026-12-19): minions and objects had the game's nameplates. They start with the look of the friendly NPCs.
    private bool MakeObjectNameplates()
    {
        if (NameplateObjectsMade)
            return false;
        NameplateMinion = Copy();
        NameplateObject = Copy();
        NameplateObjectsMade = true;
        return true;

        NameplateStyle Copy()
        {
            var json = Newtonsoft.Json.JsonConvert.SerializeObject(NameplateFriendlyNpc);
            var style = Newtonsoft.Json.JsonConvert.DeserializeObject<NameplateStyle>(json) ?? new NameplateStyle();
            // Icon: theirs is not the head marker, which stays above them.
            (style.TextOnly.IconScalePercent, style.TextOnly.IconX, style.TextOnly.IconY) = (100, 0, 0);
            style.TextOnly.ShowTitle = false;
            return style;
        }
    }

    // Once (2026-12-19): what was off because its whole tab was off is now off itself, so nobody sees a change. Also for profiles.
    public bool SplitSwitches()
    {
        if (SwitchesMade)
            return false;
        HotbarLooksEnabled = ReskinEnabled || HotbarsEnabled; // both off: its parts keep their own switches
        if (HotbarLooksEnabled && !ReskinEnabled)
        {
            ReskinHotbars.Enabled = ReskinCrossHotbars.Enabled = ReskinQolBar.Enabled = false;
            foreach (var place in ReskinHotbarPlaces)
                place.Enabled = false;
        }
        if (HotbarLooksEnabled && !HotbarsEnabled)
            CooldownSwipe.Enabled = CooldownText.Enabled = ChargesText.Enabled = ShortcutText.Enabled = HideResourceCost = HideShortcutText = OutOfRangeOverlay = false;
        if (!HotbarsEnabled)
            ShowActionIdInTooltip = false;
        if (!ReskinEnabled)
            ReskinMinimap.Enabled = ReskinChat.Enabled = ReskinDutyList.Enabled = ReskinScenario.Enabled = ReskinMainMenu.Enabled = ReskinXpBar.Enabled = ReskinLimitBreak.Enabled =
                ReskinCurrency.Enabled = ReskinWindows.Enabled = ReskinWindows.Map.Enabled = ReskinWindows.Town.Enabled = ReskinBags.Enabled = ReskinClickMenus.Enabled = ReskinPopups.Enabled = ReskinIcons.Enabled = false;
        if (!ReskinWindows.Enabled)
            ReskinWindows.Tooltips.Enabled = ReskinWindows.Character.Enabled = ReskinWindows.TeleportShortcuts = ReskinWindows.DutyBarInside = false; // they needed it
        if (!MiscEnabled)
            MiscMouseoverCast = MiscBossCasts.Enabled = MiscMinimapButton.Enabled = MiscSystemMenuLine = MiscCharacters.Enabled = MiscLoot.Enabled = MiscHideInventoryGrid = MiscHideJobGauges = false;
        ReskinEnabled = MiscEnabled = SwitchesMade = true;
        return true;
    }

    public void EnsureDefaults()
    {
        UnitFrameAlliance.PlaceSecond();
        MoveOldConditions();

        UpgradeConditions();
        FillGaugeFields();
        MakeNameplateStyles();
        var moved = SplitSwitches();
        foreach (var type in Enum.GetValues<NameplateType>())
            moved |= NameplateStyleOf(type).MakeElements();
        moved |= SplitCompanions();
        // After the split: Companions must get its own values.
        foreach (var type in Enum.GetValues<NameplateType>())
        {
            moved |= NameplateStyleOf(type).MakeDebuffs(type);
            moved |= NameplateStyleOf(type).MakeCastbar(type);
        }
        // Friendly NPCs have no HP or level: text only, their tab has no choice.
        NameplateFriendlyNpc.Mode = NameplateMode.TextOnly;
        if (!AuraTargetHideGameMade)
        {
            AuraTarget.HideGame = true;
            AuraTargetHideGameMade = true;
            moved = true;
        }
        if (!NameplateNpcTitlesMade)
        {
            // Was always off before 2026-12-17, so nobody has chosen that.
            NameplateFriendlyNpc.TextOnly.ShowTitle = true;
            NameplateNpcTitlesMade = true;
            moved = true;
        }
        if (!DefaultColorsMade)
        {
            DefaultColors.Renew(this);
            DefaultColorsMade = true;
            moved = true;
        }
        moved |= MakeObjectNameplates(); // after everything the friendly NPCs get
        NameplateMinion.Mode = NameplateObject.Mode = NameplateMode.TextOnly;
        moved |= ReskinIcons.MakeSets();
        MakeWindows();
        ReskinMinimap.MakeAnchors();
        ReskinMinimap.FillPixels();
        if (ReskinMinimap is { OwnPlace: true, PlaceFilled: true }) // else MinimapSkin, once it knows the game's scale
            ReskinMinimap.MakeSymbolPixels(ReskinMinimap.DrawnScale());
        ReskinMainMenu.MakeAnchor(ReskinScenario is { Enabled: true, InMenu: true, MenuLeft: true });
        MakeWindowButtons();
        if (moved)
            Save();

        if (Presets.Count == 0)
        {
            Presets.Add(new AppearancePreset { Name = "Ready (soft green)", Color = new Vector4(0.35f, 1f, 0.5f, 1f), Intensity = 0.55f });
            Presets.Add(new AppearancePreset { Name = "Cap warning (strong yellow)", Color = new Vector4(1f, 0.85f, 0.1f, 1f), Intensity = 1f });
            Save();
        }

        // Two ready-made built-in ants presets, added once (deleting them later is respected).
        if (!BuiltInAntPresetsAdded)
        {
            Presets.Add(new AppearancePreset
            {
                Name = "Marching ants (game-like)",
                ImageMode = GlowImageMode.BuiltInAnts,
                Color = new Vector4(1f, 0.85f, 0.1f, 1f),
                AntThickness = 2f,
                AntSegments = 16,
                AntSpeed = 4f,
            });
            Presets.Add(new AppearancePreset
            {
                Name = "Bold ants",
                ImageMode = GlowImageMode.BuiltInAnts,
                Color = new Vector4(1f, 0.85f, 0.1f, 1f),
                AntThickness = 4f,
                AntSegments = 8,
                AntSpeed = 2f,
            });
            BuiltInAntPresetsAdded = true;
            Save();
        }

        if (BarPresets.Count == 0)
        {
            BarPresets.Add(new BarPreset { Id = "bar", Name = "Top Bar" }); // fixed ID: the same in every profile
            Save();
        }

        if (ReskinSlotPresets.Count == 0)
        {
            ReskinSlotPresets.Add(ReskinHotbar.CopyAs("slots", "Clean slots"));
            Save();
        }

        if (TextPresets.Count == 0)
        {
            TextPresets.Add(new TextPreset { Id = "text", Name = "Generic Text" });
            Save();
        }
    }

    // Gauge conditions saved with the old Reaper-only list: name the gauge value instead (works for every job).
    private void FillGaugeFields()
    {
        var filled = false;
        foreach (var condition in Rules.SelectMany(r => r.Conditions))
        {
            if (condition.Type != ConditionType.Gauge || condition.GaugeField != "")
                continue;
            condition.GaugeField = condition.Gauge switch
            {
                GaugeType.ReaperSoul => "Soul",
                GaugeType.ReaperShroud => "Shroud",
                GaugeType.ReaperLemureShroud => "LemureShroud",
                GaugeType.ReaperVoidShroud => "VoidShroud",
                GaugeType.ReaperEnshroudSecondsLeft => "EnshroudedTimeRemaining",
                _ => "",
            };
            filled = true;
        }

        if (filled)
            Save();
    }

    // Conditions saved before the Aura/Cooldown/Gauge rework: fill the new fields so they behave exactly as before. Once.
    private void UpgradeConditions()
    {
        var upgraded = false;
        foreach (var condition in Rules.SelectMany(r => r.Conditions))
        {
            if (condition.Upgraded)
                continue;

            switch (condition.Type)
            {
                case ConditionType.Aura: // was: our status on a hostile target is missing or has <= Threshold seconds left
                    condition.AuraOn = AuraOwner.Target;
                    condition.TargetKind = TargetKind.Hostile;
                    condition.OnlyMine = true;
                    condition.AuraState = AuraState.Present;
                    condition.CheckAuraTime = true;
                    condition.AuraTimeCompare = Compare.LessOrEqual;
                    condition.AuraSeconds = condition.Threshold;
                    condition.MissingCountsAsTrue = true;
                    break;

                case ConditionType.Cooldown:
                    condition.CooldownState = CooldownState.OffCooldown;
                    break;

                case ConditionType.Gauge: // was: Reaper Soul >= Threshold
                    condition.Gauge = GaugeType.ReaperSoul;
                    condition.GaugeCompare = Compare.GreaterOrEqual;
                    condition.GaugeAmount = condition.Threshold;
                    break;
            }

            condition.Upgraded = true;
            upgraded = true;
        }

        if (upgraded)
            Save();
    }

    // Rules saved before the Conditions list had one condition in their own fields: move it into the list, once.
    private void MoveOldConditions()
    {
        var moved = false;
        foreach (var rule in Rules)
        {
            if (rule.OldConditionMoved)
                continue;

            if (rule.Conditions.Count == 0)
            {
                rule.Conditions.Add(new RuleCondition
                {
                    Type = rule.Condition,
                    StatusName = rule.StatusName,
                    ActionName = rule.ActionName,
                    Threshold = rule.Threshold,
                });
            }
            rule.OldConditionMoved = true;
            moved = true;
        }

        if (moved)
            Save();
    }

    // What a fresh install starts with: the owner's look without their rules and trackers, built into the plugin (DefaultSettings.json).
    // Settings that are not in that file keep the value written in the code.
    public static Configuration FirstStart()
    {
        using var file = typeof(Configuration).Assembly.GetManifestResourceStream("DefaultSettings.json");
        if (file == null)
            return new Configuration();
        using var reader = new System.IO.StreamReader(file);
        return Newtonsoft.Json.JsonConvert.DeserializeObject<Configuration>(reader.ReadToEnd()) ?? new Configuration();
    }

    // Never saved: it must not replace the real settings.
    private bool neverSave;

    // The same, to compare with and for the "Default" profile.
    public static Configuration Defaults()
    {
        var defaults = FirstStart();
        defaults.neverSave = true;
        defaults.EnsureDefaults();
        return defaults;
    }

    // The below exists just to make saving less cumbersome
    public void Save()
    {
        if (neverSave)
            return;
        Plugin.PluginInterface.SavePluginConfig(this);
    }
}
[Serializable]
public class AppearancePreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "New style";
    public Vector4 Color { get; set; } = new Vector4(1f, 1f, 0f, 1f);
    public float Intensity { get; set; } = 1f;

    // "Game ants" recolors the game's ants. "My image" shows our own image piece instead (ants turned off while it shows).
    public GlowImageMode ImageMode { get; set; } = GlowImageMode.GameAnts;

    // For "My image": a full path to a PNG/JPG on disk, or a game path (then U/V/TexWidth/TexHeight pick the picture).
    public string ImagePath { get; set; } = "ui/uld/IconA_Frame.tex";
    public int U { get; set; } = 96;
    public int V { get; set; } = 96;
    public int TexWidth { get; set; } = 48;
    public int TexHeight { get; set; } = 48;

    // On-screen size, centered on the 48x48 ants box, then nudged. 44x44 nudge (0,-1) fits a 42x42 frame PNG.
    public int PieceWidth { get; set; } = 44;
    public int PieceHeight { get; set; } = 44;
    public int OffsetX { get; set; } = 0;
    public int OffsetY { get; set; } = -1;

    // For "Built-in ants": drawn by the plugin (AntSheet) and animated frame by frame.
    public float AntThickness { get; set; } = 2f;   // on-screen pixels (at the piece's size)
    public int AntSegments { get; set; } = 16;      // dashes around the slot
    public bool AntClockwise { get; set; } = false; // the game's ants go counter-clockwise
    public float AntSpeed { get; set; } = 4f;       // dashes passing a point per second (about 4 matches the game)
    public AntStyle AntStyle { get; set; } = AntStyle.Dashes;
    public float AntCornerRadius { get; set; } = 6f;  // on-screen pixels; 0 = perfectly square
    public float AntDashLength { get; set; } = 0.5f;  // share of each step that is dash (dashes) or glowing tail (glow)
    public float AntGlowBase { get; set; } = 0.55f;   // soft glow only: brightness between the sparks (0 = sparks only)

    // The same look around something of another size: as far outside it as outside a 40x40 icon, with dashes of the same length.
    public AppearancePreset Around(int width, int height)
    {
        var copy = (AppearancePreset)MemberwiseClone();
        copy.PieceWidth = Math.Max(8, PieceWidth - 40 + width);
        copy.PieceHeight = Math.Max(8, PieceHeight - 40 + height);
        copy.AntSegments = Math.Clamp((int)MathF.Round(AntSegments * (copy.PieceWidth + copy.PieceHeight) / (float)Math.Max(8, PieceWidth + PieceHeight)), 1, AntSheet.MostSegments);
        return copy;
    }

    // Owner's chosen starting values per built-in style (Presets tab screenshots, 2026-12-14).
    // Applied when a style is picked; color and intensity are left as they are.
    public void ApplyStyleDefaults(AntStyle style)
    {
        AntStyle = style;
        AntCornerRadius = 0f;
        AntClockwise = false;
        OffsetX = 0;
        OffsetY = -1;

        switch (style)
        {
            case AntStyle.Glow:
                AntThickness = 3f;
                AntSegments = 4;
                AntDashLength = 0.5f;
                AntGlowBase = 0.5f;
                AntSpeed = 2f;
                PieceWidth = PieceHeight = 50;
                break;

            case AntStyle.Dots:
                AntThickness = 3f;
                AntSegments = 16;
                AntSpeed = 4f;
                PieceWidth = PieceHeight = 42;
                break;

            default:
                AntThickness = 2f;
                AntSegments = 16;
                AntDashLength = 0.5f;
                AntSpeed = 4f;
                PieceWidth = PieceHeight = 42;
                break;
        }
    }

    [Newtonsoft.Json.JsonIgnore]
    public bool UsesOwnPiece => ImageMode is GlowImageMode.MyImage or GlowImageMode.BuiltInAnts;
}

public enum AntStyle
{
    Dashes,
    Dots,
    Glow,
}

public enum GlowImageMode
{
    GameAnts,
    MyImage,
    BuiltInAnts,
}
