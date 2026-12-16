using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Auras: the buffs and debuffs of the player, the target, its target and the focus (UnitAuraRows.cs).
// The aura tracker is its own main tab (TrackersTab.cs).
public partial class MainWindow
{
    private static readonly string[] AuraSortNames = ["Mine first", "Least time left first", "Most time left first"];

    private static readonly (UnitKind Kind, string Tab, string HideGame)[] AuraTabs =
    [
        (UnitKind.Player, "Player", "Hide the game's buffs and debuffs"),
        (UnitKind.Target, "Target", "Hide the game's buffs and debuffs of the target"),
        (UnitKind.TargetOfTarget, "Target's Target", ""), // the game has none
        (UnitKind.Focus, "Focus", "Hide the game's buffs and debuffs of the focus"),
    ];

    private void DrawAuras()
    {
        // Each main tab is a module: its first option switches the whole module on or off.
        var config = plugin.Configuration;
        if (Checkbox("Enable the Auras module", () => config.AurasEnabled, v => config.AurasEnabled = v))
            config.Save();
        if (plugin.OverlayWindows.Failed)
            ImGui.TextColored(Orange, "Auras could not start, see /xllog.");

        using var off = ImRaii.Disabled(!config.AurasEnabled);
        Checkbox("Unlock positions", () => plugin.UnitAuraRows.Unlocked, v => plugin.UnitAuraRows.Unlocked = v);
        Tip("Shows all rows with test icons, to drag with the mouse (green = buffs, cyan = debuffs). Locked again when this window closes.");
        ImGui.Separator();

        if (!ImGui.BeginTabBar("AuraTabs"))
            return;
        foreach (var (kind, tab, hideGame) in AuraTabs)
        {
            if (!ImGui.BeginTabItem(tab))
                continue;
            if (DrawUnitAuras(kind, config.AurasOf(kind), hideGame))
                config.Save();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private bool DrawUnitAuras(UnitKind kind, UnitAuras auras, string hideGame)
    {
        var changed = Checkbox("Enable", () => auras.Enabled, v => auras.Enabled = v);
        using var off = ImRaii.Disabled(!auras.Enabled);
        if (hideGame != "")
        {
            changed |= Checkbox(hideGame, () => auras.HideGame, v => auras.HideGame = v);
            Tip("Ours have no tooltips yet, and you cannot right click them to remove a buff.");
        }
        // Not a setting: off again after a reload.
        var tests = plugin.UnitAuraRows.Tests;
        Checkbox("Show test buffs and debuffs", () => tests.Contains(kind), v => { if (v) tests.Add(kind); else tests.Remove(kind); });
        ImGui.Spacing();

        changed |= ElementFold("Buffs", () => auras.Buffs.Show, v => auras.Buffs.Show = v, () => DrawAuraRow(kind, auras.Buffs, auras.Merge));
        changed |= ElementFold("Debuffs", () => auras.Debuffs.Show, v => auras.Debuffs.Show = v, () =>
        {
            var c = Checkbox("Merge with the buffs", () => auras.Merge, v => auras.Merge = v);
            Tip("Shows them right after the buffs, in the same row, with the place and look set under Buffs.");
            if (!auras.Merge)
                return c | DrawAuraRow(kind, auras.Debuffs, true);
            ImGui.TextDisabled("Place and look: see Buffs. Which ones to show:");
            return c | DrawAuraFilter(auras.Debuffs.Active, ImGuiHelpers.GlobalScale);
        });
        return changed;
    }

    private bool DrawAuraRow(UnitKind kind, AuraRow row, bool canMark)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = Checkbox("Attach to unit frame", () => row.Attached, v =>
        {
            row.Attached = v;
            row.PlaceFree(plugin.Configuration.UnitFrameOf(kind));
        });
        Tip("On: it moves with the frame. Off: X and Y count from the middle of the screen. Each has its own settings for everything below.");

        var look = row.Active;
        changed |= DrawAuraFilter(look, scale);
        changed |= DrawAuraLook(look, canMark, 64, () =>
        {
            var c = row.Attached && Dropdown("Anchor", DebuffAnchorNames, () => look.Anchor, v => look.Anchor = v, scale);
            c |= Dropdown("Grow direction", DebuffGrowthNames, () => look.Growth, v => look.Growth = v, scale);
            var column = AuraIcons.IsColumn(look.Growth);
            c |= Choice(column ? "Next line to the right" : "Next line below", false, () => look.LinesBackward, v => look.LinesBackward = v);
            ImGui.SameLine();
            c |= Choice(column ? "Next line to the left" : "Next line above", true, () => look.LinesBackward, v => look.LinesBackward = v);
            c |= SliderInt("Icons per line", () => look.PerLine, v => look.PerLine = Math.Clamp(v, 1, 60), 1, 30, scale);
            c |= SliderInt("Gap", () => look.Gap, v => look.Gap = v, 0, 20, scale);
            c |= SliderInt("Gap between lines", () => look.LineGap, v => look.LineGap = v, 0, 40, scale);
            c |= SliderInt("X", () => look.X, v => look.X = v, row.Attached ? -300 : -2000, row.Attached ? 300 : 2000, scale);
            c |= SliderInt("Y", () => look.Y, v => look.Y = v, row.Attached ? -300 : -1200, row.Attached ? 300 : 1200, scale);
            if (!row.Attached)
                Tip("The middle of the first icon, from the middle of the screen, in pixels.");
            return c;
        });
        return changed;
    }

    // Which ones, how many and in what order.
    private static bool DrawAuraFilter(AuraLook look, float scale)
    {
        var changed = Checkbox("Only mine", () => look.OnlyMine, v => look.OnlyMine = v);
        ImGui.SameLine();
        ImGui.TextDisabled("(off = from anyone)");
        changed |= Checkbox("Hide those without a timer", () => look.HideNoTimer, v => look.HideNoTimer = v);
        changed |= Dropdown("Order", AuraSortNames, () => look.Sort, v => look.Sort = v, scale);
        return changed | SliderInt("Most shown", () => look.Max, v => look.Max = Math.Clamp(v, 1, 60), 1, 60, scale);
    }
}
