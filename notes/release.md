# Releases

Own repository (owner, 2026-12-18), not Dalamud's official list: that one allows no damage meters and wants to discuss combat plugins first. People add `https://raw.githubusercontent.com/Nyarshog/NYarPit/master/repo.json` in /xlsettings > Experimental.

## Making one
1. `Version` and `Changelog` in `NYarPit.csproj`. The version is 0.69.x.y, the first one 0.69.0.1: the 69 stays forever (owner).
2. `powershell -ExecutionPolicy Bypass -File release.ps1`: builds Release (the game does not load that one), checks the download and writes `repo.json`.
3. Commit, but first upload: on GitHub a new release with the tag `v<version>` (as in `repo.json`) and `SamplePlugin\bin\x64\Release\NYarPit\latest.zip`. Push `repo.json` last, or the installer offers a download that is not there yet.
- Punchline, exactly as the owner wrote it: "This is where I keep all my stuff ! :>".
- Inspector, Lab, and the "loaded" line in chat only show in a development copy (`IsDev`).
- `AcceptsFeedback` is off: the feedback button would go to the Dalamud team.

## Still to do for the first one
- Email: new commits have GitHub's private address since c5315cc. The 116 before it still have to be rewritten, BEFORE the first release (every commit changes, so also what a tag points to). Rehearsed on a copy: `git filter-branch` with `--env-filter` for the address and `--index-filter` to take `HotbarSkin.png` out; same files, dates and messages. Needs a backup and the owner's OK for the force push.
- Pictures for the installer: `Data\images`, at most 5 of at most 730x380 (Dalamud refuses larger ones), listed in `ImageUrls` in the csproj.
- Test: a fresh install from the link, an update, a 1920x1080 screen, a controller, another game language. The places for a smaller screen were only calculated.
- License: AGPL-3.0, the same as KamiToolKit. Fonts: Overpass (OFL), Roboto Condensed (Apache 2.0), both texts are in the download. Expressway never.
