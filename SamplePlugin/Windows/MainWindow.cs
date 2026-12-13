using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace SamplePlugin.Windows;

public class MainWindow : Window, IDisposable
{
    private readonly Plugin plugin;

    public MainWindow(Plugin plugin, string goatImagePath)
        : base("N'yar'pit##MainWindow", ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 300),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };

        this.plugin = plugin;
    }

    public void Dispose() { }

    public override void Draw()
    {
        var playerState = Plugin.PlayerState;
        if (!playerState.IsLoaded || !playerState.ClassJob.IsValid)
        {
            ImGui.Text("Log in to use this plugin.");
            return;
        }

        var currentJob = playerState.ClassJob.Value.Abbreviation.ToString();

        using var tabBar = ImRaii.TabBar("JobTabs");
        if (!tabBar.Success)
            return;

        using (var tab = ImRaii.TabItem("Reaper"))
        {
            if (tab.Success)
                DrawReaperTab(currentJob);
        }
    }

    private void DrawReaperTab(string currentJob)
    {
        var config = plugin.Configuration;

        ImGui.Spacing();
        ImGui.Text("Shadow of Death");

        var enabled = config.ReaperShadowOfDeathEnabled;
        if (ImGui.Checkbox("Glow when Death's Design is missing or running out", ref enabled))
        {
            config.ReaperShadowOfDeathEnabled = enabled;
            config.Save();
        }

        var threshold = config.ReaperRefreshThreshold;
        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);
        if (ImGui.SliderFloat("Seconds left", ref threshold, 1f, 60f, "%.0f"))
            config.ReaperRefreshThreshold = threshold;
        if (ImGui.IsItemDeactivatedAfterEdit())
            config.Save();
        ImGui.Separator();
        ImGui.Text("Hotbar position (hotbar 1)");

        var calibrating = plugin.HotbarGlow.CalibrationMode;
        if (ImGui.Checkbox("Show hotbar node IDs (calibration)", ref calibrating))
            plugin.HotbarGlow.CalibrationMode = calibrating;

        var nodeId = config.ReaperGlowSlotNodeId;
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("Slot node ID", ref nodeId))
        {
            config.ReaperGlowSlotNodeId = Math.Max(0, nodeId);
            config.Save();
        }

        var forceTest = plugin.HotbarGlow.ForceGlowTest;
        if (ImGui.Checkbox("Test: glow always on", ref forceTest))
            plugin.HotbarGlow.ForceGlowTest = forceTest;

        ImGui.Separator();
        ImGui.Text("Live check (for testing):");

        if (!config.ReaperShadowOfDeathEnabled)
        {
            ImGui.TextDisabled("This rule is turned off.");
            return;
        }

        if (currentJob != "RPR")
        {
            ImGui.TextDisabled("Switch to Reaper to test this rule.");
            return;
        }

        var result = plugin.ReaperRules.Evaluate(config.ReaperRefreshThreshold);
        var color = result.ShouldGlow ? new Vector4(0.4f, 1f, 0.4f, 1f) : new Vector4(0.7f, 0.7f, 0.7f, 1f);
        ImGui.TextColored(color, result.ShouldGlow ? "Shadow of Death should GLOW" : "No glow");
        ImGui.TextWrapped(result.Explanation);
    }
}
