using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Nameplates > Targeted/Hovered: hides the game's arrow above the target while our Targeted corners show on its nameplate.
// A target without our corners (kind switched off, no nameplate, out of view) keeps the arrow.
//
// The arrow is its own window, "_TargetCursor": the name is in the game's program file, and TargetCursor.uld's picture is
// the arrow of the owner's screenshot (2026-12-15).
// What it writes to game pieces: ONLY the alpha (Color.A, and Alpha_2 = what is really drawn) of that window's pieces.
// Originals are remembered, and written back when the corners go away and in Dispose.
public sealed unsafe class TargetArrowHider : IDisposable
{
    private const string Window = "_TargetCursor";

    private readonly Plugin plugin;
    private readonly Dictionary<nint, (byte Alpha, byte Drawn)> hidden = [];
    private bool loggedError;

    // Our corners come a frame or more after the game's arrow: right after a new target, the arrow waits for them.
    // Still no corners after this time: this target has none, and the arrow shows.
    private const int WaitForCornersMs = 150;
    private ulong target;
    private long targetSince;

    public TargetArrowHider(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += OnUpdate;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, Window, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Window, OnWindow);
    }

    // Must run on the game's main thread (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        try
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Window).Address;
            if (addon != null && hidden.Count > 0)
                HideOrRestore(addon, false);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "TargetArrowHider: putting the arrow back failed.");
        }
        hidden.Clear();
    }

    // Also here: the arrow's window may not run while nothing is targeted.
    private void OnUpdate(IFramework framework) => NoteTarget();

    private void NoteTarget()
    {
        var now = Plugin.TargetManager.Target?.GameObjectId ?? 0;
        if (now != target)
            (target, targetSince) = (now, Environment.TickCount64);
    }

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("TargetArrowHider.OnWindow");
        try
        {
            // A soft target (controller) that is not the target: the arrow may be on that one, which has no corners.
            var targets = Plugin.TargetManager;
            NoteTarget();
            var config = plugin.Configuration;
            var cornersSoon = target != 0 && config.NameplateSimple && config.NameplateTargeted.Show && Environment.TickCount64 - targetSince < WaitForCornersMs;
            var cornersShow = (plugin.NameplateBars.TargetCornersShown || cornersSoon)
                       && (targets.SoftTarget == null || targets.SoftTarget.GameObjectId == targets.Target?.GameObjectId);
            // Nothing targeted anymore: the game fades the arrow out, so a hidden arrow stays hidden until the next target.
            var fadingOut = hidden.Count > 0 && targets.Target == null && targets.SoftTarget == null;
            var hide = cornersShow || fadingOut;
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon != null && (hide || hidden.Count > 0))
                HideOrRestore(addon, hide);
        }
        catch (Exception ex)
        {
            if (!loggedError)
                Plugin.Log.Error(ex, "TargetArrowHider: hiding the arrow failed.");
            loggedError = true;
        }
    }

    private void HideOrRestore(AtkUnitBase* addon, bool hide)
    {
        var seen = new HashSet<nint>();
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null)
                continue;
            var address = (nint)node;
            seen.Add(address);
            var known = hidden.TryGetValue(address, out var before);
            if (hide)
            {
                // Not 0: the first time, or the game wrote a new value. Remember it, then hide.
                hidden[address] = (!known || node->Color.A != 0 ? node->Color.A : before.Alpha,
                                   !known || node->Alpha_2 != 0 ? node->Alpha_2 : before.Drawn);
                node->Color.A = 0;
                node->Alpha_2 = 0;
            }
            else if (known)
            {
                if (node->Color.A == 0)
                    node->Color.A = before.Alpha;
                if (node->Alpha_2 == 0)
                    node->Alpha_2 = before.Drawn;
            }
        }

        // Put back, or no longer there (interface rebuilt): forget them, never write to an old address.
        if (!hide)
            hidden.Clear();
        else
            foreach (var address in hidden.Keys.Where(a => !seen.Contains(a)).ToList())
                hidden.Remove(address);
    }
}
