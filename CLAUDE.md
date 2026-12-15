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
- `Configuration.cs`: saved settings. `GlowRule` (`Conditions` list, all must be true = AND; the old single-condition fields are moved into the list once by `MoveOldConditions`, flag `OldConditionMoved`; `RuleCondition` = Aura (status name/ID, target or player, hostile/friendly/any, only mine, present/missing, time compare) | Cooldown (action name/ID, follow form changes, off/on cooldown, time-left and fractional charges compares) | Gauge (`GaugeField` = property name of Dalamud's `{JOB}Gauge`, read by reflection for every job; ms timers shown in seconds; old `GaugeType` moved once by `FillGaugeFields`). Each has a Join (AND/OR, AND binds first). Old conditions are upgraded once by `UpgradeConditions` (flag `Upgraded`); enum numbers are saved, never reorder; glow mode, action names, preset, priority, slot), `AppearancePreset` (color, intensity, glow image mode + image path, picture, on-screen size and nudge), `ConditionType`, `GlowMode`.
- `RuleEngine.cs`: evaluates a rule's conditions (groups split at OR). Charges come from the recast timer: GetRecastTime is for all charges together (not yet verified in game). Looks up status/action IDs BY NAME from Lumina (no hard-coded IDs; assumes an English client).
- `HotbarGlow.cs`: Overlay mode. Draws a pulsing outline with ImGui over a hotbar slot node.
- `NativeHighlight.cs`: hooks the game's `ActionManager.IsActionHighlighted`. Rules in "Game highlight" mode force the game's marching ants on, or (with "Replace") force them off. Also builds tint requests.
- `NativeTint.cs`: recolors the game's own ants on slots requested by rules. Only touches slots from rules; restores originals on release and on Dispose.
- `SlotLocator.cs`: finds which hotbar slots hold given actions (RaptureHotbarModule) and which UI node each slot is. Has a debug "slot map".
- `HotbarInspector.cs`: read-only inspector of the nodes inside one hotbar slot (Inspector tab), including each image piece's file and pictures.
- `GlowPieces.cs`: "My image" presets. One own KamiToolKit image node (`OwnPiece`) per glowing slot, inside the ants holder (slot -> #3 -> #2 -> Res #12). Fed every frame by NativeHighlight. Rebuilds a piece if the game destroyed it or the holder changed.
- `CostHider.cs`: Hotbars > Misc. "Hide resource cost". Sets ONLY the text-color and edge-color alpha of slot -> #3 -> #2 -> Text #8 to 0 on every keyboard hotbar slot, remembers originals per piece (re-remembers if the game rewrites them), writes them back on untick and in Dispose (main thread, right after the highlight hook). Runs in each hotbar's PreDraw: in Framework.Update it blinked, because the game rewrites the colors when the hotbar refreshes (every frame during a cooldown). Only writes to pieces found this frame, never to remembered old addresses.
- `TooltipInspector.cs`: read-only capture of the action tooltip (addon "ActionDetail"), shown in the Inspector tab. Never follows texture pointers.
- `TooltipActionId.cs`: Hotbars > Misc. "Show action ID in tooltips". In ActionDetail PreDraw, appends " [ID:24'393]" in color 86/236/236 (Lumina SeStringBuilder PushColorRgba) to the name (Text #5) via SetText, only if HoveredAction is an Action and its Lumina name equals the shown text. Off/unload strips the tag from an open tooltip. ActionDetail facts: Text #5 = name, Text #6 = category line ("Ability ..."), Text #19 = description, HoveredAction.ActionId = the form shown (24390 Unveiled Gibbet, base 24389).
- `NameplateInspector.cs`: read-only nameplate inspector (Inspector tab). Plate -> character from Dalamud `INamePlateGui.OnPostDataUpdate` (NamePlateObjectAddress, GameObjectId); plate parts from `AddonNamePlate.NamePlateObjectArray` (NameText, GaugeBackground/Fill/Container, NameplateCollision = click zone, MarkerCollision). Hotbars are on hold while the owner tests them on many jobs; nameplates (native, own pieces inside each plate) are being explored.
- `NameplateBars.cs`: Nameplates tab (`Windows\Tabs\NameplatesTab.cs`). Tab: first option "Replace the game's nameplates" (`NameplateSimple`, the whole module; old `NameplateBarEnabled`/`NameplateHideGameBar` are no longer used), then folds Rectangle, Text and icon (incl. "Shorten long names": first word kept, others become initials, "Molten P.Z.", over N letters), (the click-zone test switches were removed: hiding the game name/icon and fitting the zone are always part of Replace; owner had left them saved OFF, which showed the game name behind ours). Own HP bar (background + fill KamiToolKit pieces) on every plate whose game HP bar background is visible, attached AfterAllSiblings of Collision #11; HP of the plate owner (NameplateInspector.OwnerOf + ObjectTable.SearchById). Option "Hide the game's HP bar" (independent of our bar) writes ONLY the color alpha of #8/#6/#7 in NamePlate PreDraw, on every plate; originals remembered and restored on untick and in Dispose (main thread, before KamiToolKit shuts down). "Simple nameplate" (verified in game 2026-12-14): also own TextNodes (name left, "Lv" + level right, inside the rectangle) and an IconImageNode (icon id from INamePlateUpdateHandler.NameIconId, left of the rectangle, square), hides game name text #3 and icon #4 (color alpha), and sets Collision #11 position/size to the rectangle in PreDraw (game values remembered, restored on untick/Dispose only if the zone still has ours). KamiToolKit `IsDisposed` is protected: OwnText/OwnIcon/OwnPiece expose it as `Gone`.
- `GlowPieceLab.cs`: Lab tab "Own glow piece": add/remove one test piece by hand (size, nudge, color).
- `NodeLab.cs`: Lab tab "old lab" (tint existing pieces; Force show removed because it broke slots). Its node-path helpers are reused.
- `Windows\MainWindow.cs`: the tab structure. Top: Hotbars | Unit Frames | Auras | Nameplates (placeholders) ... Inspector | Lab (right side). Hotbars: Ants & Glows | Texts | Bars | Misc. Ants & Glows (and Texts/Bars, placeholders): role tabs Tank | Healer | Melee | Ranged | Caster | Limited Job | Presets, each with its jobs in the owner's order (`RoleOrder`; names from the ClassJob sheet, any other JobIndex > 0 job goes to Limited Job). Inspector | Lab are pushed to the right edge by an invisible spacer tab (ImGui has no right-align for tabs). Misc.: "Disable the game's own ants" (`DisableGameAnts`, the highlight hook returns 0 for anything our rules did not force). Tab contents in `Windows\Tabs\AntsJobTab.cs` (rules) and `Windows\Tabs\AntsPresetsTab.cs` (presets), as partial MainWindow. `Windows\ConfigWindow.cs` is unused template leftover.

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
Working: three Reaper rules (Shadow of Death when Death's Design is missing or <= 30s, Gluttony off cooldown, Blood Stalk + Unveiled Gibbet/Gallows at Soul >= 90), overlay glow, native ants forced/suppressed, appearance presets (color + intensity) tinting the native ants, automatic slot finding per action on any keyboard hotbar. Presets have a "Glow image": Game ants (tint) or My image (own native image piece from a PNG/JPG on disk or a game texture, size/nudge/color/intensity; the game's ants are turned off for that action while it shows). Owner verified in game on 2026-12-14.
Also verified 2026-12-14: built-in ants (Dashes / Dots / Soft glow, per-style defaults), tab layout (Hotbars > Ants & Glows > roles > jobs, Inspector/Lab on the right), conditions Aura / Cooldown (fractional charges) / Resource (every job gauge + MP) with AND/OR, "Disable the game's own ants" and "Hide resource cost" (cooldown countdown kept) in Hotbars > Misc.
Next planned: action ID in tooltips (read-only tooltip inspector first, then a Misc. toggle; it is a new kind of write).

## Ideas, in rough priority
1. Combined conditions: AND list done (2026-12-14, per-condition fold in the rules tab). Still to do: a "NOT" option per condition and a self-buff condition, e.g. Gluttony off cooldown AND Soul >= 50; Blood Stalk not while Enshrouded.
2. Presets and automatic slot finding for Overlay mode too.
3. Settings window cleanup (hide manual hotbar/node fields, Inspector behind a Developer toggle).
4. More condition types (self buff, in combat, enemy count, target HP), then more jobs.
5. "My image" follow-ups: "keep original colors" option (no tint), animation (pulse, or a multi-picture sheet like the ants).

## Resolved: a different glow IMAGE (done with option 2, own KamiToolKit pieces)
The owner wants to replace the game's glow image on specific spells and choose it per preset. The owner prefers native in-game elements over overlays. Options:
1. Other images already inside the slot: hidden/transparent image nodes (#17 and #15 part 80 44x46 hidden; #11 part 16 72x72 alpha 0; #7 part 17 64x64 hidden). Purpose unknown. Plan: a lab that force-shows each one and tints it (must restore the originals, including when an override is switched off).
2. Own image loaded by the game: texture mod (Penumbra/Aetherment, which the owner uses) plus `AtkImageNode.LoadTexture(path)` on a node. Unverified.
3. Own PNG drawn by ImGui overlay (`TextureProvider.GetFromFile`), positioned with SlotLocator. Safe, but not native.
Outcome: option 1 failed (every piece is game-driven, see below). Option 2 done with KamiToolKit own nodes; no Penumbra needed for PNGs.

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
- Lesson: never leave a game piece with a different visibility than it had.
- CRASH (2026-12-14, crash report): the Inspector read each image's FILE NAME every frame (picture -> asset -> texture resource -> file handle). When the game swapped an icon (Blood Stalk), that memory was freed mid-read: access violation, game crash (try/catch cannot catch it). Never follow texture resource pointers every frame; the live view shows pictures only, the one-time dump reads files. Prefer alpha over visibility. If visibility must be forced, it must be set back exactly, and checked against a healthy slot.

### Slot text pieces (Inspector dumps, verified in game 2026-12-14)
- Resource cost number (bottom-left, e.g. "50" Soul on Blood Stalk): slot -> #3 -> #2 -> Text #8 (48x12). Visible with the cost text on actions with a cost; hidden with empty text otherwise. Its node alpha is changed by the game (128 seen), so do not use node alpha to hide it.
- Text #8 is REUSED for the cooldown countdown: then 40x35, textColor (255,255,255), edge (0,0,0), big centered number. Cost form is 48x12. CostHider only hides the small form (Height <= 20).
- Text #8 colors: textColor=(220,255,255,255), edge=(48,64,236,255), the SAME with Soul under and over 50, on hotbar 1 and 2. Only the node alpha changes (128 = cannot afford, 255 = can). So the text/edge color alpha is free to use for hiding it.
- Text #9 (40x12, slot -> #3 -> #2): hidden and empty on both slots checked. Text #2 (50x20, directly under the slot): visible, empty (probably the keybind label).

### Texture facts (Inspector "image:" lines, verified in game)
- The Inspector shows each image piece's file. Files replaced by Penumbra show their real disk path instead of the game path.
- Ants #13 use `ui/uld/icona_frame_hr1.tex` (the owner's own Penumbra mod "CornerHotbarFrame" replaces it). 32 pictures. The ants animate by switching between 48x48 pictures of this sheet (seen 9, 11, 12). The same sheet holds: #18 slot frame (picture 0), #11 hover/press corners (picture 16, 72x72), #7 (picture 17, 64x64), #5/#3 small 18x18 marks.
- #17 cooldown sweep: its own sheet, 81 pictures of 44x46. #15 charge ring: its own sheet, 162 pictures of 44x46.
- #20 icon: `ui/icon/003000/003621_hr1.tex` (Gluttony). #10: `ui/uld/IconA_ChargeIcon_hr1.tex`. #19: no file (plain colored layer).
- Picture positions are in normal-size units; `_hr1` files are the double-size versions.

### Option 2: KamiToolKit own pieces (added, step 2 verified in game)
- NuGet package `KamiToolKit` (v3.0.59 when checked, built with `Dalamud.NET.Sdk/15.0.0`, net10.0-windows): same SDK as this plugin.
- Makes the plugin's OWN native nodes: `ImageNode` (game texture path, several pictures), `ImGuiImageNode` (loads a PNG from disk into a native node, no Penumbra needed). `AttachNode(...)` / `DetachNode()` / `Dispose()`.
- Needs `KamiToolKitLibrary.InitializeAsync(PluginInterface, "N'yar'pit")` at load and `DisposeAsync()` / `Dispose()` (main thread) at unload.
- Step 2 verified in game (Lab > "Own glow piece", `GlowPieceLab.cs`): our own `ImGuiImageNode` attached as last child of slot -> #3 -> #2 -> Res #12 (the ants holder, 48x48). Many add/remove cycles, no crash.
- Works with: game path `ui/uld/IconA_Frame.tex` and `ui/uld/icona_frame_hr1.tex` with U/V/size in normal units (shows the Penumbra-modded ants picture correctly), a PNG from disk, and even a JPG from disk.
- With the piece showing, the game's cooldown sweep, hover/press corners and ants all keep working (owner verified). Reloading the plugin with a piece showing removes it cleanly (owner verified).
- Size/position (Lab sliders, centered on the 48x48 ants box, then nudged): owner's 42x42 PNG frame sits perfectly at 44x44 on screen, nudge (0,-1). Use as the default for presets.
- KamiToolKit is started fire-and-forget in the Plugin constructor (`Plugin.KamiInit`, `Plugin.KamiReady`); own pieces and `KamiToolKitLibrary.Dispose()` are handled on the framework thread in `Plugin.Dispose`, right after the highlight hook.

### Built-in ants (`AntSheet.cs`, preset Glow image "Built-in ants", verified in game)
- The plugin draws a dashed rounded square as a sheet of 24 frames (white + alpha), loads it with `TextureProvider.CreateFromRaw`, and animates by moving the part's U/V each frame (shared clock, so all slots march in step).
- Must use `WrapMode.Stretch` WITHOUT `FitTexture`: FitTexture (AutoFit) squeezes the whole sheet into the slot.
- Speed is "dashes passing a point per second"; about 4 matches the game's ants (owner's estimate). Frame count only changes smoothness, not speed. The game's own ants use 8 frames (in `icona_frame`).

## Nameplates (exploring, read-only so far; NameplateInspector dumps verified in game 2026-12-14)
- Addon "NamePlate", plates in `AddonNamePlate.NamePlateObjectArray`. A plate is one component (288x112), scaled by distance (seen 0.79-0.8). Pieces use plate units.
- Click zone = Collision #11 (`NameplateCollision`). The GAME sizes it per plate to the name/bar area: enemy (35,79) 217x32 (= TextW 217), player with title (16,67) 255x45 (2 lines). Owner verified: clicking level, name and HP bar targets; the left icon (#4, x 9..41) does not.
- HP bar: background Image #8 (78,96) 132x16, fill Image #6 (82,100) 124x8 part 1, container Image #7 same place part 2, Image #5 same place, hidden, alpha 0, add red 100 (probably a damage flash). The game tints them by relation (enemy bg (99,79,0) fill (255,248,176); player bg (8,80,152) alpha 201), so their node colors/alpha are game-driven.
- Name text: Text #3, 288x32 at scale 0.5 (drawn at double size), text includes title/FC tag. Name icon Image #4 32x32. Marker Image #9 / Collision #10 96x96 (hidden unless a marker is set).
- `clickThrough` was True on the enemy plate yet it was clickable: meaning unknown.
- Pieces with IDs 50000-50024 (8x Res + Image 35x45 + Text "20" with alpha 0) are NOT the game's: another plugin adds its own nodes inside plates (status icons?). Precedent that own nodes inside plates work.
- The 50000+ pieces come from the NamePlateDebuffs plugin (https://github.com/sourpuh/NamePlateDebuffs), which the owner wants to replace later with our own option.
- Owner's wishes for the Nameplates tab (if feasible): HP bar width/height, text size and font, pixel-perfect bar border, text outline and shadow options, status icons (replacing NamePlateDebuffs), more later.
- `NameplateLab.cs` (Lab tab, step 2): one own KamiToolKit bar (4x4 white texture from CreateFromRaw, tinted) attached to the target's plate (plate root = component UldManager.RootNode, or Name container Res #2), X/Y/size sliders in plate units, width can follow the target's HP. Removed when the plate is given to another character (owner from INamePlateGui), when the game destroys it, and on unload (main thread, before KamiToolKit shuts down).
- INamePlateGui updates: only a "full update" (`context.IsFullUpdate`) lists every plate; other updates list only changed plates. The plate -> owner map must be MERGED on partial updates (bug seen: first hit on the dummy wiped the map and removed the lab bar).
- KamiToolKit logs "attaching to AddonNamePlate is not supported. Use OverlayController instead." when attaching a node inside NamePlate, but the attach works (lab bar showed and followed the plate). Upstream gives no reason. OverlayController = its own separate overlay addons (not inside the plates). NamePlateDebuffs builds nodes directly inside NamePlate (PreDraw on "NamePlate", destroys them in PreFinalize). Reason for the warning unknown: watch for problems.
- The game hands plates around: when a character leaves the screen its plate goes to someone else, and it gets a different plate when it comes back. Own pieces must FOLLOW the character (find its plate every frame), not stay on a plate. NameplateLab now does this.
- KamiToolKit `ImGuiImageNode.LoadTexture(wrap)` takes over the texture and frees it with the node: create a fresh texture per node, never reuse one (ObjectDisposedException seen).
- Plate component's `UldManager.RootNode` is the click zone Collision #11, NOT a container. Attaching AsLastChild of it made our bar its child, shifted by (35,79) (owner measured X=43,Y=17 to cover the game bar at 78,96). Attach with `NodePosition.AfterAllSiblings` to be beside the game's pieces. Once lined up, clicking on our bar inside the click zone targets (sword cursor); our node has no mouse flags so it does not block clicks. Offset did not change with distance/zoom.
- Click zone timing (dump 2026-12-14): the game rewrites Collision #11 X/Y every frame and computes its ScreenX/ScreenY BEFORE PreDraw. Writing X/Y/size in PreDraw gave a zone with our size at the game's place (screen pos from game values 82,79). PostUpdate alone was not enough either (dump: X/Y ours, screen still from 82,79): the game computes screen positions INSIDE its update, right after rewriting. Now PostUpdate also sets ScreenX/Y = plate root ScreenX/Y + our X/Y x root ScaleX/Y (formula checked against the dump: 1732.7 + 82 x 1.18 = 1829.5). Verified in game 2026-12-14: zone screen spot = our rectangle's exactly, clicking the rectangle targets. The dump's `screen=` shows where the game really puts a piece.
- Game click zone for a short name (Alpaca, TextW 112): (82,79) 124x32; so the zone width is at least about the bar width.

## Modules
- Owner's rule (2026-12-14): every main tab is a module whose FIRST option switches the whole module on/off; off = greyed out and the game left alone. Hotbars: `HotbarsEnabled` (checked in HotbarGlow, NativeHighlight rules + DisableGameAnts, CostHider, TooltipActionId). Nameplates: `NameplateSimple` ("Replace the game's nameplates"). Unit Frames / Auras get theirs when built.
- Distance fade (dump 2026-12-14): the game precomputes each piece's drawn alpha `AtkResNode.Alpha_2` during its update (alpha2=140 on every piece, ours included, while root Color.A was 255), like ScreenX. Writing root Color.A did nothing. Fix: in NamePlate PostUpdate set OUR pieces' Alpha_2 = their own Color.A (KamiToolKit `NodeBase<T>.Node` gives the native node). No write to game pieces. Not yet verified.
- Distance size: the game scales the plate root with distance (ScaleX 0.77-1.26 seen). "Same size at any distance" (`NameplateFixedSize`) gives each of our pieces Scale k = 1/max(0.70, root ScaleX) and places it at center + offset x k (center = rectangle center in plate units); the click zone is fitted to the same scaled rectangle (PlateBar.K / Center). Measured 2026-12-14: normal distance scaling 1.40 (close) to 0.70 (far), steps of 0.014; below 0.70 the game plays a fast appear/disappear shrink (0.028 per frame, down to 0.07). Correcting there jittered (our k is one frame late), so k stops at 1/0.70 and ours shrinks with that animation.
- Fixed size, no lag: the game precomputes each node's drawn size `Transform` (Matrix2x2, M11/M22 = total scale) and place `ScreenX/Y` during its update. Our k was set before the update from last frame's plate scale, so each 0.014 scale step showed a one-frame pop. NamePlate PostUpdate now redoes OUR nodes' Transform and ScreenX/Y with the new plate scale (FixDrawnSize/Redraw), then fits the click zone with the new k. Owner verified 2026-12-14 (no more jitter).
- Obstacles (dump 2026-12-14): the game sets `NodeFlags.UseDepthBasedPriority` on every node of an UNtargeted plate (drawn in the 3D world, walls hide it) and clears it for the target's plate. It reaches our nodes too after any full update (fresh nodes after a reload did not have it yet, so they showed in front until the first target change). "In front of obstacles" (`NameplateAlwaysInFront`, default on) clears that flag on OUR nodes in NamePlate PostUpdate. Owner verified 2026-12-15.

## Nameplate types (tabs, switches and NPC/player split owner verified 2026-12-15)
- `NameplateTypes.cs`: `NameplateType` (Hostile NPC, Friendly NPC, Hostile Player, Friendly Player), `NameplateStyle` (a full set of settings incl. `Enabled`), `NameplateTypes.Of(plate kind, owner)`. Nameplates tab = module switch, then one sub-tab per type, each with its own "Enable" switch (off = greyed out, the game's own plate for that type). New nameplate options go in `NameplateStyle` and `DrawNameplateStyle`, never as single settings in Configuration.
- How types are decided: player = `IPlayerCharacter`, hostile if the plate's `UseAttackCursor` is true (dumps 2026-12-15: PvP enemy True, ordinary player False; `StatusFlags.Hostile` is NOT set on PvP enemies, kept only as a fallback; owner verified in PvP 2026-12-15: teammates friendly, enemies hostile). On NPC plates UseAttackCursor was False even for enemies, so it only means something for players. Do not use the red name color: players can change it in the game settings; NPC = the plate's own `NamePlateKind`: BattleNpcEnemy = hostile, anything else with HP = friendly (pets, chocobos, duty NPCs). Characters without HP (town NPCs, minions, objects) keep the game's plate.
- The old single settings (`NameplateBarX` ... `NameplateShortenOver`) are only the source copied once into the four styles (`MakeNameplateStyles`, flag `NameplateStylesMade`). `NameplateSimple` stays the module switch.
- Inspector > Nameplates shows "our type" plus objectKind, subKind and statusFlags in the dump, and the type in the list.
- `JobColors.cs`: "Color by role or job" (both player tabs, `UseJobColor` + `JobColorMode`), replaces the Fill color. Roles come from the ClassJob sheet (Role, ClassJobCategory, IsLimitedJob), jobs by abbreviation. Job colors = FF Logs' own `global-ff.css` (read from the 2026-06-29 web archive). Beastmaster, crafters and gatherers have no FF Logs color: they use their role color. Ranged/caster/limited/gatherer/crafter role colors were measured on the owner's icon screenshots; tank/healer/melee take the hue of the game's job icon backgrounds (#364598, #3B6629, #663535), brightened by eye. Not yet verified in game.
