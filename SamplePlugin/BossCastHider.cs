using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Component.GUI;

// Its full name: the library also has an old one with the same name outside any namespace.
using EnemyCastbars = FFXIVClientStructs.FFXIV.Client.UI.AddonCastBarEnemy;

namespace SamplePlugin;

// Nameplates: the game shows big castbars of its own over some enemies (bosses), in the window "CastBarEnemy" (name from
// the game's program file). Hidden for enemies whose nameplate is ours with our castbar switched on; others keep theirs.
// What it writes to game pieces: ONLY the alpha (Color.A, and Alpha_2 = what is really drawn) of those castbars' pieces,
// like GameFramesHider. Originals are remembered, and written back when ours goes away and in Dispose.
public sealed unsafe class BossCastHider : IDisposable
{
    private const string Window = "CastBarEnemy";

    private readonly Plugin plugin;
    private readonly Dictionary<nint, (byte Alpha, byte Drawn)> hidden = [];
    private bool loggedError;

    public BossCastHider(Plugin plugin)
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
            var addon = (EnemyCastbars*)Plugin.GameGui.GetAddonByName(Window).Address;
            if (addon != null && hidden.Count > 0)
                Update(addon, false);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "BossCastHider: putting the castbars back failed.");
        }
        hidden.Clear();
    }

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("BossCastHider.OnWindow");
        try
        {
            var addon = (EnemyCastbars*)args.Addon.Address;
            if (addon != null && (hidden.Count > 0 || plugin.NameplateBars.HasCastbars))
                Update(addon, true);
        }
        catch (Exception ex)
        {
            if (!loggedError)
                Plugin.Log.Error(ex, "BossCastHider: hiding the game's castbars failed.");
            loggedError = true;
        }
    }

    private void Update(EnemyCastbars* addon, bool mayHide)
    {
        var seen = new HashSet<nint>();
        foreach (var bar in addon->CastBarNodes)
        {
            if (bar.CastBarNode != null)
                GameFramesHider.HideOrRestore(bar.CastBarNode, mayHide && plugin.NameplateBars.ReplacesCastbarOf(bar.ObjectId.ObjectId), hidden, seen, 0);
        }

        // No longer there (interface rebuilt): forget them, never write to an old address.
        foreach (var address in hidden.Keys.Where(a => !seen.Contains(a)).ToList())
            hidden.Remove(address);
    }
}
