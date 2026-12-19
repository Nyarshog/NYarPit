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
            Checkbox("Test: show every text of your job (a 20 second countdown)", () => plugin.HotbarBars.TestTexts, v => plugin.HotbarBars.TestTexts = v);
        else
            Checkbox("Test: show every bar of your job (a 20 second countdown)", () => plugin.HotbarBars.Test, v => plugin.HotbarBars.Test = v);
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
        DeleteUnused("looks", config.BarPresets, Share.UnusedBarPresets(), p => p.Name);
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
        DeleteUnused("looks", config.TextPresets, Share.UnusedTextPresets(), p => p.Name);
    }
}
