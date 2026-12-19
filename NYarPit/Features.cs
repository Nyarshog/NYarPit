using System;
using System.Collections.Generic;
using System.Linq;

namespace NYarPit;

public enum FeatureCategory { Combat, Frames, Hud, Windows, System }

public enum FeatureId
{
    HotbarRules, Trackers, Meter, BossCastbars, MouseoverCast,
    UnitFrames, Auras, Nameplates,
    Hotbars, Minimap, Chat, DutyList, MainScenario, MainMenu, XpBar, LimitBreak, Currency, HideElements,
    WindowStyle, Tooltips, CharacterWindow, Bags, Map, Duties, Teleport, ClickMenus, Popups, JobIcons,
    Profiles, Setup, Characters, PitButtons, ReloadUi,
}

// One page of the settings window and one card on its Home page. Get and Set null: nothing to switch on or off.
// Words: more to find it by in the search. Parts: two or more things with a switch of their own on one page; on = at least one of them.
// Extra: not part of "All on". Needs: what it cannot do without, when that is off.
public sealed record Feature(FeatureId Id, FeatureCategory Category, string Name, string Text, Func<Configuration, bool>? Get = null, Action<Configuration, bool>? Set = null,
    string Words = "", bool Parts = false, bool Extra = false, Func<Configuration, string?>? Needs = null)
{
    public bool Matches(string search) => search.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .All(word => Name.Contains(word, StringComparison.OrdinalIgnoreCase) || Text.Contains(word, StringComparison.OrdinalIgnoreCase) || Words.Contains(word, StringComparison.OrdinalIgnoreCase));
}

// All features in the order of the window: the only list of them. The settings window (Pages.cs) and the first-time setup are made from it.
public static class Features
{
    public static readonly (FeatureCategory Category, string Name)[] Categories =
    [
        (FeatureCategory.Combat, "Combat"), (FeatureCategory.Frames, "Frames"), (FeatureCategory.Hud, "HUD"), (FeatureCategory.Windows, "Windows"), (FeatureCategory.System, "System"),
    ];

    public static readonly Feature[] All =
    [
        new(FeatureId.HotbarRules, FeatureCategory.Combat, "Hotbar Rules", "Your own rules for when a button glows, and for bars and numbers on your buttons.",
            c => c.HotbarsEnabled, (c, v) => c.HotbarsEnabled = v, "ants glow highlight preset action condition"),
        new(FeatureId.Trackers, FeatureCategory.Combat, "Trackers", "Icons and bars of your own anywhere on the screen, for cooldowns, buffs and job gauges.",
            c => c.TrackersEnabled, (c, v) => c.TrackersEnabled = v, "weakauras timer aura"),
        new(FeatureId.Meter, FeatureCategory.Combat, "Damage Meter", "Damage and healing of your group while you fight, in a small window.",
            c => c.MeterEnabled, (c, v) => c.MeterEnabled = v, "dps hps parse"),
        new(FeatureId.BossCastbars, FeatureCategory.Combat, "Boss Castbars", "A large castbar for each boss that is casting.",
            c => c.MiscBossCasts.Enabled, (c, v) => c.MiscBossCasts.Enabled = v, "cast"),
        new(FeatureId.MouseoverCast, FeatureCategory.Combat, "Mouseover Cast", "Uses your actions on the character under the mouse instead of your target. Handy for healers.",
            c => c.MiscMouseoverCast, (c, v) => c.MiscMouseoverCast = v, "auto hover heal", Extra: true),

        new(FeatureId.UnitFrames, FeatureCategory.Frames, "Unit Frames", "HP and MP bars with castbars for you, your target, its target, your focus, your party, the alliance and the enemy list.",
            c => c.UnitFramesEnabled, (c, v) => c.UnitFramesEnabled = v, "health mana party list enmity shield castbar"),
        new(FeatureId.Auras, FeatureCategory.Frames, "Buffs & Debuffs", "Buffs and debuffs of you, your target, its target and your focus as rows of icons with the time left.",
            c => c.AurasEnabled, (c, v) => c.AurasEnabled = v, "auras status"),
        new(FeatureId.Nameplates, FeatureCategory.Frames, "Nameplates", "Nameplates over enemies, players and NPCs: a bar with the name, level, castbar and debuffs.",
            c => c.NameplateSimple, (c, v) => c.NameplateSimple = v, "aggro minion head marker"),

        new(FeatureId.Hotbars, FeatureCategory.Hud, "Hotbars", "How the hotbars look, where they are, and their cooldowns and texts. Also cross hotbars and QoL Bar.",
            c => c.HotbarLooksEnabled, (c, v) => c.HotbarLooksEnabled = v, "slots swipe charges keybind shortcut resource cost out of range position scale"),
        new(FeatureId.Minimap, FeatureCategory.Hud, "Minimap", "A square or round minimap with its own border, icons, compass and sun.",
            c => c.ReskinMinimap.Enabled, (c, v) => c.ReskinMinimap.Enabled = v, "north zoom"),
        new(FeatureId.Chat, FeatureCategory.Hud, "Chat", "The chat window and tabs taken out of it. The messages keep the game's font and colors.",
            c => c.ReskinChat.Enabled, (c, v) => c.ReskinChat.Enabled = v, "channel log"),
        new(FeatureId.DutyList, FeatureCategory.Hud, "Duty List", "The list of your quests, FATEs and duty objectives.",
            c => c.ReskinDutyList.Enabled, (c, v) => c.ReskinDutyList.Enabled = v, "to do quest fate level sync"),
        new(FeatureId.MainScenario, FeatureCategory.Hud, "Main Scenario", "The guide to your next main scenario quest.",
            c => c.ReskinScenario.Enabled, (c, v) => c.ReskinScenario.Enabled = v, "msq quest"),
        new(FeatureId.MainMenu, FeatureCategory.Hud, "Main Menu", "The row of buttons that opens the game's menus.",
            c => c.ReskinMainMenu.Enabled, (c, v) => c.ReskinMainMenu.Enabled = v, "bar"),
        new(FeatureId.XpBar, FeatureCategory.Hud, "XP Bar", "Your experience, with rested experience and chains.",
            c => c.ReskinXpBar.Enabled, (c, v) => c.ReskinXpBar.Enabled = v, "experience level exp"),
        new(FeatureId.LimitBreak, FeatureCategory.Hud, "Limit Break", "The limit break as bars.",
            c => c.ReskinLimitBreak.Enabled, (c, v) => c.ReskinLimitBreak.Enabled = v, "gauge"),
        new(FeatureId.Currency, FeatureCategory.Hud, "Currency", "The currencies you pick, with their weekly cap.",
            c => c.ReskinCurrency.Enabled, (c, v) => c.ReskinCurrency.Enabled = v, "gil tomestones seals"),
        new(FeatureId.HideElements, FeatureCategory.Hud, "Hide Game Elements", "Hides parts of the game's interface that you do not need.",
            c => c.MiscHideInventoryGrid || c.MiscHideJobGauges, (c, v) => c.MiscHideInventoryGrid = c.MiscHideJobGauges = v, "inventory grid job gauges", Parts: true, Extra: true),

        new(FeatureId.WindowStyle, FeatureCategory.Windows, "Window Style", "The frame, background, buttons, tabs and lists of the game's normal windows.",
            c => c.ReskinWindows.Enabled, (c, v) => c.ReskinWindows.Enabled = v, "border close button font check box dialogue reskin"),
        new(FeatureId.Tooltips, FeatureCategory.Windows, "Tooltips", "Tooltips of items, actions and buttons, and the ID of an action.",
            c => c.ReskinWindows.Tooltips.Enabled || c.ShowActionIdInTooltip, (c, v) => { c.ReskinWindows.Tooltips.Enabled = v; c.ShowActionIdInTooltip &= v; }, "item number", Parts: true),
        new(FeatureId.CharacterWindow, FeatureCategory.Windows, "Character Window", "The order of your gear, its condition, and the border of the preview.",
            c => c.ReskinWindows.Character.Enabled, (c, v) => c.ReskinWindows.Character.Enabled = v, "gear repair equipment", Needs: WindowStyle),
        new(FeatureId.Bags, FeatureCategory.Windows, "Bags", "Your bags, key items and crystals, the Armoury Chest, saddlebags, retainers' bags, and the gear slots of the Character window.",
            c => c.ReskinBags.Enabled, (c, v) => c.ReskinBags.Enabled = v, "inventory armory retainer"),
        new(FeatureId.Map, FeatureCategory.Windows, "Map & Aethernet", "The big map, and the window of an aethernet shard.",
            c => c.ReskinWindows.Map.Enabled || c.ReskinWindows.Town.Enabled, (c, v) => c.ReskinWindows.Map.Enabled = c.ReskinWindows.Town.Enabled = v, "coordinates aether currents aetheryte teleport town", Parts: true),
        new(FeatureId.Duties, FeatureCategory.Windows, "Duty Finder & Loot", "A window with what drops in a duty, and the Duty Finder's settings inside its window.",
            c => c.MiscLoot.Enabled || c.ReskinWindows.DutyBarInside, (c, v) => c.MiscLoot.Enabled = c.ReskinWindows.DutyBarInside = v, "boss coffer chest drops", Parts: true),
        new(FeatureId.Teleport, FeatureCategory.Windows, "Teleport", "A row of shortcuts in the Teleport window: Return, your houses and your aetheryte tickets.",
            c => c.ReskinWindows.TeleportShortcuts, (c, v) => c.ReskinWindows.TeleportShortcuts = v, "aetheryte estate apartment", Needs: WindowFrame),
        new(FeatureId.ClickMenus, FeatureCategory.Windows, "Right-click Menus", "The menus that open with a right click.",
            c => c.ReskinClickMenus.Enabled, (c, v) => c.ReskinClickMenus.Enabled = v, "context"),
        new(FeatureId.Popups, FeatureCategory.Windows, "Popups", "Small messages with a countdown, such as party invites.",
            c => c.ReskinPopups.Enabled, (c, v) => c.ReskinPopups.Enabled = v, "notification invite"),
        new(FeatureId.JobIcons, FeatureCategory.Windows, "Job Icons", "Our own job and role icons instead of the game's, in windows, lists and frames.",
            c => c.ReskinIcons.Enabled, (c, v) => c.ReskinIcons.Enabled = v, "role party finder class"),

        new(FeatureId.Profiles, FeatureCategory.System, "Profiles", "Save, load and share all your settings.", Words: "backup export import"),
        new(FeatureId.Setup, FeatureCategory.System, "Setup", "Go through all features again, as after installing N'yar'pit.", Words: "first welcome"),
        new(FeatureId.Characters, FeatureCategory.System, "Character Switcher", "Your characters in the System menu and as cards on the title screen. Click one to log in with it.",
            c => c.MiscCharacters.Enabled, (c, v) => c.MiscCharacters.Enabled = v, "login account adventurer plate portrait"),
        new(FeatureId.PitButtons, FeatureCategory.System, "N'yar'pit Buttons", "Ways to open this window: a button on the minimap and a line in the System menu.",
            c => c.PitButtons, (c, v) => c.MiscMinimapButton.Enabled = c.MiscSystemMenuLine = v, "icon eye", Parts: true),
        new(FeatureId.ReloadUi, FeatureCategory.System, "Reload UI", "Reloads the game's interface, to show changed Penumbra mods.", Words: "nyprl plugins"),
    ];

    public static IEnumerable<Feature> Of(FeatureCategory category) => All.Where(f => f.Category == category);

    // null: every category. Off takes everything along, on leaves the extras to the player.
    public static void Switch(Configuration config, bool on, FeatureCategory? category = null)
    {
        foreach (var feature in All)
            if ((category == null || feature.Category == category) && !(on && feature.Extra))
                feature.Set?.Invoke(config, on);
    }

    private static string? WindowStyle(Configuration config) => config.ReskinWindows.Enabled ? null : "Needs Window Style, which is off.";

    private static string? WindowFrame(Configuration config) => config.ReskinWindows is { Enabled: true, Frame: true } ? null : "Needs Window Style > Frame and background, which is off.";
}
