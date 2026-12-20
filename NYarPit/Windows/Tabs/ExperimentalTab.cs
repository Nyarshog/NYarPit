using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace NYarPit.Windows;

// The category Experimental: features that are not finished (owner, 2026-12-20). Never part of "All on" (Feature.Extra) nor of the first-time setup.
public partial class MainWindow
{
    private static void DrawExperimentalWarning()
    {
        using (Dalamud.Interface.Utility.Raii.ImRaii.PushColor(ImGuiCol.Text, Orange))
            ImGui.TextWrapped(Lang.Of("Work in progress: these features are not finished. They can look wrong, change with an update or crash the game."));
    }

    // AoeMarkers.cs
    private bool DrawAoeMarkers(AoeMarkerLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (plugin.AoeMarkers.Failed)
            ImGui.TextColored(Orange, Lang.Of("This could not start, see /xllog."));
        ImGui.TextDisabled(Lang.Of("Only for plain circles, cones, rectangles, crosses and rings. Special markers, such as knockback, keep the game's look. Does nothing in PvP."));
        ImGui.TextDisabled(Lang.Of("A change shows on the next marker."));
        ImGui.Spacing();
        var changed = ElementFold("Fill during the cast", () => look.Fill, v => look.Fill = v, () =>
        {
            ImGui.TextDisabled(Lang.Of("The marker fills up from the enemy outwards, and is full when the cast ends. Not for crosses and rings, and not for attacks without a castbar."));
            var inside = Color("Color", () => look.FillColor, v => look.FillColor = v);
            inside |= SliderInt("Brightness (%)", () => look.FillBrightness, v => look.FillBrightness = System.Math.Clamp(v, 25, 250), 25, 250, scale);
            return inside;
        });
        changed |= ElementFold("Custom marker color", () => look.Recolor, v => look.Recolor = v, () =>
        {
            ImGui.TextDisabled(Lang.Of("Replaces the game's orange. The result can look a little different from the color you pick here."));
            var inside = Color("Color", () => look.Color, v => look.Color = v);
            inside |= SliderInt("Brightness (%)", () => look.Brightness, v => look.Brightness = System.Math.Clamp(v, 25, 250), 25, 250, scale);
            return inside;
        });
        return changed;
    }
}
