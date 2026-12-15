using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Hotbars > Bars: one tab per job (the bars), and Presets (their looks).
public partial class MainWindow
{
    private static readonly string[] BarAnchorNames = ["Top of the icon", "Middle of the icon", "Bottom of the icon"];
    private static readonly string[] BarTextPlaceNames = ["Left", "Center", "Right"];

    private void DrawBarsJobTab(string job, string currentJob)
    {
        var config = plugin.Configuration;

        ImGui.Spacing();
        if (job != currentJob)
            ImGui.TextDisabled("You are not on this job. These bars only show while you are.");
        // Not a setting: off again after a reload.
        Checkbox("Test: show every bar (a 20 second countdown)", () => plugin.HotbarBars.Test, v => plugin.HotbarBars.Test = v);
        ImGui.Separator();

        BarRule? remove = null;
        for (var i = 0; i < config.Bars.Count; i++)
        {
            var bar = config.Bars[i];
            if (bar.Job != job)
                continue;
            using var id = ImRaii.PushId(i);
            if (DrawBarRule(bar, currentJob))
                remove = bar;
        }

        if (remove != null)
        {
            config.Bars.Remove(remove);
            config.Save();
        }

        ImGui.Spacing();
        if (AddButton("Add bar"))
        {
            config.Bars.Add(new BarRule { Job = job, PresetId = config.BarPresets.Count > 0 ? config.BarPresets[0].Id : "" });
            config.Save();
        }
    }

    // Returns true if the user asked to delete this bar.
    private bool DrawBarRule(BarRule bar, string currentJob)
    {
        var delete = false;
        using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
            delete = RemoveButton("Delete###deleteBar");
        Tip("Hold Ctrl and click to delete this bar.");
        ImGui.SameLine();
        if (!ImGui.CollapsingHeader($"{bar.Name}###header"))
            return delete;

        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var indent = 20f * scale;
        ImGui.Indent(indent);

        var changed = Checkbox("Enabled", () => bar.Enabled, v => bar.Enabled = v);
        var name = bar.Name;
        if (ImGui.InputText("Name", ref name, 64))
        {
            bar.Name = name;
            changed = true;
        }

        var actions = bar.Actions;
        if (ImGui.InputText("Show on actions (comma separated)", ref actions, 256))
        {
            bar.Actions = actions;
            changed = true;
        }
        if (bar.Actions.Trim() == "")
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f), "Type the name of the action whose button gets the bar.");
        else if (plugin.RuleEngine.ActionIdsOf(bar.Actions).Count == 0)
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f), "No action with this name (check the spelling).");
        else
            ImGui.TextDisabled($"Buttons found right now: {plugin.SlotLocator.Find(plugin.RuleEngine.ActionIdsOf(bar.Actions), true).Count}. An action that replaces another one counts while it shows.");

        ImGui.Spacing();
        ImGui.Text("The bar follows:");
        using (ImRaii.PushIndent())
        using (ImRaii.PushId("source"))
        {
            var source = bar.Source;
            var type = (int)source.Type;
            ImGui.SetNextItemWidth(220 * scale);
            if (ImGui.Combo("Type", ref type, "Aura (time left)\0Cooldown (time left)\0Resource (gauge, MP)\0"))
            {
                source.Type = (ConditionType)type;
                changed = true;
            }

            switch (source.Type)
            {
                case ConditionType.Aura:
                    DrawAuraPick(source, ref changed);
                    break;
                case ConditionType.Cooldown:
                    DrawCooldownPick(source, ref changed);
                    break;
                default:
                    DrawGaugePick(source, bar.Job, ref changed);
                    changed |= Checkbox("Also show the empty bar at 0", () => bar.ShowEmpty, v => bar.ShowEmpty = v);
                    break;
            }

            var full = bar.Full;
            ImGui.SetNextItemWidth(90 * scale);
            if (ImGui.InputFloat(source.Type == ConditionType.Gauge ? "Amount of a full bar" : "Seconds of a full bar", ref full, 0, 0, "%.1f"))
            {
                bar.Full = Math.Max(0f, full);
                changed = true;
            }
            ImGui.SameLine();
            ImGui.TextDisabled(source.Type == ConditionType.Gauge ? "(0 = automatic: 100, or your maximum MP)" : "(0 = automatic)");
        }

        ImGui.Spacing();
        var preset = config.BarPresets.Find(p => p.Id == bar.PresetId) ?? (config.BarPresets.Count > 0 ? config.BarPresets[0] : null);
        ImGui.SetNextItemWidth(220 * scale);
        using (var combo = ImRaii.Combo("Look (Presets tab)", preset?.Name ?? ""))
        {
            if (combo.Success)
            {
                foreach (var p in config.BarPresets)
                {
                    if (!ImGui.Selectable($"{p.Name}###{p.Id}", p == preset))
                        continue;
                    bar.PresetId = p.Id;
                    changed = true;
                }
            }
        }

        ImGui.Spacing();
        ImGui.Text("Only show if:");
        if (bar.Conditions.Count == 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("(no conditions: whenever there is something to show)");
        }
        DrawConditions(bar.Conditions, null, bar.Job, bar.Enabled && currentJob == bar.Job, ref changed);

        if (bar.Enabled && currentJob == bar.Job)
        {
            var value = plugin.RuleEngine.Measure(bar);
            ImGui.Spacing();
            ImGui.TextColored(value.Show ? new Vector4(0.4f, 1f, 0.4f, 1f) : new Vector4(0.7f, 0.7f, 0.7f, 1f), value.Show ? "BAR" : "No bar");
            ImGui.SameLine();
            ImGui.TextWrapped(value.Explanation);
        }

        if (changed)
            config.Save();
        ImGui.Spacing();
        ImGui.Unindent(indent);
        return delete;
    }

    private void DrawBarPresetsTab()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;

        ImGui.Spacing();
        ImGui.TextDisabled("How bars look. Each bar picks one of these. Sizes are in hotbar units: an icon is 40x40.");
        Checkbox("Test: show every bar of your job (a 20 second countdown)", () => plugin.HotbarBars.Test, v => plugin.HotbarBars.Test = v);
        ImGui.Separator();

        BarPreset? remove = null;
        for (var i = 0; i < config.BarPresets.Count; i++)
        {
            var look = config.BarPresets[i];
            using var id = ImRaii.PushId(i);

            // The last one stays: bars always need a look.
            using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl || config.BarPresets.Count == 1))
                if (RemoveButton("Delete###deleteLook"))
                    remove = look;
            Tip(config.BarPresets.Count == 1 ? "The last look cannot be deleted." : "Hold Ctrl and click to delete this look.");
            ImGui.SameLine();
            if (!ImGui.CollapsingHeader($"{look.Name}###lookHeader"))
                continue;

            using var indent = ImRaii.PushIndent();
            var changed = false;
            var name = look.Name;
            ImGui.SetNextItemWidth(220 * scale);
            if (ImGui.InputText("Name", ref name, 64))
            {
                look.Name = name;
                changed = true;
            }

            changed |= Dropdown("Position", BarAnchorNames, () => look.Anchor, v => look.Anchor = v, scale);
            changed |= SliderInt("X", () => look.X, v => look.X = v, -50, 50, scale);
            changed |= SliderInt("Y", () => look.Y, v => look.Y = v, -50, 50, scale);
            changed |= SliderInt("Width", () => look.Width, v => look.Width = Math.Clamp(v, 2, 200), 4, 100, scale);
            changed |= SliderInt("Height", () => look.Height, v => look.Height = Math.Clamp(v, 2, 100), 2, 50, scale);
            changed |= SliderInt("Border (inner gap)", () => look.Padding, v => look.Padding = Math.Max(0, v), 0, 10, scale);
            changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
            ImGui.SameLine();
            changed |= Color("Fill", () => look.FillColor, v => look.FillColor = v);
            changed |= Checkbox("Start from the right", () => look.FromRight, v => look.FromRight = v);
            changed |= Checkbox("Fill up over time (off = empties)", () => look.FillUp, v => look.FillUp = v);

            changed |= ElementFold("Text", () => look.Text.Show, v => look.Text.Show = v, () =>
            {
                var c = Dropdown("Place", BarTextPlaceNames, () => look.TextPlace, v => look.TextPlace = v, scale);
                c |= SliderInt("X", () => look.TextX, v => look.TextX = v, -50, 50, scale);
                c |= SliderInt("Y", () => look.TextY, v => look.TextY = v, -50, 50, scale);
                c |= DrawTextLook(look.Text);
                c |= Checkbox("Tenths under 10 seconds (3.4)", () => look.Tenths, v => look.Tenths = v);
                return c;
            });

            if (changed)
                config.Save();
        }

        if (remove != null)
        {
            config.BarPresets.Remove(remove); // its bars fall back to the first look
            config.Save();
        }

        ImGui.Spacing();
        if (AddButton("Add look"))
        {
            config.BarPresets.Add(new BarPreset());
            config.Save();
        }
    }
}
