# Meter

Moved out of CLAUDE.md on 2026-12-17. Oldest first: a later line can correct an earlier one.

## Meter (2026-12-16, works in game and committed by the owner, combat timer too)
- Main tab after Reskin, module switch `MeterEnabled`, settings `Meter` (`MeterLook`; own tick in Profiles). Meant to replace the plugin NativeMeters (which keeps the game's window frame pictures in use). Not based on its code (AGPL).
- `MeterReader.cs`: two read-only HOOKS, only while the module is on: `ActionEffectHandler.Receive` (what an action did to each target) and `PacketDispatcher.HandleActorControlPacket`, 0x604 healing and 0x605 damage over time (first value = status, second = amount, third = who; places read in the program file).
- The game sends ONE amount for all effects over time on a target together: divided over the effects it has by potency (`OverTimeStrength.cs`, read from the English texts by name), so it is an estimate; gear and buffs are not looked at. Alone it is exact.
- Counted: you, party (also duty support members), alliance, and their pets for the owner. Not chocobos, not damage to each other. Healing includes overhealing; shields are not counted. Limit breaks count for who used them.
- `MeterFight.cs` (only calculations): starts from 0 when you enter combat, with the hits of the 3 seconds before from the first damage on (the first hit comes before the game says you fight). Ends with your combat; after you died it goes on while others of the group fight. Time stops at the last hit or heal.
- `MeterBars.cs`: own pieces in the overlay window; X/Y = the bottom left corner, tabs at the bottom stay, bars are stacked above, most on top. Numbers renewed twice a second, (in our fonts each change is drawn again, 2 per frame, so `KeepsOld` must be on or they blink from top to bottom). Combat timer = a bar of its own right above the bars. Job icon = look of Reskin > Icons > Unit Frames. Alliance letter only in an alliance raid; our own = slot 0 (`GroupReader.OwnLetterIcon`).
- "Could not make the hooks" with `BufferAllocationException` (2026-12-18): no free memory left within 2 GB of our own code, hours into a game session, at the first reload already. Why it fills up is not known. Later reloads lost more hooks, then KamiToolKit too. A fresh game start had none of it. Dalamud's other way of hooking (MinHook) was removed, so there is no second way.
