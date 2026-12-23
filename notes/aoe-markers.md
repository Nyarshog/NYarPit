# AoE markers on the ground (telegraphs)

Owner's wish (2026-12-20): another look and color, never another shape or size; maybe fill the shape in time with the castbar. Only markers the game shows anyway. Written so far, as tests in the development copy (owner agreed, 2026-12-20): the color, and a filling marker of our own. Anything else: discuss first.

## The feature: Experimental > AoE Markers (`NYarPit/Hud/AoeMarkers.cs`, built 2026-12-20)
- Setting `Configuration.AoeMarkers` (`AoeMarkerLook`, off at first), page `ExperimentalTab.cs`. Filling (on once the feature is on) and own color (off), each with a color and a brightness in percent.
- It has the ONLY hook on the function that makes markers, on only while the feature is on or the inspector watches. The inspector (`Labs/AoeInspector.cs`) is read-only again: it gets each marker from `AoeMarkers.Ended`. Its color test and filling test are gone; what is written about them below is how the feature works.
- Which markers, by FILE NAME and not by `CastType` (the file says how a shape can grow): circles and cones `general_1bf`, `general_1bxf`, `general_1f`, `gl_fanXXX_1bf/bxf` grow to all sides; rectangles `general02f`, `general02xf` get longer; crosses and rings (`general_x02f`, `gl_sircle_...`, `gl_fanXXX_...af`, `er_sicle_...`, `gl_circle..._o0g`) only get the color. With and without `er_`. All of those have the same orange in their files. Everything else is left alone: knockback, share, traps, `wf` (more colors), files of one boss (`mXXXX`).
- The picked color is divided by about the color of the game's picture (1, 0.75, 0.4), so that blue and white have a chance. Guess, only green and red were seen, and those before this.
- Off in PvP (our choice, not asked by the owner).
- The inspector may stay on all the time (owner plays with it for a week from 2026-12-20): `Configuration.AoeInspectorOn` goes on after a reload, not part of profiles. It writes to `pluginConfigs\NYarPit\aoe-markers.log` (over 20 MB: to `.old`), because Dalamud's log is cut at 10 MB. Words to search for: CASTER GONE, CASTER DEAD, BROKEN OFF, PLAYER DEAD, `Unknown` (kinds left alone), `at Aoe` (errors). User data, never commit.
- Ran from 2026-12-20 to 23 with filling and own color on: about 3800 lines in `aoe-markers.log`, no errors. The words above are counted, not yet studied one by one.
- An error: everything of ours is taken away, the feature is off until the plugin is loaded again, the page says so.

## What is known (game files, 2026-12-20)
- They are no interface but 3D effects: `vfx/omen/eff/<name>.avfx`, name in the sheet `Omen` (`Path`, `PathAlly`), from `Action.Omen` and `OmenAlt`. 771 in the sheet, 706 used by 12,512 actions.
- A few do most: `general_1bf` (circle, 3426 actions), `general02f` (rectangle, 1503), `gl_fan030` to `gl_fan270..._1bf` (cones), and the same with `er_` in front. Circles and cones share one picture, `vfx/omen/texture/msk_grd1bf.atex`. Special ones (knockback, stack...) have their own: leave those at first.

## Where the game keeps them
- NOT in its scene (`World.Instance()` and children): walking it found 87 effects around (fires, smoke), but not one marker in a whole Holminster Switch (2026-12-20). That version is gone.
- Made by the function 394BD0 (Pictomancy calls it `CreateVfx`: `E8 ?? ?? ?? ?? 48 8B D8 48 8D 95`; read in the program file 2026-12-20, 12 places call it): path, start data, two bytes, place x y z, size x y z, angle, duration, a number 0 to 7 or -1. Gives back a `VfxData` (480 bytes), its instance at +0x1B8. That one has: matrix (turn, size, place) +0x20 to +0x5F, duration +0x70, a float that starts at 0 +0x74 (assumed: time gone by), color +0xA0, state byte +0xC4 (lowest bit: still has to start, gone after the first frame), number of the running effect +0x60 (0 before and after). 3916F0 ends it. At the start (38FBxx) the game takes the color from +0xA0: written there right after making, it would count from the first frame. Later: 390F40 (instance, r, g, b, a) writes it and tells the running effect.
- Caught in a duty (2026-12-20), sizes as expected: `general_1bf` 6 x 6 (radius), `gl_fan120_1bf` 9 x 9 (range), `general02f` 2 x 15 (HALF the width, length; assumed from the numbers), turned the way the enemy looks (owner: two enemies that hit a line in front of them). Height 7.2 for circle and cone, 3.6 for the rectangle. Color 1 1 1 1, duration 1. The hook sees about 1800 effects in such a duty, nearly all footsteps.

## `AoeInspector.cs` (Inspector > "AoE markers", development copy only)
- One HOOK on that function that only listens, on only between Start and Stop (owner agreed, 2026-12-20). Then the marker is read once per frame with `ReadProcessMemory`: "no" instead of a crash for freed memory. Works in game, no crash (owner, 2026-12-20); following a marker until it is gone was wrong at first (that lowest bit), fixed and verified the same day.
- Each marker that is gone = one line in the log ("AoeInspector:"), with the cast it belongs to (nearest caster whose action has that marker) and how far the cast was when it appeared and disappeared: needed for filling in time. Stop writes how many effects were made, and the names of those that are no AoE markers.
- Markers that Splatoon or BossMod make go through the same function and are in the list too.

## Ways to change them (nothing tried)
- Color: `AoeInspector` > "Color test" writes it at +0xA0 right after the game made the marker, before it starts (color x strength). Works (owner, 2026-12-20: circle, cone and rectangle clean green, no flicker, no orange left). Not put back when switched off: a marker goes away with its attack. While it is there: the function 390F40 (`E8 ?? ?? ?? ?? 8B 4B F3`).
- Look, or filling: effect files of our own instead of the game's (what Penumbra does: a hook on loading files, riskier), or hide the game's and make our own effect or drawing at the same place and size.

## Measured with the color test (2026-12-20, 5 markers, 3 kinds of attack)
- Timing: a marker appears 0.01 to 0.02 s after the cast starts and is gone about 0.1 s after it ends (casts of 2.7, 3.2 and 3.7 s). So the whole length is known from the first frame: filling in time with the cast is possible. Every marker was matched to its cast. Attacks without a castbar, or with a marker that is not the caster's: not seen yet.
- `general02f` with width 2 belongs to an action with width 4 (`XAxisModifier`): the size is HALF the width, confirmed.
- The color is a tint: our color x the color in the effect file. Those are (r, g, b): circle and cone 1 0.46 0.12 and 1 0.99 0.47, plus a wave from 1 0.95 0.6 to 1 0.4 0.25; rectangle 1 0.98 0.53 and 0.97 0.04 0.04. So red, yellow and green come out clean, but blue is weak: blue, purple and white need more strength in blue. The parts differ, so one tint cannot make them all the same color. Blue, purple, white and a lower alpha: not tried yet.

## Filling test (`AoeInspector`, works in game: owner, 2026-12-20, smooth, no crash, 5 markers of 3 shapes all filled to 1.00)
- Right after the game made a marker, our hook calls the same function once more with the same path and start data: a second marker, OURS, with our color and 0.02 of the size. Each frame: the matrix of the game's marker with its sides made shorter by (cast so far / whole cast), given to 391170 (`E8 ?? ?? ?? ?? EB 19 48 8B 0B`: instance, matrix at an address divisible by 16). Circle and cone: both flat sides. Rectangle: only the length. Height stays.
- By `CastType`: 2, 12, 13 seen in a duty; 3, 4, 5, 7 assumed. Rings, crosses, and markers without a cast within 0.3 s: ours goes away again.
- Taking it away: 3916F0 (`E8 ?? ?? ?? ?? 4D 89 A4 DE ?? ?? ?? ??`), when the game's marker is gone, at Stop and in Dispose.
- WHO FREES THE MEMORY (read in the program file): the game keeps every effect in a set (2AA6D40) and deletes each frame those that are not alive any more (394030; 3908C0 = alive). So never free one ourselves, and a pointer is only good while its effect is alive: `StillOurs` (same table, instance, way back at instance +0x10, same number at +0x60) before every use.
- At the end of the cast the game's marker fades at once but is alive 0.1 s more: ours stood there alone in that time (screenshot). Now ours ends with the cast, also when it is broken off. NOT yet verified in game. Also not tried: an enemy killed or stunned during its cast, Stop while a marker is there, many markers at once, other plugins that draw markers, boss fights.
- The game's own markers have a wave that runs outwards over and over, and looks like a filling but is not in time with the cast (circle at 0.9 of 3.7 s: wave past half). It is in ours too.
