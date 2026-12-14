# N'yar'pit: Dalamud plugin for FFXIV

Plugin that makes hotbar actions glow when conditions are met (per job, starting with Reaper).
The owner is NOT a programmer. Explain changes in plain language, work in small steps, and always say what to test in game.

## Environment
- Windows 11, Visual Studio 2022, XIVLauncher + Dalamud (API level 15, SDK `Dalamud.NET.Sdk/15.0.0`, `net10.0-windows`).
- Git repo root: `D:\GitHub\NYarPit`. Project: `SamplePlugin\NYarPit.csproj`. C# namespace is still `SamplePlugin` (never renamed, keep it).
- Build output: `SamplePlugin\bin\x64\Debug\NYarPit.dll`, loaded in game as a dev plugin (`/xlsettings` > Experimental > Dev Plugin Locations). Open the window with `/nyp`.
- Build with `dotnet build SamplePlugin\NYarPit.csproj -p:Platform=x64`. Without `-p:Platform=x64` it silently writes to `bin\Debug\` and the game keeps loading the old DLL. Check the DLL timestamp in `bin\x64\Debug\` after building. You cannot test in game: ask the owner to test and to paste `/xllog` lines or screenshots.
- `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` is set in the csproj.

## Files and what they do
- `Plugin.cs`: entry point, Dalamud services, creates and disposes everything. Dispose order matters (hooks first).
- `Configuration.cs`: saved settings. `GlowRule` (condition, glow mode, action names, preset, priority, slot), `AppearancePreset` (color, intensity), `ConditionType`, `GlowMode`.
- `RuleEngine.cs`: evaluates a rule's condition. Looks up status/action IDs BY NAME from Lumina (no hard-coded IDs; assumes an English client).
- `HotbarGlow.cs`: Overlay mode. Draws a pulsing outline with ImGui over a hotbar slot node.
- `NativeHighlight.cs`: hooks the game's `ActionManager.IsActionHighlighted`. Rules in "Game highlight" mode force the game's marching ants on, or (with "Replace") force them off. Also builds tint requests.
- `NativeTint.cs`: recolors the game's own ants on slots requested by rules. Only touches slots from rules; restores originals on release and on Dispose.
- `SlotLocator.cs`: finds which hotbar slots hold given actions (RaptureHotbarModule) and which UI node each slot is. Has a debug "slot map".
- `HotbarInspector.cs`: read-only inspector of the nodes inside one hotbar slot (Inspector tab).
- `Windows\MainWindow.cs`: tabs: Reaper (rules), Inspector, Presets. `Windows\ConfigWindow.cs` is unused template leftover.

## Hard-won facts (verified in game)
- Hotbar addon names: hotbar 1 = `_ActionBar`, hotbar N>1 = `_ActionBar{N-1:00}` (checked for 1 and 2 and others). Keyboard hotbars only, no crossbars.
- Slot nodes: component nodes with NodeId >= 8, sorted ascending, first 12 = slots 1..12 (hotbar 2: Gluttony in slot 11 = node 18). Nodes 4 and 6 are NOT slots.
- Inside a slot: slot component -> node #3 (component) -> node #2 (component) -> image node #13 is the marching ants. It cycles `PartId` rapidly while ants show.
- Tint recipe that works with no flicker: MultiplyRed/Green/Blue = 0, AddRed/Green/Blue = wanted color (0-255), `Color.A` = intensity. Restore all originals afterwards.
- `IsActionHighlighted` is called with the BASE action id for hotbar slots; actions that change form (Blood Stalk -> Unveiled Gibbet/Gallows) need all forms listed (comma separated) for the highlight hook.
- Name lookups must NOT filter on `IsPlayerAction` (Unveiled Gibbet/Gallows fail that filter). PvP rows are excluded.
- Aliases are needed to avoid name clashes: `using LuminaAction = Lumina.Excel.Sheets.Action;` and `using LuminaStatus = Lumina.Excel.Sheets.Status;`.
- Library names change between versions: `NodeId` vs `NodeID`, `IsVisible()` vs `IsVisible`. Fix by reading the build error.

## Rules for working here
- Reading game memory is fine. WRITING to game memory (NativeTint, hooks) must always: be wrapped in try/catch, be restored on stop, and be released in Dispose before anything else. Discuss before adding any new kind of write.
- Hooks can crash the game if wrong: enable behind try/catch, log clearly, never leave a hook alive after Dispose.
- Keep changes small. Build after each change. Suggest a git commit after each working step. Do not commit user data.
- Do not hard-code action or status IDs from memory; look them up by name or verify them.
- If unsure about a game structure, say so and add a read-only debug view first (like the Inspector) instead of guessing.

## Current state
Working: three Reaper rules (Shadow of Death when Death's Design is missing or <= 30s, Gluttony off cooldown, Blood Stalk + Unveiled Gibbet/Gallows at Soul >= 90), overlay glow, native ants forced/suppressed, appearance presets (color + intensity) tinting the native ants, automatic slot finding per action on any keyboard hotbar.

## Ideas, in rough priority
1. Combined conditions (AND list), e.g. Gluttony off cooldown AND Soul >= 50; Blood Stalk not while Enshrouded.
2. Presets and automatic slot finding for Overlay mode too.
3. Settings window cleanup (hide manual hotbar/node fields, Inspector behind a Developer toggle).
4. More condition types (self buff, in combat, enemy count, target HP), then more jobs.

## Open question being discussed: a different glow IMAGE
The owner wants to replace the game's glow image on specific spells and choose it per preset. The owner prefers native in-game elements over overlays. Options:
1. Other images already inside the slot: hidden/transparent image nodes (#17 and #15 part 80 44x46 hidden; #11 part 16 72x72 alpha 0; #7 part 17 64x64 hidden). Purpose unknown. Plan: a lab that force-shows each one and tints it (must restore the originals, including when an override is switched off).
2. Own image loaded by the game: texture mod (Penumbra/Aetherment, which the owner uses) plus `AtkImageNode.LoadTexture(path)` on a node. Unverified.
3. Own PNG drawn by ImGui overlay (`TextureProvider.GetFromFile`), positioned with SlotLocator. Safe, but not native.
Plan: do the lab first, then add a "glow image" choice to presets.

### Lab results (Lab tab, `NodeLab.cs`, hotbar 2 slot 11, force show + yellow tint, plus Inspector dumps)
All pieces are under slot -> #3 -> #2, except #3 which sits directly under #3.
- #3 (44x44, part 0): frame/background, no clear change when tinted.
- #20 (40x40): the spell icon itself. Game darkens it with Multiply=50 while on cooldown.
- #19 (40x40, alpha 0, Add=255 white): a white layer over the icon, animated by alpha (probably the "ready" flash). Normally VISIBLE with alpha 0.
- #17 (44x46): the COOLDOWN CLOCK SWEEP. Its PartId steps through frames as the cooldown runs (seen part 13, 20; part 80 when idle). The GAME toggles its visibility: hidden when off cooldown, visible during cooldown (owner verified; forcing it on off-cooldown shows a dark clock frame until the next hotbar update). Not a spare: do not use as a glow image.
- #15 (part 80, 44x46): cooldown ring of spells with charges (owner confirmed). Game-driven.
- #11 (part 16, 72x72, alpha 0): corner marks when hovering or pressing the hotkey (owner confirmed). Normally VISIBLE with alpha 0, animated by alpha.
- #18 (48x48), #7 (part 17, 64x64, big filled circle), #10 (20x20, bottom-right mark), #5 (part 30) and #3 (part 31) (18x18, top-right marks): hidden on both healthy and broken slots. Purpose unknown.
- Conclusion: none of the pieces is a free spare. Every piece that showed something useful is driven by the game. Option 1 is close to dead; options 2/3 remain.
- Restore all and plugin reload both put everything back as far as the lab could tell (owner confirmed).
- Verified: changing a node in PreDraw and undoing it in PostDraw shows NOTHING on screen. The hotbar is drawn after PostDraw, so changes must stay in place between frames.

### BUG: lab left slots broken (verified with Inspector dumps)
- Hotbar 1 slot 1 and hotbar 2 slot 11 lost their cooldown sweep / charge ring. Broken = the slot NODE, not the spell: moving the spell away fixes the spell, the spell moved in breaks.
- Not fixed by: using the spell, cooldowns ending, zone change, plugin reload. Fixed by: reloading the game UI (restart game, or visit the Aesthetician).
- Dump of broken slot (Gluttony on cooldown) vs healthy slot (Arcane Circle on cooldown): #19, #17 and #11 were vis=False on the broken one, vis=True on the healthy one. #19 and #11 are always visible on a healthy slot (alpha-animated); #17 is legitimately hidden off cooldown, but was wrongly hidden during cooldown on the broken slot. Why the game stopped showing #17 is unknown (maybe linked to #19/#11 being hidden).
- A Lab "Repair slot" button switches #19 and #11 back on. Untested on a really broken slot (no broken slot left after the UI reload). Force show is removed from the Lab so slots cannot be broken again.
- Lesson: never leave a game piece with a different visibility than it had. Prefer alpha over visibility. If visibility must be forced, it must be set back exactly, and checked against a healthy slot.
