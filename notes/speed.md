# Speed, and what is left before a first release

## Speed test (2026-12-18, works in game)
- `SpeedTest.cs`, Inspector > "Speed test" or `/nyp speed`: 3 seconds wait, 10 seconds measuring. Per part of our code: ms per frame, slowest frame, memory used up, calls per frame. Also FPS, slow frames and memory cleanups of the whole game. Only measures. The result also goes to the log.
- A part is measured by `using var measured = SpeedTest.Of("Class.Method");` as the first line of the method. Every new per-frame method gets one. Parts inside parts count for themselves only.
- Not in it: the game drawing our pieces, and what Dalamud and KamiToolKit do around our code. For those, compare the FPS with the plugin on and off.
- `BagSpeedTest.cs` (notes/bags.md) stays for the bags: it also switches parts off to compare.

## Results
- Before any change (owner, 2026-12-18): plugin off 144 to 146 FPS (6.9 ms). On, standing still: 110 FPS (9.12 ms), of which our code 2.09 ms: so drawing our pieces costs next to nothing, the code is what counts. City 2.75 ms, fight 3.22 ms. Memory 614 to 833 KB per frame, 4 to 6 cleanups per second (those include the game and other plugins).
- Most expensive, standing still: GameFramesHider 0.55, HotbarReskin.OnUpdate 0.32, HotbarCooldowns 0.19 + 0.16, HotbarLayout 0.16, NativeHighlight 0.12.
- Round 1 (2026-12-18, works in game), the same writes at the same moments, only less work for them:
  - `GameFramesHider`: what ours replace is worked out once per frame (the player castbar always); windows off screen for a second are skipped. Their pieces stay hidden, and are handled again in PostUpdate or PreDraw when the window shows.
  - `HotbarCooldowns` and `CostHider`: hidden hotbars are skipped; remembered pieces are kept per hotbar or no longer copied every time.
  - `HotbarSlots.ButtonNodes`: all 12 buttons in one go through the list. `HotbarLayout` looks for texts and for pieces to put back only on hotbars where it changed some (`textsMoved`, `placed`).
  - `RuleEngine`: job name, split names and gauge functions are remembered.
- Round 1 measured (owner, 2026-12-18, all still works): standing still 2.09 to about 1.67 ms, duty 3.22 to 2.64, memory 614 to about 102 KB per frame.
- Round 2 (2026-12-18, measured standing still through the log: 1.58 to 1.38 ms, NOT yet checked by eye):
  - `SlotSet.cs`: the buttons of a hotbar and the pieces inside them, looked up once per frame and shared by `HotbarReskin`, `HotbarCooldowns` and `CostHider`. Never kept for a next frame, and dropped in PreFinalize. Only the place in the list is remembered, and checked against the node ID.
  - `GameFramesHider.KeepHidden`: while nothing has to be put back, only pieces the game wrote to are touched; everything is gone through once a second, or when what must be hidden changes.
- Checked with a counter: slots are NOT redone every frame standing still (less than 1 of 152 per frame), so the open question in notes/bags.md is closed. The time goes into looking at 152 slots every frame. Empty buttons have icon number 0xFFFFFFFF.
- The FPS of two tests at other moments cannot be compared (104 to 110 with less of our code running): compare "Our code", or plugin on and off right after each other.
- Claude can measure without the owner: start the test by itself some frames after loading (temporary line in `SpeedTest.OnUpdate`), build, and read the report in `dalamud.log`.
- Looking up a window by name costs under 1 microsecond: not worth remembering (and a remembered address can be freed memory).
- Lists and sets used every frame are fields that are cleared, not made again: memory cleanups make every plugin stop for a moment.

## Seen in the owner's logs (2026-12-18)
- Freezes at loading, cause found (2026-12-18, measured through the log): .NET translates every method to machine code the first time it runs, and nearly all our parts run for the first time in the same few frames once KamiToolKit is ready. Dalamud's HITCH warnings only show parts above 50 ms, the sum was several frames of 60 to about 450 ms.
  - `WarmUp.cs`, first thing in the `Plugin` constructor: translates all our methods and KamiToolKit's beforehand (about 2.5 s on 4 threads, off the main thread; the game ran on, slowest frame 20 ms). Nothing is run. So our look comes about 2 seconds later at loading and after a build.
  - `RuleEngine`: all action and status names in one list, made in the constructor (was: the whole list per name, in one frame). `FontPictures`: reads its fonts and draws one text in its constructor.
  - After: one frame of about 150 ms at loading (all pieces being made), then a few around 30.
- Logging in: no long frames any more (owner's log, 2026-12-18).
- Texts seemed to grow when Character, the bags or Character Configuration opened for the first time (owner, 2026-12-18): the game's text showed until ours was drawn, 3 or 4 per frame, and ours has a thicker outline. Now (NOT yet verified in game) new texts there are limited by time (`OwnTexts.NewFrame(count, milliseconds)`, 10 ms per frame; one text takes 0.5 to 0.9 ms), and while one waits (`OwnText.IsWaiting`, at most 30 frames) the game's stays hidden too.
- "attaching to AddonNamePlate is not supported" is a warning of KamiToolKit, one per piece put on a nameplate (2351 in two logs, in bursts, not every frame). Harmless so far.
- `BufferAllocationException` while making hooks (13:00 to 13:32, gone after a game restart at 13:34): no memory left for new hooks. Every hook of ours can fail that way, and KamiToolKit too. Again 2026-12-18 18:37, at the 7th load since the game started, with only texts changed: all hooks and KamiToolKit failed, the game ran on. Looked at in the running game: a hook needs 64 KB within 2 GB of our own code (not of the game's program), and there was not one free place left there, though the PC had plenty of memory. Where .NET puts our code differs per load, and the game fills up the longer it runs. So NOT only from our reloads: installing or updating in the middle of a long session could hit it too (not seen yet). A game restart helps, and the plugin says so in chat (`Hooks.NoRoom`, or KamiToolKit failed; not yet seen with a real failure). Some classes try a second way of making the hook; what still works when one fails is not checked.

## Safety checks (2026-12-18)
- Hooks: each is made in a try/catch, and without it only its own feature is missing. `NativeHighlight.OnUpdate` now runs without its hook too (our own glow images do not need it).
- The game's frames are only hidden while ours run (`running`, which needs KamiToolKit): if ours fail, the game's stay.
- Start: if anything in the `Plugin` constructor fails, `StopAll` takes away what did start and the error goes on to Dalamud (which does not call Dispose then). NOT tested with a real failure.
- Stop: every part is stopped through `Clean`, so one that fails never keeps the others from putting the game back. Waits for KamiToolKit if it is still starting. `Dispose` of a new part goes there too.
- Settings that cannot be read are copied to `NYarPit.json.unreadable-<date>` before the defaults are used. NOT tested.
- The default places are for 2560x1440. On another screen `ScreenFit` fits them once, at a fresh install or when the whole "Default" profile is loaded (`FitPlacesToScreen`): hotbars, minimap, currency, chat, main menu, scenario and duty list start from the game's own places, the rest is moved to stay on the screen. Numbers checked for 1280x720, 1920x1080 and 3840x2160, NOT seen in game; frames can overlap on small screens. Changing the size of the game's window later does nothing.
- Logging out and in works (owner, same day), no errors in the logs.
- Crash of 2026-12-18 16:53, right after a plugin reload, found in the crash dump: NullReferenceException in `PitAction`'s "can this button be used" hook, called through BossMod. Dalamud's `ReloadedHook` constructor switches a new hook on and off again (`Activate`, `Disable`). Our constructor runs beside the running game: if the game calls the function in that moment, our detour has no `Original` yet. Could hit any hook at any load. Since then every hook is made through `Hooks.At` / `Hooks.Find` (main thread, the game cannot call anything in between). KamiToolKit does the same with its own.
- The crash log can leave out plugin code. The .dmp has it: `Microsoft.Diagnostics.Runtime.dll` (in the plugin Henchman's folder) and `mscordaccore.dll` (runtime folder) read it; take the byte array inside `_stackTrace` of the thread's exception. Never walk the whole stack with it: endless loop, 50 GB of memory.
- A new user gets everything off and the setup window (`notes/profiles.md`).

- Memory of the owner's three clients (2026-12-19, 19:44; the first two played since 08:55, the dev client since 19:39). Task Manager: 2.4, 2.5 and 5.8 GB. What they really asked for (private bytes): 10.0, 9.8 and 9.1 GB. So the dev version is not the bigger one: Windows moved most of the older clients' memory out of RAM (their highest was 7.6 and 6.9 GB). Compare private bytes, never Task Manager's "Memory". Our own share is NOT measured yet: compare a fresh start with our plugin off and on.
- The same two clients' logs stopped at 100 MB after about 4 hours: ReAction and WrathCombo write about 60 lines a second (not us), later errors of ours are then not in the log.
