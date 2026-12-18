using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// No empty space around a map: the big one (MapWindow) and the one of the Aethernet window (TownSkin).
//
// A HOOK on the game's function that keeps a map in its window. The game only keeps the map's MIDDLE in there. Ours first limits
// the place to the map's edge, only for the maps in the list, then lets the game do its own. The game uses the same function for
// other maps too: those are left alone. One hook for all, on only while a map is in the list.
public sealed unsafe class MapLimits : IDisposable
{
    // Map: the Atk2DAreaMap. Node: the piece that cuts it off. Covered: how much of its top is under the window's own strip.
    private readonly record struct Limited(nint Map, nint Addon, uint Node, float Covered);

    private readonly Dictionary<string, Limited> maps = [];
    private readonly Hook<Atk2DAreaMap.Delegates.ClampPosition>? hook;
    private readonly HashSet<string> loggedErrors = [];
    private bool disposed;

    public MapLimits()
    {
        try
        {
            hook = Plugin.GameInterop.HookFromAddress<Atk2DAreaMap.Delegates.ClampPosition>((nint)Atk2DAreaMap.MemberFunctionPointers.ClampPosition, OnLimit);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "MapLimits: no hook, maps can show empty space around them.");
        }
    }

    // Must run on the game's main thread, before the windows are put back (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        disposed = true; // the windows can still ask for it until they are taken down too
        maps.Clear();
        hook?.Dispose();
    }

    // Every frame is fine. The window must call Remove before it is taken apart.
    public void Set(string window, AtkUnitBase* addon, Atk2DAreaMap* map, uint node, float covered)
    {
        if (disposed)
            return;
        maps[window] = new Limited((nint)map, (nint)addon, node, covered);
        if (hook is { IsEnabled: false })
            hook.Enable();
    }

    public void Remove(string window)
    {
        if (maps.Remove(window) && maps.Count == 0 && hook is { IsEnabled: true })
            hook.Disable();
    }

    private bool OnLimit(Atk2DAreaMap* map)
    {
        try
        {
            var found = maps.Values.FirstOrDefault(m => m.Map == (nint)map);
            if (found.Map != 0)
                Limit(map, found);
        }
        catch (Exception ex)
        {
            if (loggedErrors.Add(ex.Message))
                Plugin.Log.Error(ex, "MapLimits: limiting the map failed.");
        }
        return hook!.Original(map);
    }

    private static void Limit(Atk2DAreaMap* map, Limited found)
    {
        // The map's picture is #9 in the piece that cuts it off.
        var window = NodeLab.FindNode(&((AtkUnitBase*)found.Addon)->UldManager, found.Node);
        var part = NodeLab.ComponentOf(window);
        var picture = part == null ? null : NodeLab.FindNode(&part->UldManager, 9);
        if (picture == null || (nint)part != (nint)map->ComponentMap || !(map->MapScale > 0.01f))
            return;
        // Width and Height are half the size the map is drawn for: its middle.
        map->MapOffsetX = Keep(map->MapOffsetX, -picture->X, window->Width - picture->X, map->Width, map->MapScale);
        map->MapOffsetY = Keep(map->MapOffsetY, found.Covered - picture->Y, window->Height - picture->Y, map->Height, map->MapScale);

        // from, to: what is visible. The map is 2048 large, the offset counts from its middle.
        static float Keep(float offset, float from, float to, float middle, float zoom)
        {
            var (least, most) = ((middle - from) / zoom - 1024f, 1024f - (to - middle) / zoom);
            return least > most ? (least + most) / 2f : Math.Clamp(offset, least, most); // smaller than the window: in the middle
        }
    }
}
