# AoE markers on the ground (telegraphs)

Owner's wish (2026-12-20): another look and color, never another shape or size; maybe fill the shape in time with the castbar. Only markers the game shows anyway. Nothing is written to the game yet: writing to them is a NEW kind of write, discuss first.

## What is known (game files, 2026-12-20)
- They are no interface but 3D effects: `vfx/omen/eff/<name>.avfx`, name in the sheet `Omen` (`Path`, `PathAlly`), from `Action.Omen` and `OmenAlt`. 771 in the sheet, 706 used by 12,512 actions.
- A few do most: `general_1bf` (circle, 3426 actions), `general02f` (rectangle, 1503), `gl_fan030` to `gl_fan270..._1bf` (cones), and the same with `er_` in front. Circles and cones share one picture, `vfx/omen/texture/msk_grd1bf.atex`. Special ones (knockback, stack...) have their own: leave those at first.

## Where the game keeps them
- NOT in its scene (`World.Instance()` and children): walking it found 87 effects around (fires, smoke), but not one marker in a whole Holminster Switch (2026-12-20). That version is gone.
- Made by the function 394BD0 (Pictomancy calls it `CreateVfx`: `E8 ?? ?? ?? ?? 48 8B D8 48 8D 95`; read in the program file 2026-12-20, 12 places call it): path, start data, two bytes, place x y z, size x y z, angle, duration, a number 0 to 7 or -1. Gives back a `VfxData` (480 bytes), its instance at +0x1B8. That one has: matrix (turn, size, place) +0x20 to +0x5F, duration +0x70, a float that starts at 0 +0x74 (assumed: time gone by), color +0xA0, state byte +0xC4 (lowest bit: still has to start, gone after the first frame), number of the running effect +0x60 (0 before and after). 3916F0 ends it. At the start (38FBxx) the game takes the color from +0xA0: written there right after making, it would count from the first frame. Later: 390F40 (instance, r, g, b, a) writes it and tells the running effect.
- Caught in a duty (2026-12-20), sizes as expected: `general_1bf` 6 x 6 (radius), `gl_fan120_1bf` 9 x 9 (range), `general02f` 2 x 15 (HALF the width, length; assumed from the numbers). Height 7.2 for circle and cone, 3.6 for the rectangle. Color 1 1 1 1, duration 1. The hook sees about 1800 effects in such a duty, nearly all footsteps.

## `AoeInspector.cs` (Inspector > "AoE markers", read-only, development copy only)
- One HOOK on that function that only listens, on only between Start and Stop (owner agreed, 2026-12-20). Then the marker is read once per frame with `ReadProcessMemory`: "no" instead of a crash for freed memory. Works in game, no crash (owner, 2026-12-20); following a marker until it is gone was wrong at first (that lowest bit), the fix is not yet verified.
- Each marker that is gone = one line in the log ("AoeInspector:"), with the cast it belongs to (nearest caster whose action has that marker) and how far the cast was when it appeared and disappeared: needed for filling in time. Stop writes how many effects were made, and the names of those that are no AoE markers.
- Markers that Splatoon or BossMod make go through the same function and are in the list too.

## Ways to change them (nothing tried)
- Color: the color in the instance while the marker is there (Pictomancy changes it with a function of the game: `E8 ?? ?? ?? ?? 8B 4B F3`).
- Look, or filling: effect files of our own instead of the game's (what Penumbra does: a hook on loading files, riskier), or hide the game's and make our own effect or drawing at the same place and size.
