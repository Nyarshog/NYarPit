using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace NYarPit;

// What a bar shows right now. Show = false: nothing to show, Explanation says why.
// Icon, Stacks: for trackers (an aura's first picture, charges of an action, amount of a resource).
// Full and IsTime are also filled in while nothing is there, as far as known: ticks need them on an empty bar.
// Known: what it follows was found in the game data. Absent: known, and really not there / not on cooldown / at 0.
public readonly record struct BarValue(bool Show, float Value, float Full, bool IsTime, string Explanation, uint Icon = 0, int Stacks = 0, int MaxStacks = 0, bool Known = false, bool Absent = false)
{
    public static BarValue No(string why) => new(false, 0f, 0f, false, why);
    public static BarValue NotThere(string why, int stacks = 0, float full = 0f, bool isTime = true) => new(false, 0f, full, isTime, why, Stacks: stacks, Known: true, Absent: true);
}

// Hotbar Rules > Bars: reads the value a bar follows. Only reads.
public unsafe partial class RuleEngine
{
    public BarValue Measure(BarRule rule)
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return BarValue.No(Lang.Of("Not logged in."));
        if (!HotbarRules.JobFits(rule, HotbarRules.GroupOf(rule, config), CurrentJob()))
            return BarValue.No(Lang.Of("Not for the job you are on."));

        // Measured first, so a new aura is also noticed while the conditions are false.
        var value = Measure(rule.Source, rule.Full, rule.ShowEmpty, CurrentJob());

        if (value.Show && rule.Conditions.Count > 0 && EvaluateList(rule.Conditions, "") is { ShouldGlow: false } not)
            return BarValue.No(not.Explanation);
        return value;
    }

    private BarValue Measure(RuleCondition source, float full, bool showEmpty, string job) => source.Type switch
    {
        ConditionType.Aura => MeasureAura(source, full),
        ConditionType.Cooldown => MeasureCooldown(source, full),
        ConditionType.Gauge => MeasureGauge(source, full, showEmpty, job),
        _ => BarValue.No(Lang.Of("Pick what it follows.")),
    };

    // Trackers: without its conditions and "show when".
    public BarValue Measure(Tracker tracker, string job) => Measure(tracker.Source, tracker.Full, false, job);

    // All conditions of a list, joined by their AND/OR.
    public GlowResult EvaluateAll(List<RuleCondition> conditions) => EvaluateList(conditions, "");

    // The picture of what a tracker follows, also while it is not there. 0 = none.
    public uint PictureOf(RuleCondition source)
    {
        switch (source.Type)
        {
            case ConditionType.Aura:
                return source.StatusId > 0 ? StatusPicture(source.StatusId) : GetStatusIds(source.StatusName).Select(StatusPicture).FirstOrDefault(i => i > 0);
            case ConditionType.Cooldown:
                var id = ResolveActionId(source);
                var manager = ActionManager.Instance();
                return id == 0 ? 0 : ActionPicture(source.FollowActionChanges && manager != null ? manager->GetAdjustedActionId(id) : id);
            default:
                return 0;
        }
    }

    // By name: an action first (those of players before others), then a status.
    public uint PictureOf(string name)
    {
        var actions = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>();
        var action = GetActionIds(name).OrderByDescending(i => actions.GetRowOrDefault(i)?.IsPlayerAction ?? false).Select(ActionPicture).FirstOrDefault(i => i > 0);
        return action > 0 ? action : GetStatusIds(name).Select(StatusPicture).FirstOrDefault(i => i > 0);
    }

    private static uint StatusPicture(uint id) => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>().GetRowOrDefault(id)?.Icon ?? 0;
    private static uint ActionPicture(uint id) => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(id)?.Icon ?? 0;

    private readonly Dictionary<string, float> lastFull = [];

    private BarValue MeasureAura(RuleCondition c, float wantedFull)
    {
        HashSet<uint> ids = c.StatusId > 0 ? [c.StatusId] : GetStatusIds(c.StatusName);
        if (ids.Count == 0)
            return BarValue.No(c.StatusName == "" ? Lang.Of("Type the name of the buff or debuff.") : Lang.With($"There is no buff or debuff named \"{c.StatusName}\"."));
        var label = c.StatusName != "" ? c.StatusName : $"{Lang.Of("status")} {c.StatusId}";

        var player = Plugin.ObjectTable.LocalPlayer!;
        // How long it usually lasts, for while it is not there: the last time it was seen, or its fixed maximum.
        var key = $"{c.StatusId}|{c.StatusName}|{c.OnlyMine}";
        var usual = wantedFull > 0f ? wantedFull : lastFull.TryGetValue(key, out var seen) ? seen : ids.Max(LongestDurations.Of);
        IBattleChara who = player;
        if (c.AuraOn == AuraOwner.Target)
        {
            if (Plugin.TargetManager.Target is not IBattleChara target || target.IsDead)
                return BarValue.No(Lang.Of("No living target.")) with { Known = true, Full = usual, IsTime = true };
            if (!TargetKindMatches(target, c.TargetKind))
                return BarValue.No(Lang.Of("The target is not of the chosen kind.")) with { Known = true, Full = usual, IsTime = true };
            who = target;
        }

        var watched = DebuffReader.Watch(who.GameObjectId, key);

        // The one that lasts longest, if there are several.
        var found = false;
        float left = 0f;
        uint statusId = 0, source = 0;
        uint icon = 0;
        int stacks = 0, maxStacks = 0;
        foreach (var status in who.StatusList)
        {
            if (!ids.Contains(status.StatusId) || (c.OnlyMine && status.SourceId != player.EntityId))
                continue;
            // Just applied: the game shows the time as a negative number for a moment.
            var time = status.GameData.ValueNullable is { IsPermanent: true } ? 0f : MathF.Abs(status.RemainingTime);
            if (found && time <= left)
                continue;
            (found, left, statusId, source) = (true, time, status.StatusId, status.SourceId);
            if (status.GameData.ValueNullable is { } data)
                (icon, maxStacks, stacks) = (data.Icon, data.MaxStacks, data.MaxStacks > 1 ? Math.Clamp((int)status.Param, 1, data.MaxStacks) : 0);
        }

        if (!found)
            return BarValue.NotThere(Lang.With($"{label} is missing on {(c.AuraOn == AuraOwner.Player ? Lang.Of("you") : Lang.Of("the target"))}."), full: usual);
        if (left <= 0f)
            return new BarValue(true, 1f, 1f, false, Lang.With($"{label} has no timer (a bar is full, a text stays empty)."), icon, stacks, maxStacks, true);

        var full = wantedFull > 0f ? wantedFull : DebuffReader.FullTimeOf(who.GameObjectId, statusId, source, left, watched);
        if (wantedFull <= 0f)
            lastFull[key] = full;
        return new BarValue(true, left, full, true, Lang.With($"{label}: {left:0.0}s of {full:0.#}s."), icon, stacks, maxStacks, true);
    }

    private BarValue MeasureCooldown(RuleCondition c, float wantedFull)
    {
        var id = ResolveActionId(c);
        if (id == 0)
            return BarValue.No(c.ActionName == "" ? Lang.Of("Type the name of the action.") : Lang.With($"No action named \"{c.ActionName}\" found."));
        var manager = ActionManager.Instance();
        if (manager == null)
            return BarValue.No(Lang.Of("Action manager not available."));
        if (c.FollowActionChanges)
            id = manager->GetAdjustedActionId(id);

        var (maxCharges, charges, remaining, perCharge) = ReadCooldown(manager, id);
        var stacks = maxCharges > 1 ? (int)MathF.Floor(charges + 0.001f) : 0;
        if (remaining <= 0f)
            return BarValue.NotThere(Lang.With($"{ActionNameOf(id)} is not on cooldown."), stacks, wantedFull > 0f ? wantedFull : ActionManager.GetAdjustedRecastTime(ActionType.Action, id, true) / 1000f);
        var full = wantedFull > 0f ? wantedFull : perCharge;
        return new BarValue(true, remaining, full, true, Lang.With($"{ActionNameOf(id)}: {remaining:0.0}s of {full:0.#}s."), Stacks: stacks, Known: true);
    }

    private static BarValue MeasureGauge(RuleCondition source, float wantedFull, bool showEmpty, string job)
    {
        var field = source.GaugeField;
        if (ReadGauge(job, field, out _) is not { } value)
            return BarValue.No(Lang.Of("This resource cannot be read right now."));
        var full = wantedFull > 0f ? wantedFull : AutomaticFull(field);
        var isTime = GaugeValuesFor(job).Find(v => v.Field == field) is { IsMilliseconds: true };
        if (value <= 0f && !showEmpty)
            return BarValue.NotThere(Lang.Of("The resource is at 0."), full: full, isTime: isTime);
        return new BarValue(true, value, full, isTime, Lang.With($"{GaugeLabel(job, field)}: {value:0.#} of {full:0.#}."), Stacks: isTime ? 0 : (int)value, Known: true);
    }

    // The game data has no maximum for job gauges: most go to 100.
    private static float AutomaticFull(string field)
        => field == ManaField ? MathF.Max(1f, Plugin.ObjectTable.LocalPlayer?.MaxMp ?? 10000f) : 100f;

    // Action names, comma separated -> all their IDs.
    public HashSet<uint> ActionIdsOf(string names)
        => [.. names.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).SelectMany(GetActionIds)];
}
