using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.JobGauge.Types;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using LuminaAction = Lumina.Excel.Sheets.Action;
using LuminaStatus = Lumina.Excel.Sheets.Status;

namespace NYarPit;

public readonly record struct GlowResult(bool ShouldGlow, string Explanation);

public unsafe partial class RuleEngine(Configuration config)
{
    // Names are looked up in the game data once and remembered.
    private readonly Dictionary<string, HashSet<uint>> statusIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<uint>> actionIds = new(StringComparer.OrdinalIgnoreCase);

    // All names in one go, while the plugin loads: one name at a time meant going through the whole list for each, in one frame.
    private readonly ILookup<string, uint> statusesByName = Plugin.DataManager.GetExcelSheet<LuminaStatus>()
        .Select(row => (row.RowId, Name: row.Name.ToString())).Where(row => row.Name != "").ToLookup(row => GameLanguage.Plain(row.Name), row => row.RowId, StringComparer.OrdinalIgnoreCase);
    private readonly ILookup<string, uint> actionsByName = Plugin.DataManager.GetExcelSheet<LuminaAction>()
        .Where(row => !row.IsPvP).Select(row => (row.RowId, Name: row.Name.ToString())).Where(row => row.Name != "").ToLookup(row => GameLanguage.Plain(row.Name), row => row.RowId, StringComparer.OrdinalIgnoreCase);

    // Its English letters, whatever the language of the game (JobLetters).
    public static string CurrentJob()
    {
        var playerState = Plugin.PlayerState;
        if (!playerState.IsLoaded || !playerState.ClassJob.IsValid)
            return "";
        // Asked many times per frame: remembered per job.
        var id = playerState.ClassJob.RowId;
        if (!jobNames.TryGetValue(id, out var name))
            jobNames[id] = name = JobLetters.Of(id);
        return name;
    }

    private static readonly Dictionary<uint, string> jobNames = new();

    // One or several names, separated by commas or semicolons. Split once and remembered.
    private static readonly Dictionary<string, string[]> splitNames = new();

    public static string[] SplitNames(string names)
    {
        if (!splitNames.TryGetValue(names, out var parts))
            splitNames[names] = parts = names.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts;
    }

    public HashSet<uint> GetStatusIds(string name)
    {
        if (statusIds.TryGetValue(name, out var cached))
            return cached;

        var ids = statusesByName[GameLanguage.Plain(name)].ToHashSet();
        statusIds[name] = ids;
        return ids;
    }

    public HashSet<uint> GetActionIds(string name)
    {
        if (actionIds.TryGetValue(name, out var cached))
            return cached;

        var ids = actionsByName[GameLanguage.Plain(name)].ToHashSet();
        actionIds[name] = ids;
        return ids;
    }

    // Name of a status / action by its ID ("" if there is none). Used by the settings window.
    public static string StatusNameOf(uint id) =>
        Plugin.DataManager.GetExcelSheet<LuminaStatus>().GetRowOrDefault(id)?.Name.ToString() ?? "";

    // Remembered: the glow rules ask it every frame.
    public static string ActionNameOf(uint id)
    {
        if (!actionNames.TryGetValue(id, out var name))
            actionNames[id] = name = Plugin.DataManager.GetExcelSheet<LuminaAction>().GetRowOrDefault(id)?.Name.ToString() ?? "";
        return name;
    }

    private static readonly Dictionary<uint, string> actionNames = new();

    // False: above your level now (level sync), and it does not turn into something lower. Not an action of a job: true.
    public static bool ReachesLevel(uint actionId)
    {
        var level = Plugin.PlayerState.EffectiveLevel;
        if (level <= 0 || LevelOf(actionId) <= level)
            return true;
        var manager = ActionManager.Instance();
        var now = manager == null ? actionId : manager->GetAdjustedActionId(actionId);
        return now != actionId && LevelOf(now) is > 0 and var other && other <= level;
    }

    // 0: not an action that is learned.
    private static int LevelOf(uint actionId) => Plugin.DataManager.GetExcelSheet<LuminaAction>().GetRowOrDefault(actionId)?.ClassJobLevel ?? 0;

    // An action of a job, not one of the many others with the same name.
    public static bool IsLearned(uint actionId) => LevelOf(actionId) > 0;

    // Hotbar Rules > Ants & Glows: the rule is for actions you cannot use at your level now.
    public bool IsAboveLevel(GlowRule rule)
    {
        if (!config.BlockGlowAboveLevel)
            return false;
        // Duty actions of the same name have no level: they say nothing about the one on your hotbar.
        var any = false;
        foreach (var name in SplitNames(rule.HighlightActionName))
        {
            foreach (var id in GetActionIds(name))
            {
                if (LevelOf(id) <= 0)
                    continue;
                if (ReachesLevel(id))
                    return false;
                any = true;
            }
        }
        if (!any && rule.Mode == GlowMode.Overlay && OnSlot(rule.Hotbar, rule.SlotNodeId) is var held and not 0)
            return !ReachesLevel(held);
        return any;
    }

    private static uint OnSlot(int hotbar, int node)
    {
        var addon = hotbar is >= 1 and <= HotbarSlots.Normal ? HotbarSlots.Window(hotbar) : null;
        if (addon == null)
            return 0;
        var slot = HotbarSlots.Content(hotbar, addon, HotbarSlots.NodeIds(addon).IndexOf((uint)node));
        return slot != null && slot->CommandType == FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarSlotType.Action ? slot->CommandId : 0;
    }

    public GlowResult Evaluate(GlowRule rule)
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return new GlowResult(false, Lang.Of("Not logged in."));

        if (!HotbarRules.JobFits(rule, HotbarRules.GroupOf(rule, config), CurrentJob()))
            return new GlowResult(false, Lang.Of("Not for the job you are on."));

        if (rule.Conditions.Count == 0)
            return new GlowResult(false, Lang.Of("No conditions: add one."));

        if (IsAboveLevel(rule))
            return new GlowResult(false, Lang.With($"Blocked: not usable at level {Plugin.PlayerState.EffectiveLevel}."));

        return EvaluateList(rule.Conditions, "");
    }

    // Split at each OR: true if every condition of at least one part is true ("A and B or C and D" = (A and B) or (C and D)).
    // Also used for the conditions inside a group; prefix = the group's name for the numbers in the explanation.
    private GlowResult EvaluateList(List<RuleCondition> conditions, string prefix)
    {
        var failures = new List<string>();
        var partOk = true;
        var partFailure = "";
        var partReasons = new List<string>();
        var numbered = conditions.Count > 1 || prefix != "";

        for (var i = 0; i <= conditions.Count; i++)
        {
            var endOfPart = i == conditions.Count || (i > 0 && conditions[i].Join == ConditionJoin.Or);
            if (endOfPart)
            {
                if (partOk)
                    return new GlowResult(true, string.Join(" ", partReasons));
                failures.Add(partFailure);
                partOk = true;
                partFailure = "";
                partReasons.Clear();
                if (i == conditions.Count)
                    break;
            }

            if (!partOk)
                continue; // this part already failed, skip to the next OR

            var condition = conditions[i];
            var label = prefix + LabelOf(conditions, i);
            var result = EvaluateCondition(condition, label + ".");
            // A group's explanation already has the numbers of its conditions.
            var text = (numbered && condition.Type != ConditionType.Group ? $"({label}) " : "") + result.Explanation;
            if (result.ShouldGlow)
            {
                partReasons.Add(text);
            }
            else
            {
                partOk = false;
                partFailure = text;
            }
        }

        return new GlowResult(false, string.Join(" | ", failures));
    }

    // Conditions are called by their place (1, 2...), groups G1, G2...
    public static string LabelOf(List<RuleCondition> conditions, int index)
        => conditions[index].Type == ConditionType.Group
            ? $"G{conditions.Take(index + 1).Count(c => c.Type == ConditionType.Group)}"
            : $"{index + 1}";

    // One condition on its own (also used by the settings window to show each condition live).
    public GlowResult EvaluateCondition(RuleCondition condition, string groupPrefix = "")
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return new GlowResult(false, Lang.Of("Not logged in."));

        return condition.Type switch
        {
            ConditionType.Aura => EvaluateAura(condition),
            ConditionType.Cooldown => EvaluateCooldown(condition),
            ConditionType.Gauge => EvaluateGauge(condition),
            ConditionType.Combat => EvaluateCombat(condition),
            ConditionType.Enemies => EvaluateEnemies(condition),
            ConditionType.Health => EvaluateHealth(condition),
            ConditionType.Group when condition.Conditions.Count == 0 => new GlowResult(false, Lang.Of("Empty group: add a condition to it.")),
            ConditionType.Group => EvaluateList(condition.Conditions, groupPrefix),
            _ => new GlowResult(false, Lang.Of("Unknown condition.")),
        };
    }

    public static bool Matches(float value, Compare compare, float wanted) => compare switch
    {
        Compare.Less => value < wanted,
        Compare.LessOrEqual => value <= wanted,
        Compare.Equal => MathF.Abs(value - wanted) < 0.05f,
        Compare.GreaterOrEqual => value >= wanted,
        Compare.Greater => value > wanted,
        _ => false,
    };

    public static string Symbol(Compare compare) => compare switch
    {
        Compare.Less => "<",
        Compare.LessOrEqual => "<=",
        Compare.Equal => "=",
        Compare.GreaterOrEqual => ">=",
        Compare.Greater => ">",
        _ => "?",
    };

    // ---------- Aura ----------

    private GlowResult EvaluateAura(RuleCondition c)
    {
        var player = Plugin.ObjectTable.LocalPlayer!;

        HashSet<uint> ids = c.StatusId > 0 ? new HashSet<uint> { c.StatusId } : GetStatusIds(c.StatusName);
        if (ids.Count == 0)
            return new GlowResult(false, Lang.With($"No status named \"{c.StatusName}\" found (type an ID, or check the name)."));
        var label = c.StatusName != "" ? c.StatusName : $"{Lang.Of("status")} {c.StatusId}";

        if (WhoOf(c, out var why) is not { } who)
            return new GlowResult(false, why);

        float? remaining = null;
        foreach (var status in who.StatusList)
        {
            if (!ids.Contains(status.StatusId))
                continue;
            if (c.OnlyMine && status.SourceId != player.EntityId)
                continue;
            remaining = status.RemainingTime;
            break;
        }

        var on = c.AuraOn == AuraOwner.Player ? Lang.Of("you") : Lang.Of("the target");

        if (c.AuraState == AuraState.Missing)
            return remaining == null
                ? new GlowResult(true, Lang.With($"{label} is missing on {on}."))
                : new GlowResult(false, Lang.With($"{label} is on {on}."));

        // Present
        if (remaining == null)
        {
            if (c.CheckAuraTime && c.MissingCountsAsTrue)
                return new GlowResult(true, Lang.With($"{label} is missing on {on} (counts as true)."));
            return new GlowResult(false, Lang.With($"{label} is missing on {on}."));
        }

        if (!c.CheckAuraTime)
            return new GlowResult(true, Lang.With($"{label} is on {on}."));

        // Auras without a duration report 0 seconds.
        var ok = Matches(remaining.Value, c.AuraTimeCompare, c.AuraSeconds);
        return new GlowResult(ok, Lang.With($"{label} has {remaining:0.0}s left (wanted {Symbol(c.AuraTimeCompare)} {c.AuraSeconds:0.#}s)."));
    }

    // You, or your target. Null: "why" says it.
    private static IBattleChara? WhoOf(RuleCondition c, out string why)
    {
        why = "";
        if (c.AuraOn == AuraOwner.Player)
            return Plugin.ObjectTable.LocalPlayer;
        if (Plugin.TargetManager.Target is not IBattleChara target || target.IsDead)
            why = Lang.Of("No living target.");
        else if (!TargetKindMatches(target, c.TargetKind))
            why = c.TargetKind == TargetKind.Hostile ? Lang.Of("Target is not hostile.") : Lang.Of("Target is not friendly.");
        else
            return target;
        return null;
    }

    private static bool TargetKindMatches(IBattleChara target, TargetKind kind)
    {
        if (kind == TargetKind.Any)
            return true;

        // Hostile = an enemy-type battle NPC. Friendly = players, pets, chocobos and NPC party members.
        var hostile = target is IBattleNpc npc &&
                      npc.BattleNpcKind is not (BattleNpcSubKind.Pet or BattleNpcSubKind.Buddy or BattleNpcSubKind.NpcPartyMember);
        return kind == TargetKind.Hostile ? hostile : !hostile;
    }

    // ---------- Cooldown ----------

    public uint ResolveActionId(RuleCondition c)
    {
        if (c.ActionId > 0)
            return c.ActionId;
        foreach (var id in GetActionIds(c.ActionName))
            return id;
        return 0;
    }

    // The cooldown group every GCD action shares. Actions with a cooldown of their own (Chain Saw) have another group, and
    // this one only as their extra group. Checked in the game's Action sheet, 2026-12-15.
    internal const byte GlobalCooldownGroup = 58;

    // Charges, counted with fractions: 2 charges of 20s, 10s into the recharge = 0.5.
    private static (int MaxCharges, float Charges, float Remaining, float PerCharge) ReadCooldown(ActionManager* manager, uint id)
    {
        // Only the GCD (Excavator, Goring Blade): never "on cooldown", or rules would switch off during every GCD.
        if (Plugin.DataManager.GetExcelSheet<LuminaAction>().GetRowOrDefault(id) is { CooldownGroup: GlobalCooldownGroup })
            return (1, 1f, 0f, 0f);

        var maxCharges = Math.Max(1, (int)ActionManager.GetMaxCharges(id, 0));
        var total = manager->GetRecastTime(ActionType.Action, id);         // all charges together
        var elapsed = manager->GetRecastTimeElapsed(ActionType.Action, id);
        var recharging = total > 0f && elapsed < total;
        var charges = recharging ? maxCharges * elapsed / total : maxCharges;
        var perCharge = total / maxCharges;
        var remaining = recharging ? perCharge - (elapsed % perCharge) : 0f; // time until the next charge (or until ready)
        return (maxCharges, charges, remaining, perCharge);
    }

    private GlowResult EvaluateCooldown(RuleCondition c)
    {
        var id = ResolveActionId(c);
        if (id == 0)
            return new GlowResult(false, Lang.With($"No action named \"{c.ActionName}\" found (type an ID, or check the name)."));

        var manager = ActionManager.Instance();
        if (manager == null)
            return new GlowResult(false, Lang.Of("Action manager not available."));

        if (c.FollowActionChanges)
            id = manager->GetAdjustedActionId(id);
        var label = ActionNameOf(id);
        if (label == "")
            label = $"{Lang.Of("action")} {id}";

        var (maxCharges, charges, remaining, _) = ReadCooldown(manager, id);

        var ready = charges >= 0.999f;
        var stateOk = c.CooldownState == CooldownState.OffCooldown ? ready : !ready;
        var text = ready ? Lang.With($"{label} is off cooldown") : Lang.With($"{label} is on cooldown ({remaining:0.0}s left)");
        if (maxCharges > 1)
            text += Lang.With($", {charges:0.00}/{maxCharges} charges");

        if (!stateOk)
            return new GlowResult(false, text + ".");

        if (c.CheckRemaining && !Matches(remaining, c.RemainingCompare, c.RemainingSeconds))
            return new GlowResult(false, Lang.With($"{text}; wanted time left {Symbol(c.RemainingCompare)} {c.RemainingSeconds:0.#}s."));

        if (c.CheckCharges && !Matches(charges, c.ChargesCompare, c.Charges))
            return new GlowResult(false, Lang.With($"{text}; wanted charges {Symbol(c.ChargesCompare)} {c.Charges:0.##}."));

        return new GlowResult(true, text + ".");
    }

    // ---------- Gauge ----------
    // Every job's gauge comes from Dalamud's own gauge classes (named like "RPRGauge"), read by their
    // property names, so no job needs hand-written code. Numbers, yes/no values (1/0) and named states count.
    // Timers that Dalamud gives in milliseconds (names with "Time"/"Timer") are shown in seconds.

    public sealed record GaugeValue(string Field, string Label, bool IsMilliseconds, bool IsYesNo, Type ValueType);

    private static readonly Dictionary<string, (Type? GaugeType, List<GaugeValue> Values)> gaugeCache = new();
    private static readonly Dictionary<Type, System.Reflection.MethodInfo> gaugeGetters = new();
    private static readonly Dictionary<(Type, string), System.Reflection.PropertyInfo> gaugeProperties = new();
    private const string ManaField = "@MP";
    private const string ManaPercentField = "@MP%";

    public static List<GaugeValue> GaugeValuesFor(string job)
    {
        if (gaugeCache.TryGetValue(job, out var cached))
            return cached.Values;

        var gaugeType = typeof(RPRGauge).Assembly.GetType($"Dalamud.Game.ClientState.JobGauge.Types.{job}Gauge");
        var values = new List<GaugeValue>();
        if (gaugeType != null)
        {
            foreach (var property in gaugeType.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                var t = property.PropertyType;
                var usable = t == typeof(bool) || t.IsEnum || t == typeof(byte) || t == typeof(sbyte) || t == typeof(short) ||
                             t == typeof(ushort) || t == typeof(int) || t == typeof(uint) || t == typeof(float);
                if (!usable || property.Name == "Address" || property.GetIndexParameters().Length > 0 ||
                    property.IsDefined(typeof(ObsoleteAttribute), true)) // outdated duplicates (Summoner has a misspelled one)
                    continue;

                var isTimer = !t.IsEnum && t != typeof(bool) && t != typeof(float) &&
                              (property.Name.Contains("Time") || property.Name.Contains("Timer"));
                var label = SplitWords(property.Name) + (isTimer ? " (seconds)" : t == typeof(bool) ? " (1 = yes, 0 = no)" : "");
                values.Add(new GaugeValue(property.Name, label, isTimer, t == typeof(bool), t));
            }
        }

        // Mana, for every job (not part of the job gauge).
        values.Add(new GaugeValue(ManaField, "MP", false, false, typeof(float)));
        values.Add(new GaugeValue(ManaPercentField, "MP (%)", false, false, typeof(float)));

        gaugeCache[job] = (gaugeType, values);
        return values;
    }

    public static string GaugeLabel(string job, string field)
    {
        foreach (var v in GaugeValuesFor(job))
            if (v.Field == field)
                return v.Label;
        return field == "" ? "(gauge?)" : SplitWords(field);
    }

    private static string SplitWords(string name)
    {
        var sb = new System.Text.StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]))
                sb.Append(' ');
            sb.Append(name[i]);
        }
        return sb.ToString();
    }

    // Reads the current value of a gauge field for the job you are on. Null if it cannot be read.
    private static float? ReadGauge(string job, string field, out string shown)
    {
        shown = "";
        GaugeValuesFor(job);
        var (gaugeType, values) = gaugeCache[job];
        var info = values.Find(v => v.Field == field);
        if (info == null)
            return null;

        if (field is ManaField or ManaPercentField)
        {
            var player = Plugin.ObjectTable.LocalPlayer;
            if (player == null)
                return null;
            var mp = field == ManaField ? player.CurrentMp : player.MaxMp > 0 ? player.CurrentMp * 100f / player.MaxMp : 0f;
            shown = $"{mp:0.#}";
            return mp;
        }

        if (gaugeType == null)
            return null;

        // Finding these is slow: once per job, and once per value.
        if (!gaugeGetters.TryGetValue(gaugeType, out var get))
            gaugeGetters[gaugeType] = get = typeof(Dalamud.Plugin.Services.IJobGauges).GetMethod("Get")!.MakeGenericMethod(gaugeType);
        if (!gaugeProperties.TryGetValue((gaugeType, field), out var property))
            gaugeProperties[(gaugeType, field)] = property = gaugeType.GetProperty(field)!;
        var gauge = get.Invoke(Plugin.JobGauges, null);
        var raw = property.GetValue(gauge);
        if (raw == null)
            return null;

        if (info.IsYesNo)
        {
            var yes = (bool)raw;
            shown = yes ? "yes" : "no";
            return yes ? 1f : 0f;
        }

        if (info.ValueType.IsEnum)
        {
            var number = Convert.ToSingle(Convert.ChangeType(raw, Enum.GetUnderlyingType(info.ValueType)));
            shown = $"{raw} ({number:0})";
            return number;
        }

        var value = Convert.ToSingle(raw);
        if (info.IsMilliseconds)
            value /= 1000f;
        shown = $"{value:0.#}";
        return value;
    }

    private static GlowResult EvaluateGauge(RuleCondition c)
    {
        var job = CurrentJob();
        float? value;
        string shown;
        try
        {
            value = ReadGauge(job, c.GaugeField, out shown);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, $"Could not read gauge {job}.{c.GaugeField}.");
            return new GlowResult(false, Lang.Of("Could not read this gauge (see /xllog)."));
        }

        if (value == null)
            return new GlowResult(false, c.GaugeField == "" ? Lang.Of("Pick a gauge value.") : Lang.With($"No gauge value \"{c.GaugeField}\" for {job}."));

        var ok = Matches(value.Value, c.GaugeCompare, c.GaugeAmount);
        return new GlowResult(ok, Lang.With($"{GaugeLabel(job, c.GaugeField)} is {shown} (wanted {Symbol(c.GaugeCompare)} {c.GaugeAmount:0.#})."));
    }
}
