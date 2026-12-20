using System;
using System.Collections.Generic;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace NYarPit;

// Read-only: finds which hotbar slots hold given actions, and which UI node each slot is.
public unsafe class SlotLocator
{
    private const int SlotsPerHotbar = 12;
    private int debugHotbar = 1;

    // Returns (hotbar, button) for every button that holds one of the given actions, cross hotbars included (see HotbarSlots).
    // alsoShown: also slots that only LOOK like one of them right now (Fight or Flight while it shows Goring Blade).
    public List<(int Hotbar, uint NodeId)> Find(HashSet<uint> actionIds, bool alsoShown = false)
    {
        var result = new List<(int, uint)>();
        if (actionIds.Count == 0)
            return result;

        var module = UIModule.Instance()->GetRaptureHotbarModule();
        if (module == null)
            return result;

        for (var hotbar = 0; hotbar < HotbarSlots.Normal; hotbar++)
        {
            List<uint>? nodeIds = null;

            for (var slotIndex = 0; slotIndex < SlotsPerHotbar; slotIndex++)
            {
                var slot = module->GetSlotById((uint)hotbar, (uint)slotIndex);
                if (slot == null || !Matches(slot, actionIds, alsoShown))
                    continue;

                nodeIds ??= SlotNodeIds(hotbar + 1);
                if (slotIndex < nodeIds.Count)
                    result.Add((hotbar + 1, nodeIds[slotIndex]));
            }
        }

        for (var hotbar = HotbarSlots.Normal + 1; hotbar <= HotbarSlots.All; hotbar++)
        {
            var addon = HotbarSlots.Window(hotbar);
            if (addon == null || !addon->IsVisible)
                continue;
            var buttons = HotbarSlots.Of(hotbar, addon);
            for (var i = 0; i < buttons.Count; i++)
            {
                var button = buttons[i].Slot;
                var slot = HotbarSlots.Content(hotbar, addon, HotbarSlots.IsBar(hotbar) ? i : (int)button - 1);
                if (slot != null && Matches(slot, actionIds, alsoShown))
                    result.Add((hotbar, button));
            }
        }

        return result;
    }

    private static bool Matches(RaptureHotbarModule.HotbarSlot* slot, HashSet<uint> actionIds, bool alsoShown)
        => (slot->CommandType == RaptureHotbarModule.HotbarSlotType.Action && actionIds.Contains(slot->CommandId))
        || (alsoShown && slot->ApparentSlotType == RaptureHotbarModule.HotbarSlotType.Action && actionIds.Contains(slot->ApparentActionId));

    // The component nodes of a hotbar, sorted by ID. Assumed: smallest ID = slot 1.
    public List<uint> SlotNodeIds(int hotbar)
    {
        var addon = HotbarSlots.Window(hotbar);
        return addon == null ? [] : HotbarSlots.NodeIds(addon);
    }

    public void DrawDebug()
    {
        ImGui.Text("Slot map: the action in each slot, and the slot node it would use");

        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("Hotbar##map", ref debugHotbar))
            debugHotbar = Math.Clamp(debugHotbar, 1, 10);

        var module = UIModule.Instance()->GetRaptureHotbarModule();
        if (module == null)
        {
            ImGui.TextDisabled("Hotbar module not available.");
            return;
        }

        var nodeIds = SlotNodeIds(debugHotbar);
        ImGui.TextDisabled($"Found {nodeIds.Count} slot nodes (12 expected when the bar is shown).");

        for (var i = 0; i < SlotsPerHotbar; i++)
        {
            var slot = module->GetSlotById((uint)(debugHotbar - 1), (uint)i);

            string content;
            if (slot == null)
            {
                content = "(none)";
            }
            else if (slot->CommandType == RaptureHotbarModule.HotbarSlotType.Action)
            {
                content = Plugin.DataManager.GetExcelSheet<LuminaAction>().TryGetRow(slot->CommandId, out var row)
                    ? row.Name.ToString()
                    : $"action {slot->CommandId}";
            }
            else
            {
                content = slot->CommandType.ToString();
            }

            var node = i < nodeIds.Count ? nodeIds[i].ToString() : "?";
            ImGui.Text($"Slot {i + 1}: {content}  ->  node {node}");
        }
    }
}
