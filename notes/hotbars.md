# Hotbars: bars, texts, cooldowns, Misc. options

Moved out of CLAUDE.md on 2026-12-17. Oldest first: a later line can correct an earlier one.

## Hotbar bars (2026-12-15, not yet verified in game)
- Hotbars > Bars: progress bars inside hotbar slots. `HotbarBarRules.cs` = settings (`BarRule` in `Configuration.Bars`, look = `BarPreset` in `BarPresets`, at least one always exists), `BarValues.cs` (part of RuleEngine, `Measure`) = the value now, `HotbarBars.cs` = our own pieces, `Windows\Tabs\BarsTab.cs` = tabs. A bar = the actions whose buttons get it + what it follows (aura time, cooldown to the next charge, resource) + optional conditions (same editor as glow rules).
- Pieces go in the same place as our glow (Res #12 of the slot), removed when nothing shows. A glow added later would cover the bar, so the bar is rebuilt when `GlowPieces.StampOf` goes up.
- Slots are matched by the action they hold OR the one they look like now (`ApparentActionId`, read only): "Fight or Flight" = always, "Goring Blade" = only while it shows.
- Full time of an aura: `DebuffReader.FullTimeOf` (fixed maximum, or the time when it was applied). "Seconds of a full bar" overrides it. Gauges have no maximum in the game data: 100 unless set.
- `OwnTexts.cs`: text and piece helpers shared by nameplates and bars (moved out of NameplateBars; nameplates must look the same).
- Role colors and job icons in the Hotbars tabs were committed by the owner 2026-12-15.
- Bars work in game (owner, 2026-12-15, "no problem so far"); the owner's look ("Top Bar") is the default.
- Cooldown checks ignore the GCD (2026-12-15, not yet verified in game): actions with `CooldownGroup` 58 (Excavator, Goring Blade, all plain GCDs) never count as on cooldown. Before, a rule with "Follow the action when it changes form" lost its glow during every GCD while the replacement showed. Cooldown bars do not show the GCD either.
- Bars and the GCD fix committed by the owner 2026-12-15.
- Hotbars > Texts (2026-12-15, not yet verified in game): the same rules as Bars (`BarRule`, list `Configuration.Texts`), shown as a number only; look = `TextPreset` (`TextPresets`, starts with "Generic Text"), with role or job color of the job you are on. Same class `HotbarBars` draws both (an entry without Back/Fill is a text) and same tab file `BarsTab.cs` (`isText`). Order on one button: glow, bar, text (rebuilt when something below is newer). An aura without a timer shows no text.
- Hotbars > Texts works (owner, 2026-12-15), committed.
- Hotbars > Misc. cooldown options (2026-12-15, not yet verified in game): "Cooldown swipe", "Cooldown text", "Charges text" replace the game's (`HotbarCooldowns.cs`, settings `HotbarCooldownLooks.cs`, `EdgeSheet.cs` = the moving line, UI `Windows\Tabs\CooldownOptions.cs`). Swipe = first child of holder #12 (under ants, glows, bars), texts last. 0 charges or no charges: swipe + edge; 1+ charges: only the edge, and the GCD covers without an edge. Timers from ActionManager (here the GCD DOES count); buttons we cannot read keep the game's sweep.
- Our countdown copies the text of the game's Text #8 (big form), our charges the picture number of Image #10: so they show exactly when the game's would.
- New write: alpha (Color.A and Alpha_2) of #17, #15 and #10, in hotbar PostUpdate and PreDraw, only on buttons where ours works, restored when off and in Dispose. Countdown #8 is hidden by `CostHider` (same piece as the resource cost).
- From `ui/uld/ActionBar.uld` (component 1001 = inside a slot): drawn in this order: #20 icon, #19, #18, #17, #15, holder #12 (#13 ants), #11, #10, #9, #8, #7. #10 (charges) has 10 pictures = the digits 0 to 9, 0 is red. KamiToolKit `AsFirstChild` = drawn under the holder's other pieces.
- The game also darkens the icon itself on cooldown (#20 Multiply 50); not changed.
- Cooldown options, owner's first test (2026-12-15): swipe, edge, cooldown text and charges text work, FPS stable. Two problems, fixed the same day (not yet verified in game):
  - Border gone during the GCD and cooldowns without a GCD (also Sprint, potions): the game hides its frame #18 while its sweep #17 shows (the sweep's pictures contain a border). We now draw our own copy of the frame (`ui/uld/IconA_Frame.tex`, follows Penumbra) above the swipe.
  - Darker on cooldowns of actions that also use the GCD (0 charges, Chain Saw): the game dims the icon #20 to half there (measured x0.50 on screenshots), not on the others (x0.97 during a GCD). We now show our own bright icon under the swipe, only while the action's own cooldown runs.
  - Nothing new is written to the game's pieces. The three options are folds with their switch on the left (`ElementFold`).
- Cooldown swipe, text and charges verified and committed by the owner 2026-12-15; the owner's values are the defaults (all three on).

## Hotbar follow-ups (2026-12-16, works in game and committed by the owner; the Cease! icon fix not yet verified)
- Icons of other plugins: Wrath Combo puts its own texture into the game's icon piece #20 (texture kind `KernelTexture`; the game's own icons are files) and uses an icon number that is blank or something else (1512 "Cease!"). `HotbarReskin.PictureOfPlugin` sees that, and our zoomed copy shares that texture (`Share`: IncRef, released with our piece), cut from the WHOLE picture in its own pixels: the size of the game's part says 40x40, which gave a plain corner of it. Our bright cooldown icon is left off on those. An action made by a plugin (no row in the Action sheet) also gets our ID tag in the tooltip.
- Bright icon during cooldowns (`HotbarCooldowns`) only when the action can be paid: `ActionManager.CheckActionResources` (looks at MP and gauges, not at cooldown or target). Otherwise the game's dimmed icon shows.
- Hotbars > Misc. > "Out of range color" (`OutOfRangeOverlay`, `OutOfRangeColor`, on): own piece over the icon, under the swipe, while `HotbarSlot.IsSlotActionTargetInRange` says no (the game's own check for its cross).
- Hotbars > Misc. > "Hide shortcut text" and "Shortcut text" (`HideShortcutText`, `ShortcutText`, NOT yet verified in game): the key on the buttons of hotbars 1 to 10, drawn by `HotbarCooldowns` right in front of the game's Text #2 (directly under the slot), which is hidden by alpha. Keys with signs our fonts may not have use the game's font.
- Hotbars > Ants & Glows, top: "Block rules for actions above your level" (`BlockGlowAboveLevel`, on): `ClassJobLevel` against `PlayerState.EffectiveLevel` (the synced level), also for what the action turns into. Glow rules only, not Bars and Texts.


## Basic facts about hotbar slots

- Hotbar addon names: hotbar 1 = `_ActionBar`, hotbar N>1 = `_ActionBar{N-1:00}` (checked for 1 and 2 and others). Keyboard hotbars only, no crossbars.
- Slot nodes: component nodes with NodeId >= 8, sorted ascending, first 12 = slots 1..12 (hotbar 2: Gluttony in slot 11 = node 18). Nodes 4 and 6 are NOT slots.
- Inside a slot: slot component -> node #3 (component) -> node #2 (component) -> image node #13 is the marching ants. It cycles `PartId` rapidly while ants show.
- Tint recipe that works with no flicker: MultiplyRed/Green/Blue = 0, AddRed/Green/Blue = wanted color (0-255), `Color.A` = intensity. Restore all originals afterwards.
- `IsActionHighlighted` is called with the BASE action id for hotbar slots; actions that change form (Blood Stalk -> Unveiled Gibbet/Gallows) need all forms listed (comma separated) for the highlight hook.
- Name lookups must NOT filter on `IsPlayerAction` (Unveiled Gibbet/Gallows fail that filter). PvP rows are excluded.

## Pet hotbar (2026-12-19, works in game)
- Its window is `_ActionBarEx` (name read in the game's program file). It shows pet and beast orders, and mounts or transformations with actions of their own. In `HotbarSlots` it is number 14 (`HotbarSlots.Pet`), and `HotbarSlots.IsBar` = built like hotbars 1 to 10. Use `IsBar`, not `<= Normal`, wherever only the build of the buttons matters.
- It has the look chosen for the normal hotbars (Reskin > Hotbar > "Hotbars and pet hotbar"), and also the cooldown options, the hidden cost and the glow rules. What is on it: `RaptureHotbarModule.PetHotbar`.
- The game has four layouts for hotbars. In `ActionBar` and `ActionBarCustom` the buttons are #8 to #19, in `ActionBarHorizontal` and `ActionBarVertical` #4 to #15. Which one the pet hotbar uses is not known: `ButtonNodes` takes #4 to #7 only if there is a slot in them.
- Left out on purpose: our own place and size (`HotbarLayout` only does 1 to 10), and dropping our N'yar'pit button on it (the game fills it itself).

## Hotbar Rules: one list with groups (2026-12-19, works in game and committed by the owner)
- The main tab "Hotbars" is now "Hotbar Rules" (owner), and Trackers comes right after it. Inside: Rules | Presets (Ants & Glows, Texts, Bars) | Misc. The tabs per role and job are gone: a job filter above the list (opens on the job you are on) does that (`JobFilter`, the Trackers list has the same one).
- `HotbarRules.cs`: `IHotbarRule` (what glows, bars and texts share: `Id`, `GroupId`, `Order`), `HotbarRuleGroup` (`Configuration.HotbarGroups`) and the helpers. The three saved lists stay apart; `Order` is the place over all three. `HotbarRules.Runs` = switched on, group on, job fits: use it instead of `rule.Job == job`.
- Job "" = every job (new for hotbar rules). A group with a job replaces the job of its rules; a rule that leaves such a group keeps that job.
- Window: `HotbarRulesTab.cs` (list and settings), `ConditionEditor.cs` (was `AntsJobTab.cs`, shared with Trackers), `BarsTab.cs` and `AntsPresetsTab.cs` (only presets now).
- New glows start on "On the button" (`GameHighlight`), old ones keep what they had.
