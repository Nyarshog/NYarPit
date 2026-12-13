using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Lumina.Excel.Sheets;

namespace SamplePlugin;

public readonly record struct GlowResult(bool ShouldGlow, string Explanation);

public class ReaperRules
{
    private const string DeathsDesignName = "Death's Design";
    private readonly HashSet<uint> deathsDesignIds = new();

    public ReaperRules()
    {
        // Find every status in the game data called "Death's Design" (no hard-coded IDs).
        var sheet = Plugin.DataManager.GetExcelSheet<Status>();
        foreach (var row in sheet)
        {
            if (row.Name.ToString() == DeathsDesignName)
                deathsDesignIds.Add(row.RowId);
        }

        Plugin.Log.Information($"Found {deathsDesignIds.Count} status(es) named {DeathsDesignName}");
    }

    public GlowResult Evaluate(float thresholdSeconds)
    {
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null)
            return new GlowResult(false, "Not logged in.");

        if (deathsDesignIds.Count == 0)
            return new GlowResult(false, "Could not find Death's Design in the game data (is the game client in English?).");

        var target = Plugin.TargetManager.Target;
        if (target == null)
            return new GlowResult(false, "No target.");

        if (target is not IBattleChara enemy || enemy.ObjectKind != ObjectKind.BattleNpc || enemy.IsDead)
            return new GlowResult(false, "Target is not a living enemy.");

        float? remaining = null;
        foreach (var status in enemy.StatusList)
        {
            if (!deathsDesignIds.Contains(status.StatusId))
                continue;

            // Only count the one applied by us, not another Reaper's.
            if (status.SourceId != player.EntityId)
                continue;

            remaining = status.RemainingTime;
            break;
        }

        if (remaining == null)
            return new GlowResult(true, "Death's Design is missing on the target.");

        if (remaining <= thresholdSeconds)
            return new GlowResult(true, $"Death's Design has {remaining:0.0}s left (threshold {thresholdSeconds:0}s).");

        return new GlowResult(false, $"Death's Design has {remaining:0.0}s left, fine for now.");
    }
}
