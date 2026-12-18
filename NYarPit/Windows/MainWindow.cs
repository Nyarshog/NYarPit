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
//   Hotbars | Unit Frames | Auras | Nameplates | Trackers | Reskin | Meter | Misc. | Profiles  ............  Inspector | Lab   (tools on the right edge)
//     Hotbars: Ants & Glows | Texts | Bars | Misc.
//       Ants & Glows, Texts, Bars: Tank | Healer | Melee | Ranged | Caster | Limited Job | Presets
//         each role: one tab per job.
public partial class MainWindow : Window, IDisposable
{
    private readonly Plugin plugin;

    // Role tabs and their jobs, in the owner's order (job abbreviations; names come from the game's data).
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

    // When the window opens, jump to the role and job you are playing (once per job-tab group).
    private readonly HashSet<string> jumpedToCurrentJob = new();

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
        jumpedToCurrentJob.Clear();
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

        string[] mainTabs = { "Hotbars", "Unit Frames", "Auras", "Nameplates", "Trackers", "Reskin", "Meter", "Misc.", "Profiles" };
        // Tools for making the plugin: only in a development copy, not for those who install it.
        var tools = Plugin.PluginInterface.IsDev;
        string[] toolTabs = { "Inspector", "Lab" };
        var spacerLabel = tools ? RightEdgeSpacer(mainTabs, toolTabs) : null;

        if (!ImGui.BeginTabBar("TopTabs"))
            return;

        if (ImGui.BeginTabItem("Hotbars"))
        {
            DrawHotbars(currentJob);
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
        if (ImGui.BeginTabItem("Trackers"))
        {
            DrawTrackers(currentJob);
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
        if (ImGui.Checkbox("Enable the Hotbars module", ref enabled))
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

        if (ImGui.BeginTabItem("Ants & Glows"))
        {
            if (Checkbox("Block rules for actions above your level", () => config.BlockGlowAboveLevel, v => config.BlockGlowAboveLevel = v))
                config.Save();
            Tip("No glow on actions you cannot use because a duty lowered your level (level sync).");
            DrawRolesAndPresets("Ants", currentJob, DrawJobTab, DrawPresetsTab);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Texts"))
        {
            DrawRolesAndPresets("Texts", currentJob, DrawTextsJobTab, DrawTextPresetsTab);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Bars"))
        {
            DrawRolesAndPresets("Bars", currentJob, DrawBarsJobTab, DrawBarPresetsTab);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Misc."))
        {
            DrawHotbarMisc();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    // Hotbars > Misc.: tweaks that don't belong to a job.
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

    // Role tabs (each with one tab per job), then Presets at the end.
    private void DrawRolesAndPresets(string id, string currentJob, Action<string, string> drawJob, Action drawPresets)
    {
        if (!ImGui.BeginTabBar($"{id}RoleTabs"))
            return;

        var jump = !jumpedToCurrentJob.Contains(id);

        foreach (var (role, jobs) in Roles())
        {
            var isCurrentRole = jobs.Exists(j => j.Abbreviation == currentJob);
            var roleFlags = jump && isCurrentRole ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;

            // The same colors as nameplates colored by role, a little lighter to read well. Only the tab's own text.
            var color = jobs.Count > 0 ? JobColors.Of(jobs[0].Id, JobColorMode.Role) : null;
            if (color is { } roleColor)
                ImGui.PushStyleColor(ImGuiCol.Text, Vector4.Lerp(roleColor, Vector4.One, 0.25f));
            var roleOpen = ImGui.BeginTabItem($"{role}###{id}{role}", roleFlags);
            if (color != null)
                ImGui.PopStyleColor();
            if (!roleOpen)
                continue;

            if (ImGui.BeginTabBar($"{id}{role}Jobs"))
            {
                foreach (var (jobId, abbreviation, name) in jobs)
                {
                    var jobFlags = jump && abbreviation == currentJob ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None;
                    var label = abbreviation == currentJob ? $"{name} (current)###{id}{abbreviation}" : $"{name}###{id}{abbreviation}";
                    if (BeginJobTab(label, jobId, jobFlags))
                    {
                        drawJob(abbreviation, currentJob);
                        ImGui.EndTabItem();
                    }
                }
                ImGui.EndTabBar();
            }

            ImGui.EndTabItem();
        }

        if (BeginPresetsTab(id))
        {
            drawPresets();
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
        jumpedToCurrentJob.Add(id);
    }

    // Every Presets tab has a cyan name. Only the tab's own text, not what is inside.
    private static bool BeginPresetsTab(string id)
    {
        using var color = Dalamud.Interface.Utility.Raii.ImRaii.PushColor(ImGuiCol.Text, Cyan);
        return ImGui.BeginTabItem($"Presets###{id}Presets");
    }

    private readonly JobIconLook tabJobIcon = new() { Style = JobIconStyle.Sign, ColorMode = JobIconColor.Job };

    // A tab with the job's icon left of its name. A tab can only hold text: spaces make room, the icon is drawn over them.
    private bool BeginJobTab(string label, uint jobId, ImGuiTabItemFlags flags)
    {
        var size = MathF.Round(ImGui.GetFontSize() * 1.15f);
        var spaces = (int)MathF.Ceiling((size + ImGui.GetStyle().ItemInnerSpacing.X) / MathF.Max(1f, ImGui.CalcTextSize(" ").X));
        var open = ImGui.BeginTabItem(new string(' ', spaces) + label, flags);

        // Our sign in the job's color, as on our nameplates. Until it is drawn: the game's icon, 62100 + the job's row.
        var sign = !ImGui.IsItemVisible() ? null : plugin.JobIcons.Get(tabJobIcon.PictureOf(jobId, (int)size, (int)size))
            ?? (Plugin.TextureProvider.TryGetFromGameIcon(new GameIconLookup(62100 + jobId), out var icon) ? icon.GetWrapOrEmpty() : null);
        if (sign != null)
        {
            var min = ImGui.GetItemRectMin();
            var max = ImGui.GetItemRectMax();
            var corner = new Vector2(min.X + ImGui.GetStyle().FramePadding.X, MathF.Round((min.Y + max.Y - size) / 2f));
            var list = ImGui.GetWindowDrawList();
            list.PushClipRect(min, max, true);
            // GetColorU32 greys it out together with the rest when the module is off.
            list.AddImage(sign.Handle, corner, corner + new Vector2(size, size), Vector2.Zero, Vector2.One, ImGui.GetColorU32(Vector4.One));
            list.PopClipRect();
        }
        return open;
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
