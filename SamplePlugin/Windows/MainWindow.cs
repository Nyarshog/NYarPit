using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace SamplePlugin.Windows;

public class MainWindow : Window, IDisposable
{
    private readonly Plugin plugin;

    public MainWindow(Plugin plugin, string goatImagePath)
        : base("N'yar'pit##MainWindow", ImGuiWindowFlags.None)
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(460, 320),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };

        this.plugin = plugin;
    }

    public void Dispose() { }

    public override void Draw()
    {
        var currentJob = RuleEngine.CurrentJob();
        if (currentJob == "")
        {
            ImGui.Text("Log in to use this plugin.");
            return;
        }

        using var tabBar = ImRaii.TabBar("JobTabs");
        if (!tabBar.Success)
            return;

        using (var tab = ImRaii.TabItem("Reaper"))
        {
            if (tab.Success)
                DrawJobTab("RPR", currentJob);
        }
        using (var tab = ImRaii.TabItem("Inspector"))
        {
            if (tab.Success)
            {
                plugin.HotbarInspector.Draw();
                ImGui.Separator();
                plugin.SlotLocator.DrawDebug();
            }
        }
        using (var tab = ImRaii.TabItem("Lab"))
        {
            if (tab.Success)
            {
                if (ImGui.CollapsingHeader("Own glow piece (step 2)", ImGuiTreeNodeFlags.DefaultOpen))
                    plugin.GlowPieceLab.Draw();
                if (ImGui.CollapsingHeader("Existing pieces (old lab)"))
                    plugin.NodeLab.Draw();
            }
        }
        using (var tab = ImRaii.TabItem("Presets"))
        {
            if (tab.Success)
                DrawPresetsTab();
        }
    }
    // The "Glow image" part of a preset. Returns true if something changed.
    private static bool DrawPresetImage(AppearancePreset preset)
    {
        var changed = false;
        const string antsLabel = "Game ants (recolor the game's ants)";
        const string imageLabel = "My image (own piece, ants off while it shows)";

        ImGui.SetNextItemWidth(320 * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo("Glow image", preset.ImageMode == GlowImageMode.MyImage ? imageLabel : antsLabel))
        {
            if (combo.Success)
            {
                if (ImGui.Selectable(antsLabel, preset.ImageMode == GlowImageMode.GameAnts))
                {
                    preset.ImageMode = GlowImageMode.GameAnts;
                    changed = true;
                }

                if (ImGui.Selectable(imageLabel, preset.ImageMode == GlowImageMode.MyImage))
                {
                    preset.ImageMode = GlowImageMode.MyImage;
                    changed = true;
                }
            }
        }

        if (preset.ImageMode != GlowImageMode.MyImage)
            return changed;

        using var indent = ImRaii.PushIndent();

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

            if (ImGui.Button("Delete preset"))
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

        if (ImGui.Button("Add preset"))
        {
            config.Presets.Add(new AppearancePreset());
            config.Save();
        }
    }
    private void DrawJobTab(string job, string currentJob)
    {
        var config = plugin.Configuration;

        ImGui.Spacing();
        if (job != currentJob)
            ImGui.TextDisabled("You are not on this job. These rules only run while you are.");

        var forceTest = plugin.HotbarGlow.ForceGlowTest;
        if (ImGui.Checkbox("Test: make every rule glow (for checking slots)", ref forceTest))
            plugin.HotbarGlow.ForceGlowTest = forceTest;

        ImGui.Separator();

        var removeIndex = -1;
        for (var i = 0; i < config.Rules.Count; i++)
        {
            var rule = config.Rules[i];
            if (rule.Job != job)
                continue;

            using var id = ImRaii.PushId(i);
            if (DrawRule(rule, currentJob))
                removeIndex = i;
        }

        if (removeIndex >= 0)
        {
            config.Rules.RemoveAt(removeIndex);
            config.Save();
        }

        ImGui.Spacing();
        if (ImGui.Button("Add rule"))
        {
            config.Rules.Add(new GlowRule { Job = job });
            config.Save();
        }
    }

    // Returns true if the user asked to delete this rule.
    private bool DrawRule(GlowRule rule, string currentJob)
    {
        if (!ImGui.CollapsingHeader($"{rule.Name}###header"))
            return false;

        var config = plugin.Configuration;
        var changed = false;
        var delete = false;

        var enabled = rule.Enabled;
        if (ImGui.Checkbox("Enabled", ref enabled))
        {
            rule.Enabled = enabled;
            changed = true;
        }

        var name = rule.Name;
        if (ImGui.InputText("Name", ref name, 64))
        {
            rule.Name = name;
            changed = true;
        }

        using (var combo = ImRaii.Combo("Condition", ConditionLabel(rule.Condition)))
        {
            if (combo.Success)
            {
                foreach (var type in Enum.GetValues<ConditionType>())
                {
                    if (ImGui.Selectable(ConditionLabel(type), type == rule.Condition))
                    {
                        rule.Condition = type;
                        changed = true;
                    }
                }
            }
        }

        switch (rule.Condition)
        {
            case ConditionType.TargetStatusMissingOrExpiring:
                var statusName = rule.StatusName;
                if (ImGui.InputText("Status name", ref statusName, 64))
                {
                    rule.StatusName = statusName;
                    changed = true;
                }

                var seconds = rule.Threshold;
                if (ImGui.InputFloat("Glow at or below (seconds)", ref seconds))
                {
                    rule.Threshold = seconds;
                    changed = true;
                }
                break;

            case ConditionType.ActionOffCooldown:
                var actionName = rule.ActionName;
                if (ImGui.InputText("Action name", ref actionName, 64))
                {
                    rule.ActionName = actionName;
                    changed = true;
                }
                break;

            case ConditionType.ReaperSoulAtLeast:
                var soul = rule.Threshold;
                if (ImGui.InputFloat("Soul gauge at least", ref soul))
                {
                    rule.Threshold = soul;
                    changed = true;
                }
                break;
        }

        const string overlayLabel = "Overlay (my own glow)";
        const string nativeLabel = "Game highlight (marching ants)";

        using (var modeCombo = ImRaii.Combo("Glow mode", rule.Mode == GlowMode.Overlay ? overlayLabel : nativeLabel))
        {
            if (modeCombo.Success)
            {
                if (ImGui.Selectable(overlayLabel, rule.Mode == GlowMode.Overlay))
                {
                    rule.Mode = GlowMode.Overlay;
                    changed = true;
                }

                if (ImGui.Selectable(nativeLabel, rule.Mode == GlowMode.GameHighlight))
                {
                    rule.Mode = GlowMode.GameHighlight;
                    changed = true;
                }
            }
        }

        if (rule.Mode == GlowMode.GameHighlight)
        {
            var highlightName = rule.HighlightActionName;
            if (ImGui.InputText("Actions (Comma separated)", ref highlightName, 256))

            {
                rule.HighlightActionName = highlightName;
                changed = true;
            }
            var replace = rule.ReplaceGameHighlight;
            if (ImGui.Checkbox("Replace the game's own ants for this action", ref replace))
            {
                rule.ReplaceGameHighlight = replace;
                changed = true;
            }
            var currentPreset = config.Presets.Find(p => p.Id == rule.PresetId);
            using (var presetCombo = ImRaii.Combo("Appearance preset", currentPreset?.Name ?? "None (game default)"))
            {
                if (presetCombo.Success)
                {
                    if (ImGui.Selectable("None (game default)", currentPreset == null))
                    {
                        rule.PresetId = "";
                        changed = true;
                    }

                    foreach (var preset in config.Presets)
                    {
                        if (ImGui.Selectable($"{preset.Name}##{preset.Id}", preset.Id == rule.PresetId))
                        {
                            rule.PresetId = preset.Id;
                            changed = true;
                        }
                    }
                }
            }

            var priority = rule.Priority;
            ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
            if (ImGui.InputInt("Priority (if two rules share a slot)", ref priority))
            {
                rule.Priority = priority;
                changed = true;
            }

            var autoFind = rule.AutoFindSlot;
            if (ImGui.Checkbox("Find the slot automatically (ignores Hotbar and Slot node ID below)", ref autoFind))
            {
                rule.AutoFindSlot = autoFind;
                changed = true;
            }

            if (rule.PresetId != "" && !rule.AutoFindSlot && rule.SlotNodeId <= 0)
                ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f), "Set the Slot node ID below: the tint needs it.");
        }
        ImGui.Spacing();
        ImGui.Text("Where to glow:");

        var hotbar = rule.Hotbar;
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("Hotbar (1-10)", ref hotbar))
        {
            rule.Hotbar = Math.Clamp(hotbar, 1, 10);
            changed = true;
        }

        var nodeId = rule.SlotNodeId;
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("Slot node ID", ref nodeId))
        {
            rule.SlotNodeId = Math.Max(0, nodeId);
            changed = true;
        }

        var showing = plugin.HotbarGlow.CalibrationHotbar == rule.Hotbar;
        if (ImGui.Button(showing ? "Hide node IDs" : "Show node IDs on this hotbar"))
            plugin.HotbarGlow.CalibrationHotbar = showing ? 0 : rule.Hotbar;

        ImGui.SameLine();
        if (ImGui.Button("Delete rule"))
            delete = true;

        if (rule.Enabled && currentJob == rule.Job)
        {
            var result = plugin.RuleEngine.Evaluate(rule);
            var color = result.ShouldGlow ? new Vector4(0.4f, 1f, 0.4f, 1f) : new Vector4(0.7f, 0.7f, 0.7f, 1f);
            ImGui.TextColored(color, result.ShouldGlow ? "GLOW" : "No glow");
            ImGui.SameLine();
            ImGui.TextWrapped(result.Explanation);
        }

        if (changed)
            config.Save();

        ImGui.Spacing();
        return delete;
    }

    private static string ConditionLabel(ConditionType type) => type switch
    {
        ConditionType.TargetStatusMissingOrExpiring => "Target status missing or about to expire",
        ConditionType.ActionOffCooldown => "Action is off cooldown",
        ConditionType.ReaperSoulAtLeast => "Reaper Soul gauge at least...",
        _ => type.ToString(),
    };
}
