# N'yar'pit: Dalamud plugin for FFXIV

Replaces and extends the game's own UI with native pieces: hotbar glows and reskin, nameplates, unit frames, auras, trackers, damage meter, windows, tooltips, map, AoE markers.
The owner is NOT a programmer. Explain changes in plain language, work in small steps and build after each.

## Environment
- Windows 11, XIVLauncher + Dalamud (API level 15, SDK `Dalamud.NET.Sdk/15.0.0`, `net10.0-windows`), KamiToolKit for native pieces.
- Repo root: `D:\GitHub\NYarPit`. Project: `NYarPit\NYarPit.csproj`. C# namespace: `NYarPit`. Never rename it or a saved class without `SettingsNames.cs`: the settings file holds their full names.
- Build with `dotnet build NYarPit\NYarPit.csproj -p:Platform=x64`. Without `-p:Platform=x64` it silently writes to `bin\Debug\` and the game keeps loading the old DLL. Check the timestamp of `NYarPit\bin\x64\Debug\NYarPit.dll` after building.
- The game reloads the plugin by itself after a build. Then look in `%APPDATA%\XIVLauncher\dalamud.log` for "Finished loading NYarPit" and new errors.
- You cannot test in game: ask the owner to test and to paste `/xllog` lines or screenshots. `/nyp` opens the window.
- Plugin files in game: `%APPDATA%\XIVLauncher\pluginConfigs\NYarPit\` (settings beside it in `NYarPit.json`).

## Rules for working here
- Reading game memory is fine. WRITING to game memory (pieces, hooks) must always: be wrapped in try/catch, be restored on stop, and be released in Dispose before anything else. Discuss before adding any new kind of write.
- Hooks can crash the game if wrong: enable behind try/catch, log clearly, never leave a hook alive after Dispose. Make them only with `Hooks.At` or `Hooks.Find`, never with `GameInterop` directly (a half-made hook crashes the game; they also help when there is no room for one), and find functions with `Dependencies.Find` (patch check).
- The owner commits themself, after testing. Every reply after a change says what to test and gives a commit message. Do not commit user data (window recordings, logs, settings).
- Never commit `NYarPit/Fonts/Expressway.ttf` (may not be distributed; in .gitignore).
- Do not hard-code action or status IDs from memory; look them up by name or verify them.
- Job letters: `JobLetters`, never `ClassJob.Abbreviation` (differs per language). Texts from the screen: `notes/languages.md`.
- If unsure about a game structure, say so and add a read-only debug view first (like the Inspector) instead of guessing.

## Notes: read only what the task needs
Everything learned so far is in `notes/`, one file per topic. Before working on a topic, read its file (or search it with Grep): it holds node numbers, traps and decisions that are not in the code. New facts go into the topic's file, not here. Keep this file short. "Not yet verified" there = nobody has seen it work. Features in daily use no longer carry that mark (removed 2026-12-20, not checked one by one).

| File | About |
|---|---|
| `notes/files.md` | Which folder holds what, what the older code files do |
| `notes/hotbars.md` | Hotbar Rules tab and groups, hotbar slots, bars, texts, cooldown options |
| `notes/glow-and-lab.md` | Glow images, own ants, first use of KamiToolKit, pieces inside a slot, the Lab |
| `notes/nameplates.md` | Nameplates, debuffs, castbars, corners, fonts, positions on screen |
| `notes/unit-frames.md` | Player, target, party, alliance, enemy list |
| `notes/auras-trackers.md` | Auras tab and Trackers, the plan for company buff and chocobo timers |
| `notes/misc.md` | Mouseover cast, boss castbars, plugin icon, minimap and hotbar button, System menu line, character switcher, duty loot |
| `notes/meter.md` | Damage and healing meter |
| `notes/profiles.md` | Profiles, default settings, first-time setup window, one-time upgrade flags |
| `notes/settings-window.md` | The plugin's own window: Home, categories, pages, switches, steps still to do |
| `notes/ui-reload.md` | `/nyprl`, other plugins that keep old pictures |
| `notes/reskin.md` | Hotbars (look, position, clicks, Edit HUD), QoL Bar, limit break, minimap, currency, job icons |
| `notes/bags.md` | Bags, Armoury Chest, saddlebags, retainers, speed |
| `notes/windows.md` | Game windows in general: frames, what is inside, tooltips, window recorder, plugins that count pieces, left apart or still to do |
| `notes/window-list.md` | Each game window by itself (Character, social, company, Duty Finder, Teleport...): search its name |
| `notes/map.md` | Big map and Aethernet window (minimap: `reskin.md`) |
| `notes/reskin-misc.md` | Main menu, main scenario, click menus, duty list, XP bar, chat |
| `notes/aoe-markers.md` | AoE markers on the ground: color and filling (Experimental), how the game makes them, the inspector |
| `notes/nonsense.md` | Nonsense tab: features only for fun (Popoto Scaler) |
| `notes/speed.md` | Speed test, speed findings, safety checks |
| `notes/release.md` | Making a release (`release.ps1`, `repo.json`), what was never tested |
| `notes/languages.md` | Other game languages: the plan, what is known |
| `notes/patch-day.md` | After a game or Dalamud update: what can break, checklist, KamiToolKit or our own |

## Owner's standing wishes
- Every feature has a page whose FIRST option switches it on or off, and a card with the same switch on Home; off = greyed out and the game left alone. A new feature = a line in `Features.cs` and a case in `Pages.cs` (`notes/settings-window.md`).
- Buttons that add something are green (`AddButton`), buttons that remove something are red (`RemoveButton`).
- Native pieces in the game's own UI, not ImGui overlays.
- Reskin look: flat dark background, pixel-perfect thin border, our own font. Windows with artwork are not touched.
- What Edit HUD can move gets its own position and size in our settings, and Edit HUD has no hold on it while ours is on.
- Other plugins must keep working, Lifestream above all (map and Aethernet window).

## Traps that crashed or broke the game
- Never follow texture resource or file name pointers every frame (freed memory, crash that try/catch cannot catch). In a picture made by a plugin, `AtkTexture.Resource` is no file: check `TextureType` first.
- Never add own pieces while looping over a window's `NodeList`: they go into that list, the loop never ends, the game hangs. Find everything first, then add.
- Windows that copy lines from a template (duty list, item tooltip): check `CopiedLines.Unsafe(addon)` before adding or removing own pieces.
- Hide game pieces by alpha (`Alpha_2`, in PostUpdate and PreDraw), not by their visible flag. Never write `Color.A` or another lasting value to pieces the game copies (map icons): every later copy has it too, until a game restart. Everything is put back when off and in Dispose, before KamiToolKit shuts down.
- `NodePosition.AfterAllSiblings` can put pieces where they are never drawn (tooltips). `AfterTarget` is safe.
- Never use `NodePosition.BeforeTarget` on a group (Res): its neighbour link may be its own child, then the pieces form a circle and the game crashes. Use `ButtonSkin.FindBehind` and `AfterTarget`.
- Other plugins count the game's pieces (`NodeList[n]`: AutoRetainer, Lifestream). Ours go after them, at the end of a group, never in between: "Plugins that count" in `notes/windows.md`.
- Never place a game window far off the screen without checking `WindowPlacer.EditingHud`: the game saves it.
- Anything a class uses every frame must be created before it in `Plugin.cs`: the game keeps running during loading.

## Conventions in the code
- Every text a player reads goes through `Lang` (`notes/languages.md`), and into the three files in `NYarPit\Languages`.
- Our own window: `Theme.Check`, `Theme.Fold`, `Theme.Tab` and `Theme.Switch`, not ImGui's. Main color dark red, green only for single things (`notes/settings-window.md`).
- A piece drawn for exact screen pixels uses `OwnPieces.Fit`, never `Size = pixels / scale`. For a simple new reskin, use `SkinBoxes` (example: `ClickMenuSkin.cs`, `CharacterSkin.cs`).
- Reskinning one more normal window: its name in `ButtonSkin.Names` (pages in `PageOf`), new kinds of parts in `Kind`. Frames are `WindowSkin`'s. Look at its recording first.
- Saved settings: never rename setting classes, never reorder enums; arrays instead of lists; one-time upgrade flags end in "Made". `DefaultSettings.json` wins over the defaults in the code on a fresh install.
- Unloading runs on the main thread through `RunOnMainThread` in `Plugin.Dispose`; order matters (hooks first, `CopiedLines` last).

## Next (2026-12-23)
- Built for release: 0.69.0.8 (`notes/release.md` says whether it is out). Other people use it: saved settings must survive every update.
- The owner is testing, read the results first (files in the plugin's folder in game, or `dalamud.log`):
  - AoE Markers in fights: `aoe-markers.log`, no errors up to 2026-12-23, details not studied (`notes/aoe-markers.md`).
  - Popoto Scaler on mounts: log lines "PopotoScaler: a rider", none seen up to 2026-12-23 (`notes/nonsense.md`).
  - When the game knows the time of company buffs and chocobo: `times-left.log` (`notes/auras-trackers.md`).
- Then build: a new tab Misc. with those timers and a reminder. After that, in the same tab, features like those of SimpleTweaks and VanillaPlus (the owner picks).
- At the first game update: the patch check in the Inspector, never used for real yet (`notes/patch-day.md`).
- Still open: German and Japanese texts not read by a player, a 1920x1080 screen (`notes/release.md`). Controller: much later, the owner has none.
