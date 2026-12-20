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

    private bool minimized;
    private Vector2? openAt;
    private Vector2 place, size = new(560, 420);

    // Only the pit in a square (MiniWindow). This window stays open for Dalamud, but is not drawn.
    public bool Minimized
    {
        get => minimized;
        set
        {
            if (minimized == value)
                return;
            minimized = value;
            if (value)
                plugin.MiniWindow.Show(place);
            else
                openAt = plugin.MiniWindow.Leave(size);
        }
    }

    public override bool DrawConditions() => !minimized;

    public override void PreDraw()
    {
        theme.Push();
        if (openAt is { } at)
            ImGui.SetNextWindowPos(at);
        openAt = null;
    }

    public override void PostDraw() => theme.Pop();

    public override void Draw()
    {
        using var measured = SpeedTest.Of("MainWindow.Draw");
        (place, size) = (ImGui.GetWindowPos(), ImGui.GetWindowSize());
        var currentJob = RuleEngine.CurrentJob();
        DrawTop(currentJob != "");
        if (currentJob == "")
        {
            ImGui.Text(Lang.Of("Log in to use this plugin."));
            return;
        }

        DrawPages(currentJob);
    }

    private void DrawTool(string tool)
    {
        if (tool == "Inspector")
        {
            if (plugin.PatchCheck != null && Theme.Fold("Patch check"))
                plugin.PatchCheck.Draw();
            if (Theme.Fold("Hotbar slots (read-only)"))
                plugin.HotbarInspector.Draw();
            if (Theme.Fold("Slot map"))
                plugin.SlotLocator.DrawDebug();
            if (Theme.Fold("Action tooltip (read-only)"))
                plugin.TooltipInspector.Draw();
            if (Theme.Fold("Nameplates (read-only)"))
                plugin.NameplateInspector.Draw();
            if (Theme.Fold("Status info (read-only)"))
                plugin.StatusInfoInspector.Draw();
            if (Theme.Fold("UI reload recorder"))
                plugin.UiSceneRecorder.Draw();
            if (Theme.Fold("Window recorder"))
                plugin.WindowRecorder.Draw();
            if (plugin.WindowCollector != null && Theme.Fold("Windows found while playing"))
                plugin.WindowCollector.Draw();
            if (plugin.AoeInspector != null && Theme.Fold("AoE markers"))
                plugin.AoeInspector.Draw();
            if (Theme.Fold("Speed test"))
                plugin.SpeedTest.Draw();
            if (Theme.Fold("Bags speed test"))
                plugin.BagSpeedTest.Draw();
        }
        else
        {
            if (Theme.Fold("Nameplate bar (nameplates step 2)", ImGuiTreeNodeFlags.DefaultOpen))
                plugin.NameplateLab.Draw();
            if (Theme.Fold("Own glow piece (hotbars)"))
                plugin.GlowPieceLab.Draw();
            if (Theme.Fold("Existing pieces (old lab)"))
                plugin.NodeLab.Draw();
        }
    }

    // Every Presets tab has a cyan name. Only the tab's own text, not what is inside.
    private static bool BeginPresetsTab(string id)
    {
        using var color = Dalamud.Interface.Utility.Raii.ImRaii.PushColor(ImGuiCol.Text, Cyan);
        return Theme.Tab("Styles" + $"###{id}Presets");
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
            all.Add((row.JobIndex, row.RowId, JobLetters.Of(row.RowId), name));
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
