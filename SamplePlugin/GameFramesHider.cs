using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Unit Frames, Auras, Reskin > Limit Break and Currency, and Misc. > Hide UI Elements: hides the game's own bars, buffs and debuffs that ours replace.
// What it writes to game pieces: ONLY the alpha (Color.A, and Alpha_2 = what is really drawn) of those pieces, like
// TargetArrowHider. Originals are remembered, and written back when ours goes away and in Dispose.
// Hidden buffs and debuffs also lose NodeFlags.RespondToMouse: they still showed their tooltips, a bit beside our icons.
// The inventory grid is also clickable, which alpha does not change: there the visible flag too, like the currency's button.
public sealed unsafe class GameFramesHider : IDisposable
{
    private enum Part { PlayerAuras, TargetAuras, FocusAuras, Player, PlayerCast, Target, TargetCast, TargetOfTarget, Focus, FocusCast, Party, Alliance, Enemies, LimitBreak, Currency, Xp, InventoryGrid, JobGauges }

    // Per window: what it shows, and which of its pieces (with everything under them) are something else.
    // Numbers from the game's own layout files (ui/uld/TargetInfo.uld and so on), read 2026-12-15.
    private static readonly Dictionary<string, (Part Main, Dictionary<uint, Part> Others)> Windows = new()
    {
        ["_ParameterWidget"] = (Part.Player, new()),
        ["_CastBar"] = (Part.PlayerCast, new()),
        // Everything in one window, or (HUD layout option) split in three.
        ["_TargetInfo"] = (Part.Target, new() { [3] = Part.TargetOfTarget, [10] = Part.TargetCast, [23] = Part.TargetAuras }),
        ["_TargetInfoMainTarget"] = (Part.Target, new() { [3] = Part.TargetOfTarget }),
        ["_TargetInfoCastBar"] = (Part.TargetCast, new()),
        ["_TargetInfoBuffDebuff"] = (Part.TargetAuras, new()),
        // Your own buffs and debuffs: one window, or split in four.
        ["_Status"] = (Part.PlayerAuras, new()),
        ["_StatusCustom0"] = (Part.PlayerAuras, new()),
        ["_StatusCustom1"] = (Part.PlayerAuras, new()),
        ["_StatusCustom2"] = (Part.PlayerAuras, new()),
        ["_StatusCustom3"] = (Part.PlayerAuras, new()),
        ["_FocusTargetInfo"] = (Part.Focus, new() { [3] = Part.FocusCast, [12] = Part.FocusAuras }),
        ["_PartyList"] = (Part.Party, new()),
        ["_AllianceList1"] = (Part.Alliance, new()),
        ["_AllianceList2"] = (Part.Alliance, new()),
        ["_EnemyList"] = (Part.Enemies, new()),
        ["_LimitBreak"] = (Part.LimitBreak, new()), // Reskin > Limit Break
        ["_Money"] = (Part.Currency, new()),        // Reskin > Currency
        ["_Exp"] = (Part.Xp, new()),                // Reskin > Misc. > XP Bar
        ["_BagWidget"] = (Part.InventoryGrid, new()), // Misc. > Hide UI Elements
    };

    // Misc. > Hide UI Elements: the windows of all job gauges (names from the game's program file, 2026-12-17).
    private static readonly string[] JobGauges =
    [
        "PLD0", "WAR0", "DRK0", "DRK1", "GNB0", "WHM0", "SCH0", "SCH1", "AST0", "GFF0", "GFF1",
        "MNK0", "MNK1", "DRG0", "NIN0", "NIN1", "NIN1v70", "SAM0", "SAM1", "RRP0", "RRP1", "RDB0", "RDB1",
        "BRD0", "MCH0", "DNC0", "DNC1", "BLM0", "BLM1", "ACN0", "SMN0", "SMN1", "RDM0", "RPM0", "RPM1", "XBM0", "XBM1",
    ];

    static GameFramesHider()
    {
        foreach (var gauge in JobGauges)
            Windows["JobHud" + gauge] = (Part.JobGauges, new());
    }

    private const int DeepestLevel = 5;

    // The game's castbar also shows things that may not be a cast (opening something): after ours ended, or this long after
    // the game's appeared without a cast of ours, the game's shows again.
    private const int AfterCastMs = 1500, WaitForCastMs = 300;

    private readonly Plugin plugin;
    private readonly Dictionary<string, Dictionary<nint, (byte Alpha, byte Drawn)>> hidden = Windows.Keys.ToDictionary(w => w, _ => new Dictionary<nint, (byte, byte)>());
    private readonly Dictionary<string, HashSet<nint>> deaf = Windows.Keys.ToDictionary(w => w, _ => new HashSet<nint>()); // the mouse no longer finds them
    private readonly HashSet<nint> switchedOff = []; // parts of the inventory grid whose visible flag we took away
    private readonly HashSet<string> loggedErrors = [];
    private long castbarSince, castbarSeen;

    public GameFramesHider(Plugin plugin)
    {
        this.plugin = plugin;
        foreach (var window in Windows.Keys)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, window, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, window, OnWindow);
        }
    }

    // Must run on the game's main thread (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        foreach (var (window, pieces) in hidden)
        {
            try
            {
                var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(window).Address;
                if (addon != null && pieces.Count > 0)
                    Update(addon, window, []);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, $"GameFramesHider: putting {window} back failed.");
            }
            pieces.Clear();
        }
    }

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon == null || !Windows.ContainsKey(args.AddonName))
                return;
            if (args.AddonName == "_CastBar")
                NoteCastbar(addon);
            var unwanted = Unwanted();
            var (main, others) = Windows[args.AddonName];
            if (unwanted.Contains(main) || others.Values.Any(unwanted.Contains) || hidden[args.AddonName].Count > 0)
                Update(addon, args.AddonName, unwanted);
        }
        catch (Exception ex)
        {
            if (loggedErrors.Add(args.AddonName))
                Plugin.Log.Error(ex, $"GameFramesHider: hiding {args.AddonName} failed.");
        }
    }

    private void NoteCastbar(AtkUnitBase* addon)
    {
        if (!addon->IsVisible)
            return;
        var now = Environment.TickCount64;
        if (now - castbarSeen > 100)
            castbarSince = now;
        castbarSeen = now;
    }

    private HashSet<Part> Unwanted()
    {
        var frames = plugin.UnitFrames;
        var result = new HashSet<Part>();
        if (frames.Replaces(UnitKind.Player)) result.Add(Part.Player);
        if (frames.Replaces(UnitKind.Target)) result.Add(Part.Target);
        if (frames.Replaces(UnitKind.TargetOfTarget)) result.Add(Part.TargetOfTarget);
        if (frames.Replaces(UnitKind.Focus)) result.Add(Part.Focus);
        if (frames.Replaces(UnitKind.Party)) result.Add(Part.Party);
        if (frames.Replaces(UnitKind.Alliance)) result.Add(Part.Alliance);
        if (frames.Replaces(UnitKind.Enemies)) result.Add(Part.Enemies);
        if (frames.ReplacesCastbar(UnitKind.Target)) result.Add(Part.TargetCast);
        if (frames.ReplacesCastbar(UnitKind.Focus)) result.Add(Part.FocusCast);
        var auras = plugin.UnitAuraRows;
        if (auras.ReplacesGame(UnitKind.Player)) result.Add(Part.PlayerAuras);
        if (auras.ReplacesGame(UnitKind.Target)) result.Add(Part.TargetAuras);
        if (auras.ReplacesGame(UnitKind.Focus)) result.Add(Part.FocusAuras);
        if (plugin.LimitBreakBars.ReplacesGame) result.Add(Part.LimitBreak);
        if (plugin.CurrencyDisplay.ReplacesGame) result.Add(Part.Currency);
        if (plugin.XpBar.ReplacesGame) result.Add(Part.Xp);
        var config = plugin.Configuration;
        if (config is { MiscEnabled: true, MiscHideInventoryGrid: true }) result.Add(Part.InventoryGrid);
        if (config is { MiscEnabled: true, MiscHideJobGauges: true }) result.Add(Part.JobGauges);
        var now = Environment.TickCount64;
        if (frames.ReplacesCastbar(UnitKind.Player) && (now - frames.PlayerCastSeen < AfterCastMs || now - castbarSince < WaitForCastMs))
            result.Add(Part.PlayerCast);
        return result;
    }

    private void Update(AtkUnitBase* addon, string window, HashSet<Part> unwanted)
    {
        var pieces = hidden[window];
        var (main, others) = Windows[window];
        var seen = new HashSet<nint>();
        var heard = new HashSet<nint>();
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            // Not the window's root: its alpha also counts for the pieces that stay.
            if (node == null || node->ParentNode == null)
                continue;
            var part = PartOf(node, main, others);
            HideOrRestore(node, unwanted.Contains(part), pieces, seen, 0);
            if (part is Part.PlayerAuras or Part.TargetAuras or Part.FocusAuras)
                Deafen(node, unwanted.Contains(part), deaf[window], heard, 0);
        }
        deaf[window].IntersectWith(heard);
        if (main == Part.InventoryGrid)
            SwitchClicks(addon, !unwanted.Contains(main));

        // No longer there (interface rebuilt): forget them, never write to an old address.
        foreach (var address in pieces.Keys.Where(a => !seen.Contains(a)).ToList())
            pieces.Remove(address);
    }

    // Only gives the flag back to what we took it from.
    private static void Deafen(AtkResNode* node, bool off, HashSet<nint> deaf, HashSet<nint> heard, int level)
    {
        if (!heard.Add((nint)node))
            return;
        if (off && (node->NodeFlags & NodeFlags.RespondToMouse) != 0)
        {
            deaf.Add((nint)node);
            node->NodeFlags &= ~NodeFlags.RespondToMouse;
        }
        else if (!off && deaf.Remove((nint)node))
            node->NodeFlags |= NodeFlags.RespondToMouse;

        var component = level >= DeepestLevel ? null : NodeLab.ComponentOf(node);
        for (var i = 0; component != null && component->UldManager.NodeList != null && i < component->UldManager.NodeListCount; i++)
            if (component->UldManager.NodeList[i] != null)
                Deafen(component->UldManager.NodeList[i], off, deaf, heard, level + 1);
    }

    // Only switches back on what we switched off ourselves.
    private void SwitchClicks(AtkUnitBase* addon, bool on)
    {
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || node->ParentNode == null || node->ParentNode != addon->RootNode)
                continue;
            if (!on && node->IsVisible())
            {
                switchedOff.Add((nint)node);
                node->ToggleVisibility(false);
            }
            else if (on && switchedOff.Contains((nint)node) && !node->IsVisible())
                node->ToggleVisibility(true);
        }
        if (on)
            switchedOff.Clear();
    }

    private static Part PartOf(AtkResNode* node, Part main, Dictionary<uint, Part> others)
    {
        for (var n = node; n != null; n = n->ParentNode)
            if (others.TryGetValue(n->NodeId, out var part))
                return part;
        return main;
    }

    internal static void HideOrRestore(AtkResNode* node, bool hide, Dictionary<nint, (byte Alpha, byte Drawn)> pieces, HashSet<nint> seen, int level)
    {
        if (!seen.Add((nint)node))
            return;
        var known = pieces.TryGetValue((nint)node, out var before);
        if (hide)
        {
            // Not 0: the first time, or the game wrote a new value. Remember it, then hide.
            pieces[(nint)node] = (!known || node->Color.A != 0 ? node->Color.A : before.Alpha,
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
            pieces.Remove((nint)node);
        }

        // The bars are components, with pieces of their own inside.
        if ((ushort)node->Type < 1000 || level >= DeepestLevel || ((AtkComponentNode*)node)->Component == null)
            return;
        var manager = &((AtkComponentNode*)node)->Component->UldManager;
        for (var i = 0; manager->NodeList != null && i < manager->NodeListCount; i++)
            if (manager->NodeList[i] != null)
                HideOrRestore(manager->NodeList[i], hide, pieces, seen, level + 1);
    }
}
