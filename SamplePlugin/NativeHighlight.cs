using System;
using System.Collections.Generic;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace SamplePlugin;

public unsafe class NativeHighlight : IDisposable
{
    private delegate byte IsActionHighlightedDelegate(ActionManager* manager, ActionType actionType, uint actionId);

    private readonly Plugin plugin;
    private readonly Hook<IsActionHighlightedDelegate>? hook;
    private readonly HashSet<uint> loggedForced = new();
    private readonly HashSet<uint> loggedSuppressed = new();

    // Both sets are replaced as a whole each frame, so the hook never sees a half-built set.
    private HashSet<uint> forced = new();     // always show the ants
    private HashSet<uint> suppressed = new(); // never show the ants (rule says no)

    public NativeHighlight(Plugin plugin)
    {
        this.plugin = plugin;

        try
        {
            hook = Plugin.GameInterop.HookFromAddress<IsActionHighlightedDelegate>(
                (nint)ActionManager.MemberFunctionPointers.IsActionHighlighted, Detour);
            hook.Enable();
            Plugin.Framework.Update += OnUpdate;
            Plugin.Log.Information("Native highlight hook enabled.");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Could not enable the native highlight hook. Game highlight mode will not work.");
        }
    }

    private byte Detour(ActionManager* manager, ActionType actionType, uint actionId)
    {
        var original = hook!.Original(manager, actionType, actionId);

        try
        {
            if (actionType == ActionType.Action)
            {
                if (forced.Contains(actionId))
                {
                    if (loggedForced.Add(actionId))
                        Plugin.Log.Information($"Native highlight forced ON for action {actionId}.");
                    return 1;
                }

                if (suppressed.Contains(actionId))
                {
                    if (loggedSuppressed.Add(actionId))
                        Plugin.Log.Information($"Native highlight forced OFF for action {actionId}.");
                    return 0;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Error in highlight hook.");
        }

        return original;
    }

    private readonly HashSet<string> loggedMissing = new(StringComparer.OrdinalIgnoreCase);

    // Accepts one or several action names separated by commas or semicolons.
    private List<uint> ResolveIds(string names)
    {
        var result = new List<uint>();
        var parts = names.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var name in parts)
        {
            var ids = plugin.RuleEngine.GetActionIds(name);
            if (ids.Count == 0 && loggedMissing.Add(name))
                Plugin.Log.Warning($"No action named \"{name}\" found for native highlight.");

            result.AddRange(ids);
        }

        return result;
    }
    private void OnUpdate(IFramework framework)
    {
        var nextForced = new HashSet<uint>();
        var nextSuppressed = new HashSet<uint>();
        var job = RuleEngine.CurrentJob();

        if (job != "")
        {
            foreach (var rule in plugin.Configuration.Rules)
            {
                if (!rule.Enabled || rule.Mode != GlowMode.GameHighlight || rule.Job != job)
                    continue;

                if (rule.HighlightActionName == "")
                    continue;

                var shouldGlow = plugin.HotbarGlow.ForceGlowTest || plugin.RuleEngine.Evaluate(rule).ShouldGlow;

                if (shouldGlow)
                {
                    foreach (var id in ResolveIds(rule.HighlightActionName))
                        nextForced.Add(id);
                }
                else if (rule.ReplaceGameHighlight)
                {
                    foreach (var id in ResolveIds(rule.HighlightActionName))
                        nextSuppressed.Add(id);
                }
            }
        }

        // If any rule wants the ants on, that wins over a rule that wants them off.
        foreach (var id in nextForced)
            nextSuppressed.Remove(id);

        forced = nextForced;
        suppressed = nextSuppressed;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        hook?.Dispose();
    }
}
