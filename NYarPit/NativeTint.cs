using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Recolors the game's own marching ants on slots requested by rules. Only touches those slots.
public unsafe class NativeTint : IDisposable
{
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
        for (var i = 1; i <= HotbarSlots.All; i++)
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, HotbarSlots.WindowOf(i), OnPreDraw);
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
            var addon = HotbarSlots.Window(key.Hotbar);
            if (addon != null)
                Restore(addon, key);
        }

        applied.Clear();
    }

    private void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("NativeTint.OnPreDraw");
        try
        {
            var hotbar = HotbarSlots.HotbarOf(args.AddonName);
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
        var node = FindAnts(addon, key);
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

        var node = FindAnts(addon, key);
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

    private static AtkResNode* FindAnts(AtkUnitBase* addon, (int Hotbar, int Slot) key)
    {
        var inside = HotbarSlots.Inside(key.Hotbar, addon, (uint)key.Slot);
        return inside == null ? null : NodeLab.FindNode(&inside->UldManager, AntsNodeId);
    }
}
