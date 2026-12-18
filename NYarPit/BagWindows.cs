using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// Read-only: the windows of everything that holds items: your own bags, the Armoury Chest, saddlebags and retainers. The game has three forms (Inventory, InventoryLarge, InventoryExpansion);
// the slots are in windows of their own on top of them. Names from the game's program file, parts from the .uld files.
public static unsafe class BagWindows
{
    private const int First = 101; // numbers for HotbarReskin, after the hotbars'

    public static readonly string[] Frames = ["Inventory", "InventoryLarge", "InventoryExpansion", "InventoryEvent"];
    public const string Armoury = "ArmouryBoard";
    // What you wear, in the Character window. Only its slots: buttons and texts there are ButtonSkin's.
    public const string Equipment = "Character";
    // The company chest: the same, its slots are like those of the bags.
    public const string CompanyChest = "FreeCompanyChest";
    public const uint Facewear = 62; // its slot, with other parts inside
    // The saddlebags (the premium ones are its second tab, or the second window: not known) and the Armoury Chest hold their
    // slots themselves, the retainer's are in windows of their own like the bags'.
    public static readonly string[] OtherFrames = ["InventoryRetainer", "InventoryRetainerLarge"];
    public static readonly string[] Crystals = ["InventoryGridCrystal", "InventoryCrystalGrid", "RetainerGridCrystal", "RetainerCrystalGrid"];
    public static readonly string[] Grids =
    [
        "InventoryGrid", "InventoryGrid0", "InventoryGrid1", "InventoryGrid2", "InventoryGrid3",
        "InventoryGrid0E", "InventoryGrid1E", "InventoryGrid2E", "InventoryGrid3E",
        "InventoryEventGrid", "InventoryEventGrid0", "InventoryEventGrid1", "InventoryEventGrid2",
        "InventoryEventGrid0E", "InventoryEventGrid1E", "InventoryEventGrid2E",
        Armoury, "InventoryBuddy", "InventoryBuddy2",
        "RetainerGrid", "RetainerGrid0", "RetainerGrid1", "RetainerGrid2", "RetainerGrid3", "RetainerGrid4",
        Equipment, CompanyChest,
    ];

    public static readonly string[] All = [.. Frames, .. OtherFrames, .. Grids.Where(name => name is not (Equipment or CompanyChest)), .. Crystals];
    public static readonly int[] GridNumbers = Enumerable.Range(First, Grids.Length).ToArray();

    public static bool IsGrid(int number) => number >= First;
    public static string WindowOf(int number) => Grids[number - First];

    // 0 = not a window with slots.
    public static int NumberOf(string window) => Array.IndexOf(Grids, window) is var at and >= 0 ? First + at : 0;

    public static AtkUnitBase* Window(string name)
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
        return addon == null || !addon->IsReady ? null : addon;
    }

    // Each slot's node ID and its drag and drop part.
    public static List<(uint Slot, nint Part)> Slots(AtkUnitBase* addon)
    {
        var result = new List<(uint, nint)>();
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var part = NodeLab.ComponentOf(addon->UldManager.NodeList[i]);
            // In the Character window each slot is in a group with its bars.
            if (part != null && part->GetComponentType() == ComponentType.Base)
                part = NodeLab.ComponentOf(NodeLab.FindNode(&part->UldManager, 5));
            if (part != null && part->GetComponentType() == ComponentType.DragDrop && HotbarSlots.Inside(part) != null)
                result.Add((addon->UldManager.NodeList[i]->NodeId, (nint)part));
        }
        return result;
    }
}
