using System;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Read-only: all buttons of one hotbar with the pieces inside them, looked up ONCE per frame for everything that needs them
// (HotbarReskin, HotbarCooldowns, CostHider). Never kept for a next frame: the game may have made the hotbar again by then.
// Also thrown away when a hotbar's window is taken apart, and never used for another window than the one it was made for.
//
// What IS kept: at which place in the game's lists a piece was the last time. It is looked for there first, and only taken if
// the piece that is there now has the right number. Going through all pieces of 150 buttons is what takes the time.
public sealed unsafe class SlotSet
{
    private const int MostSlots = 16;
    private const int MostId = 24; // the pieces inside a button have the numbers 2 to 20; others' and ours are far higher

    private static readonly SlotSet[] Sets = new SlotSet[HotbarSlots.All + 1];
    private static long frame;

    private long madeIn = -1;
    private nint window;
    private readonly uint[] ids = new uint[MostSlots];
    private readonly nint[] parts = new nint[MostSlots], insides = new nint[MostSlots], shortcuts = new nint[MostSlots], pictures = new nint[MostSlots];
    private readonly nint[] nodes = new nint[MostSlots * MostId]; // 0: not looked for yet in this frame, Missing: not there
    private readonly int[] places = new int[MostSlots * MostId], insidePlaces = new int[MostSlots], picturePlaces = new int[MostSlots], partPlaces = new int[MostSlots], keyPlaces = new int[MostSlots];
    private const nint Missing = -1;

    public int Count { get; private set; }

    // The button's number, see HotbarSlots.
    public uint Id(int index) => ids[index];
    public AtkComponentBase* Part(int index) => (AtkComponentBase*)parts[index];
    // The part with the icon, the cooldown, the ants and the numbers. Null: not there.
    public AtkComponentBase* Inside(int index) => (AtkComponentBase*)insides[index];
    // The key on the button (hotbars 1 to 10). Null: none.
    public AtkTextNode* Shortcut(int index) => (AtkTextNode*)shortcuts[index];
    // The slot's own picture. Null: none.
    public AtkImageNode* Picture(int index) => (AtkImageNode*)pictures[index];
    // A piece of that inside part, by its node ID. Null: not there.
    public AtkResNode* Node(int index, uint id)
    {
        if (id >= MostId || insides[index] == 0)
            return null;
        var at = index * MostId + (int)id;
        if (nodes[at] == 0)
        {
            var node = Find(&Inside(index)->UldManager, id, ref places[at]);
            nodes[at] = node == null ? Missing : (nint)node;
        }
        return nodes[at] == Missing ? null : (AtkResNode*)nodes[at];
    }

    private static AtkResNode* Find(AtkUldManager* manager, uint id, ref int place)
    {
        if (place < manager->NodeListCount && manager->NodeList[place] is var last && last != null && last->NodeId == id)
            return last;
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || node->NodeId != id)
                continue;
            place = i;
            return node;
        }
        return null;
    }

    public AtkImageNode* Image(int index, uint id) => Node(index, id) is var node && node != null && node->Type == NodeType.Image ? (AtkImageNode*)node : null;

    // Before everything else that runs every frame (Plugin.cs).
    public static void Start()
    {
        Plugin.Framework.Update += OnUpdate;
        for (var i = 1; i <= HotbarSlots.All; i++)
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, HotbarSlots.WindowOf(i), OnClosing);
    }

    public static void Stop()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        frame++;
    }

    private static void OnUpdate(IFramework framework) => frame++;

    private static void OnClosing(AddonEvent type, AddonArgs args) => frame++;

    public static SlotSet Of(int hotbar, AtkUnitBase* addon)
    {
        var set = Sets[hotbar] ??= new SlotSet();
        if (set.madeIn != frame || set.window != (nint)addon)
        {
            set.madeIn = -1; // stays so if something goes wrong halfway
            set.Fill(hotbar, addon);
            set.window = (nint)addon;
            set.madeIn = frame;
        }
        return set;
    }

    private void Fill(int hotbar, AtkUnitBase* addon)
    {
        Count = 0;
        Array.Clear(nodes);
        if (hotbar > HotbarSlots.Normal)
        {
            foreach (var (id, part) in HotbarSlots.Of(hotbar, addon))
                Add(id, (AtkComponentBase*)part, null);
            return;
        }

        Span<nint> buttons = stackalloc nint[12];
        var count = HotbarSlots.ButtonNodes(addon, buttons);
        for (var i = 0; i < count; i++)
        {
            var whole = NodeLab.ComponentOf((AtkResNode*)buttons[i]);
            var part = whole == null ? null : NodeLab.ComponentOf(Find(&whole->UldManager, 3, ref partPlaces[Count]));
            if (part == null)
                continue;
            // The key is beside the part, not in it.
            var key = Find(&whole->UldManager, 2, ref keyPlaces[Count]);
            Add(((AtkResNode*)buttons[i])->NodeId, part, key != null && key->Type == NodeType.Text ? key : null);
        }
    }

    private void Add(uint id, AtkComponentBase* part, AtkResNode* key)
    {
        var picture = Find(&part->UldManager, 3, ref picturePlaces[Count]);
        ids[Count] = id;
        parts[Count] = (nint)part;
        insides[Count] = (nint)NodeLab.ComponentOf(Find(&part->UldManager, 2, ref insidePlaces[Count]));
        pictures[Count] = picture != null && picture->Type == NodeType.Image ? (nint)picture : 0;
        shortcuts[Count] = (nint)key;
        Count++;
    }
}

// One button of it.
public readonly unsafe struct SlotView(SlotSet set, int index)
{
    public AtkResNode* Find(uint id) => set.Node(index, id);
}
