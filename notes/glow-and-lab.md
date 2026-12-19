# Glows on hotbar slots, the Lab, own pieces (KamiToolKit)

Moved out of CLAUDE.md on 2026-12-17. Oldest first: a later line can correct an earlier one.

## Current state
Working: three Reaper rules (Shadow of Death when Death's Design is missing or <= 30s, Gluttony off cooldown, Blood Stalk + Unveiled Gibbet/Gallows at Soul >= 90), overlay glow, native ants forced/suppressed, appearance presets (color + intensity) tinting the native ants, automatic slot finding per action on any keyboard hotbar. Presets have a "Glow image": Game ants (tint) or My image (own native image piece from a PNG/JPG on disk or a game texture, size/nudge/color/intensity; the game's ants are turned off for that action while it shows). Owner verified in game on 2026-12-14.
Also verified 2026-12-14: built-in ants (Dashes / Dots / Soft glow, per-style defaults), tab layout (Hotbars > Ants & Glows > roles > jobs, Inspector/Lab on the right), conditions Aura / Cooldown (fractional charges) / Resource (every job gauge + MP) with AND/OR, "Disable the game's own ants" and "Hide resource cost" (cooldown countdown kept) in Hotbars > Misc.
Next planned: action ID in tooltips (read-only tooltip inspector first, then a Misc. toggle; it is a new kind of write).

## Ideas, in rough priority
1. Combined conditions: AND list done (2026-12-14, per-condition fold in the rules tab). Still to do: a "NOT" option per condition, e.g. Gluttony off cooldown AND Soul >= 50; Blood Stalk not while Enshrouded.
2. Presets and automatic slot finding for Overlay mode too.
3. Settings window cleanup (hide manual hotbar/node fields, Inspector behind a Developer toggle).
4. More condition types: health, enemies nearby and combat are built (2026-12-19, `FightConditions.cs`, works in game). An enemy = what the game lets you use action 7 ("attack") on; counted every 100 ms, only if a rule asks; distance up to the enemy's edge, height ignored. `ConditionEditor.PickableTypes` = order of the dropdown (Group is made with a button).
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

