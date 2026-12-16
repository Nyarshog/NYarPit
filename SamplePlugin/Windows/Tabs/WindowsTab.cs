using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Reskin > Windows (WindowSkin.cs).
public partial class MainWindow
{
    private bool DrawWindows(WindowLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        var changed = Checkbox("Enable", () => look.Enabled, v => look.Enabled = v);
        Tip("All of the game's normal windows. Tooltips, menus, the map and windows with a frame of their own keep the game's look.");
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
        changed |= ElementFold("Windows that keep the game's look", null, null, () =>
        {
            ImGui.TextDisabled("Open a window in the game and it shows up here. Ticked: it keeps the game's look.");
            var c = false;
            foreach (var name in plugin.WindowSkin.OnScreen.Concat(look.Skip).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList())
                c |= Checkbox(name, () => look.Skip.Contains(name), v => look.Skip = v ? [.. look.Skip, name] : look.Skip.Where(n => n != name).ToArray());
            return c;
        });
        return changed;
    }
}
