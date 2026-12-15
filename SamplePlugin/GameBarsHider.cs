using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Unit Frames > Player: hides the game's HP and MP bars (window "_ParameterWidget") while our player frame shows.
// What it writes to game pieces: ONLY the alpha (Color.A, and Alpha_2 = what is really drawn) of that window's pieces,
// like TargetArrowHider. Originals are remembered, and written back when ours goes away and in Dispose.
public sealed unsafe class GameBarsHider : IDisposable
{
    private const string Window = "_ParameterWidget";
    private const int DeepestLevel = 5;

    private readonly Plugin plugin;
    private readonly Dictionary<nint, (byte Alpha, byte Drawn)> hidden = [];
    private bool loggedError;

    public GameBarsHider(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, Window, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Window, OnWindow);
    }

    // Must run on the game's main thread (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        try
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Window).Address;
            if (addon != null && hidden.Count > 0)
                HideOrRestore(addon, false);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "GameBarsHider: putting the game's bars back failed.");
        }
        hidden.Clear();
    }

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        try
        {
            var hide = plugin.UnitFrames.PlayerShown && plugin.Configuration.UnitFramePlayer.HideGameFrame;
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon != null && (hide || hidden.Count > 0))
                HideOrRestore(addon, hide);
        }
        catch (Exception ex)
        {
            if (!loggedError)
                Plugin.Log.Error(ex, "GameBarsHider: hiding the game's bars failed.");
            loggedError = true;
        }
    }

    private void HideOrRestore(AtkUnitBase* addon, bool hide)
    {
        var seen = new HashSet<nint>();
        Walk(&addon->UldManager, hide, seen, 0);

        // Put back, or no longer there (interface rebuilt): forget them, never write to an old address.
        if (!hide)
            hidden.Clear();
        else
            foreach (var address in hidden.Keys.Where(a => !seen.Contains(a)).ToList())
                hidden.Remove(address);
    }

    // The bars are components, with pieces of their own inside.
    private void Walk(AtkUldManager* manager, bool hide, HashSet<nint> seen, int level)
    {
        if (manager->NodeList == null || level > DeepestLevel)
            return;
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !seen.Add((nint)node))
                continue;
            HideOrRestore(node, hide);
            if ((ushort)node->Type >= 1000 && ((AtkComponentNode*)node)->Component != null)
                Walk(&((AtkComponentNode*)node)->Component->UldManager, hide, seen, level + 1);
        }
    }

    private void HideOrRestore(AtkResNode* node, bool hide)
    {
        var known = hidden.TryGetValue((nint)node, out var before);
        if (hide)
        {
            // Not 0: the first time, or the game wrote a new value. Remember it, then hide.
            hidden[(nint)node] = (!known || node->Color.A != 0 ? node->Color.A : before.Alpha,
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
}
