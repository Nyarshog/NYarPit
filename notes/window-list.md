# Windows one by one: what is in each, what was left the game's

Split off from `windows.md` on 2026-12-20. How windows work in general is there. Search this file for the window's name.

## Character window (2026-12-17, places and items checked by log in game, works in game and committed by the owner)
- `CharacterSkin.cs`, settings `ReskinWindows.Character` (`CharacterLook`), Reskin > Windows > "Character window". Soul crystal top left, facewear top right, main hand first in the left column, rows 54 apart so six slots with their bars are as high as the preview.
- Slots = #49 to #62 in holder #48 (#61 soul crystal, #62 facewear, #53 legs, #54 hands), empty pictures #34 to #47, marks #20 to #32. Places are written in PreUpdate; what was there before is remembered and put back when off and in Dispose.
- Simple Tweaks' "Adjust Equipment Positions" (`UiAdjustments@GearPositions`, on at the owner's) moves the soul crystal to the top right, once and not every frame: no fight with ours.
- Condition = `InventoryItem.Condition` / 300 in percent, can be over 100. The game's own bars (#2 to #4 in each slot's group) are hidden by `Alpha_2`.
- The gray square behind the job icon = NineGrid #68, hidden with the icon (`JobIconRow.Square`).
- Pictures of empty slots (2026-12-19, work in game, owner): holder #33 is BEHIND the slots' holder #48, so our slot background covers them, and they are dark. `CharacterSkin.UpdateEmpties` draws them light (`EmptyShade`) in front, only where no icon is shown, and only while our slots are on.
- Looking at other players (`CharacterInspect`) is not changed.

- Character window > "Our border around the preview" (`CharacterLook.PreviewBorder`, `CharacterSkin.UpdatePreview`): our border right around the picture (#4 in Preview #72, 192x320), instead of the frame #3. Width and color = those of windows.
- Background behind the previewed character: cannot be changed with a piece of ours. `Character.uld` has no background piece there; #4 shows the picture the game draws of the 3D character, and the owner's test (another window background: nothing changed behind the character) shows that picture is solid. Only a change in how the game draws that 3D scene could do it: a new kind of write, not researched, discuss first.

## Company windows (2026-12-18, from the owner's recordings)
- Added to `ButtonSkin.Names`: `FreeCompanyChest`, `Bank` (Gil Transfer), `FreeCompanyExchange` (company actions), `FreeCompanyCreditShop`, `GrandCompanyExchange`, `GrandCompanySupplyList`, `SelectString` (the choice menu of NPCs; its question is drawn by `TooltipSkin`, like Yes/No). All parts were of known kinds.
- Company chest: its 50 slots have the same parts as a bag slot, so `BagWindows.CompanyChest` gives them the look of the bags (only the slots, like `Equipment`). The gil button (#18) has a background 24 high instead of 28: `AddMoneyButton`.
- `SignsWritten`: in the chest, `Bank` and the supply list the game's signs for gil and HQ become "gil" and "HQ". Other windows keep the game's text there: less room.
- Supply list: class icon #4 of each line in list #23 = the window's values from 65 on. ASSUMED that #4 shows that number (62008 to 62015 fit the eight crafters, and no other icon numbers are in the values).
- Left the game's: the crystal page of the chest (frames, icons, amounts), the large arrow of the gil window, the permission signs, company crest, rank and seal icons, the mission check marks.
- Owner's first look at the company chest (2026-12-18): window, tabs and slots work. Fixed after: amounts on the items in our font (`CollectSlotTexts`, font of the bags), the crystals' amounts too; texts with the game's `Glare` flag ("10/50", gil) get a black outline instead of the orange glow in ALL windows, like in the bags; boxed digits of the tabs (U+E090 = 1) become "1" to "9" where `SignsWritten` applies.
- Same day: `LookingForGroupDetail` (a group in the Party Finder), `SelectIconString` (NPC menu with icons), `FreeCompanyTopics` (first page of the Free Company). Description and comment of a group are drawn by `TooltipSkin` (several lines, colors).
  - Left the game's: the leader's name when it has a world sign in it, the language signs, the panel behind the conditions.
- Role squares of the Party Finder (2026-12-18, works in game, committed by the owner): `RoleSquares.cs`, switch `ReskinIcons.Roles` (Reskin > Icons > "Party Finder roles", on at first, since renamed "Roles"). Before, the owner's Job 1 look (a sign in role color) lay on the game's square of the same color, so the role could not be seen.
  - Group window: taken place = job as a light sign on its role color (ranged yellow, caster purple, like our frames), whatever style Job 1 has; Job 1 off = the game's icon on our square. Open place = the role's sign, lifted from `LFG_hr1.tex` (looked at outside the game), several roles = color bands. The check marks stay the game's.
  - Parts of a place: #9 square, #8 role sign, #6 job, #4 frame, #3/#2 check marks. Places #44 to #51, each next party 11 further; jobs = the window's values from 96 on (they fit the roles in the recording). Alliances are ASSUMED.
  - List: eight squares per line (#8 to #15 in a line, square #5, 16x20 in `LFG2.tex`), only flat colors.
  - Which role: by the picture's place in its file (`BandsOf`, `SmallBandsOf`). Unknown ones (crafters, gatherers) keep the game's.
  - The windows to choose a role and to recruit (`LFGSelectRole.uld`, `LFGCondition.uld`) use the same file, not recorded yet.
  - Owner's first look (2026-12-18): works. Some taken places show only a role (the game does that, why is not known), still with the game's gold frame #4: the frame is now hidden there too. Their job comes from `AgentLookingForGroup.LastViewedListing.Jobs`, only when every job the window does show is the same there (order not verified) and it fits the place's role; otherwise our role sign stays. The numbers go to the log ("RoleSquares: jobs of the group").

## Social windows (2026-12-18, from the owner's recordings)
- `ButtonSkin.Names`: `Social` with its pages `PartyMemberList`, `FriendList`, `SocialList` (Player Search), and `ContactList` (recent party members), `BlackList`, `MuteList`, `NgWordFilterList`, `CrossWorldLinkshell`, `CircleFinder` (fellowships). Their longer texts are drawn by `TooltipSkin`.
- New kinds of parts: linkshells in their list (radio button 38 high with backgrounds 22 high) get line highlights, no tab; the sort menu's round head (3 pictures, (28,0) or (56,0) of `CircleButtons`); the golden globe in title bars (64x28) gets our plate, the globe stays the game's. The lines of `ContactList` and `CircleFinder` have 4 or 5 backgrounds (`deepLines`): only the first two are highlights.
- Job icons: `ContactList` done (the window's values, from 4 on, six per line, all 50 fit the recording). `FriendList`, `SocialList`, `PartyMemberList`, `LinkShell`: the game's number lists (`NumberArrayType`), twelve numbers per line, the second = level, the third = icon (logged for all lines of the player search and for a party of one; the rest ASSUMED). `FindPeople` only shows ours where that level is the one written in the line. Trap: unused lines also have index 0 and count as visible.
- Left the game's: language signs (J E D F), online status and group signs, activity icons, the small arrows (36x20, 36x26), the party bonus signs, the round 36x36 buttons of `CircleFinder`, the square button of the party page.
- Added the same day: `LinkShell`, `PcSearchDetail` (search conditions), `CircleList` (your fellowships), `InputString` (type a name), `WebGuidance` (Community Finder). In the search conditions the status, company and language boxes (36x36), the job square and the round choices of the location stay the game's.
- Recorded, not done: `Talk` (what NPCs say).
- Party bonus, works in game (owner, 2026-12-18, in a duty with NPCs): the texts never change color, the game brightens the roles at the bottom that are there. Those (#18 to #22) are drawn by `RoleSquares.FindBonus` with our role colors (ranged yellow, caster purple); their names get 36 more room (`ToRight`). Fist, arrow and lightning come from `LFGSelectRole_hr1.tex`, shield and cross from `LFG_hr1.tex`.
- Party bonus texts (#14, #16, #17): black outline instead of the blue and orange glow (`SetGlow`). Those colors are the fixed ones of the layout file (UIColor 36 and 65), also at +0%. The owner remembers colors that change with the party: if the glow ever becomes another color, the letters take it, and the log says "party bonus text ... has another glow now". Changes of the letters' own color, and the dimmed names of roles that are missing (alpha 76), are followed as everywhere.
- Trap (2026-12-18): after changing a file with a search and replace script, look at the whole `git diff`: one pattern had cut out the normal tabs of every window.

## Everyday windows (2026-12-18, from the owner's recordings, work in game, owner 2026-12-19)
- `ButtonSkin.Names`: `ContentsFinderMenu` (the Duty Menu, only inside a duty), `Teleport`, `Emote`, `Marker` (signs), `FieldMarker` (waymarks), `CountDownSettingDialog`, `Materialize`, `PurifyItemSelector` (aetherial reduction), `ContentsInfo` (timers), `Currency`, `RaidFinder`, `Buddy` with `BuddyAction`, `BuddySkill`, `BuddyAppearance`.
- Tabs that are a picture: Teleport (`Teleport_hr1.tex`, 23 pictures) and Emotes (`EmoteCategory_hr1.tex`, 5) have the picture #6 in a group #5; Currency is like the Journal (15 pictures instead of 13); the Raid Finder like the Duty Finder, with nine icons (`RaidIcons`, from its layout file).
- Currency numbers its lines 170000 to 240000 without a list around them: `manyGroups`, only for parts.
- Raid Finder: your own class icon = image #34, value 6. Its scrolling explanation stays the game's: `TooltipSkin` draws in front of everything and would not cut it off.
- Left the game's: the art of the waymarks window, its presets and arrows, the chocobo's bars.
- Recorded, not done, they have a look of their own: `Dawn` and `DawnStory` (Trust, Duty Support), `ContentsFinderConfirm` (duty ready), `CFMenuJournalDetail` (the Duty Menu's details page).
- After the owner's first look (2026-12-18, second version works, owner 2026-12-19):
  - Trap: `CornerPieces` attached to a piece that is a part (component) go INSIDE it: 2 pixels off and behind our picture (tabs of the Duty Finder and Currency). Now attached to our own plate.
  - `RaidFinder` is the High-end Duty tab of the Duty Finder, a window of its own with the same numbers: `AdjustDutyFinder` is for both. The check boxes in its lines have their Collision as #4.
  - Emotes: the lines have a 44x44 frame around the icon (#3), no highlight. Any background higher than its line and less than half as wide is skipped.
  - Amounts to type in have a white outline on white letters in the layout file (Emboss): an outline in the color of the letters becomes black.
- Square icons (2026-12-18, asked by the owner, work in game, owner 2026-12-19):
  - `Marker`, `FieldMarker`, `BuddyAction` go through `HotbarReskin` with the look of the bag slots (`BagWindows.IsIconWindow`; off when the bags' look is off, or the window is in `Skip`). In the two lists the icon's part is #3 of a line and the slot picture #4, 2 lower than usual. The chocobo's greens (#7, #22) have the numbers of a bag slot.
  - `BuddySkill` and `BuddyAppearance`: their buttons have no icon part, so no icon number to draw it again without its edge: kind `Icon` in `ButtonSkin` puts our plate behind it and hides the game's frame. The frame of a skill not learned yet (360, 0) is also what makes it dark: `UpdateShade` does that now (half black, estimated from the picture).
  - Crash (2026-12-18, owner opened the third Companion page): stack overflow in `AtkUldManager.GetNodeCount`, the pieces were linked in a circle. In `BuddyAppearance.uld` the group #8 has its own child #9 as neighbour (`NextSiblingNode`), and KamiToolKit's `BeforeTarget` links to whatever is there. Never use `BeforeTarget` on a group; `ButtonSkin.FindBehind` looks for the real neighbour and then uses `AfterTarget`. Links of a layout file: PrevSiblingId there = `NextSiblingNode` in memory.

## Collection windows (2026-12-19, from the owner's recordings)
- `ButtonSkin.Names`: `MountNoteBook`, `MinionNoteBook`, `OrnamentNoteBook` (fashion accessories), `FishGuide2`, `FishingNote` (fishing log), `BannerList` (portraits), `MiragePrismMiragePlate` (glamour plates), `MiragePrismMiragePlateConfirm`, `BuddyEquipList` (choose the chocobo's gear). Layout files with another name: `FishGuide.uld`, `FishingNoteBook.uld`, `MiragePrismPlate.uld`.
- Mounts, minions, accessories: their icons are drag and drop slots, so they go through `HotbarReskin` with the bags' look (`BagWindows.IsIconWindow`), numbers in `IdsOf`.
- Fish and glamour plates: buttons with an icon, kind `Icon`, numbers in `ButtonSkin.IconButtons`. The Fish Guide has a hundred: at most ten new ones per frame (`NewIconsPerFrame`).
- New kinds: `Page` (page numbers, star and "all" of a guide: image (0,32) 26x24 of `MinionNoteBook` is the chosen one's plate), `Picked` (the glow 72x72 around the chosen icon: our brackets; #27, in the Fish Guide #20).
- Signs from other sheets than `CircleButtons`: `SheetOf` (page arrows, the buttons that change the view).
- Portraits: class icon #4 of a line = the window's values, found by the gear set number written in the line (`FindGearSets`).
- Longer texts of the three guides, the Fish Guide and the dye question are drawn by `TooltipSkin`.
- Left the game's: icons in the lists of search results (34x36), the "!" in the Mount Guide, the map of the fishing log, the on/off switch (50x26) of the glamour plates, pictures of mounts and minions.
- Recorded, not done, they have art of their own all over: `Achievement`, `Orchestrion`, `AOZNotebook` (blue magic), `BannerParty`.
- After the owner's first look (2026-12-19; the rest of the group is committed):
  - Page numbers: the game's number is centered on 10 of 26 wide, its plate is at 2 to 24. `Page` texts get `Align` center and 6 more room; the plates of the star and "all" go by the middle of their sign.
  - Glamour plates: the window part has 9 pieces (#7 art, #6 line, #5 X with round plate #3, #3 title, #4 subtitle). `WindowSkin.FindPlates`, only for this window name: other windows with art could have the same nine pieces. Its title is dark: our copy in the game's font with the colors of a normal title (UIColor 2 and 7). `ButtonSkin.darkWindow`: dark texts become light, and the preview gets a border (`Preview`).
  - List headings (`ListItemB`: gray bar 28 high with a round arrow, #2 arrow, #4 or #5 bar): kind `Heading`, look and arrow of our main scenario window (`ReskinScenario`). Same parts in the layout files of the Journal, the gathering, crafting and fishing logs and the Duty Finder, so they all change. `AOZNotebook` and `DawnStory` have them too, not reskinned yet. The headings of the portraits (32 high, small triangle) are another kind.
  - Fishing log: `FishingSkin.cs`, no settings of its own (follows "Frame" and "Close" of the windows). Its right half #15 has the same sizes as the Aethernet window's: frame #17, map #38 (`AddonFishingNote.Atk2DAreaMap`), behind it #39, X #16, X of the lists #3. Also 8 lower in height (`TownZoom.ChangeHeight`, now for any `Atk2DAreaMap`), and the fish below the map (#22) go 8 up. The game counts with the frame's size here, not the map piece's (`Height` 322 = half of 644, drawn map 508x644; the Aethernet's uses its own 488x624), so `TownZoom.ChangeHeight` adds and takes away instead of setting. If the numbers do not fit, the log says "the map keeps its height". `MovedPieces` = places of pieces we moved, shared with `TownSkin`. No zoom or edge limit here.

## Settings and help windows (2026-12-19, committed by the owner)
- Windows with artwork of their own are left apart (owner, 2026-12-19): `Achievement`, `Orchestrion`, `AOZNotebook`, `BannerParty`, and `WebLauncher` (Official Sites: a picture in the frame, buttons that are pictures). They only get our X, where it fits.
- New names in `ButtonSkin.Names`: `SystemMenu`, `ConfigSystem`, `ConfigKeybind`, `ConfigShareMain`, `SupportDesk`, `HowToList` (Active Help), `LicenseViewer`, `PlayGuide`. What opens from them (new reports, opened answers, upload and download of settings) was never recorded.
- Frames: three more plain ones in `WindowSkin.FindSmall`, each only for its window. `ConfigShareMain`: X is #6, not #7. `PlayGuide`: the golden frame of the window in use is outside the window part (#14).
- `ConfigKeybind`: every line has a bright box #8 behind two buttons #6 and #5, kind `Key`. The letters are dark (UIColor 55), so box and letters only change together; a key written with a sign of the game keeps its line as it is. Arrow letters are only in Overpass: `AnyFont` = the game's font in our color. Glows #4 and #2 = our brackets; which one means "waiting for a key" was not seen.
- `ConfigSystem`: the pages are DragDrop parts with an icon (kind `Square`, plate in front of the slot #3, behind the icon), the chosen one has the glow #5 (`AddPicked`). Question marks (Base with 112, 84 of `CircleButtons`) = `Round`. One of the two small arrows is mirrored with ScaleX -1.
- Sliders (kinds `Track` and `Knob`), now in all windows of `Names`, so in Character Configuration too. Colored up to the knob's place. The game's colored part (#4) is as long as the value, so the length of the bar is that of #5's background (owner's screenshots, 2026-12-19: with #4's, the empty part was missing and low values kept the game's slider).
- Bright headings with dark letters (`Journal_Separator`, NineGrid 24 high): kind `Section`, only in `SupportDesk` and `HowToList` (`brightBars`). The same picture is in the layout files of the Journal, Duty Finder, gathering, crafting, Emote and Currency windows: not done there.
- Page arrows (36x26, kind `Turn`): one triangle to the left in three sheets, so the Crafting Log, Party Finder and fellowships change too.
- `SystemMenu`: lines of plugins begin with a letter in a box (E071 to E08A) in a color; ours drops the letter and keeps the color.

## Actions and challenges (2026-12-19, works in game, committed by the owner)
- New names in `ButtonSkin.Names`: `ActionMenu` (Actions & Traits), `ContentsNote` (Challenge Log), `FateProgress` (Shared FATE), `AetherCurrent`, `RecommendList`, `MountSpeed`, `McGuffin` (Collection). Layout files with another name: `ContentsNoteBook.uld`, `FlyingPermission.uld` (aether currents). The frames were ours already.
- Left apart: `QuestRedo` (New Game+), full screen with artwork and no window frame.
- Kind `Plate`: flat backgrounds, found by their picture (`IsPlate`): name of a challenge, headings and actions on the PvP pages. Kind `Rim`: only our border, in FRONT of the game's icon, instead of the frame (#6 of 21 pictures, traits #4 of 23). So no `BeforeTarget`.
- Action icons, second version: the frame is in a group 2 further left than the icon, so the border goes by the icon's own place (`IconIn`). In front of the game's icon is our copy without round corners (`HotbarReskin.PutIcon`, zoom of the bags).
- Pictures of areas (336x112) stay; the glass in front of them (344x120, `IsZoneFrame`) is replaced by our border (kind `Preview`, at most 3 wide in a list: 8 between two).
- Texts of several lines inside lists ("Soul Gauge" / "Lv. 50"): `UpdateLines`, only in windows with `manyLines`. Each line is a text of its own; what is too long goes on in the next one, and if it does not fit the game's text stays.
- Tabs: Mount Speed has Teleport's pictures (same places in the sheet), Actions its own (`MainCommandCategory_Icon`). Page numbers of the two area windows: image `RadioButtonC` (0,0) 24x24, text centered on its 26.
- The PvP actions number their lines up to 600000 in no list (`manyGroups`). These pages, the class tabs there and the line of extra icons (#65) were hidden in the recording: made from the layout file only. The icon numbers of those class tabs are not known, they stay the game's. Your own class icon = #5, value 9.
- Left the game's: progress bars and reward icons of the challenges, stars and diamonds of the areas, the pin (20x24) of the recommendations.

## Housing, dyeing, Gold Saucer, PvP (2026-12-19, committed, the recorded ones are fine, owner)
- New names in `ButtonSkin.Names`: `HousingMenu`, `HousingGoods`, `HousingGoodsStain` (the same window, for dyeing furniture), `HousingEditExterior`, `HousingEditInterior`, `ColorantColoring` (Item Dyeing), `GoldSaucerInfo`, `PvpProfile`, `CharaCardEditMenu`. Their pages are in `PageOf`.
- Never recorded, names from the program file only: `HousingEditInterior`, all `GSInfo...` pages but `GSInfoGeneral`, all `PvpProfile...` pages but `PvpProfileQuickChat`.
- Left apart, artwork of their own: `CharaCard` (adventurer plate), `HousingLayout` (the blue bar at the bottom while placing furniture).
- `PvpProfile`: frame of 12 pieces, with a line (#8) but without the gradation: `WindowSkin.Find`, only for this name. Own class icon #5 = value 1. Its pages get the rules of `ActionMenu` (`plates`, `framedIcons`, `manyLines`).
- Furniture tabs: `HousingGoods.tex`, eight pictures of 36x36. A Free Company's rights have the same numbers: which sheet goes by the window.
- Fixtures: the dark pictures #16 to #19 and #33 to #36 lie behind the slots. Kind `Shape` draws them light (`PictureTabs.DrawShape`, shared with the empty slots of the Character window), and the slots get only a border (`Rim`).
- Dye window: icon parts with 27 frames have the icon as #12 and the frame as #10. Left the game's: the dye colors, the eight pots, the buttons with 36x36 pictures, the backgrounds behind the groups.
- Left the game's: the magnifier of the furniture search, bars of PvP ranks, cards.

## Duty Ready, bright headings, interior style (2026-12-19, verified in game by the owner)
- `DutyReadySkin.cs`, window `ContentsFinderConfirm`: no window part, but paper #66 in a golden frame of ornaments (#20 to #35). Follows the switches of the window frames. Title strip = down to the line #50, with the duty's name. The sign of the duty (#13, icon number = value 2) is drawn again without its round frame, in our border; ring #14 hidden. The X (#19) stays in its place. Own class icon #57 = value 24 (one recording only). Writes only `Alpha_2`.
- Its letters are dark, made for paper: `ButtonSkin.darkWindow` makes them light. So with the game's font, or labels off, the whole window stays the game's. New in `ButtonSkin`: `UpdateCopy`, a dark text our fonts cannot show is copied in the game's font, light (also for the glamour plates).
- Left the game's: the small row of party settings below the window (#2), the class pictures of "Your class has changed" (#40, #43). Never seen: the window while waiting for the others, and its warnings.
- Bright headings (`Journal_Separator`) dark like in the Support Desk (owner, 2026-12-19): `brightBars` also for `Journal` (there it is an Image, not a NineGrid), `ContentsFinder`, `RaidFinder`, `GatheringNote`, `RecipeNote`, `Emote`, `Currency`, `Teleport`. The fishing log has none.
- `HousingInteriorPattern` (Interior Design, a normal frame): in `ButtonSkin.Names` and `TooltipSkin.Windows`.
- The collector skipped every window in `ButtonSkin.Names`, so the pages made from layout files alone were never written down: `WindowCollector.NeverSeen` now lets those through, once each.

## Height of the details page (2026-12-19, works in game)
- `DutyDetailFit.cs`, window `JournalDetail` (beside the Duty Finder AND the Journal; `CFMenuJournalDetail` is the same layout with the same numbers, but from the Duty Menu inside a duty). Parchment #54 in a frame #11 of loose pieces, text area #40. Top and bottom are made those of the window beside it.
- First code that writes `Y` and `Height` of game pieces (owner agreed): remembered, put back, all pieces or none. The scroll bar keeps its length.
- Measured: the gold starts 6 below the parchment piece's top and ends 16 above its end (`PageTop`, `PageBottom`; our windows' border included). The dark picture over duties you cannot enter (#36 in #32) must grow too. The parchment and gold stay the game's: the text on it (JournalCanvas) is dark and must not be touched.
- The recorder now writes in which piece each piece is ("in #40").

- The gold frame and parchment stay (owner, 2026-12-19: "no touch if artwork"), also for `CFMenuJournalDetail`. While closing, the last size is kept for a second (`KeepMs`): the Duty Finder closes first, and the page was seen jumping back.

## Settings row inside the Duty Finder (2026-12-19, verified in game by the owner)
- `DutyFinderBar.cs`, `ContentsFinder` and `RaidFinder`, switch `WindowLook.DutyBarInside` (shown in Reskin > Misc. since 2026-12-19, like the Teleport row: the Windows tab is only for the general look). Our own 8 signs and 4 languages between job (#30) and tabs. Everything directly in the window from Y 124 on goes 34 down; root, window part and its large pieces get 34 taller. `DutyDetailFit` then follows by itself.
- The game's golden bar #4 above the window (owner, 2026-12-19): gold #21, signs #6 and languages #15 go far off the screen by their Y, the cog #5 moves into the title, left of the cross. If #6 is hidden, SimpleTweaks ("Improved Duty Finder Settings") uses the bar and it stays as it is. #75 (Collision, #64 in `RaidFinder`) around the bar shrinks to the 6 that lie over the window.
- Reading: `ContentsFinder.Instance()` (ClientStructs) and the game options `ContentsFinderUseLangType..` and `ContentsFinderSupplyEnable` (join in progress). Changing: the game's own function, found by its first bytes, only on a click, never while registered. It takes 27 bytes: 12 new, 12 old (for the chat lines), changed. Not found after a patch: no row, the game's layout stays, an error in the log.
- "Obtaining data..." is the game's own text (#54 in `ContentsFinder`): the wait is the same without the reskin (owner, 2026-12-19).

## Duty Finder Settings: `ContentsFinderSetting` (2026-12-19, works in game, owner)
- In `ButtonSkin.Names` and `TooltipSkin.Windows`. The seven rows are buttons with three backgrounds (#8 to #10, 32 high) in a group: `Kind.Button`; icon, name and on/off sign stay in front. Languages: new `Kind.Toggle` (also in `PcSearchDetail`, the same boxes there), the game's letter stays.
- The description (#4 in #26) can scroll: then the game's text stays (`TooltipSkin.IsScrolling`), ours would not be cut off. The soft frame #11 around Unrestricted Party and Level Sync stays the game's.

## Strategy boards: `TofuList` (2026-12-19, seen and approved by the owner)
- List on the left: a window part of 15 pieces, with a large faint picture; `WindowSkin.Find` has a case for `TofuSkin.Windows` only, the X is #6. Preview on the right (group #7): `TofuSkin.cs`, frame #20 and #19, X #16, title strip 40 high. Buttons, lines and texts: `ButtonSkin`, but not the board #18 (what people drew).
- Its letters are gold and gray, for a light frame: `darkWindow`, and the title is written again (`Parts.DarkTitle`, like the glamour plates). Lines inside a folder have a fourth background, the branch (#3).
- Square buttons (`Kind.Tool`, `PictureTabs.DrawTool`) and the signs of folders and pages: `TofuButtons_hr1.tex` (`ButtonSkin.BoardSigns`). `JobSigns` made the buttons' fine lines and the folder's plus ugly: the sign is lifted by its warm color instead (red 25 above blue, the button is gray).
- The layout files have other names than the windows: `TofuBoardList.uld`, `TofuBoardEdit.uld`, `TofuBoardEditObjectLayer.uld`, `TofuBoardEditObjectEdit.uld`, `TofuObjectList.uld`, `TofuPresetList.uld`, `TofuBoardSaveConfirm.uld`, `TofuCodeImport.uld`, `TofuCodeExport.uld`, `TofuBoardPreview.uld`.
- The editor is several windows: `TofuEdit` (no pieces of its own), `_TofuEditObjectCanvas`, `_TofuEditObjectLayer`, `_TofuEditObjectEdit`, `_TofuObjectList`. Names with "_" were never recorded; since 2026-12-19 those with "_Tofu" are.
- Canvas and layers seen and approved by the owner 2026-12-19, `TofuPreview` (a shared board) too: `_TofuEditObjectCanvas`, `_TofuEditObjectLayer` and `TofuPreview` have the same frame and go through the same code. `TofuSkin.BoardIn` = the group with the drawing (#16, #8; #18 in the list), never touched. Their round signs (28 wide, 13 or 17 pictures) are in `TofuButtons_hr1.tex`, the eye (4 pictures) in the usual sheet. Left the game's: the 20x24 sign in the title bar (also in `RecommendList`), the colored sign of the button #14 of `TofuPreview`, the chain in a layer's line.
- Also there: `_TofuObjectList` (approved by the owner 2026-12-19; "Add Object": five picture tabs, a grid of icons whose glow becomes brackets, `Kind.Lit`) and `_TofuEditObjectEdit` (settings of an object: sliders, arrows, two mirror buttons; approved by the owner). The second was never recorded; its pieces come from `TofuBoardEditObjectEdit.uld`.
- The small ones (2026-12-19, from their layout files, approved by the owner): `TofuPreset` (`TofuPresetList.uld`) and `TofuObjectLinkSetting` have a second frame around a board like the list (`TofuSkin.Side`: numbers of frames, X and title height). `TofuSaveDialog` (`TofuBoardSaveConfirm.uld`), `TofuStyleSetting`. `TofuImport` and `TofuExport` (`TofuCodeImport/Export.uld`): frame `DawnWindow`, dark already (`WindowSkin.FindSmall`); the code to copy keeps the game's letters, it scrolls.
- `TofuInputString`, `TofuGroupSetting`, `TofuConfig`: no layout file of that name, so not known which they use. They are in the lists, and get what is recognized; look at their recordings once they were opened.
- A window nobody can open: its layout can be read from the game's archive (component and widget lists of the .uld: number, parent, place, size, picture).

## Login messages (2026-12-19)
- "Connecting to the ... data center" = `TitleConnect` (one background, `WindowSkin.Find`), the queue = `SelectOk` (normal frame, texts by `TooltipSkin`). Both confirmed by the owner. `WindowCollector` also writes down windows before you are logged in (not those that start with "_", they name the characters).
- Errors of `_CharaSelectListMenu` in the log are the plugin Waitingway's.

## What people say: `Talk` (2026-12-19, works in game)
- `TalkSkin.cs`: our box instead of the ordinary bubble #13 and the name bar #12 (both in group #10, scaled 1.25). Follows the switches of the window frames; the texts are ButtonSkin's (`darkWindow`, `manyLines`), only while `TalkSkin.Shown`.
- The other bubbles (#11, #14 to #20) are artwork and stay the game's, with its letters. The log names each one when it is first seen.
- Always in the list "Windows that keep the game's look": one cannot open the settings during a conversation.

## Teleport window: row of shortcuts (2026-12-19, works in game)
- `TeleportShortcuts.cs`, switch `WindowLook.TeleportShortcuts`, built like `DutyFinderBar`: everything from Y 77 on goes 34 down, root and window part 34 taller. Our pieces at the end of the window (`AfterAllSiblings`). A click teleports, uses Return or a ticket, then closes the window.
- From the game's sheets: estates by their PlaceName (1145 Free Company, 1160 private, the same in every district), apartments by `IAetheryteEntry.IsApartment`; a shared estate (someone else's) gets no button. Return = GeneralAction 8. Tickets to one place = items with ItemAction kind 9994 (7 of them; new ones are found by themselves). The general Aetheryte Ticket is not one of them.
- House signs: `MenuSigns.House`, `CompanyHouse`, `Apartment`.
- A picture that overlaps a text goes in `SkinBoxes.Picture(..., inFront: false)`: the game reads icons late, and a picture made after the text covered it (first opening after logging in, fixed 2026-12-19).
- Number of tickets: size, position and shift in Reskin > Misc. > Teleport (`TicketText...`, `PutAmount`).
- Pictures of the expansions: cut 10 instead of 6 (`ButtonSkin`, `Teleport_hr1.tex`), so the shiny edge is gone and the meteors fill the tab. Also in the Mount speed window.

