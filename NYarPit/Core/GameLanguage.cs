using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Game;
using LuminaAction = Lumina.Excel.Sheets.Action;
using LuminaClassJob = Lumina.Excel.Sheets.ClassJob;
using LuminaStatus = Lumina.Excel.Sheets.Status;

namespace NYarPit;

// The short names of the jobs. Always the English ones, in our settings and our code: the game's differ per language (Reaper is RPR,
// SNT in German, FCH in French), and Dalamud's job gauges are named after the English ones.
public static class JobLetters
{
    private static readonly Dictionary<uint, string> ByRow = Plugin.DataManager.GetExcelSheet<LuminaClassJob>(ClientLanguage.English)
        .ToDictionary(row => row.RowId, row => row.Abbreviation.ExtractText());

    // "" = no such job.
    public static string Of(uint classJob) => ByRow.GetValueOrDefault(classJob, "");

    // 0 = no such job.
    public static uint RowOf(string letters) => letters == "" ? 0 : ByRow.FirstOrDefault(j => j.Value == letters).Key;
}

// The game's texts in other languages: what is in them, and the names in the settings after a change of language.
public static class GameLanguage
{
    private static string Now => Plugin.DataManager.Language.ToString();

    // Rules and trackers find actions, buffs and debuffs by name. Started in another language: the same ones by their names there.
    // Also for the settings of a profile. Returns whether something has changed.
    // Really translated, because the same word can be something else: "Improvisation" is a Dancer's in English, a Monk's in German.
    public static bool Update(Configuration config)
    {
        if (config.NamesLanguage == Now)
            return false;
        var rules = new SharedRules { Glows = config.Rules, Bars = config.Bars, Texts = config.Texts, Trackers = config.Trackers }; // the lists themselves
        if (!Enum.TryParse<ClientLanguage>(config.NamesLanguage, out var before))
            EnglishJobs(config, rules);
        else
            Translate(rules, before);
        config.NamesLanguage = Now;
        return true;
    }

    // The settings as they were in the other language stay beside the profiles.
    public static void KeepCopy(string file, string language, string folder)
    {
        if (language == "" || language == Now || !File.Exists(file))
            return;
        var copy = Path.Combine(folder, $"settings-{language}.json");
        File.Copy(file, copy, true);
        Plugin.Log.Information($"The game's language is {Now} now, it was {language}: names in rules and trackers are translated. The settings as they were: {copy}.");
    }

    // Until 0.69.0.5 the jobs had the letters of the game's language.
    private static void EnglishJobs(Configuration config, SharedRules rules)
    {
        var english = new Dictionary<string, string>();
        foreach (var row in Plugin.DataManager.GetExcelSheet<LuminaClassJob>().OrderByDescending(row => row.JobIndex)) // jobs before classes
            english.TryAdd(row.Abbreviation.ExtractText(), JobLetters.Of(row.RowId));
        string Change(string job) => job != "" && english.TryGetValue(job, out var letters) ? letters : job;

        foreach (var group in config.HotbarGroups)
            group.Job = Change(group.Job);
        foreach (var group in config.TrackerGroups)
            group.Job = Change(group.Job);
        RuleShare.EachName(rules, (name, kind) => kind == RuleShare.NameKind.Job ? Change(name) : name);
    }

    private static void Translate(SharedRules rules, ClientLanguage before)
    {
        var actions = new Lazy<ILookup<string, uint>>(() => Plugin.DataManager.GetExcelSheet<LuminaAction>(before).Where(row => !row.IsPvP)
            .ToLookup(row => Plain(row.Name.ExtractText()), row => row.RowId, StringComparer.OrdinalIgnoreCase));
        var statuses = new Lazy<ILookup<string, uint>>(() => Plugin.DataManager.GetExcelSheet<LuminaStatus>(before)
            .ToLookup(row => Plain(row.Name.ExtractText()), row => row.RowId, StringComparer.OrdinalIgnoreCase));
        RuleShare.EachName(rules, (name, kind) =>
        {
            if (name == "" || kind == RuleShare.NameKind.Job)
                return name;
            var found = "";
            if (kind != RuleShare.NameKind.Status)
                found = actions.Value[Plain(name)].OrderByDescending(RuleEngine.IsLearned).Select(RuleEngine.ActionNameOf).FirstOrDefault(n => n != "") ?? "";
            if (found == "" && kind != RuleShare.NameKind.Action)
                found = statuses.Value[Plain(name)].Select(RuleEngine.StatusNameOf).FirstOrDefault(n => n != "") ?? "";
            return found != "" ? found : name;
        });
        RuleShare.NamesFromIds(rules);
    }

    // To compare names: French has hard spaces in them ("Installation : production"), which nobody types.
    public static string Plain(string name) => name.Replace('\u00A0', ' ').Replace('\u202F', ' ');

    // A text from the screen without what Dalamud does not know: places to break a word (German, French) go, hard spaces (French)
    // become letters. Otherwise words run together, or we think there is something in it our fonts cannot show.
    public static byte[] WithoutBreaks(byte[] raw)
    {
        const byte start = 0x02, end = 0x03, breakHere = 0x16, hardSpace = 0x1D;
        ReadOnlySpan<byte> wordBreak = [start, breakHere, 0x01, end], space = [start, hardSpace, 0x01, end];
        if (raw.AsSpan().IndexOf(wordBreak) < 0 && raw.AsSpan().IndexOf(space) < 0)
            return raw;
        var result = new List<byte>(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] != start || i + 3 >= raw.Length || raw[i + 1] is not (breakHere or hardSpace) || raw[i + 2] != 0x01 || raw[i + 3] != end)
            {
                result.Add(raw[i]);
                continue;
            }
            if (raw[i + 1] == hardSpace)
                result.AddRange([0xC2, 0xA0]);
            i += 3;
        }
        return [.. result];
    }
}
