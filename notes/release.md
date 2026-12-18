# First release

Checked 2026-12-18 with a trial build (`dotnet build SamplePlugin/NYarPit.csproj -c Release -p:Platform=x64`: the game does not load it; the download is `bin\x64\Release\NYarPit\latest.zip`).

## Where (owner has not decided yet, advice: an own repository)
- Official Dalamud list (dalamud.dev/plugin-publishing): no damage meters, combat plugins must be discussed first, nothing that gives an advantage in PvP. AI use must be disclosed in the owner's own words, and mostly AI-written code is reviewed at their discretion. So not with the Meter, and the glow rules, trackers and mouseover cast are doubtful.
- Own repository: a `repo.json` on GitHub plus the zip in a GitHub release. People add one link in /xlsettings > Experimental.

## Still to do
- Owner: where; version number; texts and pictures; did they make the mod CornerHotbarFrame themselves? `HotbarSkin.png` is cut from it and goes along in the DLL (and is on GitHub since 36a3f67). If not: draw our own. `CornerPieces` has its shape too.
- Owner: their email address is in every commit, and the GitHub project is public.
- Roboto Condensed's license text (Apache 2.0) is missing in `Fonts` (Overpass has its own). Expressway is not in the zip and was never committed.
- `csproj`: version 0.0.0.1, punchline and description only about glows. `goat.png` and the "cool log message" are from the template; the icon is not in the zip, so `repo.json` needs `IconUrl`.
- `README.md` is only "WIP". `.github/workflows/pr-build.yml` is the template's and has wrong paths.
- `DefaultSettings.json`: the owner's own glow rules (7, RPR/PLD/MCH), text, bar and trackers (RPR), action IDs in tooltips on, places of unit frames and castbars made for the owner's layout, `MiscReloadPlugins` WayneQoLBar.
- Inspector and Lab tabs: hide for others.
- License: AGPL-3.0, the same as KamiToolKit. Good.
- Not tested: a smaller screen, a controller (cross hotbars), another game language, a really failed start.
