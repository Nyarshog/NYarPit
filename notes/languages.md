# Other game languages

Planned 2026-12-19/20, nothing built yet. Two parts, released separately.

## 1. The plugin works in a German, French or Japanese game (its own texts stay English)
From a first quick search of the code, not a full check:
- Already use the game's English data, whatever the language: `DebuffReader`, `LongestDurations`, `OverTimeStrength`, `NpcServices`, `TextJobIcons`, job letters in `LootWindow`.
- Shared codes translate names when pasting (`EachName`, `notes/auras-trackers.md`).
- Still English: the job letters in `RoleOrder` (`ClassJob.Abbreviation` differs per language).
- To check: every place that compares a name or reads a text from the screen; rules and trackers find actions and statuses by name, so what happens to saved ones when the language changes; `LootData` (has its own case for English).
- Japanese: Overpass has no Japanese letters. The settings window takes Dalamud's font there (`Theme.cs`); texts we draw in the game still have to be checked.
- Test: the owner starts the dev client in another language (launcher setting) with a short list of what to look at.

## 2. The plugin's own texts
All texts in one list per language, English for what is missing. Claude writes the translations, a player of that language should read them: game terms as the game has them. The words to start from: glossary in `notes/settings-window.md`.
