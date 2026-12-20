# After a game update

Written 2026-12-20, not gone through yet: no game update since the plugin exists. Counts are of that day.

## Before anything
- Dalamud does not start in a new game version until its makers have checked it, so no plugin runs on the first hours or days. Nothing to do for us until then.
- Small update (same Dalamud API level): our released version simply starts again. Big one (new API level): nobody gets our plugin until we build it for that level (`Dalamud.NET.Sdk` version in the csproj, KamiToolKit version that goes with it).

## What can break, and how it shows
| What | How many | How it fails |
|---|---|---|
| Names in ClientStructs (changed by its makers) | 10 of our 15 hooks, all reading | Build errors: found at once |
| Functions we find by their bytes | 8: `PitAction` 3, `MapWindow` 2, `TownIcons`, `TownZoom`, `DutyFinderBar` | Error in the log, that feature is off |
| Places in memory by number | 8 in `CopiedLines` (0x58), `MapIcons` (0x70), `MapWindow` (0x7BD, 0x768, 0x32), `MinimapSkin` (0x1C), `TownZoom` (0x5A8, 0x5B1) | SILENT: wrong values or a crash. Look at these first |
| Windows of the game | about 160 names, about 140 piece numbers | Silent: a window half in the old look. Seen by eye, or by comparing recordings (`pluginConfigs\NYarPit\windows\`, 140 of them) |
| Numbers in the game's lists (text 10057, command 23 and so on) | about 10 | Silent: a heading or question not found |
| Event numbers of the title screen (`CharacterSwitcher`) | a few | The switcher stops, with a reason |
| KamiToolKit | 3 hooks (1 used at the start), no bytes and no numbers of its own | Build errors, or none of our pieces show |

## Checklist
1. Other clients: leave our plugin off until the dev client is fine.
2. Build. Errors are renamed things in ClientStructs: fix those first. Then look at the patch check (below): it names what to look at for steps 3 to 5.
3. Check the 8 places by number, before playing with the map or the duty list.
4. Start, read the log: every hook made, no "could not", no warning of "KamiHooks" (after a new KamiToolKit).
5. Look at what is always there: hotbars, minimap, chat, duty list, unit frames, nameplates. Then map, bags, Character, Duty Finder, tooltips, a shop.
6. A duty: meter, auras, trackers, rules. Then the character switcher and `/nyprl`.
7. New version as a testing version first, then for everyone.

## The patch check (built 2026-12-20, `Labs/PatchCheck.cs`, development copy only)
- `/nyp` > Inspector > Patch check. Starts by itself the first time with a new game version, result also in the log ("Patch check, game version"). About 0.4 s, beside the game, only reads.
- Compares with `pluginConfigs\NYarPit\patch-check.json`: how everything was in the last game version that worked. Made 2026-12-20 for 2026.11.25.0000.0000. The button "Remember this version as good" (only there when something differs) writes the new one: press it last.
- Looks at: every hook made and every function found (and whether its bytes are in the game as often as before), the places in memory, 37 numbers in the lists and signs, and the layout files of about 290 windows (which pieces are new, gone or of another kind).
- The places: `DuplicateObjectsList` (0x58) and `NaviMapMarker.Unknown1C` (0x1C) have a name in ClientStructs, so these are sure. The others only by the size of what they are in and where its known parts are: "fine" there means ClientStructs did not change it, not that our number is right.
- NOT in it: the AoE marker's own places (`AoeMarkers`, 0x10 to 0xC4), the event numbers of the title screen, pieces the game makes itself (no layout file), and about 16 windows whose file is not known (named in the result).
- A new feature is in it by itself when it uses `Hooks.At`, `Hooks.Find` or `Dependencies.Find` (not `Plugin.SigScanner`) and `Plugin.AddonLifecycle` (`NotedWindows` writes the names down). A window whose layout file has another name: a line in `FileNames`. A new number in memory or in a list: a line in `CheckPlaces` or `CheckTexts`.
- Tested with a falsified file: all 5 changes were found, and the file was not written over. Never seen with a real update.

## KamiToolKit, or our own?
- We use 14 of its parts directly (pieces for pictures, text, clicks, the layer behind and above the game's windows), about 2200 lines decompiled, plus `NativeAddon` with what it needs for our two own windows (Duty Loot, Main Scenario), about 1900 more. What those parts mention in turn goes up to 11,000 and 14,000 of 43,000 lines, much of it not really needed.
- It is fixed to the version in our csproj: theirs changing does not change ours. API 15 was in it on 2026-04-29. Very active: 3.0.0 on 2026-11-21, 3.0.71 on 2026-12-19 (ours is 3.0.59).
- On a game update our own copy would be little extra work, nearly all of it on big updates. The real cost is making it: creating and freeing pieces in the game's memory, the part that crashes. We change pieces every day, but never make or free them ourselves.
- Advice (2026-12-20): keep it. If it is ever late or stops, take its source (AGPL, as ours) into the repository and fix that: same result, no rewriting first.
