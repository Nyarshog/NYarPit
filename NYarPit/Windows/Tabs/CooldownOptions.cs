using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Hotbar Rules > Misc.: our own cooldown swipe, cooldown text and charges text.
public partial class MainWindow
{
    private void DrawCooldownOptions()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var changed = false;

        ImGui.Spacing();
        ImGui.Separator();
        using (ImRaii.PushId("swipe"))
        {
            var look = config.CooldownSwipe;
            changed |= ElementFold("Cooldown swipe", () => look.Enabled, v => look.Enabled = v, () =>
            {
                ImGui.TextDisabled("Replaces the game's cooldown swipe and the ring of charges.");
                var c = Color("Swipe", () => look.Color, v => look.Color = v);
                c |= Checkbox("Fill up over time (off = clears)", () => look.FillUp, v => look.FillUp = v);
                c |= Checkbox("Counter-clockwise", () => look.CounterClockwise, v => look.CounterClockwise = v);
                c |= Checkbox("Edge", () => look.Edge, v => look.Edge = v);
                using (ImRaii.Disabled(!look.Edge))
                {
                    ImGui.SameLine();
                    c |= Color("Edge color", () => look.EdgeColor, v => look.EdgeColor = v);
                    c |= SliderInt("Edge width", () => look.EdgeWidth, v => look.EdgeWidth = Math.Clamp(v, 1, 8), 1, 8, scale);
                }
                ImGui.TextDisabled("With charges left, only the edge shows the next charge.");
                return c;
            });
        }

        using (ImRaii.PushId("countdown"))
        {
            var look = config.CooldownText;
            changed |= ElementFold("Cooldown text", () => look.Enabled, v => look.Enabled = v, () => DrawSlotText(look, "Replaces the game's countdown number.", false, scale));
        }

        using (ImRaii.PushId("charges"))
        {
            var look = config.ChargesText;
            changed |= ElementFold("Charges text", () => look.Enabled, v => look.Enabled = v, () => DrawSlotText(look, "Replaces the game's number of charges.", true, scale));
        }

        using (ImRaii.PushId("shortcut"))
        {
            var look = config.ShortcutText;
            changed |= ElementFold("Shortcut text", () => look.Enabled, v => look.Enabled = v, () => DrawSlotText(look, config.HideShortcutText ? "Hidden now: \"Hide shortcut text\" above is on." : "Replaces the game's text for the key.", false, scale));
        }

        using (ImRaii.PushId("range"))
            changed |= ElementFold("Out of range color", () => config.OutOfRangeOverlay, v => config.OutOfRangeOverlay = v, () =>
            {
                ImGui.TextDisabled("Covers the icon while your target is too far away for that action.");
                return Color("Color", () => config.OutOfRangeColor, v => config.OutOfRangeColor = v);
            });

        if (changed)
            config.Save();
    }

    private bool DrawSlotText(SlotTextLook look, string note, bool isCharges, float scale)
    {
        ImGui.TextDisabled(note);
        var changed = Dropdown("Position", BarAnchorNames, () => look.Anchor, v => look.Anchor = v, scale);
        changed |= Dropdown("Place", BarTextPlaceNames, () => look.Place, v => look.Place = v, scale);
        changed |= SliderInt("X", () => look.X, v => look.X = v, -50, 50, scale);
        changed |= SliderInt("Y", () => look.Y, v => look.Y = v, -50, 50, scale);
        changed |= SliderInt("Text size", () => look.Size, v => look.Size = v, 6, 64, scale);
        changed |= DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
        changed |= Color("Text", () => look.Color, v => look.Color = v);
        ImGui.SameLine();
        changed |= Color("Text outline", () => look.OutlineColor, v => look.OutlineColor = v);
        if (isCharges)
        {
            ImGui.SameLine();
            changed |= Color("No charges left", () => look.EmptyColor, v => look.EmptyColor = v);
        }
        return changed;
    }
}
