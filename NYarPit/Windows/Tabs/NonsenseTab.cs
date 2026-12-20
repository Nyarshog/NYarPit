using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;

namespace NYarPit.Windows;

// The category Nonsense: features that are only for fun (owner, 2026-12-20). Never part of "All on" (Feature.Extra) nor of the first-time setup.
public partial class MainWindow
{
    // PopotoScaler.cs
    private bool DrawPopotoScaler(PopotoLook look)
    {
        if (plugin.PopotoScaler.Failed)
            ImGui.TextColored(Orange, Lang.Of("This could not start, see /xllog."));
        ImGui.TextDisabled(Lang.Of("Players and NPCs, also yourself. Only you see it. Does nothing in PvP."));
        ImGui.Spacing();
        return SliderInt("Size (%)", () => look.Percent, v => look.Percent = Math.Clamp(v, PopotoScaler.Smallest, PopotoScaler.Largest), PopotoScaler.Smallest, PopotoScaler.Largest, ImGuiHelpers.GlobalScale);
    }
}
