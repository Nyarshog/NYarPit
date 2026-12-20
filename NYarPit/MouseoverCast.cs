using System;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace NYarPit;

// Misc.: "Auto mouseover cast". An action you press goes to the character under the mouse, if it can be used on that one.
// Otherwise (a harmful action on a friend, a heal on an enemy, nobody under the mouse) it goes to your target as always.
//
// Hooks the game's ActionManager.UseAction and only changes WHO the action is for. It never uses an action by itself, and
// the game still does all its own checks (range, cooldown, MP). The hook only runs while the option is on.
public sealed unsafe class MouseoverCast : IDisposable
{
    private const uint AutoAttack = 1; // ActionCategory

    private readonly Plugin plugin;
    private readonly Hook<ActionManager.Delegates.UseAction>? hook;
    private bool loggedError;

    // For the settings window: what happened with the last action pressed.
    public string Last { get; private set; } = "";
    public bool Failed => hook == null;

    public MouseoverCast(Plugin plugin)
    {
        this.plugin = plugin;
        try
        {
            hook = Hooks.At<ActionManager.Delegates.UseAction>((nint)ActionManager.MemberFunctionPointers.UseAction, Detour);
            Plugin.Framework.Update += OnUpdate;
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "MouseoverCast: could not make the hook. Auto mouseover cast will not work.");
        }
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        hook?.Dispose();
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("MouseoverCast.OnUpdate");
        var wanted = plugin.Configuration.MiscEnabled && plugin.Configuration.MiscMouseoverCast;
        if (hook == null || hook.IsEnabled == wanted)
            return;
        if (wanted)
            hook.Enable();
        else
            hook.Disable();
        Last = "";
    }

    private bool Detour(ActionManager* manager, ActionType actionType, uint actionId, ulong targetId, uint extraParam, ActionManager.UseActionMode mode, uint comboRouteId, bool* outOptAreaTargeted)
    {
        try
        {
            // Pressed just now. Not a queued action (its target was chosen when it was pressed) and not a macro (it names its own target).
            if (mode == ActionManager.UseActionMode.None && actionType == ActionType.Action && HoveredFor(manager->GetAdjustedActionId(actionId)) is var hovered && hovered != null)
                targetId = hovered->GetGameObjectId();
        }
        catch (Exception ex)
        {
            if (!loggedError)
                Plugin.Log.Error(ex, "MouseoverCast: choosing the target failed.");
            loggedError = true;
        }
        return hook!.Original(manager, actionType, actionId, targetId, extraParam, mode, comboRouteId, outOptAreaTargeted);
    }

    // The character under the mouse if this action can be used on it. Null: leave the target alone.
    private GameObject* HoveredFor(uint actionId)
    {
        if (Plugin.DataManager.GetExcelSheet<LuminaAction>().GetRowOrDefault(actionId) is not { } action || !TakesTarget(action))
            return null;

        // The interface first (party list), then nameplates, then the character itself.
        var pronouns = PronounModule.Instance();
        var targets = TargetSystem.Instance();
        var hovered = pronouns == null ? null : pronouns->UiMouseOverTarget;
        if (hovered == null && plugin.UnitFrames.Hovered is { } onFrame)
            hovered = (GameObject*)onFrame.Address; // our own unit frames
        if (hovered == null && targets != null)
            hovered = targets->MouseOverNameplateTarget != null ? targets->MouseOverNameplateTarget : targets->MouseOverTarget;
        if (hovered == null)
        {
            Last = Lang.With($"{action.Name}: nobody under the mouse, normal target.");
            return null;
        }

        var fits = LifeFits(action.DeadTargetBehaviour, hovered->IsDead()) && ActionManager.CanUseActionOnTarget(actionId, hovered);
        Last = fits ? Lang.With($"{action.Name}: on {hovered->NameString}, under the mouse.") : Lang.With($"{action.Name}: cannot be used on {hovered->NameString}, normal target.");
        return fits ? hovered : null;
    }

    // Not for actions that are only for yourself, placed on the ground, or auto-attacks.
    public static bool TakesTarget(LuminaAction action)
        => !action.TargetArea && action.ActionCategory.RowId != AutoAttack
           && (action.CanTargetHostile || action.CanTargetParty || action.CanTargetAlliance || action.CanTargetAlly || action.CanTargetOwnPet || action.CanTargetPartyPet);

    // From the Action sheet: 1 = only on the dead (Raise and the like), 0 = only on the living.
    public static bool LifeFits(int deadTargetBehaviour, bool isDead) => deadTargetBehaviour switch
    {
        0 => !isDead,
        1 => isDead,
        _ => true,
    };
}
