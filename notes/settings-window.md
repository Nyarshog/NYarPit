# The plugin's own window

Owner's plan (2026-12-19): 1. structure, 2. wording (clear for people who do not know the plugin, better terms), 3. looks: the structure of the plugin Henchman (Home with cards, categories at the top, search and cog at the top right) in our own style. Other game languages come with it.

## 1. Structure (built 2026-12-19, switches and profiles checked outside the game, window not yet verified in game)
- Home | Combat | Frames | HUD | Windows | System. `Features.cs` is the only list of features: category, name, text, search words, how to read and set its switch. The cards on Home, the pages (`Windows\Tabs\Pages.cs`: `DrawBody`) and the first-time setup are made from it.
- Every feature has its own switch. `ReskinEnabled` and `MiscEnabled` (whole tabs before) are always on now and may be ignored in new code. `Configuration.SplitSwitches` (once, `SwitchesMade`, also run on old profiles before they are loaded) switched everything off that was off because of its tab.
- New settings: `HotbarLooksEnabled` (look, places, cooldowns and texts of hotbars; `HotbarsEnabled` is only the rules and the game's ants now), `IconSkins.Enabled`, `CharacterLook.Enabled`. Tooltips no longer need Window Style. The character window, the Teleport shortcuts and the Duty Finder's settings still do (`Feature.Needs`, shown in orange).
- `Parts`: pages with two or more things that have their own switch (Tooltips, Map & Aethernet, Duty Finder & Loot, N'yar'pit Buttons, Hide Game Elements). On = at least one.
- `Extra`: not part of "All on" (Mouseover Cast, Hide Game Elements). "All on" and "All off" need Ctrl.
- Inspector and Lab: under System, development copy only.
- Comments and older notes still name the old tabs (Reskin > ..., Misc. > ...).
- Checking without the game: build to another folder with `-p:OutputPath=` (the game does not load that one) and use `dotnet fsi` with the DLL. `neverSave` must be set by reflection, or Save fails.

## Still to do
- Wording: "Auras", "Ants", "Reskin", "Misc.", "brackets", "swipe", "slots", and the job letters in `RoleOrder` (English).
- Looks: cards with icons, search and cog at the top right, status.
