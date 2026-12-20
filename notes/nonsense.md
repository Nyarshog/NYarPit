# Nonsense: features only for fun

Category Nonsense (owner, 2026-12-20): "dump dumb features". Always `Extra` in `Features.cs`: not part of "All on", not in the first-time setup. Code in `NYarPit/Nonsense`, pages in `NonsenseTab.cs`.

## Popoto Scaler (`PopotoScaler.cs`, built 2026-12-20, works in game: owner)
- Every Lalafell model 50 to 400% (owner: 200% to start with, at most 400%; the 50 is ours). Players, NPCs, yourself. Not in PvP (our choice).
- Writes `DrawObject.Scale` (Object +0x70) and calls `NotifyTransformChanged`. Only on this PC; place, hitbox and what the server knows stay the same. Race from the drawn model (`Human.Customize.Race` = 3, checked in the sheet Race), so a glamour plugin counts.
- Its own size is remembered per model and put back when off and in Dispose, only on models still in the object list. When the game writes a size itself, that is the new "own size" (a log line the 1st and 1000th time: if it comes every frame, this way does not work and needs a hook).
- Seen by the owner: slider and switch work live, who comes into view grows too, weapons follow, Examine and portraits keep their size. The game does not write the size back by itself.
- Nameplates did not follow. The game puts them at feet + `NameplateOffset` (+0x120) + `NameplateOffsetScaleMultiplier` (+0x16C) x `Scale` (+0xC4), in 89E585. The offset is measured from the bones with the model's size divided out (432F70), then x the game's own sizes: never ours. So we write the +0x16C. Works, also live and back to normal (owner, 2026-12-20).
- Left alone: object index 440 to 448, the models in windows (character, try on, portraits; owner: they keep their size). Not everything from 440 up: standing NPCs are 489 to 628 (Dalamud's description of `IObjectTable`), they were left out at first. They grow now too (owner, 2026-12-20).
- A Lalafell village was very slow for a few seconds after arriving, then normal (owner, 2026-12-20, scaler on). Cause not known: `Labs/ArrivalSpeed.cs` (development copy) writes a line "ArrivalSpeed:" to the log 15 s after each arrival, to compare with the scaler on and off. Remove it when that is answered.
- Mounts, what the owner wants (2026-12-20): everybody looks as big as their race is. A big Lalafell summons a big mount, a passenger of another race on it keeps the normal size. A Lalafell on a normal mount is enormous on it. The same the other way round when smaller.
- How the game does it (read in its code): attached models are placed in 4244C0 (`Attach`, kinds 1 to 5). It writes size of the link x size of the mount (x its bone) into `CharacterBase` +0x2A0 ("GlobalScale"). 43DA30 then draws the model in `Object.Scale` x +0x2A4 (its own) x +0x2A0. So `Object.Scale` of a rider does count, on top of the mount.
- So a rider's `Object.Scale` = wanted size / what its mount grew. Who sits where: `Mount.MountObject` (only used when it is in the object list) and `MountedEntityIds`, with `Mode` Mounted or RidingPillion.
- Nameplate of a rider: seat = model's `Position.Y` - character's `Position.Y`; the seat grows with the mount, the rest with the rider. The first version had all of it grow with the rider: too high (owner's picture).
- All of this about mounts is NOT yet verified in game. The first 6 riders are written to the log ("PopotoScaler: a rider"): "drawn" must be about "wanted" x the game's own size.
- To look at: mounts, speech bubbles, the camera on yourself, cutscenes, group pose, a Lalafell that comes in sight later, off again.
