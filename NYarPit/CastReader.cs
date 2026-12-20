using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace NYarPit;

// What a character is casting right now (seconds).
public readonly record struct ShownCast(string Name, float Current, float Total, bool Interruptible);

// Reads casts. Only reads.
public static class CastReader
{
    private static readonly Dictionary<(byte Type, uint Id), string> Names = [];

    public static ShownCast? Read(IBattleChara owner)
    {
        if (!owner.IsCasting || owner.TotalCastTime <= 0f || owner.IsDead)
            return null;
        return new ShownCast(NameOf(owner.CastActionType, owner.CastActionId), Math.Clamp(owner.CurrentCastTime, 0f, owner.TotalCastTime), owner.TotalCastTime, owner.IsCastInterruptible);
    }

    // Made-up casts for setting up the look: one that cannot be interrupted, then one that can, over and over.
    public static ShownCast ReadTest(float secondsAhead = 0f)
    {
        const float Total = 5f;
        var time = (float)((Environment.TickCount64 / 1000.0 + secondsAhead) % (2 * Total));
        return time < Total
            ? new ShownCast(Lang.Of("Test Cast"), time, Total, false)
            : new ShownCast(Lang.Of("Interruptible Test Cast"), time - Total, Total, true);
    }

    private static string NameOf(byte type, uint id)
    {
        if (Names.TryGetValue((type, id), out var kept))
            return kept;

        var data = Plugin.DataManager;
        var name = (ActionType)type switch
        {
            // High quality items are the item's number + 1,000,000.
            ActionType.Item => data.GetExcelSheet<Item>().GetRowOrDefault(id % 1_000_000)?.Name.ExtractText(),
            ActionType.EventItem => data.GetExcelSheet<EventItem>().GetRowOrDefault(id)?.Name.ExtractText(),
            ActionType.Mount => data.GetExcelSheet<Mount>().GetRowOrDefault(id)?.Singular.ExtractText(),
            ActionType.Companion => data.GetExcelSheet<Companion>().GetRowOrDefault(id)?.Singular.ExtractText(),
            ActionType.Ornament => data.GetExcelSheet<Ornament>().GetRowOrDefault(id)?.Singular.ExtractText(),
            _ => data.GetExcelSheet<LuminaAction>().GetRowOrDefault(id)?.Name.ExtractText(),
        } ?? "";

        // New fights: the game fills some names in later ("_rsv_..."). Do not keep those.
        if (name.StartsWith("_rsv", StringComparison.Ordinal))
            return "";
        if (name.Length > 0)
            name = char.ToUpperInvariant(name[0]) + name[1..];
        return Names[(type, id)] = name;
    }
}
