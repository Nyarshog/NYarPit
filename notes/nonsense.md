# Nonsense: features only for fun

Category Nonsense (owner, 2026-12-20): "dump dumb features". Always `Extra` in `Features.cs`: not part of "All on", not in the first-time setup. Code in `NYarPit/Nonsense`, pages in `NonsenseTab.cs`.

## Popoto Scaler (`PopotoScaler.cs`, built 2026-12-20, works in game: owner)
- Every Lalafell model 50 to 400% (owner: 200% to start with, at most 400%; the 50 is ours). Players, NPCs, yourself. Not in PvP (our choice).
- Writes `DrawObject.Scale` (Object +0x70) and calls `NotifyTransformChanged`. Only on this PC; place, hitbox and what the server knows stay the same. Race from the drawn model (`Human.Customize.Race` = 3, checked in the sheet Race), so a glamour plugin counts.
- Its own size is remembered per model and put back when off and in Dispose, only on models still in the object list. When the game writes a size itself, that is the new "own size" (a log line the 1st and 1000th time: if it comes every frame, this way does not work and needs a hook).
- Seen by the owner: slider and switch work live, who comes into view grows too, weapons follow, Examine and portraits keep their size. The game does not write the size back by itself.
- Nameplates did not follow. The game puts them at feet + `NameplateOffset` (+0x120) + `NameplateOffsetScaleMultiplier` (+0x16C) x `Scale` (+0xC4), in 89E585. The offset is measured from the bones with the model's size divided out (432F70), then x the game's own sizes: never ours. So we write the +0x16C. NOT yet verified in game.
- Left alone: object index 440 and up, the models in windows (character, try on, portraits). That number is from memory of Penumbra's list, not verified.
- To look at: mounts (the nameplate can be too high there: the offset has the mount in it), speech bubbles, the camera on yourself, cutscenes, group pose, a Lalafell that comes in sight later, off again.
