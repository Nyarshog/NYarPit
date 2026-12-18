using System;
using System.Collections.Generic;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Some game windows make their lines as copies of a template (DuplicateComponentNode), in groups.
//
// To throw a group away, the game looks up its FIRST copy in the window's piece list and takes the others to be right behind it.
// Adding or removing a piece of ours makes KamiToolKit have that list made again (UpdateDrawNodeList). Then the copies are in the
// opposite order, and in long lists the game's sorting can scatter them. With two or more in a group the game then keeps pieces
// in its list that it has freed, and crashes (duty list, 2026-12-16).
//
// The repair: a HOOK on UpdateDrawNodeList. Right after the game made a list again, each group is put together in the order the
// game itself gave it. Writes only the order of that list, never a piece. It also helps when another plugin caused it.
public sealed unsafe class CopiedLines : IDisposable
{
    private const int CopySize = 0xD0; // of one copy, in the game's program file

    private static readonly HashSet<string> reported = [];
    private static bool repairing;

    private readonly Hook<AtkUldManager.Delegates.UpdateDrawNodeList>? hook;
    private readonly HashSet<string> logged = [];

    // Read in the game's program file (DuplicateComponentNode and the function that throws a group away).
#pragma warning disable CS0649 // never written by us: it is game memory
    private struct Link
    {
        public AtkUldManager.DuplicateObjectList* Group;
        public Link* Before;
        public Link* Next;
    }
#pragma warning restore CS0649

    public CopiedLines()
    {
        try
        {
            if (sizeof(AtkComponentNode) != CopySize)
                throw new InvalidOperationException($"a piece is {sizeof(AtkComponentNode)} bytes, not {CopySize}");
            hook = Plugin.GameInterop.HookFromAddress<AtkUldManager.Delegates.UpdateDrawNodeList>((nint)AtkUldManager.MemberFunctionPointers.UpdateDrawNodeList, Detour);
            hook.Enable();
            repairing = true;
            Plugin.Log.Information("CopiedLines: repair on.");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "CopiedLines: no repair. Windows with copied lines keep the game's frame.");
        }
    }

    // Main thread, AFTER all our pieces are removed: removing them is what makes the lists again.
    public void Dispose()
    {
        repairing = false;
        hook?.Dispose();
    }

    private void Detour(AtkUldManager* manager)
    {
        hook!.Original(manager);
        using var measured = SpeedTest.Of("CopiedLines.Repair");
        try
        {
            Repair(manager);
        }
        catch (Exception ex)
        {
            if (logged.Add("failed"))
                Plugin.Log.Error(ex, "CopiedLines: the repair failed.");
        }
    }

    private void Repair(AtkUldManager* manager)
    {
        if (manager == null || manager->NodeList == null)
            return;
        var link = FirstOf(manager);
        for (var i = 0; link != null && i < 1000; i++, link = link->Next)
        {
            var group = link->Group;
            if (group == null || group->NodeCount < 2 || group->NodeList == null)
                continue;
            var done = CopyOrder.Gather((nint*)manager->NodeList, manager->NodeListCount, (nint)group->NodeList, (int)group->NodeCount, CopySize);
            if (done == true && logged.Add("done"))
                Plugin.Log.Information($"CopiedLines: first repair, a group of {group->NodeCount}.");
            else if (done == null && logged.Add("other"))
                Plugin.Log.Warning($"CopiedLines: a group of {group->NodeCount} is not complete in its list ({manager->NodeListCount} pieces), left alone.");
        }
    }

    private static Link* FirstOf(AtkUldManager* manager) => *(Link**)((byte*)manager + 0x58);

    private static bool In(AtkUnitBase* addon)
    {
        if (addon == null)
            return false;
        var link = FirstOf(&addon->UldManager);
        for (var i = 0; link != null && i < 1000; i++, link = link->Next)
            if (link->Group != null && link->Group->NodeCount >= 2)
                return true;
        return false;
    }

    // Adding or removing own pieces in this window now could crash the game: only when the repair is not running.
    public static bool Unsafe(AtkUnitBase* addon) => !repairing && In(addon);

    // Once per window, to know which ones are like this.
    public static void Report(AtkUnitBase* addon)
    {
        if (In(addon) && reported.Add(addon->NameString))
            Plugin.Log.Information($"CopiedLines: {addon->NameString} has groups of copied lines.");
    }
}
