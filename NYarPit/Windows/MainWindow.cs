using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using ClassJob = Lumina.Excel.Sheets.ClassJob;

namespace NYarPit.Windows;

// The main window: the tab structure. Each tab's content lives in Windows\Tabs\.
//   Hotbar Rules | Trackers | Unit Frames | Auras | Nameplates | Reskin | Meter | Misc. | Profiles  ............  Inspector | Lab   (tools on the right edge)
//     Hotbar Rules: Rules (the list, in groups) | Presets (Ants & Glows | Texts | Bars) | Misc.
public partial class MainWindow : Window, IDisposable
{
    private readonly Plugin plugin;

    // Roles and their jobs, in the owner's order (job abbreviations; names come from the game's data).
    // "Limited Job" gets every other combat job the game has (Blue Mage, and any future one).
    private static readonly (string Role, string[] Jobs)[] RoleOrder =
    {
        ("Tank", new[] { "PLD", "WAR", "DRK", "GNB" }),
        ("Healer", new[] { "WHM", "SCH", "AST", "SGE" }),
        ("Melee", new[] { "DRG", "RPR", "MNK", "SAM", "NIN", "VPR" }),
        ("Ranged", new[] { "BRD", "MCH", "DNC" }),
        ("Caster", new[] { "BLM", "SMN", "RDM", "PCT" }),
    };

    private List<(string Role, List<(uint Id, string Abbreviation, string Name)> Jobs)>? roles;

    public MainWindow(Plugin plugin)
        : base("N'yar'pit##MainWindow", ImGuiWindowFlags.None)
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(560, 420),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };

        this.plugin = plugin;
    }

    public void Dispose() { }

    public override void OnOpen()
    {
        ruleJob = trackerJob = null; // Hotbar Rules and Trackers: the job you are on
    }

    public override void OnClose() => plugin.Trackers.Unlocked = plugin.BossCastbars.Unlocked = plugin.UnitFrames.Unlocked = plugin.UnitAuraRows.Unlocked = plugin.LimitBreakBars.Unlocked = plugin.XpBar.Unlocked = plugin.CurrencyDisplay.Unlocked = plugin.MeterBars.Unlocked = plugin.MinimapSkin.Unlocked = plugin.MenuSkin.Unlocked = plugin.ScenarioSkin.Unlocked = plugin.ToDoSkin.Unlocked = plugin.ChatSkin.Unlocked = false;

    public override void Draw()
    {
        using var measured = SpeedTest.Of("MainWindow.Draw");
        var currentJob = RuleEngine.CurrentJob();
        if (currentJob == "")
        {
            ImGui.Text("Log in to use this plugin.");
            return;
        }

        string[] mainTabs = { "Hotbar Rules", "Trackers", "Unit Frames", "Auras", "Nameplates", "Reskin", "Meter", "Misc.", "Profiles" };
        // Tools for making the plugin: only in a development copy, not for those who install it.
        var tools = Plugin.PluginInterface.IsDev;
        string[] toolTabs = { "Inspector", "Lab" };
        var spacerLabel = tools ? RightEdgeSpacer(mainTabs, toolTabs) : null;

        if (!ImGui.BeginTabBar("TopTabs"))
            return;

        if (ImGui.BeginTabItem("Hotbar Rules"))
        {
            DrawHotbars(currentJob);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Trackers"))
        {
            DrawTrackers(currentJob);
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Unit Frames"))
        {
            DrawUnitFrames();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Auras"))
        {
            DrawAuras();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Nameplates"))
        {
            DrawNameplates();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Reskin"))
        {
            DrawReskin();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Meter"))
        {
            DrawMeter();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Misc."))
        {
            DrawMisc();
            ImGui.EndTabItem();
        }

        // Not a module: its name is cyan to stand apart. Only the tab's own text, not what is inside.
        ImGui.PushStyleColor(ImGuiCol.Text, Cyan);
        var profilesOpen = ImGui.BeginTabItem("Profiles");
        ImGui.PopStyleColor();
        if (profilesOpen)
        {
            DrawProfiles();
            ImGui.EndTabItem();
        }

        // An invisible, do-nothing tab that fills the gap, so the tools sit on the right edge.
        if (spacerLabel != null)
        {
            ImGui.PushStyleColor(ImGuiCol.Tab, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.TabHovered, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.TabActive, Vector4.Zero);
            ImGui.TabItemButton(spacerLabel, ImGuiTabItemFlags.NoTooltip);
            ImGui.PopStyleColor(3);
        }

        if (tools && ImGui.BeginTabItem("Inspector"))
        {
            if (ImGui.CollapsingHeader("Hotbar slots (read-only)"))
                plugin.HotbarInspector.Draw();
            if (ImGui.CollapsingHeader("Slot map"))
                plugin.SlotLocator.DrawDebug();
            if (ImGui.CollapsingHeader("Action tooltip (read-only)"))
                plugin.TooltipInspector.Draw();
            if (ImGui.CollapsingHeader("Nameplates (read-only)"))
                plugin.NameplateInspector.Draw();
            if (ImGui.CollapsingHeader("Status info (read-only)"))
                plugin.StatusInfoInspector.Draw();
            if (ImGui.CollapsingHeader("UI reload recorder"))
                plugin.UiSceneRecorder.Draw();
            if (ImGui.CollapsingHeader("Window recorder"))
                plugin.WindowRecorder.Draw();
            if (plugin.WindowCollector != null && ImGui.CollapsingHeader("Windows found while playing"))
                plugin.WindowCollector.Draw();
            if (ImGui.CollapsingHeader("Speed test"))
                plugin.SpeedTest.Draw();
            if (ImGui.CollapsingHeader("Bags speed test"))
                plugin.BagSpeedTest.Draw();
            ImGui.EndTabItem();
        }

        if (tools && ImGui.BeginTabItem("Lab"))
        {
            if (ImGui.CollapsingHeader("Nameplate bar (nameplates step 2)", ImGuiTreeNodeFlags.DefaultOpen))
                plugin.NameplateLab.Draw();
            if (ImGui.CollapsingHeader("Own glow piece (hotbars)"))
                plugin.GlowPieceLab.Draw();
            if (ImGui.CollapsingHeader("Existing pieces (old lab)"))
                plugin.NodeLab.Draw();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // Builds the label of the gap-filling tab: as many spaces as fit between the main tabs and the tools.
    // (A tab is as wide as its label plus padding, so spaces give it the width we want.)
    private static string? RightEdgeSpacer(string[] mainTabs, string[] toolTabs)
    {
        var style = ImGui.GetStyle();
        var tabPadding = style.FramePadding.X * 2f;
        var used = 0f;
        foreach (var label in mainTabs.Concat(toolTabs))
            used += ImGui.CalcTextSize(label).X + tabPadding;

        var tabCount = mainTabs.Length + toolTabs.Length + 1;
        used += style.ItemInnerSpacing.X * (tabCount - 1) + tabPadding + 2f; // + the spacer's own padding, + a small margin

        var gap = ImGui.GetContentRegionAvail().X - used;
        var spaceWidth = ImGui.CalcTextSize(" ").X;
        if (gap < spaceWidth || spaceWidth <= 0f)
            return null;

        return new string(' ', (int)(gap / spaceWidth)) + "###RightEdgeSpacer";
    }

    private void DrawHotbars(string currentJob)
    {
        // Each main tab is a module: its first option switches the whole module on or off.
        var config = plugin.Configuration;
        var enabled = config.HotbarsEnabled;
        if (ImGui.Checkbox("Enable the Hotbar Rules module", ref enabled))
        {
            config.HotbarsEnabled = enabled;
            config.Save();
        }
        ImGui.SameLine();
        ImGui.TextDisabled("(off: no glow rules, the game's ants, cost numbers and tooltips are left alone)");
        ImGui.Separator();

        using var disabled = Dalamud.Interface.Utility.Raii.ImRaii.Disabled(!enabled);
        if (!ImGui.BeginTabBar("HotbarTabs"))
            return;

        if (ImGui.BeginTabItem("Rules"))
        {
            DrawHotbarRules(currentJob);
            ImGui.EndTabItem();
        }

        if (BeginPresetsTab("Hotbars"))
        {
            DrawHotbarPresets();
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Misc."))
        {
            DrawHotbarMisc();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // Hotbar Rules > Misc.: tweaks that don't belong to a job.
    private void DrawHotbarMisc()
    {
        var config = plugin.Configuration;
        ImGui.Spacing();

        var disable = config.DisableGameAnts;
        if (ImGui.Checkbox("Disable the game's own ants", ref disable))
        {
            config.DisableGameAnts = disable;
            config.Save();
        }
        ImGui.Indent();
        ImGui.TextDisabled("No action shows the game's marching ants anymore.");
        ImGui.TextDisabled("Your own rules still show their ants or glows.");
        ImGui.Unindent();

        ImGui.Spacing();
        var hideCost = config.HideResourceCost;
        if (ImGui.Checkbox("Hide resource cost", ref hideCost))
        {
            config.HideResourceCost = hideCost;
            config.Save();
        }
        ImGui.Indent();
        ImGui.TextDisabled("Hides the cost number in the bottom-left of hotbar buttons (e.g. 50 Soul on Blood Stalk).");
        ImGui.Unindent();

        ImGui.Spacing();
        if (Checkbox("Hide shortcut text", () => config.HideShortcutText, v => config.HideShortcutText = v))
            config.Save();
        ImGui.Indent();
        ImGui.TextDisabled("Hides the key in the top-left of hotbar buttons. The keys keep working.");
        ImGui.Unindent();

        ImGui.Spacing();
        var showId = config.ShowActionIdInTooltip;
        if (ImGui.Checkbox("Show action ID in tooltips", ref showId))
        {
            config.ShowActionIdInTooltip = showId;
            config.Save();
        }
        ImGui.Indent();
        ImGui.TextDisabled("Adds the ID after the action's name, e.g. \"Gluttony [ID:24'393]\".");
        ImGui.Unindent();

        DrawCooldownOptions();
    }

    // Every Presets tab has a cyan name. Only the tab's own text, not what is inside.
    private static bool BeginPresetsTab(string id)
    {
        using var color = Dalamud.Interface.Utility.Raii.ImRaii.PushColor(ImGuiCol.Text, Cyan);
        return ImGui.BeginTabItem($"Presets###{id}Presets");
    }

    private static void DrawComingLater(string name)
    {
        if (ImGui.BeginTabItem(name))
        {
            ImGui.Spacing();
            ImGui.TextWrapped($"{name}: coming later. Hotbars come first.");
            ImGui.EndTabItem();
        }
    }

    private static void ComingLaterText()
    {
        ImGui.Spacing();
        ImGui.TextWrapped("Coming later.");
    }

    private List<(string Role, List<(uint Id, string Abbreviation, string Name)> Jobs)> Roles()
    {
        if (roles != null)
            return roles;

        // All combat jobs the game knows: JobIndex > 0 (not base classes like Marauder, not crafters/gatherers).
        var all = new List<(int Index, uint Id, string Abbreviation, string Name)>();
        foreach (var row in Plugin.DataManager.GetExcelSheet<ClassJob>())
        {
            if (row.JobIndex <= 0)
                continue;
            var name = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(row.NameEnglish.ToString());
            all.Add((row.JobIndex, row.RowId, row.Abbreviation.ToString(), name));
        }
        all.Sort((a, b) => a.Index.CompareTo(b.Index));

        var result = new List<(string Role, List<(uint Id, string Abbreviation, string Name)> Jobs)>();
        var placed = new HashSet<string>();
        foreach (var (role, abbreviations) in RoleOrder)
        {
            var list = new List<(uint Id, string Abbreviation, string Name)>();
            foreach (var abbreviation in abbreviations)
            {
                var found = all.Find(j => j.Abbreviation == abbreviation);
                if (found.Abbreviation == null)
                    continue; // not in this game version
                list.Add((found.Id, found.Abbreviation, found.Name));
                placed.Add(abbreviation);
            }
            result.Add((role, list));
        }

        var limited = all.Where(j => !placed.Contains(j.Abbreviation)).Select(j => (j.Id, j.Abbreviation, j.Name)).ToList();
        result.Add(("Limited Job", limited));

        roles = result;
        return roles;
    }
}
