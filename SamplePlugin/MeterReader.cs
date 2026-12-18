using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Network;

using BattleNpcSubKind = Dalamud.Game.ClientState.Objects.Enums.BattleNpcSubKind;

namespace SamplePlugin;

// Meter: counts the damage and healing of you, your party and your alliance (MeterFight adds it up).
//
// Two hooks that only READ what the server tells the game, and always pass it on unchanged. They only run while the module is on.
//  - ActionEffectHandler.Receive: what an action did to each target.
//  - PacketDispatcher.HandleActorControlPacket, messages 0x604 (healing over time) and 0x605 (damage over time), checked in
//    the game's program file (B3DAD2, B3DB18, 2026-12-16): first value = the status, second = the amount, third = who (only
//    sure for effects on the ground). The game sends one amount for ALL effects over time on a target together, status 0:
//    that is divided over the effects the target has, by their strength, so it is an estimate.
public sealed unsafe class MeterReader : IDisposable
{
    private const uint Nobody = 0xE0000000, HealOverTime = 0x604, DamageOverTime = 0x605;
    private const int ReadGroupEveryMs = 500, KeepEffectsMs = 5000, MostRemembered = 200;

    // The numbers of one effect inside an action (the game's own effect types).
    private const byte Damage = 3, Heal = 4, BlockedDamage = 5, ParriedDamage = 6;
    private const byte LargeAmount = 0x40, FromTarget = 0x20;

    private static readonly GroupFrame Everyone = new() { ShowMe = true, ShowAlone = true, ShowChocobo = false };

    private readonly Plugin plugin;
    private readonly Hook<ActionEffectHandler.Delegates.Receive>? actionHook;
    private readonly Hook<PacketDispatcher.Delegates.HandleActorControlPacket>? controlHook;
    private readonly Dictionary<uint, MeterPerson> group = [];
    // The effects over time last seen on a target: the last amount can come when they are gone already.
    private readonly Dictionary<(uint Target, MeterKind Kind), (long At, List<(uint Source, int Weight)> Effects)> remembered = [];
    private long groupReadAt;
    private bool logged;

    public MeterFight Fight { get; } = new();
    public bool Failed => actionHook == null || controlHook == null;

    public MeterReader(Plugin plugin)
    {
        this.plugin = plugin;
        try
        {
            actionHook = Plugin.GameInterop.HookFromAddress<ActionEffectHandler.Delegates.Receive>((nint)ActionEffectHandler.MemberFunctionPointers.Receive, OnAction);
            controlHook = Plugin.GameInterop.HookFromAddress<PacketDispatcher.Delegates.HandleActorControlPacket>((nint)PacketDispatcher.MemberFunctionPointers.HandleActorControlPacket, OnControl);
            Plugin.Framework.Update += OnUpdate;
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Meter: could not make the hooks. The meter will not count anything.");
        }
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        actionHook?.Dispose();
        controlHook?.Dispose();
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("MeterReader.OnUpdate");
        try
        {
            var wanted = plugin.Configuration.MeterEnabled && Plugin.ObjectTable.LocalPlayer != null;
            Switch(actionHook, wanted);
            Switch(controlHook, wanted);
            if (!wanted || Plugin.ObjectTable.LocalPlayer is not { } me)
                return;
            var now = Environment.TickCount64;
            if (now - groupReadAt >= ReadGroupEveryMs)
                ReadGroup(me, now);
            var iFight = Plugin.Condition[ConditionFlag.InCombat];
            Fight.Update(now, iFight, me.CurrentHp == 0, !iFight && Fight.Active && OthersFight(me.EntityId));
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    private static void Switch<T>(Hook<T>? hook, bool on) where T : Delegate
    {
        if (hook == null || hook.IsEnabled == on)
            return;
        if (on)
            hook.Enable();
        else
            hook.Disable();
    }

    private bool OthersFight(uint me)
        => group.Keys.Any(id => id != me && Plugin.ObjectTable.SearchByEntityId(id) is ICharacter { CurrentHp: > 0 } c && c.StatusFlags.HasFlag(StatusFlags.InCombat));

    // Someone who left or moved away keeps their line: MeterFight has its own copy.
    private void ReadGroup(IPlayerCharacter me, long now)
    {
        groupReadAt = now;
        group.Clear();
        var others = GroupReader.Alliance(Everyone, me);
        var own = others.Count > 0 ? GroupReader.OwnLetterIcon() : 0;
        foreach (var other in others)
            Put(other, GroupReader.LetterIcon(other.Block, false));
        foreach (var member in GroupReader.Party(Everyone, me))
            Put(member, own);

        void Put(GroupMember member, uint letter)
        {
            if (member.EntityId is not (0 or Nobody))
                group[member.EntityId] = new MeterPerson(member.Values.Name, member.Values.Job, letter);
        }
    }

    // Who it counts for: a group member, or the owner of a pet. 0: nobody we count. A chocobo is not its owner's damage.
    private uint PersonOf(uint id, GameObject* thing = null)
    {
        if (group.ContainsKey(id))
            return id;
        if (id is 0 or Nobody)
            return 0;
        var owner = thing != null ? thing->OwnerId : Plugin.ObjectTable.SearchByEntityId(id)?.OwnerId ?? 0;
        if (!group.ContainsKey(owner))
            return 0;
        return Plugin.ObjectTable.SearchByEntityId(id) is IBattleNpc { BattleNpcKind: BattleNpcSubKind.Buddy } ? 0 : owner;
    }

    private void Add(uint person, MeterKind kind, long amount)
    {
        if (group.TryGetValue(person, out var who))
            Fight.Add(Environment.TickCount64, person, who, kind, amount);
    }

    private void OnAction(uint casterEntityId, Character* casterPtr, Vector3* targetPos, ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects, GameObjectId* targetEntityIds)
    {
        using var measured = SpeedTest.Of("MeterReader.OnAction");
        try
        {
            ReadAction(casterEntityId, casterPtr, header, effects, targetEntityIds);
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
        actionHook!.Original(casterEntityId, casterPtr, targetPos, header, effects, targetEntityIds);
    }

    private void ReadAction(uint casterId, Character* caster, ActionEffectHandler.Header* header, ActionEffectHandler.TargetEffects* effects, GameObjectId* targets)
    {
        if (header == null || effects == null || targets == null)
            return;
        var person = PersonOf(casterId, (GameObject*)caster);
        for (var i = 0; i < Math.Min((int)header->NumTargets, 32); i++)
        {
            var target = targets[i].ObjectId;
            foreach (ref readonly var effect in effects[i].Effects)
            {
                var amount = (long)effect.Value + ((effect.Param4 & LargeAmount) != 0 ? effect.Param3 << 16 : 0);
                switch (effect.Type)
                {
                    case Damage or BlockedDamage or ParriedDamage when (effect.Param4 & FromTarget) != 0:
                        // Struck back by the target (Damnation and the like): the target's damage.
                        if (person == 0)
                            Add(PersonOf(target), MeterKind.Damage, amount);
                        break;
                    case Damage or BlockedDamage or ParriedDamage:
                        // Not what someone does to themselves or to us.
                        if (person != 0 && PersonOf(target) == 0)
                            Add(person, MeterKind.Damage, amount);
                        break;
                    case Heal:
                        Add(person, MeterKind.Healing, amount);
                        break;
                }
            }
        }
    }

    private void OnControl(uint entityId, uint category, uint arg1, uint arg2, uint arg3, uint arg4, uint arg5, uint arg6, uint arg7, uint arg8, GameObjectId targetId, bool isRecorded)
    {
        using var measured = SpeedTest.Of("MeterReader.OnControl");
        try
        {
            if (category == DamageOverTime && PersonOf(entityId) == 0)
                ReadOverTime(entityId, MeterKind.Damage, arg1, arg2, arg3);
            else if (category == HealOverTime)
                ReadOverTime(entityId, MeterKind.Healing, arg1, arg2, arg3);
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
        controlHook!.Original(entityId, category, arg1, arg2, arg3, arg4, arg5, arg6, arg7, arg8, targetId, isRecorded);
    }

    private void ReadOverTime(uint target, MeterKind kind, uint status, uint amount, uint source)
    {
        // On the ground, or a single effect: the game says whose it is.
        if (status != 0 && PersonOf(source) is var person and not 0)
        {
            Add(person, kind, amount);
            return;
        }

        var now = Environment.TickCount64;
        var effects = new List<(uint Source, int Weight)>();
        if (Plugin.ObjectTable.SearchByEntityId(target) is IBattleChara character)
        {
            foreach (var found in character.StatusList)
            {
                if (status != 0 && found.StatusId == status)
                {
                    Add(PersonOf(found.SourceId), kind, amount);
                    return;
                }
                if (OverTimeStrength.Of(found.StatusId, kind) is var weight and not 0)
                    effects.Add((found.SourceId, weight));
            }
        }
        // Named, but the target does not have it and nobody we count did it.
        if (status != 0)
            return;

        if (effects.Count > 0)
        {
            if (remembered.Count > MostRemembered)
                remembered.Clear();
            remembered[(target, kind)] = (now, effects);
        }
        else if (remembered.TryGetValue((target, kind), out var before) && now - before.At < KeepEffectsMs)
        {
            effects = before.Effects;
        }
        // Also over the effects of people we do not count: their part is not ours.
        var parts = MeterFight.Split(amount, effects.Select(e => e.Weight).ToArray());
        for (var i = 0; i < parts.Length; i++)
            Add(PersonOf(effects[i].Source), kind, parts[i]);
    }

    private void LogOnce(Exception ex)
    {
        if (!logged)
            Plugin.Log.Error(ex, "Meter: counting failed.");
        logged = true;
    }
}
