using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Unit Frames: one sub-tab per frame (UnitFrames.cs). Only the player's for now.
public partial class MainWindow
{
    private static readonly string[] UnitTextContentNames = ["Name", "HP % | short amount", "HP %", "HP amount", "HP amount, short", "MP amount", "MP %", "Level"];
    private static readonly string[] UnitTextPlaceNames = ["Top left", "Top", "Top right", "Left", "Center", "Right", "Bottom left", "Bottom", "Bottom right"];

    private void DrawUnitFrames()
    {
        // Each main tab is a module: its first option switches the whole module on or off.
        var config = plugin.Configuration;
        if (Checkbox("Enable the Unit Frames module", () => config.UnitFramesEnabled, v => config.UnitFramesEnabled = v))
            config.Save();
        if (plugin.OverlayWindows.Failed)
            ImGui.TextColored(Orange, "Unit frames could not start, see /xllog.");

        using var off = ImRaii.Disabled(!config.UnitFramesEnabled);
        Checkbox("Unlock positions", () => plugin.UnitFrames.Unlocked, v => plugin.UnitFrames.Unlocked = v);
        Tip("Drag the frame with the mouse. Locked again when this window closes.");
        ImGui.Separator();

        if (!ImGui.BeginTabBar("UnitFrameTabs"))
            return;
        if (ImGui.BeginTabItem("Player"))
        {
            if (DrawUnitFrame(config.UnitFramePlayer))
                config.Save();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private bool DrawUnitFrame(UnitFrame frame)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = Checkbox("Enable", () => frame.Enabled, v => frame.Enabled = v);
        using var off = ImRaii.Disabled(!frame.Enabled);
        changed |= Checkbox("Hide the game's HP and MP bars", () => frame.HideGameFrame, v => frame.HideGameFrame = v);
        changed |= Checkbox("Clickable", () => frame.Clickable, v => frame.Clickable = v);
        Tip("Left click targets you, right click opens the game's menu. Off: clicks go through the frame.");
        ImGui.Spacing();

        changed |= ElementFold("Frame", null, null, () =>
        {
            var c = SliderInt("X", () => frame.X, v => frame.X = v, -2000, 2000, scale);
            c |= SliderInt("Y", () => frame.Y, v => frame.Y = v, -1200, 1200, scale);
            c |= SliderInt("Width", () => frame.Width, v => frame.Width = Math.Clamp(v, 10, 1000), 40, 600, scale);
            c |= SliderInt("Height", () => frame.Height, v => frame.Height = Math.Clamp(v, 8, 400), 10, 200, scale);
            c |= SliderInt("Border", () => frame.Border, v => frame.Border = Math.Clamp(v, 0, 20), 0, 5, scale);
            c |= SliderInt("Shading (%)", () => frame.ShadePercent, v => frame.ShadePercent = Math.Clamp(v, 0, 100), 0, 100, scale);
            c |= Color("Border color", () => frame.BorderColor, v => frame.BorderColor = v);
            ImGui.SameLine();
            return c | Color("Missing HP or MP", () => frame.BackColor, v => frame.BackColor = v);
        });
        changed |= ElementFold("Health", null, null, () =>
        {
            var c = DrawJobColor("(replaces the color below)", () => frame.UseJobColor, v => frame.UseJobColor = v, () => frame.JobColorMode, v => frame.JobColorMode = v);
            return c | Color("Health color", () => frame.HealthColor, v => frame.HealthColor = v);
        });
        changed |= ElementFold("Mana (GP and CP too)", () => frame.ShowMana, v => frame.ShowMana = v, () =>
        {
            var c = SliderInt("Mana height", () => frame.ManaHeight, v => frame.ManaHeight = Math.Clamp(v, 1, 200), 1, 50, scale);
            return c | Color("Mana color", () => frame.ManaColor, v => frame.ManaColor = v);
        });

        ImGui.Spacing();
        ImGui.TextDisabled("Texts, placed inside the health bar:");
        UnitText? remove = null;
        for (var i = 0; i < frame.Texts.Length; i++)
        {
            var text = frame.Texts[i];
            using var id = ImRaii.PushId(i);
            changed |= ElementFold($"Text {i + 1}", () => text.Look.Show, v => text.Look.Show = v, () =>
            {
                var c = Dropdown("Shows", UnitTextContentNames, () => text.Content, v => text.Content = v, scale);
                c |= Dropdown("Place", UnitTextPlaceNames, () => text.Place, v => text.Place = v, scale);
                c |= SliderInt("X", () => text.X, v => text.X = v, -200, 200, scale);
                c |= SliderInt("Y", () => text.Y, v => text.Y = v, -100, 100, scale);
                c |= DrawTextLook(text.Look);
                if (RemoveButton("Remove text"))
                    remove = text;
                return c;
            });
        }
        if (remove != null)
        {
            frame.Texts = frame.Texts.Where(t => t != remove).ToArray();
            changed = true;
        }
        ImGui.Spacing();
        if (AddButton("Add text"))
        {
            frame.Texts = [.. frame.Texts, new UnitText { Content = UnitTextContent.Level, Place = UnitTextPlace.TopRight }];
            changed = true;
        }
        return changed;
    }
}
