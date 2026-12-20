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
2. Build. Errors are renamed things in ClientStructs: fix those first.
3. Check the 8 places by number, before playing with the map or the duty list.
4. Start, read the log: every hook made, no "could not", no warning of "KamiHooks" (after a new KamiToolKit).
5. Look at what is always there: hotbars, minimap, chat, duty list, unit frames, nameplates. Then map, bags, Character, Duty Finder, tooltips, a shop.
6. A duty: meter, auras, trackers, rules. Then the character switcher and `/nyprl`.
7. New version as a testing version first, then for everyone.

## Idea: let the plugin do most of it ("patch check", not built)
One button in the Inspector after a new game version: are the 8 functions found, do the 8 numbers still point at something sensible, do the numbers in the lists still have the same text, and what differs between the open windows and their old recordings.

## KamiToolKit, or our own?
- We use 14 of its parts directly (pieces for pictures, text, clicks, the layer behind and above the game's windows), about 2200 lines decompiled, plus `NativeAddon` with what it needs for our two own windows (Duty Loot, Main Scenario), about 1900 more. What those parts mention in turn goes up to 11,000 and 14,000 of 43,000 lines, much of it not really needed.
- It is fixed to the version in our csproj: theirs changing does not change ours. API 15 was in it on 2026-04-29. Very active: 3.0.0 on 2026-11-21, 3.0.71 on 2026-12-19 (ours is 3.0.59).
- On a game update our own copy would be little extra work, nearly all of it on big updates. The real cost is making it: creating and freeing pieces in the game's memory, the part that crashes. We change pieces every day, but never make or free them ourselves.
- Advice (2026-12-20): keep it. If it is ever late or stops, take its source (AGPL, as ours) into the repository and fix that: same result, no rewriting first.
