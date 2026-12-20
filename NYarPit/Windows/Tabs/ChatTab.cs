using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Reskin > Chat (ChatSkin.cs).
public partial class MainWindow
{
    private bool DrawChat(ChatLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        var changed = false;
        ImGui.Spacing();

        changed |= ElementFold("Position and size", null, null, () =>
        {
            var c = DrawPlace(look.Place, ref plugin.ChatSkin.Unlocked, "The bottom left corner", false, "the game");
            ImGui.Spacing();
            c |= Checkbox("Lock size", () => look.SizeLocked, v => look.SizeLocked = v);
            Tip("Hides the handle in the corner of the chat. Off: drag the handle, and the numbers below change along.");
            c |= PixelField("Width", () => look.Width, v => look.Width = Math.Max(v, 100));
            c |= PixelField("Height", () => look.Height, v => look.Height = Math.Max(v, 60));
            Tip("The whole chat window in pixels. The bottom left corner stays where it is.");
            var now = plugin.ChatSkin.BoxesSize;
            if (look.SizeFilled && ((int)now.X != look.Width || (int)now.Y != look.Height))
                ImGui.TextDisabled(Lang.With($"It is now {now.X:0} x {now.Y:0}: the game does not allow smaller or larger."));
            return c;
        });
        changed |= ElementFold("Colors and lines", null, null, () =>
        {
            var c = SliderInt("Line width (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 4), 0, 4, scale);
            c |= Color("Line", () => look.LineColor, v => look.LineColor = v);
            ImGui.SameLine();
            c |= Color("Messages", () => look.LogColor, v => look.LogColor = v);
            ImGui.SameLine();
            c |= Color("Tabs and input", () => look.BackColor, v => look.BackColor = v);
            c |= Color("Open tab", () => look.SelectedColor, v => look.SelectedColor = v);
            ImGui.SameLine();
            c |= Color("Under the mouse", () => look.HoverColor, v => look.HoverColor = v);
            ImGui.SameLine();
            c |= Color("Button symbols", () => look.SignColor, v => look.SignColor = v);
            c |= Color("New messages", () => look.UnreadColor, v => look.UnreadColor = v);
            ImGui.SameLine();
            c |= Color("Scroll bar", () => look.ScrollColor, v => look.ScrollColor = v);
            ImGui.SameLine();
            return c | Color("Scroll bar background", () => look.ScrollBackColor, v => look.ScrollBackColor = v);
        });
        changed |= ElementFold("Show the channel before what you type", () => look.Channel, v => look.Channel = v, () =>
        {
            var c = Checkbox("In the color of the channel", () => look.ChannelColor, v => look.ChannelColor = v);
            ImGui.TextDisabled(Lang.Of("The color you picked in the game under Log Text Color."));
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
