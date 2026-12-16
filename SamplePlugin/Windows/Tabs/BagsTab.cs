using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Reskin > Bags (BagSkin.cs, the slots: HotbarReskin.cs).
public partial class MainWindow
{
    private bool DrawBags(BagLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        var changed = Checkbox("Enable", () => look.Enabled, v => look.Enabled = v);
        Tip("Your own bags, in all three sizes, with the key items and crystals.");
        using var off = ImRaii.Disabled(!look.Enabled);
        ImGui.Spacing();

        changed |= ElementFold("Slots", () => look.Slots.Enabled, v => look.Slots.Enabled = v, () => DrawSlotChoice(look.Slots));
        changed |= ElementFold("Items, Key Items and page buttons", () => look.Tabs, v => look.Tabs = v, () =>
        {
            var c = SliderInt("Border (pixels)", () => look.TabBorder, v => look.TabBorder = Math.Clamp(v, 0, 6), 0, 4, scale);
            c |= Color("Background", () => look.TabColor, v => look.TabColor = v);
            ImGui.SameLine();
            c |= Color("Border color", () => look.TabBorderColor, v => look.TabBorderColor = v);
            c |= ElementFold("Brackets on the selected one (half inside, half outside)", () => look.TabSelectedCorners.Show, v => look.TabSelectedCorners.Show = v, () => DrawCorners(look.TabSelectedCorners));
            return c | ElementFold("Brackets under the mouse (just outside)", () => look.TabHoverCorners.Show, v => look.TabHoverCorners.Show = v, () => DrawCorners(look.TabHoverCorners));
        });
        changed |= ElementFold("Close button (X)", () => look.Close, v => look.Close = v, () =>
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
        changed |= ElementFold("Our font for all texts", () => look.Texts, v => look.Texts = v, () =>
        {
            var c = DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
            c |= SliderInt("Size (%)", () => look.SizePercent, v => look.SizePercent = Math.Clamp(v, 50, 200), 50, 150, scale);
            ImGui.TextDisabled("Colors stay the game's. A text with the game's own symbols in it keeps the game's font.");
            return c;
        });
        return changed;
    }
}
