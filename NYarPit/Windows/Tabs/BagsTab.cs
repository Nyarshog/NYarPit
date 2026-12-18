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
        Tip("Your own bags in all three sizes, key items and crystals, the Armoury Chest, the saddlebags, your retainers' bags, and the slots of what you wear in the Character window.");
        using var off = ImRaii.Disabled(!look.Enabled);
        ImGui.Spacing();

        changed |= ElementFold("Slots", () => look.Slots.Enabled, v => look.Slots.Enabled = v, () => DrawSlotChoice(look.Slots));
        changed |= ElementFold("Buttons", () => look.Tabs, v => look.Tabs = v, () =>
        {
            var c = SliderInt("Border (pixels)", () => look.TabBorder, v => look.TabBorder = Math.Clamp(v, 0, 6), 0, 4, scale);
            c |= Color("Background", () => look.TabColor, v => look.TabColor = v);
            ImGui.SameLine();
            c |= Color("Border color", () => look.TabBorderColor, v => look.TabBorderColor = v);
            c |= ElementFold("Brackets on the selected one (half inside, half outside)", () => look.TabSelectedCorners.Show, v => look.TabSelectedCorners.Show = v, () => DrawCorners(look.TabSelectedCorners));
            return c | ElementFold("Brackets under the mouse (just outside)", () => look.TabHoverCorners.Show, v => look.TabHoverCorners.Show = v, () => DrawCorners(look.TabHoverCorners));
        });
        changed |= ElementFold("Armoury Chest icons", () => look.Board, v => look.Board = v, () =>
        {
            ImGui.TextDisabled("Plate and brackets are those of the buttons.");
            return Color("Icon", () => look.BoardColor, v => look.BoardColor = v);
        });
        changed |= ElementFold("Armoury Chest panel", () => look.Panel, v => look.Panel = v, () =>
        {
            ImGui.TextDisabled("The panel around the slots. Its border is that of the buttons.");
            return Color("Background", () => look.PanelColor, v => look.PanelColor = v);
        });
        changed |= ElementFold("Our font for all texts", () => look.Texts, v => look.Texts = v, () =>
        {
            var c = DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
            c |= SliderInt("Size (%)", () => look.SizePercent, v => look.SizePercent = Math.Clamp(v, 50, 200), 50, 150, scale);
            ImGui.TextDisabled("Colors stay the game's, except the orange glow of the slot count. A text with the game's own symbols in it keeps the game's font.");
            return c;
        });
        ImGui.TextDisabled("The frame and the X are in the Windows tab.");
        return changed;
    }
}
