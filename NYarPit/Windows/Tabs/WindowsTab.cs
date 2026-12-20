using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Reskin > Windows (WindowSkin.cs).
public partial class MainWindow
{
    private bool DrawWindows(WindowLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        var changed = false;
        ImGui.Spacing();

        changed |= ElementFold("Frame and background", () => look.Frame, v => look.Frame = v, () =>
        {
            var c = SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 10), 0, 5, scale);
            c |= Color("Background", () => look.BackColor, v => look.BackColor = v);
            ImGui.SameLine();
            c |= Color("Title", () => look.TitleColor, v => look.TitleColor = v);
            ImGui.SameLine();
            c |= Color("Border color", () => look.BorderColor, v => look.BorderColor = v);
            ImGui.SameLine();
            return c | Color("Border of the window in use", () => look.ActiveBorderColor, v => look.ActiveBorderColor = v);
        });
        changed |= ElementFold("Buttons", null, null, () => DrawWindowButtons(look));

        changed |= ElementFold("Windows to leave alone", null, null, () =>
        {
            ImGui.TextDisabled(Lang.Of("Open a window in the game, and it appears here. Tick it to keep the game's look for that window."));
            var c = false;
            foreach (var name in plugin.WindowSkin.OnScreen.Concat(plugin.DutyReadySkin.Shown ? [DutyReadySkin.Name] : []).Concat(plugin.DutyDetailFit.Active ? [DutyDetailFit.Name] : []).Append(TalkSkin.Name).Concat(look.Skip).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList())
                c |= Checkbox(name, () => look.Skip.Contains(name), v => look.Skip = v ? [.. look.Skip, name] : look.Skip.Where(n => n != name).ToArray());
            return c;
        });
        return changed;
    }

    private bool DrawTooltipLook(TooltipLook tips)
    {
        var scale = ImGuiHelpers.GlobalScale;
        return ElementFold("New look for tooltips", () => tips.Enabled, v => tips.Enabled = v, () =>
        {
            ImGui.TextDisabled(Lang.Of("For items and actions. Their font is set under Window Style > Buttons > Font of texts and lists, and their position in the game's HUD Layout."));
            var c = Checkbox("Also the small ones, such as names of buttons", () => tips.Small, v => tips.Small = v);
            c |= SliderInt("Border (pixels)", () => tips.Border, v => tips.Border = Math.Clamp(v, 0, 10), 0, 5, scale);
            c |= Color("Background", () => tips.BackColor, v => tips.BackColor = v);
            ImGui.SameLine();
            c |= Color("Border color", () => tips.BorderColor, v => tips.BorderColor = v);
            ImGui.SameLine();
            c |= Color("Lines", () => tips.LineColor, v => tips.LineColor = v);
            ImGui.SameLine();
            return c | Color("Behind the item level", () => tips.BandColor, v => tips.BandColor = v);
        });
    }

    private bool DrawCharacterWindow(WindowLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        var own = look.Character;
        var c = Checkbox("Rearrange the gear slots", () => own.Arrange, v => own.Arrange = v);
        Tip("Soul crystal and facewear in the top corners, main hand first in the left column.");
        c |= Checkbox("Border around the preview", () => own.PreviewBorder, v => own.PreviewBorder = v);
        Tip("The same border as around the windows: Window Style > Frame and background.");
        c |= Checkbox("Show the condition below each slot", () => own.Bars, v => own.Bars = v);
        using var off = ImRaii.Disabled(!own.Bars);
        c |= SliderInt("Text size", () => own.TextSize, v => own.TextSize = Math.Clamp(v, 6, 12), 6, 12, scale);
        c |= SliderInt("Low below (%)", () => own.LowPercent, v => own.LowPercent = Math.Clamp(v, 0, 100), 0, 100, scale);
        c |= Color("Good", () => own.GoodColor, v => own.GoodColor = v);
        ImGui.SameLine();
        c |= Color("Above 100%", () => own.OverColor, v => own.OverColor = v);
        ImGui.SameLine();
        c |= Color("Low", () => own.LowColor, v => own.LowColor = v);
        ImGui.SameLine();
        return c | Color("Empty part", () => own.BackColor, v => own.BackColor = v);
    }

    // The X of every window, and what is inside the windows (ButtonSkin.cs).
    private bool DrawWindowButtons(WindowLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var inside = look.Inside;
        var changed = ElementFold("Close button (X)", () => look.Close, v => look.Close = v, () =>
        {
            var c = SliderInt("Size", () => look.CloseSize, v => look.CloseSize = Math.Clamp(v, 10, 28), 10, 28, scale);
            c |= SliderInt("Round corners (%)", () => look.CloseRounding, v => look.CloseRounding = Math.Clamp(v, 0, 100), 0, 100, scale);
            c |= SliderInt("Border (pixels)", () => look.CloseBorder, v => look.CloseBorder = Math.Clamp(v, 0, 6), 0, 4, scale);
            c |= Color("X", () => look.CloseColor, v => look.CloseColor = v);
            ImGui.SameLine();
            c |= Color("X under the mouse", () => look.CloseHighlight, v => look.CloseHighlight = v);
            ImGui.SameLine();
            c |= Color("Background", () => look.CloseBack, v => look.CloseBack = v);
            ImGui.SameLine();
            return c | Color("Border color", () => look.CloseBorderColor, v => look.CloseBorderColor = v);
        });
        ImGui.Spacing();
        ImGui.TextDisabled(Lang.Of("The X changes on every window. The rest works in these so far: vendors, Repair, Materia Melding, Desynthesis, titles, Character, Free Company, Journal, Duty Finder, Party Finder, logs (crafting, gathering, hunting), Collectables, Market Board, retainers, glamours, housing signs, Character Configuration, Item Comparison, Item Search List, amounts and Yes/No questions."));
        changed |= Checkbox("Tabs", () => inside.Tabs, v => inside.Tabs = v);
        ImGui.SameLine();
        changed |= Checkbox("Buttons##inside", () => inside.Buttons, v => inside.Buttons = v);
        ImGui.SameLine();
        changed |= Checkbox("Check boxes", () => inside.Checks, v => inside.Checks = v);
        ImGui.SameLine();
        changed |= Checkbox("Menus and highlights", () => inside.Menus, v => inside.Menus = v);
        changed |= Checkbox("Texts", () => inside.Labels, v => inside.Labels = v);
        Tip("The font set below, for the titles, tabs, buttons and menus in a window.");
        ImGui.SameLine();
        changed |= Checkbox("Texts in lists", () => inside.Lines, v => inside.Lines = v);
        Tip("The font set below, for what is in a list: names, prices, amounts.");
        ImGui.Spacing();
        changed |= ElementFold("Colors and border", null, null, () =>
        {
            var c = SliderInt("Border (pixels)", () => inside.Border, v => inside.Border = Math.Clamp(v, 0, 6), 0, 4, scale);
            c |= Color("Background", () => inside.Color, v => inside.Color = v);
            ImGui.SameLine();
            c |= Color("Border color", () => inside.BorderColor, v => inside.BorderColor = v);
            ImGui.SameLine();
            c |= Color("Symbol", () => inside.SignColor, v => inside.SignColor = v);
            c |= Color("Check mark", () => inside.CheckColor, v => inside.CheckColor = v);
            ImGui.SameLine();
            c |= Color("Selected line in a list", () => inside.LineColor, v => inside.LineColor = v);
            c |= ElementFold("Corner Brackets on the open tab", () => inside.SelectedCorners.Show, v => inside.SelectedCorners.Show = v, () => DrawCorners(inside.SelectedCorners));
            return c | ElementFold("Corner Brackets under the mouse", () => inside.HoverCorners.Show, v => inside.HoverCorners.Show = v, () => DrawCorners(inside.HoverCorners));
        });
        changed |= ElementFold("Font of texts and lists", null, null, () =>
        {
            var c = DrawFont(() => inside.Font, v => inside.Font = v, () => inside.Bold, v => inside.Bold = v);
            c |= SliderInt("Size (%)", () => inside.SizePercent, v => inside.SizePercent = Math.Clamp(v, 50, 200), 50, 150, scale);
            ImGui.TextDisabled(Lang.Of("The colors stay the game's. Texts with a symbol in them keep the game's font."));
            return c;
        });
        return changed;
    }
}
