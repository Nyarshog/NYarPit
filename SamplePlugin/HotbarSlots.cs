using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Read-only: the buttons of all hotbars, cross hotbars included. Everything is looked up when asked, never kept.
//
// Hotbars are numbered 1 to 10, then 11 = cross hotbar, 12 and 13 = the left and right double cross hotbar (WXHB).
// A button's number is its node ID on hotbars, and 1 to 16 (its place in the game's own list) on cross hotbars.
// Inside, every button has the same parts with the same IDs (ActionBar.uld and ActionCross.uld).
public static unsafe class HotbarSlots
{
    public const int Normal = 10;
    public const int All = 13;
    private const int Cross = 11;
    private const int SlotsPerHotbar = 12;
    private const uint FirstSlotNodeId = 8;
    private static readonly string[] Windows =
    [
        HotbarGlow.AddonName(1), HotbarGlow.AddonName(2), HotbarGlow.AddonName(3), HotbarGlow.AddonName(4), HotbarGlow.AddonName(5),
        HotbarGlow.AddonName(6), HotbarGlow.AddonName(7), HotbarGlow.AddonName(8), HotbarGlow.AddonName(9), HotbarGlow.AddonName(10),
        "_ActionCross", "_ActionDoubleCrossL", "_ActionDoubleCrossR",
    ];

    public static string WindowOf(int hotbar) => Windows[Math.Clamp(hotbar, 1, All) - 1];

    // 0 = not a hotbar.
    public static int HotbarOf(string window) => Array.IndexOf(Windows, window) + 1;

    // Null: not there.
    public static AtkUnitBase* Window(int hotbar) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(WindowOf(hotbar)).Address;

    // Each button's number and its drag and drop part, first button first.
    public static List<(uint Slot, nint Part)> Of(int hotbar, AtkUnitBase* addon)
    {
        var result = new List<(uint, nint)>();
        if (hotbar <= Normal)
        {
            foreach (var id in NodeIds(addon))
            {
                var part = Part(hotbar, addon, id);
                if (part != null)
                    result.Add((id, (nint)part));
            }
            return result;
        }

        var slots = ((AddonActionBarBase*)addon)->ActionBarSlotVector.AsSpan();
        for (var i = 0; i < slots.Length && i < 16; i++)
            if (slots[i].ComponentDragDrop != null)
                result.Add(((uint)i + 1, (nint)slots[i].ComponentDragDrop));
        return result;
    }

    // Hotbars only: the button nodes, sorted by ID (smallest = button 1).
    public static List<uint> NodeIds(AtkUnitBase* addon)
    {
        var ids = new List<uint>();
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node != null && (ushort)node->Type >= 1000 && node->NodeId >= FirstSlotNodeId)
                ids.Add(node->NodeId);
        }
        ids.Sort();
        if (ids.Count > SlotsPerHotbar)
            ids.RemoveRange(SlotsPerHotbar, ids.Count - SlotsPerHotbar);
        return ids;
    }

    private static AtkComponentBase* Part(int hotbar, AtkUnitBase* addon, uint slot)
    {
        if (hotbar <= Normal)
        {
            var whole = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, slot));
            return whole == null ? null : NodeLab.ComponentOf(NodeLab.FindNode(&whole->UldManager, 3));
        }
        var slots = ((AddonActionBarBase*)addon)->ActionBarSlotVector.AsSpan();
        return slot >= 1 && slot <= slots.Length ? (AtkComponentBase*)slots[(int)slot - 1].ComponentDragDrop : null;
    }

    // The part that holds the icon, the cooldown, the ants and the numbers.
    public static AtkComponentBase* Inside(AtkComponentBase* part)
        => part == null ? null : NodeLab.ComponentOf(NodeLab.FindNode(&part->UldManager, 2));

    public static AtkComponentBase* Inside(int hotbar, AtkUnitBase* addon, uint slot) => Inside(Part(hotbar, addon, slot));

    // What is on a button. index: 0 = the first button. Null: not known.
    public static RaptureHotbarModule.HotbarSlot* Content(int hotbar, AtkUnitBase* addon, int index)
    {
        var module = UIModule.Instance()->GetRaptureHotbarModule();
        if (module == null || index < 0)
            return null;
        if (hotbar <= Normal)
            return module->GetSlotById((uint)(hotbar - 1), (uint)index);
        if (index > 15)
            return null;

        // The double cross hotbars show one half of a set.
        if (hotbar > Cross)
        {
            var half = (AddonActionDoubleCrossBase*)addon;
            return index > 7 ? null : CrossSlot(module, half->BarTarget, index + (half->UseLeftSide != 0 ? 0 : 8));
        }

        var cross = (AddonActionCross*)addon;
        // Both triggers held: the middle eight buttons show half of another set. Only taken if its icon is the one we see.
        if (index is >= 4 and <= 11 && cross->Selected is (ActionCrossSelect.LR or ActionCrossSelect.RL))
        {
            var left = false;
            var set = cross->GetExpandedHoldBarTarget(&left);
            var held = CrossSlot(module, set, index - 4 + (left ? 0 : 8));
            if (held != null && SameIcon(hotbar, addon, index, held))
                return held;
        }

        if (((AddonActionBarBase*)addon)->DisplayPetBar || cross->DisplayPetBarCross)
        {
            var pet = module->PetCrossHotbar.GetHotbarSlot((uint)index);
            if (pet != null && SameIcon(hotbar, addon, index, pet))
                return pet;
        }
        return CrossSlot(module, ((AddonActionBarBase*)addon)->RaptureHotbarId, index);
    }

    private static RaptureHotbarModule.HotbarSlot* CrossSlot(RaptureHotbarModule* module, uint set, int index)
        => set is >= 10 and <= 17 ? module->GetSlotById(set, (uint)index) : null;

    private static bool SameIcon(int hotbar, AtkUnitBase* addon, int index, RaptureHotbarModule.HotbarSlot* content)
    {
        var inside = (AtkComponentIcon*)Inside(hotbar, addon, (uint)index + 1);
        // High quality items: 1 million is added to the number.
        return inside != null && inside->IconId % 1_000_000 == content->IconId % 1_000_000;
    }
}
