# Reskin: game windows, their insides, tooltips, Character window

Moved out of CLAUDE.md on 2026-12-17. Oldest first: a later line can correct an earlier one.

## Windows (2026-12-16, frame and X work in game, owner)
- Reskin > Windows, `WindowSkin.cs`, settings `ReskinWindows` (`WindowLook`), UI `Windows\Tabs\WindowsTab.cs`: flat background, title strip, pixel border and our X on every normal game window.
- Normal window = `AtkUnitBase.WindowNode` with exactly 12 or 13 pieces: #2 header (#3 title, #4 subtitle, #5 and #6 small buttons, #7 X with picture #2 of 28x28, and with 13 pieces #8 the line under the title), then gradation image, golden frame (window in use), normal frame, two click zones. Read in the `.uld` files: about 480 windows. Anything else keeps the game's frame; the X is also replaced there if #7 is the same button.
- In game, piece #1 of a component's `.uld` list (its container) is the component node itself, so it is NOT in the `NodeList` (first version asked for it: no window matched, only the X worked). A window with the game's X but another frame writes its real pieces to the log once ("WindowSkin pieces of ...").
- The visible part of the game's frame inside its picture: 6 units from the left, right and top, 14 from the bottom (measured on the picture).
- All windows are found in `AllLoadedUnitsList` each frame, visible ones only. Listeners are added per window name the first time one is seen. Writes ONLY `Alpha_2` of the replaced pieces. ASSUMED: the golden frame is visible only on the window in use.
- `Skip` = windows that keep the game's look (ticked in the tab). The X settings were copied once from the bags (`MakeWindows`, flag `ReskinWindowsMade`).

## 2026-12-17 (NOT yet verified in game)
- Sharp edges at any scale: the game keeps a piece's width and height as WHOLE numbers, before scaling. A picture drawn for exact pixels at 80% needs 42.5 units and became 42: 33.6 pixels instead of 34, so right and bottom edges were soft (owner's 80% hotbars). Every piece drawn for exact screen pixels must use `OwnPieces.Fit` (size in pixels, scale = 1 / the scale around it), never `Size = pixels / scale`. Used by slots, job icons, bags, main menu, chat, `SkinBoxes`, the X of windows.
- Not changed: bars, texts and glows inside hotbar buttons are in the button's units, so at 80% their edges can still fall between pixels.
- Friendly NPC titles: `ENpcResident.Title` ("Tomestone Exchange", about 1100 NPCs), `NpcServices.TitleOf`, shown as 《...》 under the name; the game's own title goes first. Tick "Title" in the Friendly NPC tab, switched on once (flag `NameplateNpcTitlesMade`).
- Job icons in shop menus: `TextJobIcons.cs`, Reskin > Icons > "Text" (`ReskinIcons.Text`). In `ShopExchangeCurrency` (seen) and `ShopExchangeItem` (same parts in its `.uld`, not seen) the menu #3 has them INSIDE the text: bytes 02 12 02, number + 1, 03, twice (job, class), number = Dalamud's `BitmapFontIcon` (all 43 jobs match by name). Text write, like the tooltip ID: those icons become the game's own empty icon 69 (same size, really empty), ours are pieces in front of that text. The game writes a line's text again when it scrolls. Put back when off and in Dispose. Another menu like that = one more entry in `Menus`.
- `InclusionShop` (other shops) has two 18x18 pictures (#2, #3) on the right of each menu line instead: not done.
- Inspector > "Window recorder" (`WindowRecorder.cs`, read-only) writes the open shop window to `pluginConfigs\NYarPit\window-record.txt`. Works in game since the crash below was fixed. Since later that day it records EVERY open window except the HUD (`AlwaysThere`), also the frameless pages inside others (Character), adds each recording to `window-records.txt` (heading = windows, target, the owner's note), and can wait 8 seconds for a menu (not yet verified in game).
- CRASH (2026-12-17, crash report): the recorder's first version read the file name of every picture (`HotbarInspector.TextureInfo` with files). Most likely cause: in a picture made by a plugin, `AtkTexture.Resource` is a bare texture, not a file. Check `TextureType == Resource` first (now done there), and outside the hotbar dump never ask for files at all. Texts of type `String` in a window's values are not read either.

## Inside the windows (2026-12-17, vendors, the next group and the icon tabs committed by the owner; all committed by the owner)
- Reskin > Windows > Buttons: the fold now holds the X (old "Close button (X)") and all switches for tabs, buttons, check boxes, menus, labels and texts in lists. Settings `ReskinWindows.Inside` (`WindowButtonLook`), started once like the bags' buttons and font (flag `ReskinWindowButtonsMade`).
- `ButtonSkin.cs` goes by KIND of part, not by window: RadioButton = tab, Button (#3 background + #2 text, or one 28x28 picture of `CircleButtons`), CheckBox (#4 box, #3 check), DropDownList (#2 closed, #3 the open list), List / TreeList lines, Text. Another window = one more name in `Names` (now the vendors: `ShopExchangeCurrency`, `ShopExchangeItem`, `ShopExchangeCoin`, `InclusionShop`, `Shop`; only the first one was seen in game, the others only in their `.uld`).
- Pieces sit beside the game's, inside the same part, NOT in one holder for the window: lists keep spare lines (at the place of the first one, marked visible but not drawn), and lines are cut off at the edge of the list; only pieces inside the line follow that.
- Too long for their place: words are cut off with "...", numbers never (they stick out up to 30%, else the game's text stays; 2026-12-17, HP in the Character window, NOT yet verified in game).
- Item names carry their color inside the text (`UIForegroundPayload`): read and used for our font. Texts with the game's symbols, several colors or several lines stay the game's.
- Vendors verified in game and committed by the owner 2026-12-17. Added after from the owner's recordings (NOT yet verified in game): `SkyIslandExchange2`, `Repair`, `MateriaAttach`, `SalvageItemSelector`, `CharacterTitle`, `FreeCompany` and its pages, `CharacterRepute`. Pages are windows of their own without a frame: `PageOf` makes them follow the `Skip` choice of their window.
  - Amounts to type in (NumericInput #8 box, #5 amount, #6 less, #7 more); the amount is the game's text while #4 (golden line = typing, ASSUMED) shows. Mirrored arrows: `ImageNodeFlags.FlipH`.
  - Reputation lines have two bars built like highlights: a highlight is at least 16 high.
  - Desynthesis: crafter icons by the window's values 16 + 8 x item (`JobIconWindows`). Repair and Free Company members also show job icons, but where their numbers come from is not known.
  - The two 18x18 pictures in the menus of `InclusionShop` were scrip icons (65087...) in the owner's recording, not job icons.
  - Icon tabs (2026-12-17, committed by the owner): `Journal`, `ContentsFinder`, `RecipeNote`, `GatheringNote`, `CollectablesShop`, `FreeCompanyRights`.
    - Class tabs (kind `Frame`): our plate behind the class icon. The icon itself = Reskin > Icons > Job 1 (`JobIconWindows`: icon numbers are the windows' own values). The Gathering Log's four icons (62201 to 62204) are not job icons and stay. Own class: Crafting Log #9, Duty Finder #34 (Job 2).
    - Colored tabs (kind `Picture`, `PictureTabs.cs`): the game's own picture with its round frame cut off, drawn again with our border. The colors stay, they tell the tabs apart. Duty Finder pictures = icons `DutyIcons`, in the order of its layout file.
    - Buttons that switch between 2 or 3 things (kind `Half`): the light pictures 14, 15 and 28 of `ToggleButton` = picked.
    - Search box (TextInput): only the box #19. The typed text, the golden line and the list of suggestions stay the game's.
    - In a window itself (not in a part) pieces from number 100000 on are another plugin's (seen in the Crafting Log, "Restock"): left alone.
    - Left the game's: page arrows (36x26) and search mark button (24x24) of the logs, the small language buttons and the low "i" buttons of the Duty Finder, the quest buttons with check marks in the Journal.
  - Last recorded group (2026-12-17, committed by the owner): `Character` with its pages, `JournalDetail`, `LookingForGroup` (layout file `LFG.uld`), `MonsterNote` (`MonsterNoteBook.uld`), `ItemSearch`, `ItemSearchResult`, `RetainerList`, `RetainerSellList`, `RetainerSell`, `MiragePrism`, `HousingSignBoard`, `FreeCompanyProfile`, `ConfigCharacter` with its pages (only `ConfigCharaOpeGeneral` was seen, the other names are from the program file).
    - Equipment slots: drawn by `HotbarReskin` with the look of the bags (`BagWindows.Equipment`, only the slots; texts and buttons there are ButtonSkin's). The soul crystal (#62) has other part numbers.
    - Kind `Cell` = a plate BEHIND a small icon (Market Board categories). Kind `Dot` = one of several choices (a filled square).
    - Signs: also the small round buttons (24x24, rows 112 and 136 of `CircleButtons`) and the gear set buttons (`CharacterGearSet.tex`, 32x32). Round check boxes with a golden ring: brackets instead of the ring.
    - `JournalDetail`: the text on the paper (type JournalCanvas) is NOT touched: the game copies and throws away its parts for every quest.
    - Left the game's: sliders, the Gamepad/Mouse switch and the pictures on the left of Character Configuration, 36x36 buttons and page arrows of the Party Finder, hearts and arrows of the Market Board, the stripes and role squares of the Party Finder's lines, the class icons of the retainer list (number unknown).
  - The recordings were removed after this (owner, 2026-12-17). More windows may come as the owner plays.
- Left the game's: scroll bars, the dark stripes of lists, the arrow of a closed menu.

## Tooltips and your own job (2026-12-17, committed by the owner; the tooltips "seem to work")
- Reskin > Icons > "Character" (`IconSkins.Character`, `CharacterName`): the job icon (#67) and name (#65) at the top of the Character window have a look of their own, job color at first. The name only changes while labels use one of our fonts.
- Four more windows in `ButtonSkin.Names`, from the owner's recordings: `ItemDetailCompare` (Item Comparison), `ItemFinder` (Item Search List), `InputNumeric` (amounts), `SelectYesno`. Left the game's: the ring buttons of Item Comparison, the form of Yes/No that has to be held.
- Reskin > Windows > Tooltips, `TooltipSkin.cs`, settings `ReskinWindows.Tooltips` (`TooltipLook`): windows `ItemDetail`, `ActionDetail`, and `Tooltip` (the small one; its frame is NineGrid #3). Flat background, pixel border, 1 pixel lines, our border around the icon. Edit HUD still places them.
  - `RichPictures.cs`: texts of several lines and colors in our font, drawn in the background for exact pixels, smaller (down to 72%) if they need more lines than the game's. Also used for the long texts of the windows above (`HasRichTexts`; ButtonSkin leaves those out).
  - While a text is drawn (at most 250 ms) it shows nothing, so the fonts do not flicker.
  - The game's signs have no letter in our fonts: HQ, gil and item level are written out (`Read`). Any other: that whole text stays the game's, and the log says which sign once ("TooltipSkin: no sign U+...").
  - Other plugins' lines (InventoryTools...) are part of the game's texts, so they get our font too. Their own pieces (numbers from 10'000'000 on) are left alone.
  - Writes ONLY `Alpha_2` of the replaced pieces.
  - Trap (owner's first test: no text at all): in `ActionDetail` and `ItemDetail` the game's sibling links lead into another group (#2's next is its own child #3), so `NodePosition.AfterAllSiblings` put our texts where they are never drawn. Walk the `PrevSiblingNode`s with the same parent to the front one and use `AfterTarget`.
  - Job icons of the action tooltip (#23 to #25): Reskin > Icons > "Tooltips" (`IconSkins.Tooltip`), numbers = number list `ActionDetail`, place 4 (seen) to 6 (assumed).
  - For a test: `AtkTooltipManager.ShowTooltip` with a text opens the small tooltip; the item and action ones did not open that way.

## Character window (2026-12-17, places and items checked by log in game, works in game and committed by the owner)
- `CharacterSkin.cs`, settings `ReskinWindows.Character` (`CharacterLook`), Reskin > Windows > "Character window". Soul crystal top left, facewear top right, main hand first in the left column, rows 54 apart so six slots with their bars are as high as the preview.
- Slots = #49 to #62 in holder #48 (#61 soul crystal, #62 facewear, #53 legs, #54 hands), empty pictures #34 to #47, marks #20 to #32. Places are written in PreUpdate; what was there before is remembered and put back when off and in Dispose.
- Simple Tweaks' "Adjust Equipment Positions" (`UiAdjustments@GearPositions`, on at the owner's) moves the soul crystal to the top right, once and not every frame: no fight with ours.
- Condition = `InventoryItem.Condition` / 300 in percent, can be over 100. The game's own bars (#2 to #4 in each slot's group) are hidden by `Alpha_2`.
- The gray square behind the job icon = NineGrid #68, hidden with the icon (`JobIconRow.Square`).
- Looking at other players (`CharacterInspect`) is not changed.


## Preview border and map (2026-12-17, first version tested and committed by the owner)
- Character window > "Our border around the preview" (`CharacterLook.PreviewBorder`, `CharacterSkin.UpdatePreview`): our border right around the picture (#4 in Preview #72, 192x320), instead of the frame #3. Width and color = those of windows.
- Background behind the previewed character: cannot be changed with a piece of ours. `Character.uld` has no background piece there; #4 shows the picture the game draws of the 3D character, and the owner's test (another window background: nothing changed behind the character) shows that picture is solid. Only a change in how the game draws that 3D scene could do it: a new kind of write, not researched, discuss first.
- Map = window `AreaMap` (`AreaMap.uld`), settings `ReskinWindows.Map` (`MapLook`), Reskin > Windows > Map. `MapSkin.cs`: flat plate behind the map, frame, title strip, X, resize corner, zoom bar. `ButtonSkin.AdjustMap`: buttons, texts, menus.
  - Pieces in #1, front to back: title above the window #2 (text #3, blue shine #4), crosshair #5, list #6, #8 = place (menus #9 and #10, texts #11 and #12, button #13), #14 = column on the left (zoom out #15, slider #16, zoom in #17, up #19, check boxes #18, #20 to #23), #24 = layers (16 choices #25 to #40, shade #41), #42 = coordinates below the window (#43), #45 = place of the mouse (text #46, shade #47), #48 = frame (X #49, resize #50, frame #51), shade #52 behind the place names, map #53, window part #54 (soft dark background #2, two click zones; not the 12 or 13 pieces of `WindowSkin`).
  - The frame's picture (#51): visible edge 7.5 from the left, 5.5 from the top, 8 from the right, 10 from the bottom; the map starts at 9, 27 and ends 9 and 11 before the edge.
  - Signs on the buttons are DARK on gold, in `AreaMap_hr1.tex` (21 pictures): `MapSkin.ReadSign`. + and - are drawn by `MinimapIcons`.
  - Coordinates go through `MinimapSkin.PlainText` (the game's own dot and small digits), now in `ButtonSkin.Read`. Those of the mouse (#46) had too little room ("Y:..."): they may go 80 units further left (`ToLeft`, NOT yet verified in game).
  - Left the game's: the map itself, its icons and names, the shades #41 and #52.
  - Seen in the log: the game fades the whole window by the alpha of #1, so ours fade along. It hides the place #8, the column #14 and the shade #52 at times (assumed: when the window is not in use), and #45 while the mouse is not on the map.

## Map, part 2 (2026-12-18, NOT yet verified in game)
- Own tab Reskin > Map (`MapTab.cs`), settings still `ReskinWindows.Map` (`MapLook`). `MapWindow.cs`: place, size, locks, buttons in the top bar, icon filter. `MapSkin.cs`: only the look.
- Place and scale through `WindowPlacer`. The map works out the mouse from X/Y of the window's top piece, so ours count. It does NOT use the window's scale when dragging the map: at another scale than 100% the map moves faster or slower than the mouse.
- Dragging the window while ours count: the game moves its own values, so `FollowMouse` only takes from the game THAT it is dragged, and follows the mouse itself.
- Size through `SetSizeFromConfig` (like the chat). It does not keep to the game's smallest and largest size. Zoomed out all the way (0.25) the map is 512 x 512 units: "Fit" = window of 530 x 550.
- Buttons: 80%, 20 units apart, in the bar of 21 high. #13 is in group #8, the others in #14, both at 8, 6. The zoom slider #16 is upright and does not fit: switched off. Ours lies down between - and + (`MapExtras.cs`, `MapZoomBar`): it reads `AtkComponentSlider.Value` and sets it with `SetValue(value, true)`, which zooms as the game's own slider does.
- Icons: `AreaMap.MarkerMemory[i].NodeContainer` (its piece is at +0x70, not in ClientStructs) goes with `ExtendArrayType.AreaMapSubZones` entry i (`MapMarkerBase`, has the icon).
- No empty space (the owner agreed to the hook, 2026-12-18): `MapWindow.OnLimit`, a HOOK on `Atk2DAreaMap.ClampPosition`. The game only keeps the map's MIDDLE in the window (`MapOffsetX/Y` within 1024). Ours limits the offset first, only for `AddonAreaMap.AreaMap`, then calls the original; the icons are placed right after it. With the visible area from L to R and M the middle (`AreaMap.Width`, which is HALF the window): offset between (M - L)/zoom - 1024 and 1024 - (R - M)/zoom, the middle if the map is smaller.
- Aetherytes in front: `MapAetherytes`, our own copies of those icons right above the map (#53), cut off at its edge by ourselves. NOT by `AtkResNode.Priority`: the map's icons are made with `DuplicateComponentNode`, and another order of such copies crashes the game (CopiedLines). Which icons: `MapMarker` with DataType 3 (aetheryte) and 4 (aethernet). They are also above the player's arrow.
