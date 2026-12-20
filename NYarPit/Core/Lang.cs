using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Dalamud.Game;
using Newtonsoft.Json;

namespace NYarPit;

// The plugin's own texts in the player's language. The code has the English text, Languages\German.json and so on have what it becomes:
// "English": "translation". Not in the list: English. Places for names and numbers are {0}, {1}.
// Which language: Configuration.TextLanguage, "" = that of the game.
public static class Lang
{
    public static readonly ClientLanguage[] All = [ClientLanguage.English, ClientLanguage.German, ClientLanguage.French, ClientLanguage.Japanese];

    private static Dictionary<string, string> texts = [];
    private static readonly Dictionary<string, string> Labels = [];
    private static ConditionalWeakTable<string[], string[]> lists = [];

    public static ClientLanguage Now { get; private set; } = ClientLanguage.English;

    // At the start, and after another choice.
    public static void Use(string chosen)
    {
        Now = Enum.TryParse<ClientLanguage>(chosen, out var language) && All.Contains(language) ? language : Plugin.DataManager.Language;
        Labels.Clear();
        lists = [];
        texts = [];
        if (Now == ClientLanguage.English)
            return;
        try
        {
            using var stream = typeof(Lang).Assembly.GetManifestResourceStream($"{Now}.json");
            if (stream == null)
                return;
            using var reader = new System.IO.StreamReader(stream);
            var all = JsonConvert.DeserializeObject<Dictionary<string, string>>(reader.ReadToEnd()) ?? [];
            // A translation with other places in it than the English text would stop the window from being drawn.
            texts = all.Where(t => t.Value != "" && Places(t.Key).SetEquals(Places(t.Value))).ToDictionary(t => t.Key, t => t.Value);
            Plugin.Log.Information($"Lang: {Now}, {texts.Count} texts{(texts.Count < all.Count ? $", {all.Count - texts.Count} are wrong and stay English" : "")}.");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, $"Lang: the texts for {Now} could not be read, they stay English.");
        }
    }

    public static string Of(string english) => texts.GetValueOrDefault(english, english);

    // For a text with names or numbers in it: Lang.With($"{count} of {all} on").
    public static string With(FormattableString english) => string.Format(Of(english.Format), english.GetArguments());

    // For what can be clicked: ImGui knows it by its text, so it keeps the English one behind ###. Otherwise open folds and tabs would be forgotten.
    public static string Label(string english)
    {
        if (texts.Count == 0)
            return english;
        if (Labels.TryGetValue(english, out var label))
            return label;
        var cut = english.IndexOf("##", StringComparison.Ordinal);
        var words = cut < 0 ? english : english[..cut];
        if (words == "" || !texts.TryGetValue(words, out var translated))
            return english; // not kept: names that players gave things come here too
        var id = english.IndexOf("###", StringComparison.Ordinal);
        return Labels[english] = $"{translated}###{(id < 0 ? english : english[(id + 3)..])}";
    }

    // The same list again for the same list: this is asked every frame.
    public static string[] List(string[] english) => texts.Count == 0 ? english : lists.GetValue(english, all => all.Select(Of).ToArray());

    // The choices of an ImGui.Combo in one text, with \0 behind each.
    public static string Choices(string english)
    {
        if (texts.Count == 0)
            return english;
        if (!Labels.TryGetValue(english, out var all))
            Labels[english] = all = string.Join('\0', english.Split('\0').Select(Of));
        return all;
    }

    private static HashSet<string> Places(string text) => [.. Regex.Matches(text, @"\{\d+").Select(m => m.Value)];
}
