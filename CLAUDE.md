# N'yar'pit: Dalamud plugin for FFXIV

Replaces and extends the game's own UI with native pieces: hotbar glows and reskin, nameplates, unit frames, auras, trackers, damage meter, windows, tooltips, map.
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
- Hooks can crash the game if wrong: enable behind try/catch, log clearly, never leave a hook alive after Dispose.
- The owner commits themself, after testing. Every reply after a change says what to test and gives a commit message. Do not commit user data.
- Never commit `NYarPit/Fonts/Expressway.ttf` (may not be distributed; in .gitignore).
- Do not hard-code action or status IDs from memory; look them up by name or verify them.
- If unsure about a game structure, say so and add a read-only debug view first (like the Inspector) instead of guessing.

## Notes: read only what the task needs
Everything learned so far is in `notes/`, one file per topic. Before working on a topic, read its file (or search it with Grep): it holds node numbers, traps and decisions that are not in the code. New facts go into the topic's file, not here. Keep this file short.

| File | About |
|---|---|
| `notes/files.md` | What the older code files do |
| `notes/hotbars.md` | Hotbar Rules tab and groups, hotbar slots, bars, texts, cooldown options |
| `notes/glow-and-lab.md` | Glow images, own ants, first use of KamiToolKit, pieces inside a slot, the Lab |
| `notes/nameplates.md` | Nameplates, debuffs, castbars, corners, fonts, positions on screen |
| `notes/unit-frames.md` | Player, target, party, alliance, enemy list |
| `notes/auras-trackers.md` | Auras tab and Trackers |
| `notes/misc.md` | Mouseover cast, boss castbars, plugin icon, minimap and hotbar button, System menu line, character switcher, duty loot |
| `notes/meter.md` | Damage and healing meter |
| `notes/profiles.md` | Profiles, default settings, first-time setup window, one-time upgrade flags |
| `notes/settings-window.md` | The plugin's own window: Home, categories, pages, switches, steps still to do |
| `notes/ui-reload.md` | `/nyprl`, other plugins that keep old pictures |
| `notes/reskin.md` | Hotbars (look, position, clicks, Edit HUD), QoL Bar, limit break, minimap, currency, job icons |
| `notes/bags.md` | Bags, Armoury Chest, saddlebags, retainers, speed |
| `notes/windows.md` | Window frames, what is inside windows, tooltips, Character window, map, Aethernet window, window recorder, which windows are done, left apart or still to do |
| `notes/reskin-misc.md` | Main menu, main scenario, click menus, duty list, XP bar, chat |
| `notes/speed.md` | Speed test, speed findings, safety checks |
| `notes/release.md` | Making a release (`release.ps1`, `repo.json`), what was never tested |

## Owner's standing wishes
- Every feature has a page whose FIRST option switches it on or off, and a card with the same switch on Home; off = greyed out and the game left alone. A new feature = a line in `Features.cs` and a case in `Pages.cs` (`notes/settings-window.md`).
- Buttons that add something are green (`AddButton`), buttons that remove something are red (`RemoveButton`).
- Native pieces in the game's own UI, not ImGui overlays.
- Reskin look: flat dark background, pixel-perfect thin border, our own font. Goal: no more Material UI and CornerHotbarFrame mods.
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
- Make every hook with `Hooks.At` or `Hooks.Find`, never with `GameInterop` directly: Dalamud switches a new hook on for a moment while making it, and the game crashes if it calls it then.
- Anything a class uses every frame must be created before it in `Plugin.cs`: the game keeps running during loading.

## Conventions in the code
- A piece drawn for exact screen pixels uses `OwnPieces.Fit`, never `Size = pixels / scale`. For a simple new reskin, use `SkinBoxes` (example: `ClickMenuSkin.cs`, `CharacterSkin.cs`).
- Reskinning one more normal window: its name in `ButtonSkin.Names` (pages in `PageOf`), new kinds of parts in `Kind`. Frames are `WindowSkin`'s. Look at its recording first.
- Saved settings: never rename setting classes, never reorder enums; arrays instead of lists; one-time upgrade flags end in "Made". `DefaultSettings.json` wins over the defaults in the code on a fresh install.
- Unloading runs on the main thread through `RunOnMainThread` in `Plugin.Dispose`; order matters (hooks first, `CopiedLines` last).

## Next (2026-12-19)
- Features are done for now (owner, 2026-12-19). Now our own settings window: structure and wording (both built, words to use: `notes/settings-window.md`), then the looks, and other game languages with that. Controller: much later, the owner has none.
- Version 0.69.0.4 is the newest (custom repository); installing and updating from the link work. The 69 stays forever. Other people may use it: saved settings must survive every update.
- Reskin: every recorded window is done or left apart (owner: windows with artwork, also the gold frame of the details pages, are not touched). New recordings land in `pluginConfigs\NYarPit\windows\`: user data, never commit.
- To be tested: the arrows beside the title cards (only with more than 5 characters, `notes/misc.md`), a 1920x1080 screen (how: `notes/release.md`).
