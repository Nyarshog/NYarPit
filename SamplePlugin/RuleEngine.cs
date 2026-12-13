using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.JobGauge.Types;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using LuminaAction = Lumina.Excel.Sheets.Action;
using LuminaStatus = Lumina.Excel.Sheets.Status;

namespace SamplePlugin;

public readonly record struct GlowResult(bool ShouldGlow, string Explanation);

public unsafe class RuleEngine
{
    // Names are looked up in the game data once and remembered.
    private readonly Dictionary<string, HashSet<uint>> statusIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<uint>> actionIds = new(StringComparer.OrdinalIgnoreCase);

    public static string CurrentJob()
    {
        var playerState = Plugin.PlayerState;
        if (!playerState.IsLoaded || !playerState.ClassJob.IsValid)
            return "";
        return playerState.ClassJob.Value.Abbreviation.ToString();
    }

    private HashSet<uint> GetStatusIds(string name)
    {
        if (statusIds.TryGetValue(name, out var cached))
            return cached;

        var ids = new HashSet<uint>();
        foreach (var row in Plugin.DataManager.GetExcelSheet<LuminaStatus>())
        {
            if (string.Equals(row.Name.ToString(), name, StringComparison.OrdinalIgnoreCase))
                ids.Add(row.RowId);
        }

        statusIds[name] = ids;
        return ids;
    }

    private HashSet<uint> GetActionIds(string name)
    {
        if (actionIds.TryGetValue(name, out var cached))
            return cached;

        var ids = new HashSet<uint>();
        foreach (var row in Plugin.DataManager.GetExcelSheet<LuminaAction>())
        {
            if (row.IsPlayerAction && !row.IsPvP &&
                string.Equals(row.Name.ToString(), name, StringComparison.OrdinalIgnoreCase))
                ids.Add(row.RowId);
        }

        actionIds[name] = ids;
        return ids;
    }

    public GlowResult Evaluate(GlowRule rule)
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return new GlowResult(false, "Not logged in.");

        if (CurrentJob() != rule.Job)
            return new GlowResult(false, $"Not on {rule.Job}.");

        return rule.Condition switch
        {
            ConditionType.TargetStatusMissingOrExpiring => EvaluateTargetStatus(rule),
            ConditionType.ActionOffCooldown => EvaluateCooldown(rule),
            ConditionType.ReaperSoulAtLeast => EvaluateSoul(rule),
            _ => new GlowResult(false, "Unknown condition."),
        };
    }

    private GlowResult EvaluateTargetStatus(GlowRule rule)
    {
        var player = Plugin.ObjectTable.LocalPlayer!;

        var ids = GetStatusIds(rule.StatusName);
        if (ids.Count == 0)
            return new GlowResult(false, $"No status named \"{rule.StatusName}\" found (is the client in English?).");

        var target = Plugin.TargetManager.Target;
        if (target == null)
            return new GlowResult(false, "No target.");

        if (target is not IBattleChara enemy || enemy.ObjectKind != ObjectKind.BattleNpc || enemy.IsDead)
            return new GlowResult(false, "Target is not a living enemy.");

        float? remaining = null;
        foreach (var status in enemy.StatusList)
        {
            if (!ids.Contains(status.StatusId))
                continue;

            // Only count the one applied by us.
            if (status.SourceId != player.EntityId)
                continue;

            remaining = status.RemainingTime;
            break;
        }

        if (remaining == null)
            return new GlowResult(true, $"{rule.StatusName} is missing on the target.");

        if (remaining <= rule.Threshold)
            return new GlowResult(true, $"{rule.StatusName} has {remaining:0.0}s left (threshold {rule.Threshold:0}s).");

        return new GlowResult(false, $"{rule.StatusName} has {remaining:0.0}s left, fine for now.");
    }

    private GlowResult EvaluateCooldown(GlowRule rule)
    {
        var ids = GetActionIds(rule.ActionName);
        if (ids.Count == 0)
            return new GlowResult(false, $"No action named \"{rule.ActionName}\" found (is the client in English?).");

        var manager = ActionManager.Instance();
        if (manager == null)
            return new GlowResult(false, "Action manager not available.");

        foreach (var id in ids)
        {
            if (manager->IsActionOffCooldown(ActionType.Action, id))
                return new GlowResult(true, $"{rule.ActionName} is off cooldown.");
        }

        return new GlowResult(false, $"{rule.ActionName} is on cooldown.");
    }

    private static GlowResult EvaluateSoul(GlowRule rule)
    {
        var soul = Plugin.JobGauges.Get<RPRGauge>().Soul;
        if (soul >= rule.Threshold)
            return new GlowResult(true, $"Soul gauge is {soul} (needs {rule.Threshold:0}).");

        return new GlowResult(false, $"Soul gauge is {soul} (needs {rule.Threshold:0}).");
    }
}
