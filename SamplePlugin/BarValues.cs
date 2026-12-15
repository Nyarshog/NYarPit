using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace SamplePlugin;

// What a bar shows right now. Show = false: nothing to show, Explanation says why.
public readonly record struct BarValue(bool Show, float Value, float Full, bool IsTime, string Explanation)
{
    public static BarValue No(string why) => new(false, 0f, 0f, false, why);
}

// Hotbars > Bars: reads the value a bar follows. Only reads.
public unsafe partial class RuleEngine
{
    public BarValue Measure(BarRule rule)
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return BarValue.No("Not logged in.");
        if (CurrentJob() != rule.Job)
            return BarValue.No($"Not on {rule.Job}.");

        // Measured first, so a new aura is also noticed while the conditions are false.
        var value = rule.Source.Type switch
        {
            ConditionType.Aura => MeasureAura(rule.Source, rule.Full),
            ConditionType.Cooldown => MeasureCooldown(rule.Source, rule.Full),
            ConditionType.Gauge => MeasureGauge(rule),
            _ => BarValue.No("Pick what the bar follows."),
        };

        if (value.Show && rule.Conditions.Count > 0 && EvaluateList(rule.Conditions, "") is { ShouldGlow: false } not)
            return BarValue.No(not.Explanation);
        return value;
    }

    private BarValue MeasureAura(RuleCondition c, float wantedFull)
    {
        HashSet<uint> ids = c.StatusId > 0 ? [c.StatusId] : GetStatusIds(c.StatusName);
        if (ids.Count == 0)
            return BarValue.No(c.StatusName == "" ? "Type the name of the aura." : $"No status named \"{c.StatusName}\" found.");
        var label = c.StatusName != "" ? c.StatusName : $"status {c.StatusId}";

        var player = Plugin.ObjectTable.LocalPlayer!;
        IBattleChara who = player;
        if (c.AuraOn == AuraOwner.Target)
        {
            if (Plugin.TargetManager.Target is not IBattleChara target || target.IsDead)
                return BarValue.No("No living target.");
            if (!TargetKindMatches(target, c.TargetKind))
                return BarValue.No("The target is not of the chosen kind.");
            who = target;
        }

        var watched = DebuffReader.Watch(who.GameObjectId, $"{c.StatusId}|{c.StatusName}|{c.OnlyMine}");

        // The one that lasts longest, if there are several.
        var found = false;
        float left = 0f;
        uint statusId = 0, source = 0;
        foreach (var status in who.StatusList)
        {
            if (!ids.Contains(status.StatusId) || (c.OnlyMine && status.SourceId != player.EntityId))
                continue;
            // Just applied: the game shows the time as a negative number for a moment.
            var time = status.GameData.ValueNullable is { IsPermanent: true } ? 0f : MathF.Abs(status.RemainingTime);
            if (found && time <= left)
                continue;
            (found, left, statusId, source) = (true, time, status.StatusId, status.SourceId);
        }

        if (!found)
            return BarValue.No($"{label} is missing on {(c.AuraOn == AuraOwner.Player ? "you" : "the target")}.");
        if (left <= 0f)
            return new BarValue(true, 1f, 1f, false, $"{label} has no timer (a bar is full, a text stays empty).");

        var full = wantedFull > 0f ? wantedFull : DebuffReader.FullTimeOf(who.GameObjectId, statusId, source, left, watched);
        return new BarValue(true, left, full, true, $"{label}: {left:0.0}s of {full:0.#}s.");
    }

    private BarValue MeasureCooldown(RuleCondition c, float wantedFull)
    {
        var id = ResolveActionId(c);
        if (id == 0)
            return BarValue.No(c.ActionName == "" ? "Type the name of the action." : $"No action named \"{c.ActionName}\" found.");
        var manager = ActionManager.Instance();
        if (manager == null)
            return BarValue.No("Action manager not available.");
        if (c.FollowActionChanges)
            id = manager->GetAdjustedActionId(id);

        var (_, _, remaining, perCharge) = ReadCooldown(manager, id);
        if (remaining <= 0f)
            return BarValue.No($"{ActionNameOf(id)} is not on cooldown.");
        var full = wantedFull > 0f ? wantedFull : perCharge;
        return new BarValue(true, remaining, full, true, $"{ActionNameOf(id)}: {remaining:0.0}s of {full:0.#}s.");
    }

    private static BarValue MeasureGauge(BarRule rule)
    {
        var field = rule.Source.GaugeField;
        if (ReadGauge(rule.Job, field, out _) is not { } value)
            return BarValue.No("This resource cannot be read right now.");
        if (value <= 0f && !rule.ShowEmpty)
            return BarValue.No("The resource is at 0.");

        var full = rule.Full > 0f ? rule.Full : AutomaticFull(field);
        var isTime = GaugeValuesFor(rule.Job).Find(v => v.Field == field) is { IsMilliseconds: true };
        return new BarValue(true, value, full, isTime, $"{GaugeLabel(rule.Job, field)}: {value:0.#} of {full:0.#}.");
    }

    // The game data has no maximum for job gauges: most go to 100.
    private static float AutomaticFull(string field)
        => field == ManaField ? MathF.Max(1f, Plugin.ObjectTable.LocalPlayer?.MaxMp ?? 10000f) : 100f;

    // Action names, comma separated -> all their IDs.
    public HashSet<uint> ActionIdsOf(string names)
        => [.. names.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).SelectMany(GetActionIds)];
}
