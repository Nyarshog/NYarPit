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
        var changed = Checkbox("Enable", () => look.Enabled, v => look.Enabled = v);
        Tip("All of the game's normal windows, and tooltips. Menus, the map and windows with a frame of their own keep the game's look.");
        using var off = ImRaii.Disabled(!look.Enabled);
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
            return c | Color("Border, window in use", () => look.ActiveBorderColor, v => look.ActiveBorderColor = v);
        });
        changed |= ElementFold("Buttons", null, null, () => DrawWindowButtons(look));
        using (ImRaii.Disabled(!look.Frame))
            changed |= Checkbox("Duty Finder: settings inside the window", () => look.DutyBarInside, v => look.DutyBarInside = v);
        Tip("Our own buttons between your job and the tabs, instead of the game's bar above the window (its cog moves into the title). The window gets a little taller. Needs Frame and background.");
        using (ImRaii.Disabled(!look.Frame))
            changed |= ElementFold("Teleport: row of shortcuts", () => look.TeleportShortcuts, v => look.TeleportShortcuts = v, () =>
            {
                ImGui.TextDisabled("Return, your houses and the aetheryte tickets in your bags: only what you have. Needs Frame and background.");
                ImGui.Text("Number of tickets");
                var c = SliderInt("Text size", () => look.TicketTextSize, v => look.TicketTextSize = Math.Clamp(v, 6, 24), 6, 24, scale);
                c |= Dropdown("Position", DebuffTextAnchorNames, () => look.TicketTextAnchor, v => look.TicketTextAnchor = v, scale);
                c |= SliderInt("Left / right", () => look.TicketTextX, v => look.TicketTextX = Math.Clamp(v, -30, 30), -30, 30, scale);
                return c | SliderInt("Up / down", () => look.TicketTextY, v => look.TicketTextY = Math.Clamp(v, -30, 30), -30, 30, scale);
            });
        changed |= ElementFold("Tooltips", () => look.Tooltips.Enabled, v => look.Tooltips.Enabled = v, () =>
        {
            var tips = look.Tooltips;
            ImGui.TextDisabled("Items and actions. The font is the one under Buttons > Font of labels and lists. The game's HUD Layout still decides where they are.");
            var c = Checkbox("Also the small ones of buttons", () => tips.Small, v => tips.Small = v);
            c |= SliderInt("Border (pixels)", () => tips.Border, v => tips.Border = Math.Clamp(v, 0, 10), 0, 5, scale);
            c |= Color("Background", () => tips.BackColor, v => tips.BackColor = v);
            ImGui.SameLine();
            c |= Color("Border color", () => tips.BorderColor, v => tips.BorderColor = v);
            ImGui.SameLine();
            c |= Color("Lines", () => tips.LineColor, v => tips.LineColor = v);
            ImGui.SameLine();
            return c | Color("Behind the item level", () => tips.BandColor, v => tips.BandColor = v);
        });
        changed |= ElementFold("Character window", null, null, () =>
        {
            var own = look.Character;
            var c = Checkbox("Our order of the slots", () => own.Arrange, v => own.Arrange = v);
            Tip("Soul crystal and facewear in the top corners, main hand first in the left column.");
            c |= Checkbox("Our border around the preview", () => own.PreviewBorder, v => own.PreviewBorder = v);
            Tip("As wide and in the color of the border of windows (Frame and background).");
            c |= Checkbox("Condition below each slot", () => own.Bars, v => own.Bars = v);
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
        });
        changed |= ElementFold("Windows that keep the game's look", null, null, () =>
        {
            ImGui.TextDisabled("Open a window in the game and it shows up here. Ticked: it keeps the game's look.");
            var c = false;
            foreach (var name in plugin.WindowSkin.OnScreen.Concat(plugin.DutyReadySkin.Shown ? [DutyReadySkin.Name] : []).Concat(plugin.DutyDetailFit.Active ? [DutyDetailFit.Name] : []).Append(TalkSkin.Name).Concat(look.Skip).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList())
                c |= Checkbox(name, () => look.Skip.Contains(name), v => look.Skip = v ? [.. look.Skip, name] : look.Skip.Where(n => n != name).ToArray());
            return c;
        });
        return changed;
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
            c |= Color("X, mouse over", () => look.CloseHighlight, v => look.CloseHighlight = v);
            ImGui.SameLine();
            c |= Color("Background", () => look.CloseBack, v => look.CloseBack = v);
            ImGui.SameLine();
            return c | Color("Border color", () => look.CloseBorderColor, v => look.CloseBorderColor = v);
        });
        ImGui.Spacing();
        ImGui.TextDisabled("The X is on every window. The rest so far: vendors, Repair, Materia Melding, Desynthesis, titles, Character, Free Company, Journal, Duty Finder, Party Finder, logs (crafting, gathering, hunting), Collectables, Market Board, retainers, glamours, housing signs, Character Configuration, Item Comparison, Item Search List, amounts and Yes/No questions.");
        changed |= Checkbox("Tabs", () => inside.Tabs, v => inside.Tabs = v);
        ImGui.SameLine();
        changed |= Checkbox("Buttons##inside", () => inside.Buttons, v => inside.Buttons = v);
        ImGui.SameLine();
        changed |= Checkbox("Check boxes", () => inside.Checks, v => inside.Checks = v);
        ImGui.SameLine();
        changed |= Checkbox("Menus and highlights", () => inside.Menus, v => inside.Menus = v);
        changed |= Checkbox("Labels", () => inside.Labels, v => inside.Labels = v);
        Tip("Our font for the texts of the window, its tabs, buttons and menus.");
        ImGui.SameLine();
        changed |= Checkbox("Texts in lists", () => inside.Lines, v => inside.Lines = v);
        Tip("Our font for the lines: names, prices, amounts.");
        ImGui.Spacing();
        changed |= ElementFold("Look of the buttons", null, null, () =>
        {
            var c = SliderInt("Border (pixels)", () => inside.Border, v => inside.Border = Math.Clamp(v, 0, 6), 0, 4, scale);
            c |= Color("Background", () => inside.Color, v => inside.Color = v);
            ImGui.SameLine();
            c |= Color("Border color", () => inside.BorderColor, v => inside.BorderColor = v);
            ImGui.SameLine();
            c |= Color("Sign", () => inside.SignColor, v => inside.SignColor = v);
            c |= Color("Check", () => inside.CheckColor, v => inside.CheckColor = v);
            ImGui.SameLine();
            c |= Color("Line picked or under the mouse", () => inside.LineColor, v => inside.LineColor = v);
            c |= ElementFold("Brackets on the selected tab (half inside, half outside)", () => inside.SelectedCorners.Show, v => inside.SelectedCorners.Show = v, () => DrawCorners(inside.SelectedCorners));
            return c | ElementFold("Brackets under the mouse (just outside)", () => inside.HoverCorners.Show, v => inside.HoverCorners.Show = v, () => DrawCorners(inside.HoverCorners));
        });
        changed |= ElementFold("Font of labels and lists", null, null, () =>
        {
            var c = DrawFont(() => inside.Font, v => inside.Font = v, () => inside.Bold, v => inside.Bold = v);
            c |= SliderInt("Size (%)", () => inside.SizePercent, v => inside.SizePercent = Math.Clamp(v, 50, 200), 50, 150, scale);
            ImGui.TextDisabled("Colors stay the game's. A text with the game's own symbols in it keeps the game's font.");
            return c;
        });
        return changed;
    }
}
