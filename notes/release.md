# Releases

Own repository (owner, 2026-12-18), not Dalamud's official list: that one allows no damage meters and wants to discuss combat plugins first. People add `https://raw.githubusercontent.com/Nyarshog/NYarPit/master/repo.json` in /xlsettings > Experimental.

## Making one
1. `Version` and `Changelog` in `NYarPit.csproj`. The version is 0.69.x.y, the first one 0.69.0.1: the 69 stays forever (owner).
2. `powershell -ExecutionPolicy Bypass -File release.ps1`: builds Release (the game does not load that one), checks the download and writes `repo.json`.
3. Commit, but first upload: on GitHub a new release with the tag `v<version>` (as in `repo.json`) and `NYarPit\bin\x64\Release\NYarPit\latest.zip`. Push `repo.json` last, or the installer offers a download that is not there yet.
   - The zip goes in the box "Attach binaries" BELOW the description, not in the text (went wrong the first time). The link can say "Not Found" for a few minutes after that.
   - Check: the DownloadLinkInstall in `repo.json` on GitHub gives a file with the same checksum as the one built here.
- A testing version: `release.ps1 -Testing`. `repo.json` then keeps the version for everybody and gets a second one beside it (`TestingAssemblyVersion`, `TestingDalamudApiLevel`, `TestingChangelog`, `DownloadLinkTesting`). On GitHub tick "Set as a pre-release". Who gets it: /xlsettings > Experimental > "Get plugin testing builds", and right click the plugin > "Receive plugin testing versions". For everybody later, unchanged: `release.ps1 -Tested` (same download, nothing to upload; it checks the version inside), then untick "Set as a pre-release" on GitHub and push `repo.json`.
- Punchline, exactly as the owner wrote it: "This is where I keep all my stuff ! :>".
- Inspector, Lab, and the "loaded" line in chat only show in a development copy (`IsDev`).
- `AcceptsFeedback` is off: the feedback button would go to the Dalamud team.

## 0.69.0.8, built 2026-12-23, for everybody (upload and push: owner)
New: AoE Markers (Experimental), Popoto Scaler (Nonsense), minimizing the settings window. No saved setting was renamed or removed since 0.69.0.7 (checked), three are new: `AoeMarkers`, `AoeInspectorOn`, `PopotoScaler`. Before it: the development copy ran from 2026-12-20 to 23, no errors of ours in the logs that were left. Popoto Scaler on mounts: no "a rider" line in those logs, so still not verified. SHA-256 of the download: `9fa469a132b6ce0897436a0fa7abdcdfa7fbc2c2a37b3d6a1a4f376286c7178a`.

## 0.69.0.7, released 2026-12-20 as a testing version, the same day for everybody with `-Tested` (download checked: the same file)
Hooks get a signpost when there is no room (`notes/speed.md`). To see in the log of a client that ran for hours: "Hooks: no room for ..., trying again with a signpost", then "made with a signpost". An update without those lines proves nothing. First one: second client, 23 minutes after its start, all fine, there was room. Switching the plugin off and on after hours is the same test as an update. No saved setting changed. After almost 4 hours (owner, two clients): off and on, and the update from .6, fine, but there was still room. What was built after it (folders, minimizing, AoE inspector) is NOT in it: next number.

## 0.69.0.6, released 2026-12-20 (download checked: the same file)
Other game languages and our own texts in German, French and Japanese (the patch notes say: German and Japanese unchecked, French partly), title cards. No saved setting was renamed or removed since 0.69.0.5 (checked), two are new: `NamesLanguage`, `TextLanguage`.

## 0.69.0.5, released 2026-12-20 (download checked: the same file)
The new settings window (structure, wording, looks). No saved setting was renamed or removed since 0.69.0.4 (checked); `SplitSwitches` turns the two old tab switches into one per feature, once.

## 0.69.0.4, made 2026-12-19
Hotbar Rules in one list with groups, sharing by code, conditions for health, enemies and combat. No saved setting was renamed or removed since 0.69.0.3 (checked).

## 0.69.0.3, released 2026-12-19 (download checked: the same file)
Character switcher and title cards, Duty Loot, Teleport shortcuts, popups, pet hotbar, gold quest names. No saved setting was renamed or removed since 0.69.0.2 (checked).

## Testing a 1920x1080 screen (worked out 2026-12-19, not done yet)
- The game in a window of 1920x1080 on one of the owner's monitors: every pixel is one real pixel, and it is as large as a real monitor of 23.6 inch (31.5 inch at 2560x1440 has the same pixel size, Windows scaling is 100%). Never full screen at 1080p: that is stretched.
- Then Profiles > Load the Default profile with everything ticked: only then, or after a fresh install, `ScreenFit` fits the places. Load makes a backup by itself. Log line: "ScreenFit: the default places are fitted to 1920x1080"; another size there = the window is not exactly right.

## 0.69.0.2, made 2026-12-19
All windows reskinned, nameplates (aggro colors, dead enemies, minions and objects), AutoRetainer. The first update that others get: no saved setting was renamed or removed since 0.69.0.1 (checked).

## The first one: 0.69.0.1, released 2026-12-18. Still to do
- Email: done 2026-12-18. All commits have GitHub's private address and `HotbarSkin.png` is out of the history (every commit number changed). Backup with the OLD address, never upload: `D:\GitHub\NYarPit-backup-2026-12-18`. GitHub still shows old commits to who knows their number; only GitHub Support can remove those.
- Pictures for the installer: done (owner, 2026-12-20). `Data\images`, at most 5 of at most 730x380 (Dalamud refuses larger ones), listed in `ImageUrls` in the csproj.
- Install and update from the link: work (owner's other clients, 2026-12-19, 0.69.0.2).
- Test: a 1920x1080 screen, a controller, another game language. The places for a smaller screen were only calculated.
- License: AGPL-3.0, the same as KamiToolKit. Fonts: Overpass (OFL), Roboto Condensed (Apache 2.0), both texts are in the download. Expressway never.
