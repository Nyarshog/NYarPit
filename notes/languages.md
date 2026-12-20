# Other game languages

Two parts, released separately.

## 1. The plugin works in a German, French or Japanese game (its own texts stay English)
Checked and built 2026-12-20, NOT yet tested in game. Checked with the game's own files: all four languages are on every PC, `GetExcelSheet<T>(ClientLanguage.German)` reads them.

- `GameLanguage.cs` holds everything about it.
- **Job letters**: always the English ones in settings and code (`JobLetters.Of`, `JobLetters.RowOf`), never `ClassJob.Abbreviation` of the game's language. German and French differ for most jobs (RPR = SNT = FCH), German SCH is the rogue. Japanese has the English ones. Dalamud's gauge classes have the English ones too: before this, gauges, job colors, job lists and test groups were broken there. Letters in settings and codes from 0.69.0.5 and older are turned into English ones.
- **Names in rules and trackers** are in the language they were made in: `Configuration.NamesLanguage` ("" = from before 0.69.0.6: the language the game has now). When the game starts in another language, `GameLanguage.Update` translates them, also for a profile being loaded. The settings as they were: `settings-<old language>.json` beside the profiles.
  - Not by trying names of other languages: the same word can be another action ("Improvisation" = Dancer in English, Perfect Balance in German; Sheltron / Schiltron; Medica).
  - There and back gives the same name for all job actions but Brazen and Meticulous Woodsman.
  - Profiles saved before 0.69.0.6 do not say their language: loaded in another one, their names are not found.
- **Hidden codes in texts**: German and French have places to break a word (02 16 01 03), French also hard spaces (02 1D 01 03). Dalamud's `SeString` does not know them: words ran together, or we left the text in the game's font. Use `GameLanguage.WithoutBreaks` before `SeString.Parse` of a text from the screen, and `GameLanguage.Plain` to compare names.
- **Letters**: our fonts have all German and French letters. Missing in some: ♂ ♀ ★ ♪ and Greek (`FontPictures.CanShow` only looks for Japanese and the game's own signs); English has such names too. Not changed.
- **Japanese**: such texts stay in the game's font, the settings window takes Dalamud's (`Theme.cs`). Looks like a mix of fonts, nothing is missing.
- Already fine: everything that asks the English data on purpose (`DebuffReader`, `LongestDurations`, `OverTimeStrength`, `NpcServices`, `TextJobIcons`), and questions compared with the game's own sheets (log out, service account, headings of the duty list).

Test in German (launcher setting), then back to English:
1. Log in, no errors in `/xllog`; the character switcher.
2. `/nyp`: all jobs are in the job list, in their colors; your rules and trackers are there with German names and work, also one with a job gauge.
3. Hotbars, party frames and nameplates have job colors; test mode of the party frames.
4. Duty list, windows, bags and right click menus: our font, also for long words.
5. Duty Finder: the loot window finds the duty (try one with a colon in French).
6. Back in English: the rules have their English names again.

## 2. The plugin's own texts
All texts in one list per language, English for what is missing. Claude writes the translations, a player of that language should read them: game terms as the game has them. The words to start from: glossary in `notes/settings-window.md`.
