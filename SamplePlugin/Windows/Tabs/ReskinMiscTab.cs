using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace SamplePlugin.Windows;

// Reskin > Misc.: the simple reskins, each in a fold with its own switch.
public partial class MainWindow
{
    private bool DrawReskinMisc(Configuration config)
    {
        ImGui.Spacing();
        var changed = ElementFold("Main Menu", () => config.ReskinMainMenu.Enabled, v => config.ReskinMainMenu.Enabled = v, () => DrawMainMenu(config.ReskinMainMenu));
        changed |= ElementFold("Main Scenario", () => config.ReskinScenario.Enabled, v => config.ReskinScenario.Enabled = v, () => DrawScenario(config.ReskinScenario));
        changed |= ElementFold("Click Menus", () => config.ReskinClickMenus.Enabled, v => config.ReskinClickMenus.Enabled = v, () => DrawClickMenus(config.ReskinClickMenus));
        return changed;
    }

    // Instead of Edit HUD's place. unlocked: not a setting.
    private bool DrawPlace(SkinPlace place, ref bool unlocked)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Checkbox("Unlock position", ref unlocked);
        Tip("Drag it with the mouse. Off again when this window closes.");
        ImGui.SameLine();
        var changed = false;
        if (ImGui.Button("Copy the place from Edit HUD"))
        {
            place.Filled = false;
            changed = true;
        }
        Tip("Edit HUD does not move it while this is on. This takes over the game's place and size once.");
        changed |= SliderInt("X", () => place.X, v => place.X = v, -2000, 2000, scale);
        changed |= SliderInt("Y", () => place.Y, v => place.Y = v, -1200, 1200, scale);
        Tip("The top left corner, from the middle of the screen, in pixels.");
        changed |= SliderInt("Scale (%)", () => place.Scale, v => place.Scale = Math.Clamp(v, 30, 400), 50, 300, scale);
        return changed;
    }

    // MenuSkin.cs
    private bool DrawMainMenu(MenuLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled("The seven round buttons: Character, Duty, Logs, Travel, Party, Social and System.");
        var changed = DrawPlace(look.Place, ref plugin.MenuSkin.Unlocked);
        ImGui.Spacing();
        changed |= SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 6), 0, 4, scale);
        changed |= SliderInt("Space between (pixels)", () => look.Gap, v => look.Gap = Math.Clamp(v, 0, 12), 0, 12, scale);
        changed |= SliderInt("Sign size (%)", () => look.SignPercent, v => look.SignPercent = Math.Clamp(v, 30, 100), 30, 100, scale);
        changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Mouse over", () => look.HoverColor, v => look.HoverColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        changed |= Color("Sign", () => look.SignColor, v => look.SignColor = v);
        ImGui.SameLine();
        changed |= Color("Something new", () => look.NewColor, v => look.NewColor = v);
        return changed;
    }

    // ScenarioSkin.cs
    private bool DrawScenario(ScenarioLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled("The main scenario guide, with the quests below it.");
        var changed = DrawPlace(look.Place, ref plugin.ScenarioSkin.Unlocked);
        ImGui.Spacing();
        changed |= SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 4), 0, 4, scale);
        changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Title background", () => look.TitleColor, v => look.TitleColor = v);
        ImGui.SameLine();
        changed |= Color("Mouse over", () => look.HoverColor, v => look.HoverColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        changed |= Color("Meteor", () => look.SignColor, v => look.SignColor = v);
        ImGui.SameLine();
        changed |= Color("Other quests' sign", () => look.MarkColor, v => look.MarkColor = v);
        ImGui.SameLine();
        changed |= Color("Text", () => look.TextColor, v => look.TextColor = v);
        changed |= DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
        changed |= SliderInt("Text size", () => look.TextSize, v => look.TextSize = Math.Clamp(v, 8, 20), 8, 18, scale);
        return changed;
    }

    // ClickMenuSkin.cs
    private bool DrawClickMenus(ClickMenuLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled("The menus of a right click, of the main menu and of the chat's channels. Lines with colors or symbols keep the game's font.");
        var changed = SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 4), 0, 4, scale);
        changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Title background", () => look.TitleColor, v => look.TitleColor = v);
        ImGui.SameLine();
        changed |= Color("Mouse over", () => look.HoverColor, v => look.HoverColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        ImGui.SameLine();
        changed |= Color("Channel in use", () => look.CheckColor, v => look.CheckColor = v);
        changed |= DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
        changed |= SliderInt("Text size", () => look.TextSize, v => look.TextSize = Math.Clamp(v, 8, 20), 8, 18, scale);
        return changed;
    }
}
