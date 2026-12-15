using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Auras: Misc. only, empty for now. The aura tracker is its own main tab (TrackersTab.cs).
public partial class MainWindow
{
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

        if (ImGui.BeginTabItem("Misc."))
        {
            ImGui.Spacing();
            ImGui.TextDisabled("Nothing here yet.");
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }
}
