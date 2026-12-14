using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace SamplePlugin.Windows;

// Nameplates tab: our own HP bar and the Simple nameplate inside the game's nameplates (NameplateBars).
// Layout: what to show (checkboxes), then folds: Rectangle, Text and icon, Developer.
public partial class MainWindow
{
    private const ImGuiColorEditFlags NpColorFlags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar;

    private void DrawNameplates()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var changed = false;

        ImGui.TextWrapped("Our own pieces, drawn inside the game's nameplates (they move, scale and hide with them), " +
                          "on every nameplate where the game shows an HP bar.");
        ImGui.Spacing();

        changed |= Checkbox("Simple nameplate", () => config.NameplateSimple, v => config.NameplateSimple = v);
        ImGui.SameLine();
        ImGui.TextDisabled("(rectangle with name and level inside, icon to the left; clicking the rectangle targets)");

        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(config.NameplateSimple))
            changed |= Checkbox("Our own HP bar only", () => config.NameplateBarEnabled, v => config.NameplateBarEnabled = v);
        if (config.NameplateSimple)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("(included in the Simple nameplate)");
        }

        changed |= Checkbox("Hide the game's HP bar", () => config.NameplateHideGameBar, v => config.NameplateHideGameBar = v);
        ImGui.Spacing();

        var anyOn = config.NameplateBarEnabled || config.NameplateSimple;
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(!anyOn))
        {
            if (ImGui.CollapsingHeader("Rectangle (HP bar)##npbar", ImGuiTreeNodeFlags.DefaultOpen))
            {
                using var indent = Dalamud.Interface.Utility.Raii.ImRaii.PushIndent();
                ImGui.TextDisabled("Size and place, in plate units (a plate is 288x112).");
                changed |= SliderInt("X##npbar", () => config.NameplateBarX, v => config.NameplateBarX = v, -100, 300, scale);
                changed |= SliderInt("Y##npbar", () => config.NameplateBarY, v => config.NameplateBarY = v, -50, 200, scale);
                changed |= SliderInt("Width##npbar", () => config.NameplateBarWidth, v => config.NameplateBarWidth = v, 4, 400, scale);
                changed |= SliderInt("Height##npbar", () => config.NameplateBarHeight, v => config.NameplateBarHeight = v, 2, 100, scale);
                changed |= SliderInt("Border (inner gap)##npbar", () => config.NameplateBarPadding, v => config.NameplateBarPadding = v, 0, 20, scale);
                if (ImGui.Button("Simple nameplate size##npbar"))
                {
                    config.NameplateBarX = 44;
                    config.NameplateBarY = 80;
                    config.NameplateBarWidth = 200;
                    config.NameplateBarHeight = 24;
                    changed = true;
                }
                ImGui.SameLine();
                if (ImGui.Button("Same place as the game's bar##npbar"))
                {
                    config.NameplateBarX = 78;
                    config.NameplateBarY = 96;
                    config.NameplateBarWidth = 132;
                    config.NameplateBarHeight = 16;
                    changed = true;
                }

                changed |= Color("Background##npbar", () => config.NameplateBarBackColor, v => config.NameplateBarBackColor = v);
                ImGui.SameLine();
                changed |= Color("Fill##npbar", () => config.NameplateBarFillColor, v => config.NameplateBarFillColor = v);
            }

            using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(!config.NameplateSimple))
            {
                if (ImGui.CollapsingHeader("Text and icon (Simple nameplate)##npbar", ImGuiTreeNodeFlags.DefaultOpen))
                {
                    using var indent = Dalamud.Interface.Utility.Raii.ImRaii.PushIndent();
                    changed |= SliderInt("Text size##npbar", () => config.NameplateTextSize, v => config.NameplateTextSize = v, 6, 64, scale);
                    changed |= SliderInt("Text gap from the edges##npbar", () => config.NameplateTextInset, v => config.NameplateTextInset = v, 0, 40, scale);
                    changed |= SliderInt("Gap between icon and rectangle##npbar", () => config.NameplateIconGap, v => config.NameplateIconGap = v, -20, 40, scale);
                    changed |= Color("Text##npbar", () => config.NameplateTextColor, v => config.NameplateTextColor = v);
                    ImGui.SameLine();
                    changed |= Color("Text outline##npbar", () => config.NameplateTextOutlineColor, v => config.NameplateTextOutlineColor = v);

                    ImGui.Spacing();
                    changed |= Checkbox("Shorten long names##npbar", () => config.NameplateShortenNames, v => config.NameplateShortenNames = v);
                    ImGui.SameLine();
                    ImGui.TextDisabled("(\"Molten Phoebad\" -> \"Molten P.\")");
                    if (config.NameplateShortenNames)
                        changed |= SliderInt("Shorten names longer than (letters)##npbar", () => config.NameplateShortenOver, v => config.NameplateShortenOver = v, 1, 40, scale);
                }
            }

            if (ImGui.CollapsingHeader("Developer##npbar"))
            {
                using var indent = Dalamud.Interface.Utility.Raii.ImRaii.PushIndent();
                ImGui.TextDisabled("Test switches used while fixing the click zone. Leave both on.");
                changed |= Checkbox("Fit the click zone to the rectangle##npbar", () => config.NameplateFitClickZone, v => config.NameplateFitClickZone = v);
                changed |= Checkbox("Hide the game's name and icon##npbar", () => config.NameplateHideGameName, v => config.NameplateHideGameName = v);
            }
        }

        ImGui.Spacing();
        ImGui.TextDisabled("Tip: Ctrl+click a slider to type an exact number.");

        if (changed)
            config.Save();
    }

    private static bool Checkbox(string label, Func<bool> get, Action<bool> set)
    {
        var value = get();
        if (!ImGui.Checkbox(label, ref value))
            return false;
        set(value);
        return true;
    }

    private static bool Color(string label, Func<Vector4> get, Action<Vector4> set)
    {
        var value = get();
        if (!ImGui.ColorEdit4(label, ref value, NpColorFlags))
            return false;
        set(value);
        return true;
    }

    private static bool SliderInt(string label, Func<int> get, Action<int> set, int min, int max, float scale)
    {
        var value = get();
        ImGui.SetNextItemWidth(220 * scale);
        if (!ImGui.SliderInt(label, ref value, min, max))
            return false;
        set(value);
        return true;
    }
}
