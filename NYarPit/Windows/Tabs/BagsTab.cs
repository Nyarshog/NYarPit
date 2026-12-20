using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Reskin > Bags (BagSkin.cs, the slots: HotbarReskin.cs).
public partial class MainWindow
{
    private bool DrawBags(BagLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        var changed = false;
        ImGui.Spacing();

        changed |= ElementFold("Item slots", () => look.Slots.Enabled, v => look.Slots.Enabled = v, () => DrawSlotChoice(look.Slots));
        changed |= ElementFold("Buttons", () => look.Tabs, v => look.Tabs = v, () =>
        {
            var c = SliderInt("Border (pixels)", () => look.TabBorder, v => look.TabBorder = Math.Clamp(v, 0, 6), 0, 4, scale);
            c |= Color("Background", () => look.TabColor, v => look.TabColor = v);
            ImGui.SameLine();
            c |= Color("Border color", () => look.TabBorderColor, v => look.TabBorderColor = v);
            c |= ElementFold("Corner Brackets on the selected one", () => look.TabSelectedCorners.Show, v => look.TabSelectedCorners.Show = v, () => DrawCorners(look.TabSelectedCorners));
            return c | ElementFold("Corner Brackets under the mouse", () => look.TabHoverCorners.Show, v => look.TabHoverCorners.Show = v, () => DrawCorners(look.TabHoverCorners));
        });
        changed |= ElementFold("Armoury Chest icons", () => look.Board, v => look.Board = v, () =>
        {
            ImGui.TextDisabled(Lang.Of("Background, border and Corner Brackets are those of the buttons."));
            return Color("Icon", () => look.BoardColor, v => look.BoardColor = v);
        });
        changed |= ElementFold("Armoury Chest panel", () => look.Panel, v => look.Panel = v, () =>
        {
            ImGui.TextDisabled(Lang.Of("The panel around the item slots. It has the same border as the buttons."));
            return Color("Background", () => look.PanelColor, v => look.PanelColor = v);
        });
        changed |= ElementFold("Custom font", () => look.Texts, v => look.Texts = v, () =>
        {
            var c = DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
            c |= SliderInt("Size (%)", () => look.SizePercent, v => look.SizePercent = Math.Clamp(v, 50, 200), 50, 150, scale);
            ImGui.TextDisabled(Lang.Of("The colors stay the game's, except the orange glow of the slot count. Texts with a symbol in them keep the game's font."));
            return c;
        });
        ImGui.TextDisabled(Lang.Of("The frame of the windows and the X are set under Window Style."));
        return changed;
    }
}
