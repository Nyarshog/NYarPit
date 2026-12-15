using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Hotbars > Misc. "Hide resource cost": hides the cost number in the bottom-left of hotbar slots
// (slot -> #3 -> #2 -> Text #8, e.g. "50" Soul on Blood Stalk).
//
// What it writes (verified safe in Inspector dumps, 2026-12-14): ONLY the alpha byte of the text color and of the
// outline (edge) color of that text piece. Originals are remembered per piece and written back when the option is
// switched off and in Dispose. If the game writes new values, they are remembered instead.
//
// The same piece shows the cooldown countdown in a bigger form: hidden the same way where HotbarCooldowns shows its own.
//
// Timing: done in each hotbar's PreDraw (right before it is drawn), like NativeTint. Doing it in Framework.Update
// made the numbers blink: the game rewrites the colors when a hotbar refreshes (every frame during a cooldown,
// when emotes grey out while moving), after Framework.Update, so one frame was drawn visible (owner, 2026-12-14).
public unsafe class CostHider : IDisposable
{
    private const string CostTextPath = "3/2/8";
    private const int Hotbars = 10;
    private const int SlotsPerHotbar = 12;

    private readonly Plugin plugin;

    // Text piece address -> its hotbar and original text alpha and edge alpha.
    private readonly Dictionary<nint, (int Hotbar, byte Text, byte Edge)> hidden = new();
    private bool loggedError;

    public CostHider(Plugin plugin)
    {
        this.plugin = plugin;
        for (var i = 1; i <= Hotbars; i++)
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, HotbarGlow.AddonName(i), OnPreDraw);
    }

    private void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        try
        {
            var hotbar = HotbarFromName(args.AddonName);
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (hotbar == 0 || addon == null)
                return;

            if (plugin.Configuration.HotbarsEnabled && (plugin.Configuration.HideResourceCost || plugin.Configuration.CooldownText.Enabled))
                Hide(hotbar, addon);
            else
                Restore(hotbar, addon);
        }
        catch (Exception ex)
        {
            if (!loggedError)
            {
                loggedError = true;
                Plugin.Log.Error(ex, "CostHider failed.");
            }
        }
    }

    private void Hide(int hotbar, AtkUnitBase* addon)
    {
        var seen = new HashSet<nint>();
        foreach (var (slot, address) in CostTexts(hotbar, addon))
        {
            var text = (AtkTextNode*)address;
            seen.Add(address);

            // The game reuses this piece for the cooldown countdown: then it is big (40x35, white, black outline)
            // instead of the small cost line (48x12). Each form has its own option; if we hid the other form a moment ago,
            // give the alpha back (the game switches size and text but keeps our alpha 0).
            var hide = IsCostLine(&text->AtkResNode)
                ? plugin.Configuration.HideResourceCost
                : plugin.HotbarCooldowns.ReplacesCountdown(hotbar, slot);
            if (!hide)
            {
                if (hidden.Remove(address, out var before))
                {
                    if (text->TextColor.A == 0)
                        text->TextColor.A = before.Text;
                    if (text->EdgeColor.A == 0)
                        text->EdgeColor.A = before.Edge;
                }
                continue;
            }

            // Alpha not 0: either first time, or the game wrote new colors. Remember them, then hide.
            if (text->TextColor.A != 0 || text->EdgeColor.A != 0)
            {
                hidden[address] = (hotbar, text->TextColor.A, text->EdgeColor.A);
                text->TextColor.A = 0;
                text->EdgeColor.A = 0;
            }
        }

        // Pieces of this hotbar that no longer exist (hotbar rebuilt): forget them, never write to their old address.
        foreach (var (address, info) in new List<KeyValuePair<nint, (int Hotbar, byte Text, byte Edge)>>(hidden))
        {
            if (info.Hotbar == hotbar && !seen.Contains(address))
                hidden.Remove(address);
        }
    }

    // Writes the originals back, but only on pieces that exist right now.
    private void Restore(int hotbar, AtkUnitBase* addon)
    {
        if (hidden.Count == 0)
            return;

        foreach (var (_, address) in CostTexts(hotbar, addon))
        {
            if (hidden.Remove(address, out var original))
            {
                var text = (AtkTextNode*)address;
                text->TextColor.A = original.Text;
                text->EdgeColor.A = original.Edge;
            }
        }

        // Anything left for this hotbar no longer exists.
        foreach (var (address, info) in new List<KeyValuePair<nint, (int Hotbar, byte Text, byte Edge)>>(hidden))
        {
            if (info.Hotbar == hotbar)
                hidden.Remove(address);
        }
    }

    // The cost text piece of every slot of one hotbar.
    private List<(uint Slot, nint Address)> CostTexts(int hotbar, AtkUnitBase* addon)
    {
        var result = new List<(uint, nint)>();
        var slotIds = plugin.SlotLocator.SlotNodeIds(hotbar);
        for (var i = 0; i < slotIds.Count && i < SlotsPerHotbar; i++)
        {
            var slot = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, slotIds[i]));
            if (slot == null)
                continue;

            var node = NodeLab.FindByPath(slot, CostTextPath);
            if (node != null && node->Type == NodeType.Text)
                result.Add((slotIds[i], (nint)node));
        }

        return result;
    }

    // Cost line = the small 48x12 form (seen in dumps); the cooldown countdown form is 40x35.
    public static bool IsCostLine(AtkResNode* node) => node->Height <= 20;

    public static int HotbarFromName(string name)
    {
        for (var i = 1; i <= Hotbars; i++)
        {
            if (HotbarGlow.AddonName(i) == name)
                return i;
        }

        return 0;
    }

    // Called on the main thread by Plugin.Dispose.
    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(OnPreDraw);
        try
        {
            for (var hotbar = 1; hotbar <= Hotbars && hidden.Count > 0; hotbar++)
            {
                var address = Plugin.GameGui.GetAddonByName(HotbarGlow.AddonName(hotbar)).Address;
                if (address != nint.Zero)
                    Restore(hotbar, (AtkUnitBase*)address);
            }
            hidden.Clear();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "CostHider: could not restore the cost numbers.");
        }
    }
}
