using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Reskin > Main Menu (MenuSkin.cs).
public partial class MainWindow
{
    private bool DrawMainMenu(MenuLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        var changed = Checkbox("Enable", () => look.Enabled, v => look.Enabled = v);
        Tip("The seven round buttons: Character, Duty, Logs, Travel, Party, Social and System.");
        using var off = ImRaii.Disabled(!look.Enabled);
        ImGui.Spacing();

        changed |= SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 6), 0, 4, scale);
        changed |= SliderInt("Space between (pixels)", () => look.Gap, v => look.Gap = Math.Clamp(v, 0, 12), 0, 12, scale);
        changed |= SliderInt("Sign size (%)", () => look.SignPercent, v => look.SignPercent = Math.Clamp(v, 30, 100), 30, 100, scale);
        changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Mouse over", () => look.HoverColor, v => look.HoverColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        changed |= Color("Sign", () => look.SignColor, v => look.SignColor = v);
        ImGui.SameLine();
        changed |= Color("Something new", () => look.NewColor, v => look.NewColor = v);
        return changed;
    }
}
