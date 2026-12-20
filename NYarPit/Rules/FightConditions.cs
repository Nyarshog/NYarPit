using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace NYarPit;

// Conditions about the fight: in combat, how many enemies are close, health. Only reads.
public unsafe partial class RuleEngine
{
    private const uint AutoAttack = 7; // sheet Action: "attack" (checked 2026-12-19). What it can be used on is an enemy, also one that does not attack first
    private const int CountEveryMs = 100;

    private readonly List<(Vector3 Place, float Radius, bool Fighting)> enemies = [];
    private long enemiesReadAt;

    private static GlowResult EvaluateCombat(RuleCondition c)
    {
        var fighting = Plugin.Condition[ConditionFlag.InCombat];
        return new GlowResult(fighting == (c.CombatState == CombatState.InCombat), fighting ? Lang.Of("You are in combat.") : Lang.Of("You are not in combat."));
    }

    private static GlowResult EvaluateHealth(RuleCondition c)
    {
        if (WhoOf(c, out var why) is not { } who)
            return new GlowResult(false, why);
        if (who.MaxHp == 0)
            return new GlowResult(false, Lang.Of("Health not known."));
        var percent = 100f * who.CurrentHp / who.MaxHp;
        return new GlowResult(Matches(percent, c.HealthCompare, c.HealthPercent),
            Lang.With($"{(c.AuraOn == AuraOwner.Player ? Lang.Of("My HP") : Lang.Of("HP of the target"))}: {percent:0.#}% (wanted {Symbol(c.HealthCompare)} {c.HealthPercent:0.#}%)."));
    }

    private GlowResult EvaluateEnemies(RuleCondition c)
    {
        Vector3 middle;
        if (c.EnemiesAround == AuraOwner.Player)
            middle = Plugin.ObjectTable.LocalPlayer!.Position;
        else if (Plugin.TargetManager.Target is IBattleChara { IsDead: false } target)
            middle = target.Position;
        else
            return new GlowResult(false, Lang.Of("No living target."));

        ReadEnemies();
        var count = 0;
        foreach (var (place, radius, fighting) in enemies)
        {
            // As the game does for an action with this radius: up to the edge of the enemy, height does not count.
            var away = Vector2.Distance(new Vector2(place.X, place.Z), new Vector2(middle.X, middle.Z)) - radius;
            if (away <= c.EnemyRange && (fighting || !c.OnlyFighting))
                count++;
        }
        return new GlowResult(Matches(count, c.EnemyCompare, c.EnemyCount),
            Lang.With($"Enemies within {c.EnemyRange:0.#} yalms of {(c.EnemiesAround == AuraOwner.Player ? Lang.Of("you") : Lang.Of("the target"))}{(c.OnlyFighting ? Lang.Of(", in combat") : "")}: {count} (wanted {Symbol(c.EnemyCompare)} {c.EnemyCount})."));
    }

    // Shared by all rules: the list is gone through ten times a second, and only if a rule asks.
    private void ReadEnemies()
    {
        var now = Environment.TickCount64;
        if (now - enemiesReadAt < CountEveryMs)
            return;
        enemiesReadAt = now;
        enemies.Clear();
        foreach (var thing in Plugin.ObjectTable)
            if (thing is IBattleChara { IsDead: false, IsTargetable: true } who && who.Address != 0 && ActionManager.CanUseActionOnTarget(AutoAttack, (GameObject*)who.Address))
                enemies.Add((who.Position, who.HitboxRadius, who.StatusFlags.HasFlag(StatusFlags.InCombat)));
    }
}
