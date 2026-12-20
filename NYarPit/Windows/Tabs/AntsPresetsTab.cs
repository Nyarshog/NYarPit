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
            (GlowImageMode.GameAnts, "The game's own dashes, in your color"),
            (GlowImageMode.BuiltInAnts, "Our glow, with your own shape and speed"),
            (GlowImageMode.MyImage, "My own picture"),
        };

        var current = Array.Find(labels, l => l.Mode == preset.ImageMode).Label ?? labels[0].Label;
        ImGui.SetNextItemWidth(320 * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo(Lang.Label("Glow"), Lang.Of(current)))
        {
            if (combo.Success)
            {
                foreach (var (mode, label) in labels)
                {
                    if (ImGui.Selectable(Lang.Label(label), preset.ImageMode == mode))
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
            if (ImGui.Combo(Lang.Label("Shape"), ref style, Lang.Choices("Dashes\0Dots\0Soft glow\0")))
            {
                preset.ApplyStyleDefaults((AntStyle)style);
                changed = true;
            }

            var (thicknessLabel, segmentsLabel, lengthLabel) = preset.AntStyle switch
            {
                AntStyle.Dots => ("Dot size", "Number of dots", ""),
                AntStyle.Glow => ("Glow width", "Number of sparks", "Spark tail length"),
                _ => ("Thickness", "Number of dashes", "Dash length"),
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
                if (ImGui.SliderFloat(Lang.Label("Strength of the glow below (%)"), ref glowBase, 0f, 100f, "%.0f"))
                {
                    preset.AntGlowBase = glowBase / 100f;
                    changed = true;
                }
            }

            var corner = preset.AntCornerRadius;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (ImGui.SliderFloat(Lang.Label("Round corners (0 = square)"), ref corner, 0f, 22f, "%.1f"))
            {
                preset.AntCornerRadius = corner;
                changed = true;
            }

            var direction = preset.AntClockwise ? 1 : 0;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (ImGui.Combo(Lang.Label("Direction"), ref direction, Lang.Choices("Counter-clockwise, like the game's\0Clockwise\0")))
            {
                preset.AntClockwise = direction == 1;
                changed = true;
            }

            var speed = preset.AntSpeed;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (ImGui.SliderFloat(Lang.Label("Speed (steps per second)"), ref speed, 0f, 8f, "%.2f"))
            {
                preset.AntSpeed = speed;
                changed = true;
            }

            ImGui.TextDisabled(Lang.Of("Most changes show a moment after you let go of the slider."));
        }
        else
        {
            var path = preset.ImagePath;
            ImGui.SetNextItemWidth(420 * ImGuiHelpers.GlobalScale);
            if (ImGui.InputText(Lang.Label("Picture (path of a PNG file, or of a file in the game)"), ref path, 512))
            {
                preset.ImagePath = path;
                changed = true;
            }

            if (GlowPieces.ImageExists(preset.ImagePath))
                ImGui.TextColored(new Vector4(0.4f, 1f, 0.4f, 1f), Lang.Of("Picture found."));
            else
                ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f), Lang.Of("There is no picture here, so nothing will show."));

            if (!System.IO.Path.IsPathRooted(preset.ImagePath.Trim()))
            {
                ImGui.TextDisabled(Lang.Of("Size of the picture in the game's file (its normal size, not the high resolution one):"));
                changed |= IntField("U", preset.U, v => preset.U = v);
                changed |= IntField("V", preset.V, v => preset.V = v);
                changed |= IntField("Picture width", preset.TexWidth, v => preset.TexWidth = v);
                changed |= IntField("Picture height", preset.TexHeight, v => preset.TexHeight = v);
            }
        }

        ImGui.TextDisabled(Lang.Of("On the button (the game's own glow is 48x48):"));
        changed |= SliderField("Width", preset.PieceWidth, 8, 96, v => preset.PieceWidth = v);
        changed |= SliderField("Height", preset.PieceHeight, 8, 96, v => preset.PieceHeight = v);
        changed |= SliderField("Move right (+) or left (-)", preset.OffsetX, -24, 24, v => preset.OffsetX = v);
        changed |= SliderField("Move down (+) or up (-)", preset.OffsetY, -24, 24, v => preset.OffsetY = v);

        return changed;
    }

    private static bool IntField(string label, int value, Action<int> set)
    {
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (!ImGui.InputInt(Lang.Label(label), ref value))
            return false;
        set(Math.Max(0, value));
        return true;
    }

    private static bool SliderField(string label, int value, int min, int max, Action<int> set)
    {
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (!ImGui.SliderInt(Lang.Label(label), ref value, min, max))
            return false;
        set(value);
        return true;
    }

    private void DrawPresetsTab()
    {
        var config = plugin.Configuration;

        ImGui.Spacing();
        ImGui.TextWrapped(Lang.Of("How a glow looks. Each glow rule and each tracker picks one of these styles. Change a style, and everything that uses it changes along."));
        ImGui.Separator();

        var removeIndex = -1;
        for (var i = 0; i < config.Presets.Count; i++)
        {
            var preset = config.Presets[i];
            using var id = ImRaii.PushId(i);

            // Foldable, like the rules in the Reaper tab. "###" keeps it open while the name is edited.
            if (!Theme.Fold($"{preset.Name}###presetHeader"))
                continue;

            var changed = false;

            var name = preset.Name;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (ImGui.InputText(Lang.Label("Name"), ref name, 64))
            {
                preset.Name = name;
                changed = true;
            }

            var color = new Vector3(preset.Color.X, preset.Color.Y, preset.Color.Z);
            if (ImGui.ColorEdit3(Lang.Label("Color"), ref color))
            {
                preset.Color = new Vector4(color, 1f);
                changed = true;
            }

            var intensity = preset.Intensity;
            ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
            if (ImGui.SliderFloat(Lang.Label("Strength"), ref intensity, 0.1f, 1f, "%.2f"))
            {
                preset.Intensity = intensity;
                changed = true;
            }

            if (DrawPresetImage(preset))
                changed = true;

            if (RemoveButton("Delete style"))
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

        if (AddButton("Add style"))
        {
            config.Presets.Add(new AppearancePreset { Name = Lang.Of("New style") });
            config.Save();
        }
        DeleteUnused("styles", config.Presets, Share.UnusedPresets(), p => p.Name);
    }
}
