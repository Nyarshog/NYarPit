using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Reskin: our own look for parts of the game's interface, instead of texture mods.
public partial class MainWindow
{
    private void DrawReskin()
    {
        // Each main tab is a module: its first option switches the whole module on or off.
        var config = plugin.Configuration;
        if (Checkbox("Enable the Reskin module", () => config.ReskinEnabled, v => config.ReskinEnabled = v))
            config.Save();
        ImGui.Separator();

        using var off = ImRaii.Disabled(!config.ReskinEnabled);
        if (!ImGui.BeginTabBar("ReskinTabs"))
            return;
        if (ImGui.BeginTabItem("Hotbar"))
        {
            if (DrawHotbarSkin(config.ReskinHotbar))
                config.Save();
            ImGui.EndTabItem();
        }
        foreach (var name in new[] { "Minimap", "Limit Break", "Currency", "Bags" })
        {
            if (!ImGui.BeginTabItem(name))
                continue;
            ImGui.TextDisabled("Nothing here yet.");
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private static bool DrawHotbarSkin(HotbarSkin skin)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = false;
        ImGui.Spacing();
        changed |= ElementFold("Slots", () => skin.Slots, v => skin.Slots = v, () =>
        {
            ImGui.TextDisabled("The same border and background on every slot, empty or not.");
            var edited = SliderInt("Border width (pixels)", () => skin.BorderWidth, v => skin.BorderWidth = v, 1, 4, scale);
            edited |= Color("Border color", () => skin.BorderColor, v => skin.BorderColor = v);
            edited |= Color("Background color", () => skin.BackColor, v => skin.BackColor = v);
            return edited;
        });
        changed |= ElementFold("Brackets", () => skin.Brackets, v => skin.Brackets = v, () =>
        {
            ImGui.TextDisabled("The corners around a slot when you hover it or press its key.");
            return Color("Color", () => skin.BracketsColor, v => skin.BracketsColor = v);
        });
        changed |= ElementFold("Glow", () => skin.Glow, v => skin.Glow = v, () =>
        {
            ImGui.TextDisabled("Flat dashes for the game's own glow. Colors from your glow rules still apply.");
            return false;
        });
        return changed;
    }
}
