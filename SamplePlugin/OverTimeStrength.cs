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

// Which statuses hurt or heal over time, and how strong each is (its potency). Both only exist in the English texts of the
// game: the status says "damage over time", and the action of the same name says "Potency: 60".
public static class OverTimeStrength
{
    private const int Unknown = 50;
    private const uint AllClasses = 1; // ClassJobCategory: not an action of a job

    private static readonly Regex Colors = new(@"<(?:edge)?colortype\(\d+\)>", RegexOptions.Compiled);
    // A number that depends on level and job is written as <if(...],85,65)>: the first one is for the highest level.
    private static readonly Regex DamagePotency = new(@"(?:^|<br>)Potency: ?(?:<if\(.*?\],(?<n>\d+)|(?<n>[\d,]+))", RegexOptions.Compiled);
    private static readonly Regex CurePotency = new(@"Cure Potency: ?(?:<if\(.*?\],(?<n>\d+)|(?<n>[\d,]+))", RegexOptions.Compiled);

    private static readonly Task<(Dictionary<uint, int> Damage, Dictionary<uint, int> Healing)> Reading = Task.Run(Read);

    // 0: not a status of this kind (or not read yet).
    public static int Of(uint status, MeterKind kind)
        => !Reading.IsCompletedSuccessfully ? 0 : (kind == MeterKind.Damage ? Reading.Result.Damage : Reading.Result.Healing).GetValueOrDefault(status);

    private static (Dictionary<uint, int>, Dictionary<uint, int>) Read()
    {
        var damage = new Dictionary<uint, int>();
        var healing = new Dictionary<uint, int>();
        try
        {
            var damageByName = new Dictionary<string, int>();
            var healingByName = new Dictionary<string, int>();
            var actions = Plugin.DataManager.GetExcelSheet<LuminaAction>(ClientLanguage.English);
            // First what a job has on its list, then what those change into (Higanbana, Eukrasian Dosis). The first one found
            // counts: duty actions of the same name have other numbers.
            foreach (var listed in new[] { true, false })
            {
                foreach (var row in Plugin.DataManager.GetExcelSheet<ActionTransient>(ClientLanguage.English))
                {
                    if (actions.GetRowOrDefault(row.RowId) is not { IsPvP: false } action || action.IsPlayerAction != listed || action.ClassJobCategory.RowId <= AllClasses)
                        continue;
                    var text = row.Description.ToMacroString();
                    if (PotencyIn(text, MeterKind.Damage) is var hurts and not 0)
                        damageByName.TryAdd(action.Name.ExtractText(), hurts);
                    if (PotencyIn(text, MeterKind.Healing) is var heals and not 0)
                        healingByName.TryAdd(action.Name.ExtractText(), heals);
                }
            }

            foreach (var status in Plugin.DataManager.GetExcelSheet<LuminaStatus>(ClientLanguage.English))
            {
                var name = status.Name.ExtractText();
                switch (KindOf(status.StatusCategory, status.Description.ExtractText()))
                {
                    case MeterKind.Damage:
                        damage[status.RowId] = damageByName.GetValueOrDefault(name, Unknown);
                        break;
                    case MeterKind.Healing:
                        healing[status.RowId] = healingByName.GetValueOrDefault(name, Unknown);
                        break;
                }
            }
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "Meter: could not read the strength of effects over time.");
        }
        return (damage, healing);
    }

    // category: 1 = buff, 2 = debuff.
    public static MeterKind? KindOf(byte category, string description)
    {
        if (category == 2 && description.Contains("damage over time", StringComparison.OrdinalIgnoreCase))
            return MeterKind.Damage;
        return category == 1 && description.Contains("HP over time", StringComparison.OrdinalIgnoreCase) ? MeterKind.Healing : null;
    }

    // text: the description with its codes. 0: none. The last one: the direct part of an action comes first.
    public static int PotencyIn(string text, MeterKind kind)
    {
        var found = (kind == MeterKind.Damage ? DamagePotency : CurePotency).Matches(Colors.Replace(text, "")).LastOrDefault();
        return found != null && int.TryParse(found.Groups["n"].Value.Replace(",", ""), out var potency) ? potency : 0;
    }
}
