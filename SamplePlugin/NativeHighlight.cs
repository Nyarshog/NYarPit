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
            Plugin.Log.Information("Native highlight hook enabled.");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Could not enable the native highlight hook. Game highlight mode will not work.");
        }
        Plugin.Framework.Update += OnUpdate; // also without the hook: our own images do not need it
    }

    private byte Detour(ActionManager* manager, ActionType actionType, uint actionId)
    {
        var original = hook!.Original(manager, actionType, actionId);
        using var measured = SpeedTest.Of("NativeHighlight.Detour");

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

            // Hotbars > Misc. "Disable the game's ants": anything our rules did not force stays off.
            if (plugin.Configuration.DisableGameAnts && plugin.Configuration.HotbarsEnabled)
                return 0;
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Error in highlight hook.");
        }

        return original;
    }

    private readonly HashSet<string> loggedMissing = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTime> missingSince = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> seenThisFrame = new(StringComparer.OrdinalIgnoreCase);

    // Accepts one or several action names separated by commas or semicolons.
    // all: also those above your level (Ants & Glows: "Block rules...").
    private List<uint> ResolveIds(string names, bool all = true)
    {
        if (!all && plugin.Configuration.BlockGlowAboveLevel && !plugin.HotbarGlow.ForceGlowTest)
            return ResolveIds(names).FindAll(RuleEngine.ReachesLevel);

        var result = new List<uint>();
        foreach (var name in RuleEngine.SplitNames(names))
        {
            var ids = plugin.RuleEngine.GetActionIds(name);
            seenThisFrame.Add(name);

            if (ids.Count > 0)
            {
                missingSince.Remove(name);
                result.AddRange(ids);
                continue;
            }

            // Only complain if the name stays unresolved for a few seconds (not while typing).
            if (!missingSince.TryGetValue(name, out var since))
                missingSince[name] = DateTime.UtcNow;
            else if (DateTime.UtcNow - since > TimeSpan.FromSeconds(5) && loggedMissing.Add(name))
                Plugin.Log.Warning($"No action named \"{name}\" found for native highlight.");
        }

        return result;
    }
    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("NativeHighlight.OnUpdate");
        seenThisFrame.Clear();

        var nextForced = new HashSet<uint>();
        var nextSuppressed = new HashSet<uint>();
        var tint = new Dictionary<(int Hotbar, int Slot), (int Priority, AppearancePreset Preset)>();
        var images = new Dictionary<(int Hotbar, int Slot), (int Priority, AppearancePreset Preset)>();
        var job = RuleEngine.CurrentJob();

        if (job != "" && plugin.Configuration.HotbarsEnabled)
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
                    var preset = rule.PresetId != "" ? plugin.Configuration.Presets.Find(p => p.Id == rule.PresetId) : null;
                    var ownImage = preset is { UsesOwnPiece: true };

                    // "My image": our own piece shows instead, so the game's ants are turned off for these actions.
                    foreach (var id in ResolveIds(rule.HighlightActionName, false))
                    {
                        if (ownImage)
                            nextSuppressed.Add(id);
                        else
                            nextForced.Add(id);
                    }

                    // Ask for a tint (game ants) or our own image on this rule's slot(s), if it has a preset.
                    if (preset != null)
                    {
                        var target = ownImage ? images : tint;

                        if (rule.AutoFindSlot)
                        {
                            var wanted = new HashSet<uint>(ResolveIds(rule.HighlightActionName, false));
                            foreach (var (hotbar, nodeId) in plugin.SlotLocator.Find(wanted))
                                AddTint(target, (hotbar, (int)nodeId), rule.Priority, preset);
                        }
                        else if (rule.SlotNodeId > 0)
                        {
                            AddTint(target, (rule.Hotbar, rule.SlotNodeId), rule.Priority, preset);
                        }
                    }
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

        // Forget names that are no longer typed in any rule (half-typed leftovers).
        foreach (var name in new List<string>(missingSince.Keys))
        {
            if (!seenThisFrame.Contains(name))
                missingSince.Remove(name);
        }

        var requests = new Dictionary<(int Hotbar, int Slot), AppearancePreset>();
        foreach (var (key, value) in tint)
            requests[key] = value.Preset;
        // If a slot has both, the higher priority wins: drop the loser from the other list.
        var imageRequests = new Dictionary<(int Hotbar, int Slot), AppearancePreset>();
        foreach (var (key, value) in images)
        {
            if (tint.TryGetValue(key, out var other) && other.Priority > value.Priority)
                continue;
            imageRequests[key] = value.Preset;
            requests.Remove(key);
        }

        plugin.NativeTint.SetRequests(requests);

        try
        {
            plugin.GlowPieces.Update(imageRequests);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "GlowPieces update failed.");
        }

        forced = nextForced;
        suppressed = nextSuppressed;
    }
    private static void AddTint(Dictionary<(int Hotbar, int Slot), (int Priority, AppearancePreset Preset)> tint,
    (int Hotbar, int Slot) key, int priority, AppearancePreset preset)
    {
        if (!tint.TryGetValue(key, out var existing) || priority > existing.Priority)
            tint[key] = (priority, preset);
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        hook?.Dispose();
    }
}
