using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Plugin.Services;

namespace NYarPit;

// Remembers what of the game we use, while the features ask for it: functions and windows. For Labs/PatchCheck.cs, so that a new feature
// is in the check by itself. Nothing here changes what the features get.
internal static class Dependencies
{
    // Signature null: ClientStructs knows the function. Error null: found.
    public sealed record Function(string Name, string? Signature, string? Error);

    private static readonly List<Function> functions = [];
    private static readonly SortedSet<string> windows = new(StringComparer.Ordinal);

    public static Function[] Functions { get { lock (functions) return [.. functions]; } }
    public static string[] Windows { get { lock (windows) return [.. windows]; } }

    public static void Add(string name, string? signature, string? error)
    {
        lock (functions)
        {
            // Two of the same kind in one file (PitAction): the second gets a number.
            var (own, number) = (name, 1);
            while (functions.Exists(f => f.Name == own && f.Signature != signature))
                own = $"{name} {++number}";
            functions.RemoveAll(f => f.Name == own);
            functions.Add(new Function(own, signature, error));
        }
    }

    public static void AddWindows(IEnumerable<string> names)
    {
        lock (windows)
            windows.UnionWith(names.Where(name => name != ""));
    }

    // "MapWindow: IconAtDelegate"
    public static string Name(string file, string what) => $"{System.IO.Path.GetFileNameWithoutExtension(file)}: {what}";

    // A function of the game by its bytes. Use this and not Plugin.SigScanner.
    public static nint Find(string signature, string what, [CallerFilePath] string file = "")
    {
        try
        {
            var address = Plugin.SigScanner.ScanText(signature);
            Add(Name(file, what), signature, null);
            return address;
        }
        catch (Exception ex)
        {
            Add(Name(file, what), signature, ex.Message);
            throw;
        }
    }
}

// Dalamud's own service, only writing down the names of the windows that are listened to.
internal sealed class NotedWindows(IAddonLifecycle dalamud) : IAddonLifecycle
{
    public void RegisterListener(AddonEvent eventType, IEnumerable<string> addonNames, IAddonLifecycle.AddonEventDelegate handler)
    {
        var names = addonNames.ToArray();
        Dependencies.AddWindows(names);
        dalamud.RegisterListener(eventType, names, handler);
    }

    public void RegisterListener(AddonEvent eventType, string addonName, IAddonLifecycle.AddonEventDelegate handler)
    {
        Dependencies.AddWindows([addonName]);
        dalamud.RegisterListener(eventType, addonName, handler);
    }

    public void RegisterListener(AddonEvent eventType, IAddonLifecycle.AddonEventDelegate handler) => dalamud.RegisterListener(eventType, handler);

    public void UnregisterListener(AddonEvent eventType, IEnumerable<string> addonNames, IAddonLifecycle.AddonEventDelegate? handler = null)
        => dalamud.UnregisterListener(eventType, addonNames, handler!);

    public void UnregisterListener(AddonEvent eventType, string addonName, IAddonLifecycle.AddonEventDelegate? handler = null)
        => dalamud.UnregisterListener(eventType, addonName, handler!);

    public void UnregisterListener(AddonEvent eventType, IAddonLifecycle.AddonEventDelegate? handler = null) => dalamud.UnregisterListener(eventType, handler!);

    public void UnregisterListener(params IAddonLifecycle.AddonEventDelegate[] handlers) => dalamud.UnregisterListener(handlers);

    public nint GetOriginalVirtualTable(nint virtualTableAddress) => dalamud.GetOriginalVirtualTable(virtualTableAddress);
}
