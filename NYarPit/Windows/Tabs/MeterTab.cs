using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Meter: damage and healing of you, your party and your alliance.
public partial class MainWindow
{
    private void DrawMeter()
    {
        var config = plugin.Configuration;
        var look = config.Meter;
        var meter = plugin.MeterBars;
        var scale = ImGuiHelpers.GlobalScale;

        ImGui.Spacing();
        if (plugin.MeterReader.Failed)
            ImGui.TextColored(Orange, Lang.Of("The meter cannot count right now. If reloading the plugin does not help, restart the game. Details are in /xllog."));
        ImGui.TextDisabled(Lang.Of("Starts from 0 when you enter combat. The last fight stays until then."));
        ImGui.TextDisabled(Lang.Of("Damage over time is an estimate if several players have it on the same enemy. Healing includes overhealing."));
        ImGui.Spacing();

        // Not settings: off again after a reload.
        Checkbox("Show a test meter", () => meter.Test, v => meter.Test = v);
        ImGui.SameLine();
        Checkbox("Test with an alliance raid", () => meter.TestRaid, v => meter.TestRaid = v);
        ImGui.SameLine();
        Checkbox("Unlock position", () => meter.Unlocked, v => meter.Unlocked = v);
        Tip("Shows the test meter, so you can drag it with the mouse. It locks again when you close this window.");
        ImGui.Spacing();

        var changed = ElementFold("Position and size", null, null, () =>
        {
            var c = PixelField("X", () => look.X, v => look.X = v);
            c |= PixelField("Y", () => look.Y, v => look.Y = v);
            Tip("The bottom left corner of the meter, from the middle of the screen. The bars are stacked upward from there.");
            c |= SliderInt("Width", () => look.Width, v => look.Width = Math.Clamp(v, 50, 1500), 150, 800, scale);
            c |= SliderInt("Bar height", () => look.Height, v => look.Height = Math.Clamp(v, 8, 100), 10, 50, scale);
            c |= SliderInt("Spacing", () => look.Spacing, v => look.Spacing = Math.Clamp(v, 0, 100), 0, 20, scale);
            c |= SliderInt("Maximum bars", () => look.Rows, v => look.Rows = Math.Clamp(v, 1, 48), 1, 24, scale);
            c |= SliderInt("Maximum bars in an alliance raid", () => look.RaidRows, v => look.RaidRows = Math.Clamp(v, 1, 48), 1, 48, scale);
            return c;
        });
        changed |= ElementFold("Bars", null, null, () =>
        {
            var c = Dropdown("Fill color", JobIconColorNames, () => look.ColorMode, v => look.ColorMode = v, scale);
            c |= SliderInt("Shading (%)", () => look.ShadePercent, v => look.ShadePercent = Math.Clamp(v, 0, 100), 0, 100, scale);
            if (look.ColorMode == JobIconColor.Custom)
            {
                c |= Color("Fill", () => look.FillColor, v => look.FillColor = v);
                ImGui.SameLine();
            }
            c |= Color("Background", () => look.BackColor, v => look.BackColor = v);
            ImGui.TextDisabled(Lang.Of("The job icons are those of Job Icons > Unit Frames."));
            return c;
        });
        changed |= ElementFold("Name", () => look.Name.Show, v => look.Name.Show = v, () => DrawTextLook(look.Name));
        changed |= ElementFold("Numbers", () => look.Numbers.Show, v => look.Numbers.Show = v, () =>
        {
            ImGui.TextDisabled(Lang.Of("Shows the total, then the amount per second. The font Axis costs the least FPS here."));
            return DrawTextLook(look.Numbers);
        });
        changed |= ElementFold("Combat timer", () => look.ShowTimer, v => look.ShowTimer = v, () =>
        {
            ImGui.TextDisabled(Lang.Of("A bar above the others with how long the fight takes. It stops when the fight ends."));
            var c = SliderInt("Height", () => look.TimerHeight, v => look.TimerHeight = Math.Clamp(v, 8, 100), 10, 50, scale);
            c |= Color("Background", () => look.TimerColor, v => look.TimerColor = v);
            return c | DrawTextLook(look.Timer);
        });
        changed |= ElementFold("Tabs", null, null, () =>
        {
            var c = SliderInt("Height", () => look.TabHeight, v => look.TabHeight = Math.Clamp(v, 8, 100), 10, 50, scale);
            c |= Color("Background", () => look.TabColor, v => look.TabColor = v);
            ImGui.SameLine();
            c |= Color("Picked", () => look.PickedTabColor, v => look.PickedTabColor = v);
            return c | DrawTextLook(look.Tabs);
        });
        if (changed)
            config.Save();
    }
}
