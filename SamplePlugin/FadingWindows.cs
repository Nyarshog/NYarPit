using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// A window the game closes is no longer visible for the game at once, but it is still drawn while it fades out. Whoever hides
// the game's pieces must go on that long, or they show behind ours (owner, 2026-12-18). Only reads.
public static unsafe class FadingWindows
{
    // Longer than any window fades. Not for ever: closed bags stay in memory, and looking through them every frame is slow.
    private const int FadeMs = 1000;

    private static readonly Dictionary<nint, long> LastVisible = [];
    private static bool logged;

    // On screen, or just closed. Only asked for windows we changed, on the game's main thread.
    public static bool MayBeDrawn(AtkUnitBase* addon)
    {
        if (addon == null)
            return false;
        var now = Environment.TickCount64;
        if (addon->IsVisible && addon->IsReady)
        {
            LastVisible[(nint)addon] = now;
            return true;
        }
        return LastVisible.TryGetValue((nint)addon, out var last) && now - last <= FadeMs;
    }

    // Once per start of the plugin: shows that the game really draws a window it has closed.
    public static void LogDrawn(AtkUnitBase* addon)
    {
        if (logged || (addon->IsVisible && addon->IsReady))
            return;
        logged = true;
        Plugin.Log.Information($"FadingWindows: {addon->NameString} is still drawn after closing (visible {addon->IsVisible}, ready {addon->IsReady}).");
    }
}
