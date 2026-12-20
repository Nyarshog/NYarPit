using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

public unsafe class HotbarGlow
{
    private readonly Plugin plugin;

    // Not saved: these are only for setting things up.
    public int CalibrationHotbar { get; set; } // 0 = off
    public bool ForceGlowTest { get; set; }

    public HotbarGlow(Plugin plugin)
    {
        this.plugin = plugin;
    }

    // Hotbar 1 is "_ActionBar", hotbar 2 is "_ActionBar01", and so on.
    public static string AddonName(int hotbar) => hotbar <= 1 ? "_ActionBar" : $"_ActionBar{hotbar - 1:00}";

    public void Draw()
    {
        using var measured = SpeedTest.Of("HotbarGlow.Draw");
        if (CalibrationHotbar > 0)
            DrawCalibration(AddonName(CalibrationHotbar));

        var job = RuleEngine.CurrentJob();
        if (job == "" || !plugin.Configuration.HotbarsEnabled)
            return;

        foreach (var rule in plugin.Configuration.Rules)
        {
            if (rule.Mode != GlowMode.Overlay || rule.SlotNodeId <= 0 || !HotbarRules.Runs(rule, plugin.Configuration, job))
                continue;

            if (!ForceGlowTest && !plugin.RuleEngine.Evaluate(rule).ShouldGlow)
                continue;

            if (TryGetSlotRect(AddonName(rule.Hotbar), (uint)rule.SlotNodeId, out var min, out var max))
                DrawGlow(min, max);
        }
    }

    private static AtkUnitBase* GetAddon(string name)
    {
        var address = Plugin.GameGui.GetAddonByName(name).Address;
        if (address == nint.Zero)
            return null;

        var addon = (AtkUnitBase*)address;
        return addon->IsVisible ? addon : null;
    }

    private static bool TryGetSlotRect(string addonName, uint nodeId, out Vector2 min, out Vector2 max)
    {
        min = max = default;

        var addon = GetAddon(addonName);
        if (addon == null)
            return false;

        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || node->NodeId != nodeId)
                continue;

            if (!node->IsVisible())
                return false;

            min = new Vector2(node->ScreenX, node->ScreenY);
            max = min + new Vector2(node->Width, node->Height) * addon->Scale;
            return true;
        }

        return false;
    }

    private static void DrawCalibration(string addonName)
    {
        var addon = GetAddon(addonName);
        if (addon == null)
            return;

        var drawList = ImGui.GetForegroundDrawList();
        var boxColor = ImGui.ColorConvertFloat4ToU32(new Vector4(0.2f, 1f, 1f, 1f));
        var textColor = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 0.2f, 1f));

        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || (ushort)node->Type < 1000 || !node->IsVisible())
                continue;

            var min = new Vector2(node->ScreenX, node->ScreenY);
            var max = min + new Vector2(node->Width, node->Height) * addon->Scale;
            drawList.AddRect(min, max, boxColor, 0f, ImDrawFlags.None, 1f);
            drawList.AddText(min + new Vector2(3, 3), textColor, node->NodeId.ToString());
        }
    }

    private static void DrawGlow(Vector2 min, Vector2 max)
    {
        var drawList = ImGui.GetBackgroundDrawList();
        var pulse = 0.5f + 0.5f * MathF.Sin((float)ImGui.GetTime() * 5f);
        var alpha = 0.5f + 0.5f * pulse;

        // Three outlines, each wider and fainter than the last, give a soft glow.
        for (var i = 0; i < 3; i++)
        {
            var grow = new Vector2(i * 2f);
            var color = ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 0.85f, 0.3f, alpha * (1f - i * 0.3f)));
            drawList.AddRect(min - grow, max + grow, color, 4f + i * 2f, ImDrawFlags.None, 2f);
        }
    }
}
