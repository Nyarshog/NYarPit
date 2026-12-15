using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using KamiToolKit.Core.Enums;

namespace SamplePlugin.Windows;

// Auras: Additional Auras (our own tracker) and Misc. (empty for now).
public partial class MainWindow
{
    private static readonly string[] OverlayLayerNames = ["Background", "Behind the interface", "Above the interface", "In front of everything"];

    private void DrawAuras()
    {
        // Each main tab is a module: its first option switches the whole module on or off.
        var config = plugin.Configuration;
        if (Checkbox("Enable the Auras module", () => config.AurasEnabled, v => config.AurasEnabled = v))
            config.Save();
        ImGui.Separator();

        using var off = ImRaii.Disabled(!config.AurasEnabled);
        if (!ImGui.BeginTabBar("AuraTabs"))
            return;

        if (ImGui.BeginTabItem("Additional Auras"))
        {
            DrawAuraTest();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Misc."))
        {
            ImGui.Spacing();
            ImGui.TextDisabled("Nothing here yet.");
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private void DrawAuraTest()
    {
        var test = plugin.AuraTest;
        var scale = ImGuiHelpers.GlobalScale;
        var screen = ImGui.GetMainViewport().Size;

        ImGui.Spacing();
        ImGui.TextWrapped("First step: one made-up aura, as a native element of our own. Nothing here is saved.");
        Checkbox("Show the test aura", () => test.Show, v => test.Show = v);
        ImGui.SameLine();
        ImGui.TextDisabled(test.State);
        SliderInt("X", () => test.X, v => test.X = v, 0, (int)screen.X, scale);
        SliderInt("Y", () => test.Y, v => test.Y = v, 0, (int)screen.Y, scale);
        Checkbox("Click-through", () => test.ClickThrough, v => test.ClickThrough = v);
        ImGui.SameLine();
        ImGui.TextDisabled(test.ClickThrough ? "(clicks reach what is behind it)" : $"(it catches clicks and shows a tooltip; clicks caught: {test.Clicks})");
        Dropdown("Layer", OverlayLayerNames, () => test.Layer, v => test.Layer = v, scale);

        // 0 = that window does not exist (yet).
        ImGui.TextDisabled($"Game layer of the test aura: {StatusInfoInspector.LayerOf(AuraTest.WindowOf(test.Layer))}, of the game's status info: {StatusInfoInspector.LayerOf("_StatusCustom0")}");
    }
}
