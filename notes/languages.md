# Other game languages

Two parts, released separately.

## 1. The plugin works in a German, French or Japanese game (its own texts stay English)
Built 2026-12-20, tested by the owner the same day: fine. Checked with the game's own files: all four languages are on every PC, `GetExcelSheet<T>(ClientLanguage.German)` reads them.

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
**Built 2026-12-20, languages switch fine in game (owner): the system, and all texts of the settings window and outside of it (1327 per language). The owner looked at the pages: nothing cut off or overlapping, French reads well (the owner speaks it). German and Japanese: no player of those languages has read them. The texts outside the window were seen in French (owner, 2026-12-20): fine, after the title of the progress box was added.**

- `Lang.cs`; the translations are in `NYarPit\Languages\German.json`, `French.json`, `Japanese.json` ("English text": "translation", built into the DLL). The English text in the code is the key: change it there, and change it in all three files too.
- Language: System > Language (`Configuration.TextLanguage`, "" = that of the game). Works at once, not part of profiles.
- In code: `Lang.Of("...")` for a text, `Lang.With($"... {x} ...")` for one with names or numbers (key: `... {0} ...`), `Lang.Label("...")` for what ImGui knows by its text (keeps the English one as its id), `Lang.List` for a list of choices, `Lang.Choices` for one with \0.
- The shared helpers translate by themselves: `Checkbox`, `SliderInt`, `Color`, `Choice`, `Dropdown`, `ElementFold`, `SwitchLine`, `PixelField`, `AddButton`, `RemoveButton`, `Tip` and all of `Theme`. Give them the plain English text. Only a text with {x} in it needs `Lang.With` around it.
- After every change of texts: `dotnet run --project tools/CheckTexts -- NYarPit`.
- Tooltips of the minimap button, the loot buttons and the plate popup, the loot data and the help of the commands keep the language the plugin started with: another choice shows there after a reload of the plugin.
- Names of bosses, items and duties come from the game, in the language of the game, not in the one chosen under System > Language.
- A question with a name in it (`LogInQuestion`): one text with {0}, split there, because the name stands elsewhere in other languages.
- The progress box of the character switcher is drawn with our fonts (`ScreenTexts`); Windows fills in the Japanese letters (checked outside the game).
- Values of job gauges ("Soul", "Shroud") stay English: they are names from Dalamud's classes.
- Not translated on purpose: Inspector, Lab, job letters, names of fonts and other plugins, window names such as AreaMap. A style or copy gets the ending " (copy)" in English.
- Corner Brackets = Eckklammern / crochets d'angle / コーナーブラケット; Cooldown Swipe = Abkling-Schatten / ombre de recharge / リキャストの影; glow = Leuchten / lueur / 光; a button on a hotbar = Kommando / raccourci / アイコン.
- AoE Markers = AoE-Markierungen / marqueurs d'AoE / AoE範囲表示.
- Japanese: the whole window takes Dalamud's font (`Theme.NoJapanese`).
- Words: German "du", French "vous". Terms from the game's files: Kommandomenü / barre de raccourcis, Minikarte / boussole, Aufgabenliste / liste des objectifs / 目的リスト, Limitrausch / Transcendance, Job-Balken / interface de job / ジョブHUD, Arsenal, Gehilfe / servant, Inhaltssuche / outil de mission, Fokusziel / cible focalisée, HUD-Layout / ATH.

Still to do, in this order:
1. A player reads German and Japanese, above all the sentences put together from pieces (`ConditionSummary`).

The plan was:
All texts in one list per language, English for what is missing. Claude writes the translations, a player of that language should read them: game terms as the game has them. The words to start from: glossary in `notes/settings-window.md`.
