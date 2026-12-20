# Files and what they do

## Folders of the code (since 2026-12-20)
Everything keeps the namespace `NYarPit`, whatever its folder: the settings file holds the full names. The notes name files without their folder; find them with Glob (`**/Name.cs`). A new file goes in the folder of its topic.

| Folder in `NYarPit\` | What |
|---|---|
| (top) | `Plugin.cs` (start and stop of everything), `Configuration.cs` (saved settings) |
| `Core` | Hooks, languages, profiles, the list of features, first start, reload of the UI |
| `Drawing` | Shared by many: own pieces, fonts, texts, borders, signs, job icons and colors |
| `Hotbars` | Look, place, cooldowns, glows, own button, mouseover cast, QoL Bar |
| `Rules` | Conditions and rules of hotbars and trackers, share codes |
| `Trackers`, `Meter`, `Nameplates` | Those features |
| `UnitFrames` | Frames, castbars, auras, boss castbars, limit break, hiding the game's own |
| `Map` | Big map, minimap and its button, Aethernet window |
| `GameWindows` | Frames and insides of the game's windows, bags, tooltips, duty loot |
| `Hud` | Chat, main menu, System menu line, click menus, scenario, duty list, XP bar, currency, AoE markers |
| `Nonsense` | Features only for fun |
| `Characters` | Character list and switcher, title cards, plate portraits |
| `Labs` | Inspectors, recorders, speed tests: only for development |
| `Windows` | Our OWN settings window (`Tabs` = its pages) |
| `Fonts`, `Languages`, `Loot` | Data, no code |

## Older files, one by one
Newer ones are described in their topic's notes. Oldest first: a later line can correct an earlier one.
- `Plugin.cs`: entry point, Dalamud services, creates and disposes everything. Dispose order matters (hooks first).
- `Configuration.cs`: saved settings. `GlowRule` (`Conditions` list, all must be true = AND; the old single-condition fields are moved into the list once by `MoveOldConditions`, flag `OldConditionMoved`; `RuleCondition` = Aura (status name/ID, target or player, hostile/friendly/any, only mine, present/missing, time compare) | Cooldown (action name/ID, follow form changes, off/on cooldown, time-left and fractional charges compares) | Gauge (`GaugeField` = property name of Dalamud's `{JOB}Gauge`, read by reflection for every job; ms timers shown in seconds; old `GaugeType` moved once by `FillGaugeFields`). Each has a Join (AND/OR, AND binds first). Old conditions are upgraded once by `UpgradeConditions` (flag `Upgraded`); enum numbers are saved, never reorder; glow mode, action names, preset, priority, slot), `AppearancePreset` (color, intensity, glow image mode + image path, picture, on-screen size and nudge), `ConditionType`, `GlowMode`.
- `RuleEngine.cs`: evaluates a rule's conditions (groups split at OR). Charges come from the recast timer: GetRecastTime is for all charges together (not yet verified in game). Looks up status/action IDs BY NAME from Lumina (no hard-coded IDs; other game languages: `languages.md`).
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

