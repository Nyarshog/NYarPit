using System;
using System.Collections.Generic;
using System.Linq;

namespace NYarPit;

public enum FeatureCategory { Combat, Frames, Hud, Windows, System, Experimental, Nonsense }

public enum FeatureId
{
    HotbarRules, Trackers, Meter, BossCastbars, MouseoverCast,
    UnitFrames, Auras, Nameplates,
    Hotbars, Minimap, Chat, DutyList, MainScenario, MainMenu, XpBar, LimitBreak, Currency, HideElements,
    WindowStyle, Tooltips, CharacterWindow, Bags, Map, Duties, Teleport, ClickMenus, Popups, JobIcons,
    Profiles, Setup, Characters, PitButtons, ReloadUi, Language,
    AoeMarkers,
    PopotoScaler,
}

// One page of the settings window and one card on its Home page. Get and Set null: nothing to switch on or off.
// Words: more to find it by in the search. Parts: two or more things with a switch of their own on one page; on = at least one of them.
// Extra: not part of "All on". Needs: what it cannot do without, when that is off.
public sealed record Feature(FeatureId Id, FeatureCategory Category, string Name, string Text, Func<Configuration, bool>? Get = null, Action<Configuration, bool>? Set = null,
    string Words = "", bool Parts = false, bool Extra = false, Func<Configuration, string?>? Needs = null)
{
    public bool Matches(string search) => search.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .All(word => Lang.Of(Name).Contains(word, StringComparison.OrdinalIgnoreCase) || Lang.Of(Text).Contains(word, StringComparison.OrdinalIgnoreCase)
            || Name.Contains(word, StringComparison.OrdinalIgnoreCase) || Text.Contains(word, StringComparison.OrdinalIgnoreCase) || Words.Contains(word, StringComparison.OrdinalIgnoreCase));
}

// All features in the order of the window: the only list of them. The settings window (Pages.cs) and the first-time setup are made from it.
public static class Features
{
    public static readonly (FeatureCategory Category, string Name)[] Categories =
    [
        (FeatureCategory.Combat, "Combat"), (FeatureCategory.Frames, "Frames"), (FeatureCategory.Hud, "HUD"), (FeatureCategory.Windows, "Windows"), (FeatureCategory.Experimental, "Experimental"), (FeatureCategory.Nonsense, "Nonsense"),
        (FeatureCategory.System, "System"),
    ];

    public static readonly Feature[] All =
    [
        new(FeatureId.HotbarRules, FeatureCategory.Combat, "Hotbar Rules", "Make a button glow, or put a bar or a number on it, when something happens that you choose.",
            c => c.HotbarsEnabled, (c, v) => c.HotbarsEnabled = v, "ants glow highlight preset style action condition proc"),
        new(FeatureId.Trackers, FeatureCategory.Combat, "Trackers", "Your own icons and bars anywhere on the screen, with the time left of buffs, debuffs and cooldowns, or a job gauge.",
            c => c.TrackersEnabled, (c, v) => c.TrackersEnabled = v, "weakauras timer aura"),
        new(FeatureId.Meter, FeatureCategory.Combat, "Damage Meter", "A list of how much damage and healing each member of your group does.",
            c => c.MeterEnabled, (c, v) => c.MeterEnabled = v, "dps hps parse"),
        new(FeatureId.BossCastbars, FeatureCategory.Combat, "Boss Castbars", "A large castbar for each boss that is casting.",
            c => c.MiscBossCasts.Enabled, (c, v) => c.MiscBossCasts.Enabled = v, "cast"),
        new(FeatureId.MouseoverCast, FeatureCategory.Combat, "Mouseover Cast", "Uses your actions on the character under the mouse instead of your target. Handy for healers.",
            c => c.MiscMouseoverCast, (c, v) => c.MiscMouseoverCast = v, "auto hover heal", Extra: true),

        new(FeatureId.UnitFrames, FeatureCategory.Frames, "Unit Frames", "New HP, MP and castbars for you, your target, your focus target, your party, the alliance and the enemy list.",
            c => c.UnitFramesEnabled, (c, v) => c.UnitFramesEnabled = v, "health mana party list enmity shield castbar"),
        new(FeatureId.Auras, FeatureCategory.Frames, "Buffs & Debuffs", "New rows of icons for the buffs and debuffs on you, your target and your focus target.",
            c => c.AurasEnabled, (c, v) => c.AurasEnabled = v, "auras status"),
        new(FeatureId.Nameplates, FeatureCategory.Frames, "Nameplates", "New nameplates above enemies, players and NPCs, with an HP bar, castbar and your debuffs.",
            c => c.NameplateSimple, (c, v) => c.NameplateSimple = v, "aggro minion head marker"),

        new(FeatureId.Hotbars, FeatureCategory.Hud, "Hotbars", "How your hotbars look, where they are, and how they show cooldowns and keys. Also for cross hotbars and the plugin QoL Bar.",
            c => c.HotbarLooksEnabled, (c, v) => c.HotbarLooksEnabled = v, "slots swipe charges keybind shortcut resource cost out of range position scale"),
        new(FeatureId.Minimap, FeatureCategory.Hud, "Minimap", "A square or round minimap with its own border, icons, compass and sun.",
            c => c.ReskinMinimap.Enabled, (c, v) => c.ReskinMinimap.Enabled = v, "north zoom"),
        new(FeatureId.Chat, FeatureCategory.Hud, "Chat", "A flat, dark chat window, also for tabs you pulled out of it. Your messages stay as they are.",
            c => c.ReskinChat.Enabled, (c, v) => c.ReskinChat.Enabled = v, "channel log"),
        new(FeatureId.DutyList, FeatureCategory.Hud, "Duty List", "A clearer list of your quests, FATEs and duty objectives.",
            c => c.ReskinDutyList.Enabled, (c, v) => c.ReskinDutyList.Enabled = v, "to do quest fate level sync"),
        new(FeatureId.MainScenario, FeatureCategory.Hud, "Main Scenario", "The guide to your next main scenario quest, on the screen or as a button on the Main Menu.",
            c => c.ReskinScenario.Enabled, (c, v) => c.ReskinScenario.Enabled = v, "msq quest"),
        new(FeatureId.MainMenu, FeatureCategory.Hud, "Main Menu", "A flat, dark version of the round buttons that open the game's menus.",
            c => c.ReskinMainMenu.Enabled, (c, v) => c.ReskinMainMenu.Enabled = v, "bar"),
        new(FeatureId.XpBar, FeatureCategory.Hud, "XP Bar", "A flat bar for your experience points, with rested XP and EXP chains.",
            c => c.ReskinXpBar.Enabled, (c, v) => c.ReskinXpBar.Enabled = v, "experience level exp"),
        new(FeatureId.LimitBreak, FeatureCategory.Hud, "Limit Break", "Flat bars that show how far the limit break is.",
            c => c.ReskinLimitBreak.Enabled, (c, v) => c.ReskinLimitBreak.Enabled = v, "gauge"),
        new(FeatureId.Currency, FeatureCategory.Hud, "Currency", "Shows any currencies or items you pick, with how much of the weekly cap you have.",
            c => c.ReskinCurrency.Enabled, (c, v) => c.ReskinCurrency.Enabled = v, "gil tomestones seals"),
        new(FeatureId.HideElements, FeatureCategory.Hud, "Hide Game Elements", "Hides parts of the game's interface that you do not need.",
            c => c.MiscHideInventoryGrid || c.MiscHideJobGauges, (c, v) => c.MiscHideInventoryGrid = c.MiscHideJobGauges = v, "inventory grid job gauges", Parts: true, Extra: true),

        new(FeatureId.WindowStyle, FeatureCategory.Windows, "Window Style", "A flat, dark look for the game's windows: frame, buttons, tabs and lists.",
            c => c.ReskinWindows.Enabled, (c, v) => c.ReskinWindows.Enabled = v, "border close button font check box dialogue reskin"),
        new(FeatureId.Tooltips, FeatureCategory.Windows, "Tooltips", "The same flat look for tooltips. Can also show the ID of an action.",
            c => c.ReskinWindows.Tooltips.Enabled || c.ShowActionIdInTooltip, (c, v) => { c.ReskinWindows.Tooltips.Enabled = v; c.ShowActionIdInTooltip &= v; }, "item number", Parts: true),
        new(FeatureId.CharacterWindow, FeatureCategory.Windows, "Character Window", "Puts your gear in a clearer order and shows how worn each piece is.",
            c => c.ReskinWindows.Character.Enabled, (c, v) => c.ReskinWindows.Character.Enabled = v, "gear repair equipment", Needs: WindowStyle),
        new(FeatureId.Bags, FeatureCategory.Windows, "Bags", "A flat, dark look for your bags, Armoury Chest, saddlebags and retainers, and for the gear slots of the Character window.",
            c => c.ReskinBags.Enabled, (c, v) => c.ReskinBags.Enabled = v, "inventory armory retainer"),
        new(FeatureId.Map, FeatureCategory.Windows, "Map & Aethernet", "A cleaner big map and aethernet window, with the size, zoom and icons you want.",
            c => c.ReskinWindows.Map.Enabled || c.ReskinWindows.Town.Enabled, (c, v) => c.ReskinWindows.Map.Enabled = c.ReskinWindows.Town.Enabled = v, "coordinates aether currents aetheryte teleport town", Parts: true),
        new(FeatureId.Duties, FeatureCategory.Windows, "Duty Finder & Loot", "See what drops in a duty, and find the Duty Finder's settings inside its window.",
            c => c.MiscLoot.Enabled || c.ReskinWindows.DutyBarInside, (c, v) => c.MiscLoot.Enabled = c.ReskinWindows.DutyBarInside = v, "boss coffer chest drops", Parts: true),
        new(FeatureId.Teleport, FeatureCategory.Windows, "Teleport", "Adds shortcuts to the Teleport window: Return, your houses and your aetheryte tickets.",
            c => c.ReskinWindows.TeleportShortcuts, (c, v) => c.ReskinWindows.TeleportShortcuts = v, "aetheryte estate apartment", Needs: WindowFrame),
        new(FeatureId.ClickMenus, FeatureCategory.Windows, "Right-click Menus", "A flat, dark look for the menus that open with a right click.",
            c => c.ReskinClickMenus.Enabled, (c, v) => c.ReskinClickMenus.Enabled = v, "context"),
        new(FeatureId.Popups, FeatureCategory.Windows, "Popups", "A flat, dark look for small messages with a countdown, such as party invites.",
            c => c.ReskinPopups.Enabled, (c, v) => c.ReskinPopups.Enabled = v, "notification invite"),
        new(FeatureId.JobIcons, FeatureCategory.Windows, "Job Icons", "Replaces the game's job and role icons with clear, flat ones in the colors you pick.",
            c => c.ReskinIcons.Enabled, (c, v) => c.ReskinIcons.Enabled = v, "role party finder class"),

        new(FeatureId.Profiles, FeatureCategory.System, "Profiles", "Save your settings, load them again, or share them with others.", Words: "backup export import"),
        // Experimental and Nonsense: always Extra, so nobody gets them without choosing them.
        new(FeatureId.AoeMarkers, FeatureCategory.Experimental, "AoE Markers", "The markers on the ground where an attack will hit fill up in time with the cast, and can have another color.",
            c => c.AoeMarkers.Enabled, (c, v) => c.AoeMarkers.Enabled = v, "telegraph omen ground circle cone", Extra: true),

        new(FeatureId.PopotoScaler, FeatureCategory.Nonsense, "Popoto Scaler", "Makes every Lalafell bigger. Or smaller, if that is possible.",
            c => c.PopotoScaler.Enabled, (c, v) => c.PopotoScaler.Enabled = v, "size model giant scale", Extra: true),

        new(FeatureId.Setup, FeatureCategory.System, "Setup", "Goes through all features step by step, like after installing N'yar'pit.", Words: "first welcome"),
        new(FeatureId.Language, FeatureCategory.System, "Language", "The language of N'yar'pit's own texts.", Words: "sprache langue 言語 german deutsch french français japanese 日本語 translation"),
        new(FeatureId.Characters, FeatureCategory.System, "Character Switcher", "Log in with another character in one click, from the System menu or the title screen.",
            c => c.MiscCharacters.Enabled, (c, v) => c.MiscCharacters.Enabled = v, "login account adventurer plate portrait"),
        new(FeatureId.PitButtons, FeatureCategory.System, "N'yar'pit Buttons", "Ways to open this window: a button on the minimap and a line in the System menu.",
            c => c.PitButtons, (c, v) => c.MiscMinimapButton.Enabled = c.MiscSystemMenuLine = v, "icon eye", Parts: true),
        new(FeatureId.ReloadUi, FeatureCategory.System, "Reload UI", "Loads the game's interface again, so changed Penumbra mods show without logging out.", Words: "nyprl plugins"),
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
