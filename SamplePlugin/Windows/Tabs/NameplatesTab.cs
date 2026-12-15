using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Nameplates tab: our own nameplates inside the game's (NameplateBars).
// Layout: "Replace the game's nameplates" (the whole module), then one sub-tab per kind of character,
// each with its own on/off switch and its own full set of settings (NameplateStyle).
public partial class MainWindow
{
    private const ImGuiColorEditFlags NpColorFlags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar;

    private void DrawNameplates()
    {
        var config = plugin.Configuration;
        var changed = false;

        changed |= Checkbox("Replace the game's nameplates", () => config.NameplateSimple, v => config.NameplateSimple = v);
        ImGui.SameLine();
        ImGui.TextDisabled("(the whole Nameplates module; off = the game's own nameplates)");
        ImGui.Separator();

        using (ImRaii.Disabled(!config.NameplateSimple))
        {
            if (ImGui.BeginTabBar("NameplateTypes"))
            {
                changed |= DrawNameplateType(NameplateType.HostileNpc, "Enemies, including the ones that do not attack first.");
                changed |= DrawNameplateType(NameplateType.FriendlyNpc, "NPCs with an HP bar that are not enemies: pets, chocobos, duty companions.");
                changed |= DrawNameplateType(NameplateType.HostilePlayer, "Players you can fight (PvP).");
                changed |= DrawNameplateType(NameplateType.FriendlyPlayer, "You, your party and every other player.");
                ImGui.EndTabBar();
            }
        }

        if (changed)
            config.Save();
    }

    private bool DrawNameplateType(NameplateType type, string description)
    {
        var label = NameplateTypes.Label(type);
        if (!ImGui.BeginTabItem(label))
            return false;

        // The ID keeps each sub-tab's sliders and folds separate.
        ImGui.PushID($"np{type}");
        var style = plugin.Configuration.NameplateStyleOf(type);
        var changed = Checkbox($"Enable {label} nameplates", () => style.Enabled, v => style.Enabled = v);
        ImGui.SameLine();
        ImGui.TextDisabled("(off = the game's own nameplate for these)");
        ImGui.TextDisabled(description);
        ImGui.Separator();

        using (ImRaii.Disabled(!style.Enabled))
            changed |= DrawNameplateStyle(style, type is NameplateType.HostilePlayer or NameplateType.FriendlyPlayer);

        ImGui.PopID();
        ImGui.EndTabItem();
        return changed;
    }

    private static bool DrawNameplateStyle(NameplateStyle style, bool isPlayer)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = false;

        if (ImGui.CollapsingHeader("Rectangle (HP)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            using var indent = ImRaii.PushIndent();
            changed |= Checkbox("Same size at any distance", () => style.FixedSize, v => style.FixedSize = v);
            ImGui.SameLine();
            ImGui.TextDisabled("(off: shrinks with distance like the game's)");
            changed |= Checkbox("In front of obstacles", () => style.AlwaysInFront, v => style.AlwaysInFront = v);
            ImGui.SameLine();
            ImGui.TextDisabled("(off: walls and objects hide nameplates you have not targeted, like the game)");
            ImGui.TextDisabled("Size and place, in plate units (a plate is 288x112).");
            changed |= SliderInt("X", () => style.X, v => style.X = v, -100, 300, scale);
            changed |= SliderInt("Y", () => style.Y, v => style.Y = v, -50, 200, scale);
            changed |= SliderInt("Width", () => style.Width, v => style.Width = v, 4, 400, scale);
            changed |= SliderInt("Height", () => style.Height, v => style.Height = v, 2, 100, scale);
            changed |= SliderInt("Border (inner gap)", () => style.Padding, v => style.Padding = v, 0, 20, scale);
            if (ImGui.Button("Default size and place"))
            {
                style.X = 44;
                style.Y = 80;
                style.Width = 200;
                style.Height = 24;
                changed = true;
            }

            changed |= Color("Background", () => style.BackColor, v => style.BackColor = v);
            ImGui.SameLine();
            var jobColor = isPlayer && style.UseJobColor;
            using (ImRaii.Disabled(jobColor))
                changed |= Color("Fill", () => style.FillColor, v => style.FillColor = v);

            if (isPlayer)
            {
                changed |= Checkbox("Color by role or job", () => style.UseJobColor, v => style.UseJobColor = v);
                ImGui.SameLine();
                ImGui.TextDisabled("(replaces the Fill color)");
                using var off = ImRaii.Disabled(!style.UseJobColor);
                using var indentMode = ImRaii.PushIndent();
                changed |= ModeButton(style, "Role", JobColorMode.Role);
                ImGui.SameLine();
                changed |= ModeButton(style, "Job (FF Logs colors)", JobColorMode.Job);
            }
        }

        if (ImGui.CollapsingHeader("Text and icon", ImGuiTreeNodeFlags.DefaultOpen))
        {
            using var indent = ImRaii.PushIndent();
            changed |= SliderInt("Text size", () => style.TextSize, v => style.TextSize = v, 6, 64, scale);
            changed |= SliderInt("Text gap from the edges", () => style.TextInset, v => style.TextInset = v, 0, 40, scale);
            changed |= SliderInt("Gap between icon and rectangle", () => style.IconGap, v => style.IconGap = v, -20, 40, scale);
            changed |= Color("Text", () => style.TextColor, v => style.TextColor = v);
            ImGui.SameLine();
            changed |= Color("Text outline", () => style.TextOutlineColor, v => style.TextOutlineColor = v);

            ImGui.Spacing();
            changed |= Checkbox("Shorten long names", () => style.ShortenNames, v => style.ShortenNames = v);
            ImGui.SameLine();
            ImGui.TextDisabled("(\"Molten Phoebad\" -> \"Molten P.\")");
            if (style.ShortenNames)
                changed |= SliderInt("Shorten names longer than (letters)", () => style.ShortenOver, v => style.ShortenOver = v, 1, 40, scale);
        }

        ImGui.Spacing();
        ImGui.TextDisabled("Tip: Ctrl+click a slider to type an exact number.");
        return changed;
    }

    private static bool ModeButton(NameplateStyle style, string label, JobColorMode mode)
    {
        if (!ImGui.RadioButton(label, style.JobColorMode == mode))
            return false;
        style.JobColorMode = mode;
        return true;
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
