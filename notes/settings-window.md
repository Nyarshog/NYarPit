# The plugin's own window

Owner's plan (2026-12-19): 1. structure, 2. wording (clear for people who do not know the plugin, better terms), 3. looks: the structure of the plugin Henchman (Home with cards, categories at the top, search and cog at the top right) in our own style. Other game languages come with it.

## 1. Structure (built 2026-12-19, switches and profiles checked outside the game, owner: all fine)
- Home | Combat | Frames | HUD | Windows | Experimental | Nonsense | System. Experimental (owner, 2026-12-20): features that are not finished, with one orange warning for the whole category: above its pages, and on Home. Nonsense: `notes/nonsense.md`. They are always `Extra` (not part of "All on"), and not in the first-time setup. When one is finished: give it another category in `Features.cs`, nothing else. `Features.cs` is the only list of features: category, name, text, search words, how to read and set its switch. The cards on Home, the pages (`Windows\Tabs\Pages.cs`: `DrawBody`) and the first-time setup are made from it.
- Every feature has its own switch. `ReskinEnabled` and `MiscEnabled` (whole tabs before) are always on now and may be ignored in new code. `Configuration.SplitSwitches` (once, `SwitchesMade`, also run on old profiles before they are loaded) switched everything off that was off because of its tab.
- New settings: `HotbarLooksEnabled` (look, places, cooldowns and texts of hotbars; `HotbarsEnabled` is only the rules and the game's ants now), `IconSkins.Enabled`, `CharacterLook.Enabled`. Tooltips no longer need Window Style. The character window, the Teleport shortcuts and the Duty Finder's settings still do (`Feature.Needs`, shown in orange).
- `Parts`: pages with two or more things that have their own switch (Tooltips, Map & Aethernet, Duty Finder & Loot, N'yar'pit Buttons, Hide Game Elements). On = at least one.
- `Extra`: not part of "All on" (Mouseover Cast, Hide Game Elements). "All on" and "All off" need Ctrl.
- Inspector and Lab: under System, development copy only.
- Comments and older notes still name the old tabs (Reskin > ..., Misc. > ...).
- Checking without the game: build to another folder with `-p:OutputPath=` (the game does not load that one) and use `dotnet fsi` with the DLL. `neverSave` must be set by reflection, or Save fails.

## 2. Wording (2026-12-19, not yet read by the owner in game)
Other languages: `notes/languages.md`.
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

## 3. Looks (2026-12-19, seen and liked by the owner)
- `Windows\Theme.cs`: colors, thin black borders, no rounding, Overpass (Dalamud's font with a Japanese game client), the dark red of the pit as the main color (owner): `Accent` for areas and lines, `Bright` (lighter) for texts and small icons. Green is only for single things: the server and the eye beside your character in the character switcher (its progress bar is red). Pushed in PreDraw and popped in PostDraw of the main window and the setup.
- No title bar: `DrawTop` (Pages.cs) draws the band with logo, search, cog (= System, which has no tab of its own) and X. While there is something in the search, Home shows what matches.
- Minimize (2026-12-20, works in game): a click on the pit in the band leaves only the pit in a square (`MiniWindow.cs`), where the corner of the window was; click = open again there, drag = move (`Theme.LogoButton`, also moves the large window). The main window stays open for Dalamud (`DrawConditions`), so frames that are unlocked for moving stay unlocked. `/nyp`, the minimap button and the System menu line open it again. Not remembered after a reload.
- Categories and pages are our own buttons, not ImGui tabs: `category` and `lastPage` say what is open. The tabs inside a page are still ImGui's.
- White Corner Brackets: the open page, and the card under the mouse, as on the game's tabs. Red line and icon: the feature is on.
- A card opens on letting go of the mouse, so that dragging one moves the window.
- Inside pages: sections (`ElementFold`) have their switch at the right end and a line beside what is inside; tabs go through `Theme.Tab` (red line on the open one), never `ImGui.BeginTabItem`; the lists of Hotbar Rules and Trackers are lighter panels.
- Our own versions instead of ImGui's: `Theme.Check` (smaller box, same line height), `Theme.Fold` (a section, not half a margin too far left), `Theme.SwitchLine` (switch with words: "Enable" of one tab of a page). Never `ImGui.Checkbox` or `ImGui.CollapsingHeader` on a page.
- Green of "add" buttons and "Showing now": the soft green of the pit. Too long names in the lists of rules and trackers are cut with "...", the whole name is in a tip.
- The gap between the list and the settings (Hotbar Rules, Trackers) can be dragged: `DrawGrip`, one width for both (`WindowListWidth`).
- ImGui draws only up to half of the margin of a window: the top band needs its own `PushClipRect`.
- The red pit is the default everywhere (icon of the plugin list too: `Data/icon-red.png`). Who already had the green button keeps it: it is a saved setting.
- Icons: `Theme.IconOf` (Font Awesome, comes with Dalamud): a new feature needs a line there.

## Still to do
- Languages: `notes/languages.md`.
