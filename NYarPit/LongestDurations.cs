using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Dalamud.Game;
using Lumina.Excel.Sheets;
using LuminaAction = Lumina.Excel.Sheets.Action;
using LuminaStatus = Lumina.Excel.Sheets.Status;

namespace SamplePlugin;

// Buffs and debuffs whose time adds up (Death's Design, Surging Tempest: +30s, at most 60s). Their maximum is only written
// in the English action descriptions: "Extends duration of Death's Design by 30s to a maximum of 60s."
public static class LongestDurations
{
    private static readonly Regex Text = new(@"[Ee]xtends (?:duration of )?(?<name>[^.\n]+?)(?: duration)? by \d+s,? (?:up )?to a maximum of (?<max>\d+)s", RegexOptions.Compiled);

    // Reads every action description once, in the background.
    private static readonly Task<Dictionary<uint, float>> Reading = Task.Run(Read);

    // 0 = its time does not add up (or not read yet).
    public static float Of(uint statusId) => Reading.IsCompletedSuccessfully ? Reading.Result.GetValueOrDefault(statusId) : 0f;

    private static Dictionary<uint, float> Read()
    {
        var found = new Dictionary<uint, float>();
        try
        {
            var byName = new Dictionary<string, float>();
            var actions = Plugin.DataManager.GetExcelSheet<LuminaAction>();
            foreach (var row in Plugin.DataManager.GetExcelSheet<ActionTransient>(ClientLanguage.English))
            {
                // No job: old actions that are not in the game any more.
                if (actions.GetRowOrDefault(row.RowId) is not { } action || action.ClassJobCategory.RowId == 0)
                    continue;
                foreach (Match match in Text.Matches(row.Description.ExtractText()))
                {
                    var name = match.Groups["name"].Value;
                    byName[name] = MathF.Max(byName.GetValueOrDefault(name), float.Parse(match.Groups["max"].Value));
                }
            }

            foreach (var status in Plugin.DataManager.GetExcelSheet<LuminaStatus>(ClientLanguage.English))
                if (byName.TryGetValue(status.Name.ExtractText(), out var max))
                    found[status.RowId] = max;
            Plugin.Log.Information("Durations that add up: " + string.Join(", ", byName.Select(n => $"{n.Key} {n.Value}s")));
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Could not read the maximum durations.");
        }
        return found;
    }
}
