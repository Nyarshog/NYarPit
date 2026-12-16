using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Reskin > Chat (ChatSkin.cs).
public partial class MainWindow
{
    private bool DrawChat(ChatLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        var changed = Checkbox("Enable", () => look.Enabled, v => look.Enabled = v);
        Tip("The chat window, and tabs taken out of it. The messages and what you type keep the game's font and colors.");
        using var off = ImRaii.Disabled(!look.Enabled);
        ImGui.Spacing();

        changed |= ElementFold("Position and size", null, null, () =>
        {
            var c = DrawPlace(look.Place, ref plugin.ChatSkin.Unlocked, "The bottom left corner", false, "the game");
            ImGui.Spacing();
            c |= Checkbox("Lock size", () => look.SizeLocked, v => look.SizeLocked = v);
            Tip("The game's handle in the corner of the chat is gone. Off: the handle is back, and the numbers below follow it.");
            c |= PixelField("Width", () => look.Width, v => look.Width = Math.Max(v, 100));
            c |= PixelField("Height", () => look.Height, v => look.Height = Math.Max(v, 60));
            Tip("Of all boxes together with their lines, in pixels. The bottom left corner stays where it is.");
            var now = plugin.ChatSkin.BoxesSize;
            if (look.SizeFilled && ((int)now.X != look.Width || (int)now.Y != look.Height))
                ImGui.TextDisabled($"Now {now.X:0} x {now.Y:0}: the game has a smallest and a largest size.");
            return c;
        });
        changed |= ElementFold("Boxes", null, null, () =>
        {
            var c = SliderInt("Line between them (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 4), 0, 4, scale);
            c |= Color("Line", () => look.LineColor, v => look.LineColor = v);
            ImGui.SameLine();
            c |= Color("Messages", () => look.LogColor, v => look.LogColor = v);
            ImGui.SameLine();
            c |= Color("Other boxes", () => look.BackColor, v => look.BackColor = v);
            c |= Color("Open tab", () => look.SelectedColor, v => look.SelectedColor = v);
            ImGui.SameLine();
            c |= Color("Mouse over", () => look.HoverColor, v => look.HoverColor = v);
            ImGui.SameLine();
            c |= Color("Button signs", () => look.SignColor, v => look.SignColor = v);
            c |= Color("New messages", () => look.UnreadColor, v => look.UnreadColor = v);
            ImGui.SameLine();
            c |= Color("Scroll bar", () => look.ScrollColor, v => look.ScrollColor = v);
            ImGui.SameLine();
            return c | Color("Scroll bar background", () => look.ScrollBackColor, v => look.ScrollBackColor = v);
        });
        changed |= ElementFold("Channel in front of the prompt", () => look.Channel, v => look.Channel = v, () =>
        {
            var c = Checkbox("Color of the channel", () => look.ChannelColor, v => look.ChannelColor = v);
            ImGui.TextDisabled("The one you picked in the game's Log Text Color.");
            return c;
        });
        changed |= ElementFold("Font of tabs and channel", null, null, () =>
        {
            var c = DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
            return c | SliderInt("Text size", () => look.TextSize, v => look.TextSize = Math.Clamp(v, 6, 24), 6, 18, scale);
        });
        return changed;
    }
}
