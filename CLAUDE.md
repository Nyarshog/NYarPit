# N'yar'pit: Dalamud plugin for FFXIV

Plugin that makes hotbar actions glow when conditions are met (per job, starting with Reaper).
The owner is NOT a programmer. Explain changes in plain language, work in small steps, and always say what to test in game.

## Environment
- Windows 11, Visual Studio 2022, XIVLauncher + Dalamud (API level 15, SDK `Dalamud.NET.Sdk/15.0.0`, `net10.0-windows`).
- Git repo root: `D:\GitHub\NYarPit`. Project: `SamplePlugin\NYarPit.csproj`. C# namespace is still `SamplePlugin` (never renamed, keep it).
- Build output: `SamplePlugin\bin\x64\Debug\NYarPit.dll`, loaded in game as a dev plugin (`/xlsettings` > Experimental > Dev Plugin Locations). Open the window with `/nyp`.
- Build with `dotnet build SamplePlugin\NYarPit.csproj -p:Platform=x64`. Without `-p:Platform=x64` it silently writes to `bin\Debug\` and the game keeps loading the old DLL. Check the DLL timestamp in `bin\x64\Debug\` after building. You cannot test in game: ask the owner to test and to paste `/xllog` lines or screenshots.
- `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` is set in the csproj.
- Plugin files in game: `%APPDATA%\XIVLauncher\pluginConfigs\NYarPit\` (settings beside it in `NYarPit.json`), log: `%APPDATA%\XIVLauncher\dalamud.log`. The game reloads the plugin by itself after a build.

## Rules for working here
- Reading game memory is fine. WRITING to game memory (NativeTint, hooks) must always: be wrapped in try/catch, be restored on stop, and be released in Dispose before anything else. Discuss before adding any new kind of write.
- Hooks can crash the game if wrong: enable behind try/catch, log clearly, never leave a hook alive after Dispose.
- Keep changes small. Build after each change. Suggest a git commit after each working step. Do not commit user data.
- Do not hard-code action or status IDs from memory; look them up by name or verify them.
- If unsure about a game structure, say so and add a read-only debug view first (like the Inspector) instead of guessing.
- The owner commits themself, after testing. Every reply after a change says what to test and gives a commit message.
- Never commit `SamplePlugin/Fonts/Expressway.ttf` (may not be distributed; in .gitignore).

## Notes: read only what the task needs
Everything learned so far is in `notes/`, one file per topic. Before working on a topic, read its file (or search it with Grep): it holds node numbers, traps and decisions that are not in the code. New facts go into the topic's file, not here. Keep this file short: it is loaded in every session.

| File | About |
|---|---|
| `notes/files.md` | What the older code files do |
| `notes/hotbars.md` | Hotbar slots, bars, texts, cooldown options |
| `notes/glow-and-lab.md` | Glow images, own ants, first use of KamiToolKit, pieces inside a slot, the Lab |
| `notes/nameplates.md` | Nameplates, debuffs, castbars, corners, fonts, positions on screen |
| `notes/unit-frames.md` | Player, target, party, alliance, enemy list |
| `notes/auras-trackers.md` | Auras tab and Trackers |
| `notes/misc.md` | Mouseover cast, boss castbars, plugin icon, minimap button, System menu line, character switcher (idea, do not build yet) |
| `notes/meter.md` | Damage and healing meter |
| `notes/profiles.md` | Profiles, default settings, one-time upgrade flags |
| `notes/ui-reload.md` | `/nyprl`, other plugins that keep old pictures |
| `notes/reskin.md` | Hotbars (look, position, clicks, Edit HUD), QoL Bar, limit break, minimap, currency, job icons |
| `notes/bags.md` | Bags, Armoury Chest, saddlebags, retainers, speed |
| `notes/windows.md` | Window frames, buttons and lists inside windows, tooltips, Character window, sharp edges, window recorder |
| `notes/reskin-misc.md` | Main menu, main scenario, click menus, duty list, XP bar, chat |

## Owner's standing wishes
- Every main tab is a module whose FIRST option switches the whole module on or off; off = greyed out and the game left alone.
- Buttons that add something are green (`AddButton`), buttons that remove something are red (`RemoveButton`).
- Native pieces in the game's own UI, not ImGui overlays.
- Reskin look: flat dark background, pixel-perfect thin border, our own font. Goal: no more Material UI and CornerHotbarFrame mods.
- What Edit HUD can move gets its own position and size in our settings, and Edit HUD has no hold on it while ours is on.

## Traps that crashed or broke the game
- Never follow texture resource or file name pointers every frame (freed memory, crash that try/catch cannot catch). In a picture made by a plugin, `AtkTexture.Resource` is no file: check `TextureType` first.
- Never add own pieces while looping over a window's `NodeList`: they go into that list, the loop never ends, the game hangs. Find everything first, then add.
- Windows that copy lines from a template (duty list, item tooltip): check `CopiedLines.Unsafe(addon)` before adding or removing own pieces.
- Hide game pieces by alpha (`Alpha_2`, in PostUpdate and PreDraw), not by their visible flag. Everything is put back when off and in Dispose, before KamiToolKit shuts down.
- `NodePosition.AfterAllSiblings` can put pieces where they are never drawn (tooltips). `AfterTarget` is safe.
- Never place a game window far off the screen without checking `WindowPlacer.EditingHud`: the game saves it.
- Anything a class uses every frame must be created before it in `Plugin.cs`: the game keeps running during loading.

## Conventions in the code
- A piece drawn for exact screen pixels uses `OwnPieces.Fit`, never `Size = pixels / scale`. For a simple new reskin, use `SkinBoxes` (example: `ClickMenuSkin.cs`, `CharacterSkin.cs`).
- Saved settings: never rename setting classes, never reorder enums; arrays instead of lists; one-time upgrade flags end in "Made". `DefaultSettings.json` wins over the defaults in the code on a fresh install.
- Unloading runs on the main thread through `RunOnMainThread` in `Plugin.Dispose`; order matters (hooks first, `CopiedLines` last).
- Aliases against name clashes: `using LuminaAction = Lumina.Excel.Sheets.Action;` and `using LuminaStatus = Lumina.Excel.Sheets.Status;`.
- Library names change between versions (`NodeId` / `NodeID`, `IsVisible()` / `IsVisible`): go by the build error.

## Next (owner, 2026-12-17)
- The map: the owner used the plugin Mappy and switched it off. Ours should be similar, but native. First only the look, features later.
- Border of the character preview in the Character window (#3, NineGrid inside Preview #72): reskin it.
- The background behind that preview: only find out if it can be changed, do not change it.
