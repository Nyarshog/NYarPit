using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace SamplePlugin.Windows;

// Nameplates tab: our own HP bar and the Simple nameplate inside the game's nameplates (NameplateBars).
// Layout: "Replace the game's nameplates" (the whole module), then folds: Rectangle, Text and icon.
public partial class MainWindow
{
    private const ImGuiColorEditFlags NpColorFlags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar;

    private void DrawNameplates()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var changed = false;

        changed |= Checkbox("Replace the game's nameplates", () => config.NameplateSimple, v => config.NameplateSimple = v);
        ImGui.SameLine();
        ImGui.TextDisabled("(the whole Nameplates module; off = the game's own nameplates)");
        ImGui.Separator();
        ImGui.TextWrapped("Our own nameplate: a rectangle (HP) with the name and level inside, the icon to its left. " +
                          "It replaces the game's on every nameplate that shows an HP bar; clicking the rectangle targets.");
        ImGui.Spacing();

        var anyOn = config.NameplateSimple;
        using (Dalamud.Interface.Utility.Raii.ImRaii.Disabled(!anyOn))
        {
            if (ImGui.CollapsingHeader("Rectangle (HP)##npbar", ImGuiTreeNodeFlags.DefaultOpen))
            {
                using var indent = Dalamud.Interface.Utility.Raii.ImRaii.PushIndent();
                changed |= Checkbox("Same size at any distance##npbar", () => config.NameplateFixedSize, v => config.NameplateFixedSize = v);
                ImGui.SameLine();
                ImGui.TextDisabled("(off: shrinks with distance like the game's)");
                changed |= Checkbox("In front of obstacles##npbar", () => config.NameplateAlwaysInFront, v => config.NameplateAlwaysInFront = v);
                ImGui.SameLine();
                ImGui.TextDisabled("(off: walls and objects hide nameplates you have not targeted, like the game)");
                ImGui.TextDisabled("Size and place, in plate units (a plate is 288x112).");
                changed |= SliderInt("X##npbar", () => config.NameplateBarX, v => config.NameplateBarX = v, -100, 300, scale);
                changed |= SliderInt("Y##npbar", () => config.NameplateBarY, v => config.NameplateBarY = v, -50, 200, scale);
                changed |= SliderInt("Width##npbar", () => config.NameplateBarWidth, v => config.NameplateBarWidth = v, 4, 400, scale);
                changed |= SliderInt("Height##npbar", () => config.NameplateBarHeight, v => config.NameplateBarHeight = v, 2, 100, scale);
                changed |= SliderInt("Border (inner gap)##npbar", () => config.NameplateBarPadding, v => config.NameplateBarPadding = v, 0, 20, scale);
                if (ImGui.Button("Default size and place##npbar"))
                {
                    config.NameplateBarX = 44;
                    config.NameplateBarY = 80;
                    config.NameplateBarWidth = 200;
                    config.NameplateBarHeight = 24;
                    changed = true;
                }

                changed |= Color("Background##npbar", () => config.NameplateBarBackColor, v => config.NameplateBarBackColor = v);
                ImGui.SameLine();
                changed |= Color("Fill##npbar", () => config.NameplateBarFillColor, v => config.NameplateBarFillColor = v);
            }

            {
                if (ImGui.CollapsingHeader("Text and icon##npbar", ImGuiTreeNodeFlags.DefaultOpen))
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
