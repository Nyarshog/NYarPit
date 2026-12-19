using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Hotbar Rules > Presets > Ants & Glows.
public partial class MainWindow
{
    // The "Glow image" part of a preset. Returns true if something changed.
    private static bool DrawPresetImage(AppearancePreset preset)
    {
        var changed = false;
        var labels = new (GlowImageMode Mode, string Label)[]
        {
            (GlowImageMode.GameAnts, "Game ants (recolor the game's ants)"),
            (GlowImageMode.BuiltInAnts, "Built-in ants (drawn by the plugin, game ants off)"),
            (GlowImageMode.MyImage, "My image (own picture, game ants off)"),
        };

        var current = Array.Find(labels, l => l.Mode == preset.ImageMode).Label ?? labels[0].Label;
        ImGui.SetNextItemWidth(320 * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo("Glow image", current))
        {
            if (combo.Success)
            {
                foreach (var (mode, label) in labels)
                {
                    if (ImGui.Selectable(label, preset.ImageMode == mode))
                    {
                        // Picking built-in ants starts from the chosen style's default values.
                        if (mode == GlowImageMode.BuiltInAnts && preset.ImageMode != mode)
                            preset.ApplyStyleDefaults(preset.AntStyle);
                        preset.ImageMode = mode;
                        changed = true;
                    }
                }
            }
        }

        if (!preset.UsesOwnPiece)
            return changed;

        using var indent = ImRaii.PushIndent();

        if (preset.ImageMode == GlowImageMode.BuiltInAnts)
        {
            var style = (int)preset.AntStyle;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (ImGui.Combo("Style", ref style, "Dashes\0Dots\0Soft glow\0"))
            {
                preset.ApplyStyleDefaults((AntStyle)style);
                changed = true;
            }

            var (thicknessLabel, segmentsLabel, lengthLabel) = preset.AntStyle switch
            {
                AntStyle.Dots => ("Dot size", "Number of dots", ""),
                AntStyle.Glow => ("Glow width", "Number of sparks", "Spark tail length"),
                _ => ("Thickness", "Segments (dashes around)", "Dash length"),
            };

            var thickness = preset.AntThickness;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (ImGui.SliderFloat(thicknessLabel, ref thickness, 0.5f, 10f, "%.2f"))
            {
                preset.AntThickness = thickness;
                changed = true;
            }

            changed |= SliderField(segmentsLabel, preset.AntSegments, 1, 48, v => preset.AntSegments = v);

            if (lengthLabel != "")
            {
                var length = preset.AntDashLength * 100f;
                ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
                if (ImGui.SliderFloat($"{lengthLabel} (%)", ref length, 5f, 95f, "%.0f"))
                {
                    preset.AntDashLength = length / 100f;
                    changed = true;
                }
            }

            if (preset.AntStyle == AntStyle.Glow)
            {
                var glowBase = preset.AntGlowBase * 100f;
                ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
                if (ImGui.SliderFloat("Glow base strength (%)", ref glowBase, 0f, 100f, "%.0f"))
                {
                    preset.AntGlowBase = glowBase / 100f;
                    changed = true;
                }
            }

            var corner = preset.AntCornerRadius;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (ImGui.SliderFloat("Corner roundness (0 = square)", ref corner, 0f, 22f, "%.1f"))
            {
                preset.AntCornerRadius = corner;
                changed = true;
            }

            var direction = preset.AntClockwise ? 1 : 0;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (ImGui.Combo("Direction", ref direction, "Counter-clockwise (like the game)\0Clockwise\0"))
            {
                preset.AntClockwise = direction == 1;
                changed = true;
            }

            var speed = preset.AntSpeed;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (ImGui.SliderFloat("Speed (steps per second)", ref speed, 0f, 8f, "%.2f"))
            {
                preset.AntSpeed = speed;
                changed = true;
            }

            ImGui.TextDisabled("Style, size, thickness, count, length, corners and glow strength redraw a moment after you stop moving the slider.");
        }
        else
        {
            var path = preset.ImagePath;
            ImGui.SetNextItemWidth(420 * ImGuiHelpers.GlobalScale);
            if (ImGui.InputText("Image (PNG path or game path)", ref path, 512))
            {
                preset.ImagePath = path;
                changed = true;
            }

            if (GlowPieces.ImageExists(preset.ImagePath))
                ImGui.TextColored(new Vector4(0.4f, 1f, 0.4f, 1f), "Image found.");
            else
                ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f), "Image not found: nothing will show.");

            if (!System.IO.Path.IsPathRooted(preset.ImagePath.Trim()))
            {
                ImGui.TextDisabled("Picture inside the game file (normal-size units):");
                changed |= IntField("U", preset.U, v => preset.U = v);
                changed |= IntField("V", preset.V, v => preset.V = v);
                changed |= IntField("Picture width", preset.TexWidth, v => preset.TexWidth = v);
                changed |= IntField("Picture height", preset.TexHeight, v => preset.TexHeight = v);
            }
        }

        ImGui.TextDisabled("On screen (centered on the 48x48 ants box, then nudged):");
        changed |= SliderField("Width (on screen)", preset.PieceWidth, 8, 96, v => preset.PieceWidth = v);
        changed |= SliderField("Height (on screen)", preset.PieceHeight, 8, 96, v => preset.PieceHeight = v);
        changed |= SliderField("Nudge (+ right, - left)", preset.OffsetX, -24, 24, v => preset.OffsetX = v);
        changed |= SliderField("Nudge (+ down, - up)", preset.OffsetY, -24, 24, v => preset.OffsetY = v);

        return changed;
    }

    private static bool IntField(string label, int value, Action<int> set)
    {
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (!ImGui.InputInt(label, ref value))
            return false;
        set(Math.Max(0, value));
        return true;
    }

    private static bool SliderField(string label, int value, int min, int max, Action<int> set)
    {
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (!ImGui.SliderInt(label, ref value, min, max))
            return false;
        set(value);
        return true;
    }

    private void DrawPresetsTab()
    {
        var config = plugin.Configuration;

        ImGui.Spacing();
        ImGui.TextWrapped("Appearance presets. A rule in Game highlight mode picks one. Glow image: recolor the game's ants, or show your own image instead. Slots that don't belong to a rule are never changed.");
        ImGui.Separator();

        var removeIndex = -1;
        for (var i = 0; i < config.Presets.Count; i++)
        {
            var preset = config.Presets[i];
            using var id = ImRaii.PushId(i);

            // Foldable, like the rules in the Reaper tab. "###" keeps it open while the name is edited.
            if (!ImGui.CollapsingHeader($"{preset.Name}###presetHeader"))
                continue;

            var changed = false;

            var name = preset.Name;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (ImGui.InputText("Name", ref name, 64))
            {
                preset.Name = name;
                changed = true;
            }

            var color = new Vector3(preset.Color.X, preset.Color.Y, preset.Color.Z);
            if (ImGui.ColorEdit3("Color", ref color))
            {
                preset.Color = new Vector4(color, 1f);
                changed = true;
            }

            var intensity = preset.Intensity;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (ImGui.SliderFloat("Intensity", ref intensity, 0.1f, 1f, "%.2f"))
            {
                preset.Intensity = intensity;
                changed = true;
            }

            if (DrawPresetImage(preset))
                changed = true;

            if (RemoveButton("Delete preset"))
                removeIndex = i;

            if (changed)
                config.Save();

            ImGui.Separator();
        }

        if (removeIndex >= 0)
        {
            var removedId = config.Presets[removeIndex].Id;
            config.Presets.RemoveAt(removeIndex);
            foreach (var rule in config.Rules)
            {
                if (rule.PresetId == removedId)
                    rule.PresetId = "";
            }
            config.Save();
        }

        if (AddButton("Add preset"))
        {
            config.Presets.Add(new AppearancePreset());
            config.Save();
        }
        DeleteUnused("presets", config.Presets, Share.UnusedPresets(), p => p.Name);
    }
}
