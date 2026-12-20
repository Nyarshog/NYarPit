using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// Unit Frames, Auras, Reskin > Limit Break and Currency, and Misc. > Hide UI Elements: hides the game's own bars, buffs and debuffs that ours replace.
// What it writes to game pieces: ONLY the alpha (Color.A, and Alpha_2 = what is really drawn) of those pieces, like
// TargetArrowHider. Originals are remembered, and written back when ours goes away and in Dispose.
// Hidden buffs and debuffs also lose NodeFlags.RespondToMouse: they still showed their tooltips, a bit beside our icons.
// The same for the hidden enemy list (2026-12-19): it still caught hovers and clicks under our frames, and targeted the enemies in its own order.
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
    // Per window: what it shows, and what we did to it.
    private sealed class State(Part main, Dictionary<uint, Part> others)
    {
        public readonly Part Main = main;
        public readonly Dictionary<uint, Part> Others = others;
        public readonly uint Parts = others.Values.Aggregate(Bit(main), (all, part) => all | Bit(part));
        public readonly Dictionary<nint, (byte Alpha, byte Drawn)> Hidden = [];
        public readonly HashSet<nint> Deaf = []; // the mouse no longer finds them
        public long LastVisible = long.MinValue / 2;
        // The last time everything in the window was gone through, for which window and to hide what.
        public long LastFull = long.MinValue / 2;
        public nint Window;
        public uint Wanted;
    }

    // This often everything is gone through. In between only what must be hidden, and nothing is done to what still is.
    private const int FullMs = 1000;

    // A window that has not been on screen for this long is skipped (it may still fade out just after it is closed). Its
    // pieces stay hidden meanwhile, and are looked at again as soon as it shows: before drawing at the latest.
    private const int FadeMs = 1000;

    private readonly Dictionary<string, State> states = Windows.ToDictionary(w => w.Key, w => new State(w.Value.Main, w.Value.Others));
    // Used again by every Update, so that no new ones are made all the time.
    private readonly HashSet<nint> seen = [], heard = [];
    // What ours replace, one bit per Part. Worked out once per frame, when first asked; the player's castbar always.
    private uint unwantedNow;
    private bool unwantedKnown;
    private readonly HashSet<nint> switchedOff = []; // parts of the inventory grid whose visible flag we took away
    private readonly HashSet<string> loggedErrors = [];
    private long castbarSince, castbarSeen;

    public GameFramesHider(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += OnUpdate;
        foreach (var window in Windows.Keys)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, window, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, window, OnWindow);
        }
    }

    // Must run on the game's main thread (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        foreach (var (window, state) in states)
        {
            try
            {
                var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(window).Address;
                if (addon != null && state.Hidden.Count > 0)
                    Update(addon, state, 0);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, $"GameFramesHider: putting {window} back failed.");
            }
            state.Hidden.Clear();
        }
    }

    private static uint Bit(Part part) => 1u << (int)part;

    // After those that decide it (Plugin.cs makes this class after them).
    private void OnUpdate(IFramework framework) => unwantedKnown = false;

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("GameFramesHider.OnWindow");
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon == null || !states.TryGetValue(args.AddonName, out var state))
                return;
            if (state.Main == Part.PlayerCast)
                NoteCastbar(addon);
            var now = Environment.TickCount64;
            if (addon->IsVisible)
                state.LastVisible = now;
            else if (now - state.LastVisible > FadeMs)
                return;
            var unwanted = Unwanted();
            if ((unwanted & state.Parts) != 0 || state.Hidden.Count > 0)
            {
                var wanted = unwanted & state.Parts;
                if (state.Window == (nint)addon && state.Wanted == wanted && now - state.LastFull < FullMs && state.Main != Part.InventoryGrid)
                {
                    KeepHidden(addon, state, unwanted);
                    return;
                }
                Update(addon, state, unwanted);
                (state.Window, state.Wanted, state.LastFull) = ((nint)addon, wanted, now);
            }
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

    private uint Unwanted()
    {
        if (!unwantedKnown)
        {
            unwantedNow = 0;
            foreach (var part in AlwaysTheSame())
                unwantedNow |= Bit(part);
            unwantedKnown = true;
        }
        var frames = plugin.UnitFrames;
        var now = Environment.TickCount64;
        return frames.ReplacesCastbar(UnitKind.Player) && (now - frames.PlayerCastSeen < AfterCastMs || now - castbarSince < WaitForCastMs)
            ? unwantedNow | Bit(Part.PlayerCast) : unwantedNow;
    }

    // Does not change within a frame. All but the player's castbar.
    private List<Part> AlwaysTheSame()
    {
        var frames = plugin.UnitFrames;
        var result = new List<Part>(20);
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
        return result;
    }

    // Nothing to put back: only hides again what the game has written since, and what is new.
    private static void KeepHidden(AtkUnitBase* addon, State state, uint unwanted)
    {
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || node->ParentNode == null)
                continue;
            var part = state.Others.Count == 0 ? state.Main : PartOf(node, state.Main, state.Others);
            if ((unwanted & Bit(part)) != 0)
                KeepHidden(node, state, part is Part.PlayerAuras or Part.TargetAuras or Part.FocusAuras or Part.Enemies, 0);
        }
    }

    private static void KeepHidden(AtkResNode* node, State state, bool auras, int level)
    {
        if (node->Color.A != 0 || node->Alpha_2 != 0)
            Hide(node, state.Hidden);
        if (auras && (node->NodeFlags & NodeFlags.RespondToMouse) != 0)
        {
            state.Deaf.Add((nint)node);
            node->NodeFlags &= ~NodeFlags.RespondToMouse;
        }
        var component = level >= DeepestLevel ? null : NodeLab.ComponentOf(node);
        for (var i = 0; component != null && component->UldManager.NodeList != null && i < component->UldManager.NodeListCount; i++)
            if (component->UldManager.NodeList[i] != null)
                KeepHidden(component->UldManager.NodeList[i], state, auras, level + 1);
    }

    // Remembers what the game wrote last, then hides.
    private static void Hide(AtkResNode* node, Dictionary<nint, (byte Alpha, byte Drawn)> pieces)
    {
        var known = pieces.TryGetValue((nint)node, out var before);
        if (known && node->Color.A == 0 && node->Alpha_2 == 0)
            return;
        pieces[(nint)node] = (!known || node->Color.A != 0 ? node->Color.A : before.Alpha,
                              !known || node->Alpha_2 != 0 ? node->Alpha_2 : before.Drawn);
        node->Color.A = 0;
        node->Alpha_2 = 0;
    }

    private void Update(AtkUnitBase* addon, State state, uint unwanted)
    {
        var pieces = state.Hidden;
        seen.Clear();
        heard.Clear();
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            // Not the window's root: its alpha also counts for the pieces that stay.
            if (node == null || node->ParentNode == null)
                continue;
            var part = state.Others.Count == 0 ? state.Main : PartOf(node, state.Main, state.Others);
            var off = (unwanted & Bit(part)) != 0;
            HideOrRestore(node, off, pieces, seen, 0);
            if (part is Part.PlayerAuras or Part.TargetAuras or Part.FocusAuras or Part.Enemies)
                Deafen(node, off, state.Deaf, heard, 0);
        }
        if (state.Deaf.Count > 0)
            state.Deaf.IntersectWith(heard);
        if (state.Main == Part.InventoryGrid)
            SwitchClicks(addon, (unwanted & Bit(state.Main)) == 0);

        // No longer there (interface rebuilt): forget them, never write to an old address. (Removing while looping is allowed.)
        foreach (var address in pieces.Keys)
            if (!seen.Contains(address))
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
        if (hide)
        {
            Hide(node, pieces);
        }
        else if (pieces.TryGetValue((nint)node, out var before))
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
