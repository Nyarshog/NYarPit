using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Misc.: options that belong to no other module.
public partial class MainWindow
{
    private string reloadPluginSearch = "";

    private void DrawMisc()
    {
        // Each main tab is a module: its first option switches the whole module on or off.
        var config = plugin.Configuration;
        if (Checkbox("Enable the Misc. module", () => config.MiscEnabled, v => config.MiscEnabled = v))
            config.Save();
        ImGui.Separator();

        using var off = ImRaii.Disabled(!config.MiscEnabled);
        ImGui.Spacing();
        if (Checkbox("Auto mouseover cast", () => config.MiscMouseoverCast, v => config.MiscMouseoverCast = v))
            config.Save();
        using (ImRaii.PushIndent())
            DrawMouseoverNotes();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        if (ElementFold("Boss castbars", () => config.MiscBossCasts.Enabled, v => config.MiscBossCasts.Enabled = v, () => DrawBossCasts(config.MiscBossCasts)))
            config.Save();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        if (ElementFold("Hide UI Elements", null, null, DrawHideElements))
            config.Save();

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();
        DrawUiReload();
    }

    // GameFramesHider.cs
    private bool DrawHideElements()
    {
        var config = plugin.Configuration;
        var changed = Checkbox("Inventory Grid", () => config.MiscHideInventoryGrid, v => config.MiscHideInventoryGrid = v);
        Tip("The small picture of your bags that shows how full they are.");
        changed |= Checkbox("Job Gauges", () => config.MiscHideJobGauges, v => config.MiscHideJobGauges = v);
        Tip("The game's own gauges of all jobs. Our bars, trackers and rules that follow a gauge keep working.");
        return changed;
    }

    // BossCastbars.cs
    private bool DrawBossCasts(BossCastLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var bars = plugin.BossCastbars;
        ImGui.TextDisabled("One castbar for each boss that is casting. Bosses are the enemies that get a big castbar from the game.");
        ImGui.Checkbox("Unlock position", ref bars.Unlocked);
        Tip("Shows test casts, and the first one can be dragged with the mouse. Off again when this window closes.");
        var changed = Choice("Grow downward", false, () => look.Upward, v => look.Upward = v);
        ImGui.SameLine();
        changed |= Choice("Grow upward", true, () => look.Upward, v => look.Upward = v);
        Tip("Where the next one goes. The first one stays where it is.");
        changed |= SliderInt("Gap", () => look.Gap, v => look.Gap = Math.Clamp(v, -1, 200), -1, 50, scale);
        changed |= SliderInt("Shading (%)", () => look.ShadePercent, v => look.ShadePercent = Math.Clamp(v, 0, 100), 0, 100, scale);
        return changed | DrawCastbar(look.Castbar, () => bars.Test, v => bars.Test = v, "(three at once)", 2000, 1200, 1000);
    }

    private void DrawMouseoverNotes()
    {
        var config = plugin.Configuration;
        ImGui.TextDisabled("Actions go to the character under your mouse: in the party list, on its nameplate, or the character itself.");
        ImGui.TextDisabled("If the action cannot be used on that one (an attack on a friend, a heal on an enemy), it goes to your target as always.");
        ImGui.TextDisabled("Macros and actions placed on the ground are left alone.");

        var cast = plugin.MouseoverCast;
        if (cast.Failed)
            ImGui.TextColored(Orange, "This could not start, see /xllog.");
        else if (config is { MiscEnabled: true, MiscMouseoverCast: true } && cast.Last != "")
            ImGui.Text($"Last action: {cast.Last}");
    }

    private void DrawUiReload()
    {
        var config = plugin.Configuration;
        var reloader = plugin.UiReloader;
        var blocked = reloader.Blocked();
        using (ImRaii.Disabled(blocked != null))
        {
            if (ImGui.Button("Reload the game's UI"))
                reloader.Start();
        }
        ImGui.SameLine();
        ImGui.TextDisabled("or type /nyprl");
        using var indent = ImRaii.PushIndent();
        ImGui.TextDisabled("Shows changed Penumbra UI mods, like a visit to the Aesthetician. Only while your character is free.");
        if (reloader.Busy)
            ImGui.TextColored(Orange, "Reloading...");
        else if (blocked != null && config.MiscEnabled)
            ImGui.TextColored(Orange, $"Not now: {blocked}.");
        else if (reloader.Last != "")
            ImGui.Text(reloader.Last);

        var installed = Plugin.PluginInterface.InstalledPlugins
            .Where(p => UiReloader.CanPick(p.InternalName))
            .GroupBy(p => p.InternalName)
            .Select(g => (Id: g.Key, Name: g.First().Name, Loaded: g.Any(p => p.IsLoaded)))
            .ToList();
        var picked = config.MiscReloadPlugins;
        var names = picked.Select(id => installed.FirstOrDefault(p => p.Id == id).Name ?? id);
        ImGui.Spacing();
        ImGui.TextWrapped($"Reloaded with it: {(picked.Length == 0 ? "no plugins" : string.Join(", ", names))}");
        if (!ImGui.CollapsingHeader("Plugins to reload with the UI"))
            return;
        ImGui.TextDisabled("These are switched off during the reload and on again after it.");
        ImGui.SetNextItemWidth(250);
        ImGui.InputTextWithHint("##reloadPluginSearch", "Search", ref reloadPluginSearch, 60);

        using var list = ImRaii.Child("reloadPlugins", new Vector2(0, 260), true);
        if (!list)
            return;
        // Every loaded plugin, plus the picked ones that are not loaded now (so they can be unticked).
        var shown = installed.Where(p => p.Loaded || picked.Contains(p.Id))
            .Concat(picked.Where(id => installed.All(p => p.Id != id)).Select(id => (Id: id, Name: id, Loaded: false)))
            .Where(p => p.Name.Contains(reloadPluginSearch, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase);
        foreach (var other in shown)
        {
            if (Checkbox($"{other.Name}{(other.Loaded ? "" : " (not loaded)")}##{other.Id}", () => picked.Contains(other.Id),
                    v => config.MiscReloadPlugins = v ? [.. picked, other.Id] : picked.Where(id => id != other.Id).ToArray()))
                config.Save();
        }
    }
}
