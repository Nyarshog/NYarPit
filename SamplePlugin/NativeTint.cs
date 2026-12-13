using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Recolors the game's own marching ants on slots requested by rules. Only touches those slots.
public unsafe class NativeTint : IDisposable
{
    // Path inside a hotbar slot, as seen in the inspector: slot -> #3 -> #2 -> image #13 (the ants).
    private const uint MiddleNodeId = 3;
    private const uint InnerNodeId = 2;
    private const uint AntsNodeId = 13;

    private struct Saved
    {
        public byte Alpha, MulR, MulG, MulB;
        public short AddR, AddG, AddB;
    }

    private readonly Dictionary<(int Hotbar, int Slot), Saved> applied = new();
    private Dictionary<(int Hotbar, int Slot), AppearancePreset> requests = new();

    public NativeTint()
    {
        for (var i = 1; i <= 10; i++)
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, HotbarGlow.AddonName(i), OnPreDraw);
    }

    // Called once per frame by NativeHighlight with the slots that should be tinted right now.
    public void SetRequests(Dictionary<(int Hotbar, int Slot), AppearancePreset> next)
    {
        requests = next;
    }

    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(OnPreDraw);

        foreach (var key in new List<(int Hotbar, int Slot)>(applied.Keys))
        {
            var address = Plugin.GameGui.GetAddonByName(HotbarGlow.AddonName(key.Hotbar)).Address;
            if (address != nint.Zero)
                Restore((AtkUnitBase*)address, key);
        }

        applied.Clear();
    }

    private void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        try
        {
            var hotbar = HotbarFromName(args.AddonName);
            if (hotbar == 0)
                return;

            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon == null)
                return;

            var current = requests;

            foreach (var (key, preset) in current)
            {
                if (key.Hotbar == hotbar)
                    Apply(addon, key, preset);
            }

            List<(int Hotbar, int Slot)>? stale = null;
            foreach (var key in applied.Keys)
            {
                if (key.Hotbar == hotbar && !current.ContainsKey(key))
                    (stale ??= new()).Add(key);
            }

            if (stale != null)
            {
                foreach (var key in stale)
                    Restore(addon, key);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "NativeTint failed.");
        }
    }

    private void Apply(AtkUnitBase* addon, (int Hotbar, int Slot) key, AppearancePreset preset)
    {
        var node = FindAnts(addon, (uint)key.Slot);
        if (node == null)
            return;

        if (!applied.ContainsKey(key))
        {
            applied[key] = new Saved
            {
                Alpha = node->Color.A,
                MulR = node->MultiplyRed,
                MulG = node->MultiplyGreen,
                MulB = node->MultiplyBlue,
                AddR = node->AddRed,
                AddG = node->AddGreen,
                AddB = node->AddBlue,
            };
        }

        var c = preset.Color;

        // Black out the original colors, then add the wanted color on top.
        node->MultiplyRed = 0;
        node->MultiplyGreen = 0;
        node->MultiplyBlue = 0;
        node->AddRed = (short)Math.Round(Math.Clamp(c.X, 0f, 1f) * 255f);
        node->AddGreen = (short)Math.Round(Math.Clamp(c.Y, 0f, 1f) * 255f);
        node->AddBlue = (short)Math.Round(Math.Clamp(c.Z, 0f, 1f) * 255f);
        node->Color.A = (byte)Math.Round(Math.Clamp(preset.Intensity, 0f, 1f) * 255f);
    }

    private void Restore(AtkUnitBase* addon, (int Hotbar, int Slot) key)
    {
        if (!applied.TryGetValue(key, out var saved))
            return;

        var node = FindAnts(addon, (uint)key.Slot);
        if (node != null)
        {
            node->Color.A = saved.Alpha;
            node->MultiplyRed = saved.MulR;
            node->MultiplyGreen = saved.MulG;
            node->MultiplyBlue = saved.MulB;
            node->AddRed = saved.AddR;
            node->AddGreen = saved.AddG;
            node->AddBlue = saved.AddB;
        }

        applied.Remove(key);
    }

    private static int HotbarFromName(string name)
    {
        for (var i = 1; i <= 10; i++)
        {
            if (HotbarGlow.AddonName(i) == name)
                return i;
        }

        return 0;
    }

    private static AtkResNode* FindAnts(AtkUnitBase* addon, uint slotId)
    {
        var c1 = ComponentOf(FindNode(&addon->UldManager, slotId));
        if (c1 == null)
            return null;

        var c2 = ComponentOf(FindNode(&c1->UldManager, MiddleNodeId));
        if (c2 == null)
            return null;

        var c3 = ComponentOf(FindNode(&c2->UldManager, InnerNodeId));
        if (c3 == null)
            return null;

        return FindNode(&c3->UldManager, AntsNodeId);
    }

    private static AtkComponentBase* ComponentOf(AtkResNode* node)
    {
        if (node == null || (ushort)node->Type < 1000)
            return null;
        return ((AtkComponentNode*)node)->Component;
    }

    private static AtkResNode* FindNode(AtkUldManager* uld, uint id)
    {
        for (var i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node != null && node->NodeId == id)
                return node;
        }

        return null;
    }
}
