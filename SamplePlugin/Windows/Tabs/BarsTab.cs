using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Hotbars > Bars and > Texts: one tab per job (the rules, same editor for both), and Presets (their looks).
public partial class MainWindow
{
    private static readonly string[] BarAnchorNames = ["Top of the icon", "Middle of the icon", "Bottom of the icon"];
    private static readonly string[] BarTextPlaceNames = ["Left", "Center", "Right"];

    private void DrawBarsJobTab(string job, string currentJob) => DrawValueRules(job, currentJob, false);
    private void DrawTextsJobTab(string job, string currentJob) => DrawValueRules(job, currentJob, true);

    private void DrawValueRules(string job, string currentJob, bool isText)
    {
        var config = plugin.Configuration;
        var rules = isText ? config.Texts : config.Bars;
        var what = isText ? "text" : "bar";

        ImGui.Spacing();
        if (job != currentJob)
            ImGui.TextDisabled($"You are not on this job. These {what}s only show while you are.");
        DrawValueTest(isText);
        ImGui.Separator();

        BarRule? remove = null;
        for (var i = 0; i < rules.Count; i++)
        {
            var bar = rules[i];
            if (bar.Job != job)
                continue;
            using var id = ImRaii.PushId(i);
            if (DrawBarRule(bar, currentJob, isText))
                remove = bar;
        }

        if (remove != null)
        {
            rules.Remove(remove);
            config.Save();
        }

        ImGui.Spacing();
        if (AddButton($"Add {what}"))
        {
            rules.Add(new BarRule { Name = $"New {what}", Job = job, PresetId = LooksOf(isText).FirstOrDefault().Id ?? "" });
            config.Save();
        }
    }

    // Not a setting: off again after a reload.
    private void DrawValueTest(bool isText)
    {
        if (isText)
            Checkbox("Test: show every text of your job (a 20 second countdown)", () => plugin.HotbarBars.TestTexts, v => plugin.HotbarBars.TestTexts = v);
        else
            Checkbox("Test: show every bar of your job (a 20 second countdown)", () => plugin.HotbarBars.Test, v => plugin.HotbarBars.Test = v);
    }

    private List<(string Id, string Name)> LooksOf(bool isText)
        => isText
            ? plugin.Configuration.TextPresets.Select(p => (p.Id, p.Name)).ToList()
            : plugin.Configuration.BarPresets.Select(p => (p.Id, p.Name)).ToList();

    // Returns true if the user asked to delete this bar or text.
    private bool DrawBarRule(BarRule bar, string currentJob, bool isText)
    {
        var delete = false;
        using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
            delete = RemoveButton("Delete###deleteBar");
        Tip(isText ? "Hold Ctrl and click to delete this text." : "Hold Ctrl and click to delete this bar.");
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
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f), "Type the name of the action whose button gets it.");
        else if (plugin.RuleEngine.ActionIdsOf(bar.Actions).Count == 0)
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f), "No action with this name (check the spelling).");
        else
            ImGui.TextDisabled($"Buttons found right now: {plugin.SlotLocator.Find(plugin.RuleEngine.ActionIdsOf(bar.Actions), true).Count}. An action that replaces another one counts while it shows.");

        ImGui.Spacing();
        ImGui.Text(isText ? "The text shows:" : "The bar follows:");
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
                    changed |= Checkbox(isText ? "Also show 0" : "Also show the empty bar at 0", () => bar.ShowEmpty, v => bar.ShowEmpty = v);
                    break;
            }

            if (!isText)
            {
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
        }

        ImGui.Spacing();
        var looks = LooksOf(isText);
        var preset = looks.Find(p => p.Id == bar.PresetId);
        if (preset.Id == null)
            preset = looks.FirstOrDefault();
        ImGui.SetNextItemWidth(220 * scale);
        using (var combo = ImRaii.Combo("Look (Presets tab)", preset.Name ?? ""))
        {
            if (combo.Success)
            {
                foreach (var p in looks)
                {
                    if (!ImGui.Selectable($"{p.Name}###{p.Id}", p.Id == preset.Id))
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
            if (isText && value.Show && HotbarBars.TextOf(value, false) == "")
                value = value with { Show = false };
            ImGui.Spacing();
            ImGui.TextColored(value.Show ? new Vector4(0.4f, 1f, 0.4f, 1f) : new Vector4(0.7f, 0.7f, 0.7f, 1f), isText ? (value.Show ? "TEXT" : "No text") : value.Show ? "BAR" : "No bar");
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
        DrawValueTest(false);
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

    private void DrawTextPresetsTab()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;

        ImGui.Spacing();
        ImGui.TextDisabled("How texts look. Each text picks one of these. Positions are in hotbar units: an icon is 40x40.");
        DrawValueTest(true);
        ImGui.Separator();

        TextPreset? remove = null;
        for (var i = 0; i < config.TextPresets.Count; i++)
        {
            var look = config.TextPresets[i];
            using var id = ImRaii.PushId(i);

            // The last one stays: texts always need a look.
            using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl || config.TextPresets.Count == 1))
                if (RemoveButton("Delete###deleteLook"))
                    remove = look;
            Tip(config.TextPresets.Count == 1 ? "The last look cannot be deleted." : "Hold Ctrl and click to delete this look.");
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
            changed |= Dropdown("Place", BarTextPlaceNames, () => look.Place, v => look.Place = v, scale);
            changed |= SliderInt("X", () => look.X, v => look.X = v, -50, 50, scale);
            changed |= SliderInt("Y", () => look.Y, v => look.Y = v, -50, 50, scale);
            changed |= SliderInt("Text size", () => look.Size, v => look.Size = v, 6, 64, scale);
            changed |= DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
            using (ImRaii.Disabled(look.UseJobColor))
                changed |= Color("Text", () => look.Color, v => look.Color = v);
            ImGui.SameLine();
            changed |= Color("Text outline", () => look.OutlineColor, v => look.OutlineColor = v);
            changed |= DrawJobColor("(your current job, replaces the Text color)", () => look.UseJobColor, v => look.UseJobColor = v, () => look.JobColorMode, v => look.JobColorMode = v);
            changed |= Checkbox("Tenths under 10 seconds (3.4)", () => look.Tenths, v => look.Tenths = v);

            if (changed)
                config.Save();
        }

        if (remove != null)
        {
            config.TextPresets.Remove(remove); // its texts fall back to the first look
            config.Save();
        }

        ImGui.Spacing();
        if (AddButton("Add look"))
        {
            config.TextPresets.Add(new TextPreset());
            config.Save();
        }
    }
}
