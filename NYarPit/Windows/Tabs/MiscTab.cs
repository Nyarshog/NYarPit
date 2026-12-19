using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Misc.: options that belong to no other module.
public partial class MainWindow
{
    private string reloadPluginSearch = "";

    // PitButton.cs
    private static bool DrawMinimapButton(PitButtonLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled("Click it to open or close this window, right click it to reload the game's interface. You can drag it onto a hotbar.");
        var changed = Dropdown("Anchor", UnitTextPlaceNames, () => look.Anchor, v => (look.Anchor, look.X, look.Y) = (v, 0, 0), scale);
        Tip("The corner or side of the minimap where it is.");
        changed |= SliderInt("X", () => look.X, v => look.X = Math.Clamp(v, -2000, 2000), -200, 200, scale);
        changed |= SliderInt("Y", () => look.Y, v => look.Y = Math.Clamp(v, -2000, 2000), -200, 200, scale);
        changed |= SliderInt("Size", () => look.Side, v => look.Side = Math.Clamp(v, 12, 200), 16, 80, scale);
        changed |= Dropdown("Look", PluginIconLooks, () => look.Style, v => look.Style = v, scale);
        if (look.Style != JobIconStyle.Sign)
        {
            changed |= SliderInt("Border", () => look.Border, v => look.Border = Math.Clamp(v, 0, 20), 0, 5, scale);
            changed |= SliderInt("Round corners (%)", () => look.Rounding, v => look.Rounding = Math.Clamp(v, 0, 100), 0, 100, scale);
            Tip("0 is a square, 100 is a circle.");
        }
        changed |= Choice("Green", PitButtonLook.Green, () => look.Color, v => look.Color = v);
        ImGui.SameLine();
        changed |= Choice("Dark red", PitButtonLook.Red, () => look.Color, v => look.Color = v);
        return changed | Color("Color", () => look.Color, v => look.Color = v);
    }

    // LootWindow.cs
    private bool DrawLoot(LootLook look)
    {
        ImGui.TextDisabled("A window that lists what drops in the duty you are in, or the one you picked in the Duty Finder.");
        ImGui.TextDisabled("Open it with the coffer button next to the level in the Duty Finder, or next to Duty Information inside a duty. Or type /nyp loot.");
        ImGui.TextDisabled("Click an item in it to link it in the chat, right click it for more.");
        if (ImGui.Button("Open or close the window"))
            plugin.LootWindow.Toggle();
        var changed = Checkbox("Open it when entering a duty", () => look.OpenInDuty, v => look.OpenInDuty = v);
        changed |= Checkbox("Keep the lists up to date", () => look.Update, v => look.Update = v);
        Tip("The game does not say what drops where, so players keep lists of it (LuminaSupplemental on GitHub). Newer lists are downloaded when you open the window, at most once a day. Off: only the lists that came with the plugin.");
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextUnformatted("Text sizes");
        changed |= SliderInt("Bosses and coffers", () => look.HeadTextSize, v => look.HeadTextSize = Math.Clamp(v, 8, 24), 8, 24, scale);
        changed |= SliderInt("Items", () => look.ItemTextSize, v => look.ItemTextSize = Math.Clamp(v, 8, 24), 8, 24, scale);
        changed |= SliderInt("Item level and chance", () => look.NumberTextSize, v => look.NumberTextSize = Math.Clamp(v, 8, 24), 8, 24, scale);
        changed |= SliderInt("Buttons on top", () => look.ButtonTextSize, v => look.ButtonTextSize = Math.Clamp(v, 8, 24), 8, 24, scale);
        Tip("The lines grow with the texts. The window keeps its size.");
        return changed;
    }

    private static readonly string[] PluginIconLooks = ["Only the symbol", "Colored symbol on a dark square", "Light symbol on a colored square"];

    // GameFramesHider.cs
    private bool DrawHideElements()
    {
        var config = plugin.Configuration;
        var changed = Checkbox("Hide the inventory grid", () => config.MiscHideInventoryGrid, v => config.MiscHideInventoryGrid = v);
        Tip("The small grid on your screen that shows how full your bags are.");
        changed |= Checkbox("Hide the job gauges", () => config.MiscHideJobGauges, v => config.MiscHideJobGauges = v);
        Tip("The game's gauges of all jobs. Your trackers and rules that use a gauge keep working.");
        return changed;
    }

    // BossCastbars.cs
    private bool DrawBossCasts(BossCastLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var bars = plugin.BossCastbars;
        ImGui.TextDisabled("One castbar for each boss that is casting. Bosses here are the enemies that also get a big castbar from the game.");
        ImGui.Checkbox("Unlock position", ref bars.Unlocked);
        Tip("Shows test casts: drag the first one with the mouse. It locks again when you close this window.");
        var changed = Choice("Grow downward", false, () => look.Upward, v => look.Upward = v);
        ImGui.SameLine();
        changed |= Choice("Grow upward", true, () => look.Upward, v => look.Upward = v);
        Tip("Where the next one is added. The first one stays where it is.");
        changed |= SliderInt("Spacing", () => look.Gap, v => look.Gap = Math.Clamp(v, -1, 200), -1, 50, scale);
        changed |= SliderInt("Shading (%)", () => look.ShadePercent, v => look.ShadePercent = Math.Clamp(v, 0, 100), 0, 100, scale);
        return changed | DrawCastbar(look.Castbar, () => bars.Test, v => bars.Test = v, "(three at once)", 2000, 1200, 1000);
    }

    private void DrawMouseoverNotes()
    {
        var config = plugin.Configuration;
        ImGui.TextDisabled("Point at someone and use an action: it goes to them, and your target stays the same. You can point at the character, its nameplate or its line in the party list.");
        ImGui.TextDisabled("If the action does not work on them, such as an attack on an ally, it goes to your target as always.");
        ImGui.TextDisabled("Macros and actions that you place on the ground are not changed.");

        var cast = plugin.MouseoverCast;
        if (cast.Failed)
            ImGui.TextColored(Orange, "This could not start, see /xllog.");
        else if (config.MiscMouseoverCast && cast.Last != "")
            ImGui.Text($"Last action: {cast.Last}");
    }

    private void DrawUiReload()
    {
        var config = plugin.Configuration;
        var reloader = plugin.UiReloader;
        var blocked = reloader.Blocked();
        using (ImRaii.Disabled(blocked != null))
        {
            if (ImGui.Button("Reload the game's interface"))
                reloader.Start();
        }
        ImGui.SameLine();
        ImGui.TextDisabled("or type /nyprl");
        using var indent = ImRaii.PushIndent();
        ImGui.TextDisabled("Loads the whole interface again, so changed Penumbra mods show without logging out. Only works while your character is free, so not in combat or while talking to someone.");
        if (reloader.Busy)
            ImGui.TextColored(Orange, "Reloading...");
        else if (blocked != null)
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
        ImGui.TextWrapped($"Plugins that reload with it: {(picked.Length == 0 ? "none" : string.Join(", ", names))}");
        if (!ImGui.CollapsingHeader("Choose plugins that reload with it"))
            return;
        ImGui.TextDisabled("For plugins that keep showing old pictures. They are switched off during the reload, and on again after it.");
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
