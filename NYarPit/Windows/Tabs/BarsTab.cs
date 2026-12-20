using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Hotbar Rules > Presets > Bars and > Texts: how they look.
public partial class MainWindow
{
    private static readonly string[] BarAnchorNames = ["Top of the icon", "Middle of the icon", "Bottom of the icon"];
    private static readonly string[] BarTextPlaceNames = ["Left", "Center", "Right"];

    // Not a setting: off again after a reload.
    private void DrawValueTest(bool isText)
    {
        if (isText)
            Checkbox("Show every number of your job as a test (counts down from 20 seconds)", () => plugin.HotbarBars.TestTexts, v => plugin.HotbarBars.TestTexts = v);
        else
            Checkbox("Show every bar of your job as a test (counts down from 20 seconds)", () => plugin.HotbarBars.Test, v => plugin.HotbarBars.Test = v);
    }

    private List<(string Id, string Name)> LooksOf(bool isText)
        => isText
            ? plugin.Configuration.TextPresets.Select(p => (p.Id, p.Name)).ToList()
            : plugin.Configuration.BarPresets.Select(p => (p.Id, p.Name)).ToList();

    private void DrawBarPresetsTab()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;

        ImGui.Spacing();
        ImGui.TextDisabled(Lang.Of("How a bar on a button looks. Each bar rule picks one of these styles. Sizes: an icon is 40x40."));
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
            Tip(config.BarPresets.Count == 1 ? "You need at least one style." : "Hold Ctrl and click to delete this style.");
            ImGui.SameLine();
            if (!Theme.Fold($"{look.Name}###lookHeader"))
                continue;

            using var indent = ImRaii.PushIndent();
            var changed = false;
            var name = look.Name;
            ImGui.SetNextItemWidth(220 * scale);
            if (ImGui.InputText(Lang.Label("Name"), ref name, 64))
            {
                look.Name = name;
                changed = true;
            }

            changed |= Dropdown("Vertical position", BarAnchorNames, () => look.Anchor, v => look.Anchor = v, scale);
            changed |= SliderInt("X", () => look.X, v => look.X = v, -50, 50, scale);
            changed |= SliderInt("Y", () => look.Y, v => look.Y = v, -50, 50, scale);
            changed |= SliderInt("Width", () => look.Width, v => look.Width = Math.Clamp(v, 2, 200), 4, 100, scale);
            changed |= SliderInt("Height", () => look.Height, v => look.Height = Math.Clamp(v, 2, 100), 2, 50, scale);
            changed |= SliderInt("Border width", () => look.Padding, v => look.Padding = Math.Max(0, v), 0, 10, scale);
            changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
            ImGui.SameLine();
            changed |= Color("Fill", () => look.FillColor, v => look.FillColor = v);
            changed |= Checkbox("Start from the right", () => look.FromRight, v => look.FromRight = v);
            changed |= Checkbox("Fills up over time (off: empties)", () => look.FillUp, v => look.FillUp = v);

            changed |= ElementFold("Text", () => look.Text.Show, v => look.Text.Show = v, () =>
            {
                var c = Dropdown("Horizontal position", BarTextPlaceNames, () => look.TextPlace, v => look.TextPlace = v, scale);
                c |= SliderInt("X", () => look.TextX, v => look.TextX = v, -50, 50, scale);
                c |= SliderInt("Y", () => look.TextY, v => look.TextY = v, -50, 50, scale);
                c |= DrawTextLook(look.Text);
                c |= Checkbox("One decimal below 10 seconds (3.4)", () => look.Tenths, v => look.Tenths = v);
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
        if (AddButton("Add style"))
        {
            config.BarPresets.Add(new BarPreset { Name = Lang.Of("New bar style") });
            config.Save();
        }
        DeleteUnused("styles", config.BarPresets, Share.UnusedBarPresets(), p => p.Name);
    }

    private void DrawTextPresetsTab()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;

        ImGui.Spacing();
        ImGui.TextDisabled(Lang.Of("How a number on a button looks. Each number rule picks one of these styles. Sizes: an icon is 40x40."));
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
            Tip(config.TextPresets.Count == 1 ? "You need at least one style." : "Hold Ctrl and click to delete this style.");
            ImGui.SameLine();
            if (!Theme.Fold($"{look.Name}###lookHeader"))
                continue;

            using var indent = ImRaii.PushIndent();
            var changed = false;
            var name = look.Name;
            ImGui.SetNextItemWidth(220 * scale);
            if (ImGui.InputText(Lang.Label("Name"), ref name, 64))
            {
                look.Name = name;
                changed = true;
            }

            changed |= Dropdown("Vertical position", BarAnchorNames, () => look.Anchor, v => look.Anchor = v, scale);
            changed |= Dropdown("Horizontal position", BarTextPlaceNames, () => look.Place, v => look.Place = v, scale);
            changed |= SliderInt("X", () => look.X, v => look.X = v, -50, 50, scale);
            changed |= SliderInt("Y", () => look.Y, v => look.Y = v, -50, 50, scale);
            changed |= SliderInt("Text size", () => look.Size, v => look.Size = v, 6, 64, scale);
            changed |= DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
            using (ImRaii.Disabled(look.UseJobColor))
                changed |= Color("Text", () => look.Color, v => look.Color = v);
            ImGui.SameLine();
            changed |= Color("Text outline", () => look.OutlineColor, v => look.OutlineColor = v);
            changed |= DrawJobColor("(your current job, replaces the Text color)", () => look.UseJobColor, v => look.UseJobColor = v, () => look.JobColorMode, v => look.JobColorMode = v);
            changed |= Checkbox("One decimal below 10 seconds (3.4)", () => look.Tenths, v => look.Tenths = v);

            if (changed)
                config.Save();
        }

        if (remove != null)
        {
            config.TextPresets.Remove(remove); // its texts fall back to the first look
            config.Save();
        }

        ImGui.Spacing();
        if (AddButton("Add style"))
        {
            config.TextPresets.Add(new TextPreset { Name = Lang.Of("New number style") });
            config.Save();
        }
        DeleteUnused("styles", config.TextPresets, Share.UnusedTextPresets(), p => p.Name);
    }
}
