# Releases

Own repository (owner, 2026-12-18), not Dalamud's official list: that one allows no damage meters and wants to discuss combat plugins first. People add `https://raw.githubusercontent.com/Nyarshog/NYarPit/master/repo.json` in /xlsettings > Experimental.

## Making one
1. `Version` and `Changelog` in `NYarPit.csproj`. The version is 0.69.x.y: the 69 stays forever (owner).
2. `powershell -ExecutionPolicy Bypass -File release.ps1`: builds Release (the game does not load that one), checks the download and writes `repo.json`.
3. Commit, but first upload: on GitHub a new release with the tag `v<version>` (as in `repo.json`) and `SamplePlugin\bin\x64\Release\NYarPit\latest.zip`. Push `repo.json` last, or the installer offers a download that is not there yet.
- Punchline, exactly as the owner wrote it: "This is where I keep all my stuff ! :>".
- Inspector, Lab, and the "loaded" line in chat only show in a development copy (`IsDev`).
- `AcceptsFeedback` is off: the feedback button would go to the Dalamud team.

## Still to do for the first one
- Email: the owner's address is in all commits of a public project. Wanted: GitHub's private address from now on, and the old commits rewritten (with a backup, and `HotbarSkin.png` taken out of the history at the same time). BEFORE the first release: it changes every commit, so also what a tag points to.
- Owner: look over the description (csproj) and README, screenshots (then `ImageUrls` in the csproj).
- Test: a fresh install from the link, an update, a 1920x1080 screen, a controller, another game language. The places for a smaller screen were only calculated.
- License: AGPL-3.0, the same as KamiToolKit. Fonts: Overpass (OFL), Roboto Condensed (Apache 2.0), both texts are in the download. Expressway never.
