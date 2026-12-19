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

// The main window: Home | Combat | Frames | HUD | Windows, System behind the cog, with a page for each feature (Windows\Tabs\Pages.cs, Features.cs).
// The content of the pages lives in Windows\Tabs\.
public partial class MainWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private readonly Theme theme;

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
        : base("N'yar'pit##MainWindow", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse)
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(560, 420),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };

        this.plugin = plugin;
        theme = plugin.Theme;
    }

    public void Dispose() { }

    public override void OnOpen()
    {
        ruleJob = trackerJob = null; // Hotbar Rules and Trackers: the job you are on
    }

    public override void OnClose() => plugin.Trackers.Unlocked = plugin.BossCastbars.Unlocked = plugin.UnitFrames.Unlocked = plugin.UnitAuraRows.Unlocked = plugin.LimitBreakBars.Unlocked = plugin.XpBar.Unlocked = plugin.CurrencyDisplay.Unlocked = plugin.MeterBars.Unlocked = plugin.MinimapSkin.Unlocked = plugin.MenuSkin.Unlocked = plugin.ScenarioSkin.Unlocked = plugin.ToDoSkin.Unlocked = plugin.ChatSkin.Unlocked = false;

    public override void PreDraw() => theme.Push();

    public override void PostDraw() => theme.Pop();

    public override void Draw()
    {
        using var measured = SpeedTest.Of("MainWindow.Draw");
        var currentJob = RuleEngine.CurrentJob();
        DrawTop(currentJob != "");
        if (currentJob == "")
        {
            ImGui.Text("Log in to use this plugin.");
            return;
        }

        DrawPages(currentJob);
    }

    private void DrawTool(string tool)
    {
        if (tool == "Inspector")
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
        }
        else
        {
            if (ImGui.CollapsingHeader("Nameplate bar (nameplates step 2)", ImGuiTreeNodeFlags.DefaultOpen))
                plugin.NameplateLab.Draw();
            if (ImGui.CollapsingHeader("Own glow piece (hotbars)"))
                plugin.GlowPieceLab.Draw();
            if (ImGui.CollapsingHeader("Existing pieces (old lab)"))
                plugin.NodeLab.Draw();
        }
    }

    // Every Presets tab has a cyan name. Only the tab's own text, not what is inside.
    private static bool BeginPresetsTab(string id)
    {
        using var color = Dalamud.Interface.Utility.Raii.ImRaii.PushColor(ImGuiCol.Text, Cyan);
        return ImGui.BeginTabItem($"Styles###{id}Presets");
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
