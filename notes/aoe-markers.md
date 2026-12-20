# AoE markers on the ground (telegraphs)

Owner's wish (2026-12-20): another look and color, never another shape or size; maybe fill the shape in time with the castbar. Only markers the game shows anyway. Nothing is written to the game yet: writing to them is a NEW kind of write, discuss first.

## What is known (game files, 2026-12-20)
- They are no interface but 3D effects: `vfx/omen/eff/<name>.avfx`, name in the sheet `Omen` (`Path`, `PathAlly`), from `Action.Omen` and `OmenAlt`. 771 in the sheet, 706 used by 12,512 actions.
- A few do most: `general_1bf` (circle, 3426 actions), `general02f` (rectangle, 1503), `gl_fan030` to `gl_fan270..._1bf` (cones), and the same with `er_` in front. Circles and cones share one picture, `vfx/omen/texture/msk_grd1bf.atex`. Special ones (knockback, stack...) have their own: leave those at first.

## `AoeInspector.cs` (Inspector > "AoE markers", read-only, development copy only)
- Walks the game's scene once per frame while switched on: `World.Instance()`, children and their siblings (a ring). Effects = `Scene.VfxObject`: `Scale`, `Position`, `Color`, `Speed`; file name = `VfxResourceInstance` > `VfxResourceObject` > `ApricotResourceHandle`.`FileName`. Memory is read with `ReadProcessMemory`: "no" instead of a crash for freed memory.
- Works in game (2026-12-20, by log): 7405 objects, 87 effects, all with name, size and color, with the switch "All effects". But real AoE markers are NOT there: the owner ran a whole Holminster Switch with it (2026-12-20) and not one line came. So the game keeps them outside the scene (assumed: as `Graphics.Vfx.VfxData`, 480 bytes, with its `VfxResourceInstance` at +0x1B8, as Pictomancy does). Next idea: a hook that only listens on the function that makes them (Pictomancy: `E8 ?? ?? ?? ?? 48 8B D8 48 8D 95`, found once in today's game, 394BD0: path, place, size, angle, duration).
- "inner" color = `VfxResourceInstance` +0xA0, not in ClientStructs, from the library Pictomancy (inside Splatoon and BossMod), which writes it with a function of the game.
- Each marker that is gone = one line in the log ("AoeInspector:"), with the cast it belongs to (nearest caster whose action has that marker) and how far the cast was when it appeared and disappeared: needed for filling in time.

## Ways to change them (nothing tried)
- Color: `VfxObject.Color` or the inner color while the marker is there.
- Look, or filling: effect files of our own instead of the game's (what Penumbra does: a hook on loading files, riskier), or hide the game's and make our own effect or drawing at the same place and size.
