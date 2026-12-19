# The plugin's own window

Owner's plan (2026-12-19): 1. structure, 2. wording (clear for people who do not know the plugin, better terms), 3. looks: the structure of the plugin Henchman (Home with cards, categories at the top, search and cog at the top right) in our own style. Other game languages come with it.

## 1. Structure (built 2026-12-19, switches and profiles checked outside the game, owner: all fine)
- Home | Combat | Frames | HUD | Windows | System. `Features.cs` is the only list of features: category, name, text, search words, how to read and set its switch. The cards on Home, the pages (`Windows\Tabs\Pages.cs`: `DrawBody`) and the first-time setup are made from it.
- Every feature has its own switch. `ReskinEnabled` and `MiscEnabled` (whole tabs before) are always on now and may be ignored in new code. `Configuration.SplitSwitches` (once, `SwitchesMade`, also run on old profiles before they are loaded) switched everything off that was off because of its tab.
- New settings: `HotbarLooksEnabled` (look, places, cooldowns and texts of hotbars; `HotbarsEnabled` is only the rules and the game's ants now), `IconSkins.Enabled`, `CharacterLook.Enabled`. Tooltips no longer need Window Style. The character window, the Teleport shortcuts and the Duty Finder's settings still do (`Feature.Needs`, shown in orange).
- `Parts`: pages with two or more things that have their own switch (Tooltips, Map & Aethernet, Duty Finder & Loot, N'yar'pit Buttons, Hide Game Elements). On = at least one.
- `Extra`: not part of "All on" (Mouseover Cast, Hide Game Elements). "All on" and "All off" need Ctrl.
- Inspector and Lab: under System, development copy only.
- Comments and older notes still name the old tabs (Reskin > ..., Misc. > ...).
- Checking without the game: build to another folder with `-p:OutputPath=` (the game does not load that one) and use `dotnet fsi` with the DLL. `neverSave` must be set by reflection, or Save fails.

## 2. Wording (2026-12-19, not yet read by the owner in game)
Use these words for every new text. Only what the player reads changed: names in the code and in the settings are still the old ones.

| In the code | What the player reads |
|---|---|
| Ants | the game's own button glow (explained once as "the moving dashes"); ours: "our glow" |
| Aura | buff or debuff; what you make on the Trackers page is a tracker |
| Preset, look of a glow, bar, number or button | style, on a tab Styles |
| Text rule | number |
| Swipe | Cooldown Swipe (owner: people know that name); its edge is a line |
| Brackets | Corner Brackets (owner) |
| Sign | symbol |
| Tick (on a bar) | mark |
| Gauge, resource | job gauge or MP |
| Healthbar, health, mana, absorb | HP bar, MP bar, shields |
| Edit HUD | the HUD Layout |
| made-up, example | test ("Show a test ...") |
| Our font, our border | custom font, custom border |

- Long grey texts wrap by themselves (`TextWrapPos` in `DrawFeature` and in the right half of Hotbar Rules and Trackers; `Tip` wraps too). A grey text does not repeat the description at the top of its page.
- A page or an empty list first says what the thing is for, with an example. A tip says what happens, then what "off" does.
- A new text starts with what the player sees, not with how it works. Ranges: "0: square. 100: a circle."
- Names that players gave things (and the names of the styles that came with the plugin, such as "Marching ants") are saved settings: not changed.

## Still to do
- The job letters in `RoleOrder` are English: with the languages.
- Looks: cards with icons, search and cog at the top right, status.
