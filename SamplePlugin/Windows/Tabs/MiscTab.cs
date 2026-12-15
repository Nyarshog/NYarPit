using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Misc.: options that belong to no other module.
public partial class MainWindow
{
    private void DrawMisc()
    {
        // Each main tab is a module: its first option switches the whole module on or off.
        var config = plugin.Configuration;
        if (Checkbox("Enable the Misc. module", () => config.MiscEnabled, v => config.MiscEnabled = v))
            config.Save();
        ImGui.Separator();

        using var off = ImRaii.Disabled(!config.MiscEnabled);
        ImGui.Spacing();
        if (Checkbox("Auto mouseover cast", () => config.MiscMouseoverCast, v => config.MiscMouseoverCast = v))
            config.Save();
        using var indent = ImRaii.PushIndent();
        ImGui.TextDisabled("Actions go to the character under your mouse: in the party list, on its nameplate, or the character itself.");
        ImGui.TextDisabled("If the action cannot be used on that one (an attack on a friend, a heal on an enemy), it goes to your target as always.");
        ImGui.TextDisabled("Macros and actions placed on the ground are left alone.");

        var cast = plugin.MouseoverCast;
        if (cast.Failed)
            ImGui.TextColored(Orange, "This could not start, see /xllog.");
        else if (config is { MiscEnabled: true, MiscMouseoverCast: true } && cast.Last != "")
            ImGui.Text($"Last action: {cast.Last}");
    }
}
