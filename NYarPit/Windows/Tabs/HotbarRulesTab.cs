using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Hotbar Rules > Rules: glows, bars and texts in one list with groups, like the Trackers tab. Left: the list.
// Right: the settings of the one picked. Hotbar Rules > Presets: their looks.
public partial class MainWindow
{
    private string pickedRule = ""; // ID of a group or rule
    private string? ruleJob;        // which jobs the list shows: null = the one you are on, "" = all

    private void DrawHotbarRules(string currentJob)
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;

        if (Checkbox("Switch off the game's own button glow", () => config.DisableGameAnts, v => config.DisableGameAnts = v))
            config.Save();
        Tip("The moving dashes the game puts around a button, for example when a combo continues. Your own rules keep working.");
        ImGui.SameLine();
        if (Checkbox("No glow on actions above your level", () => config.BlockGlowAboveLevel, v => config.BlockGlowAboveLevel = v))
            config.Save();
        Tip("For duties that lower your level (level sync): actions you cannot use there never glow.");

        ImGui.AlignTextToFramePadding();
        ImGui.Text(Lang.Of("Show as a test:"));
        ImGui.SameLine();
        Checkbox("Glows", () => plugin.HotbarGlow.ForceGlowTest, v => plugin.HotbarGlow.ForceGlowTest = v);
        Tip("Shows every glow you made for your job.");
        ImGui.SameLine();
        Checkbox("Bars", () => plugin.HotbarBars.Test, v => plugin.HotbarBars.Test = v);
        Tip("Shows every bar you made for your job, counting down from 20 seconds.");
        ImGui.SameLine();
        Checkbox("Numbers", () => plugin.HotbarBars.TestTexts, v => plugin.HotbarBars.TestTexts = v);
        Tip("Shows every number you made for your job, counting down from 20 seconds.");
        ImGui.Separator();

        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Card))
        {
            if (ImGui.BeginChild("ruleList", new Vector2(ListWidth() * scale, 0), true))
                DrawRuleList(currentJob);
            ImGui.EndChild();
        }
        DrawGrip();
        if (ImGui.BeginChild("ruleSettings", Vector2.Zero, true))
        {
            using var id = ImRaii.PushId(pickedRule);
            using var wrap = ImRaii.TextWrapPos(0f); // long grey texts go on on the next line
            if (config.HotbarGroups.Find(g => g.Id == pickedRule) is { } group)
                DrawRuleGroup(group, currentJob);
            else if (HotbarRules.All(config).Find(r => r.Id == pickedRule) is { } rule)
                DrawRule(rule, currentJob);
            else
                ImGui.TextWrapped(Lang.Of("A rule makes one of your buttons glow, or puts a bar or a number on it, when something happens that you choose. For example: glow when a buff is about to run out.\n\nPress \"Add rule\" to make one, or pick one on the left to change it."));
        }
        ImGui.EndChild();
    }

    // ---------- Left: the list ----------

    private bool InRuleList(IHotbarRule rule, string currentJob)
        => ruleJob == "" || HotbarRules.JobFits(rule, HotbarRules.GroupOf(rule, plugin.Configuration), ruleJob ?? currentJob);

    // A group without a job is there when it has something to show, or nothing at all yet.
    private bool InRuleList(HotbarRuleGroup group, string currentJob)
    {
        if (ruleJob == "" || group.Job == (ruleJob ?? currentJob))
            return true;
        if (group.Job != "")
            return false;
        var members = HotbarRules.All(plugin.Configuration).FindAll(r => r.GroupId == group.Id);
        return members.Count == 0 || members.Exists(r => InRuleList(r, currentJob));
    }

    private void DrawRuleList(string currentJob)
    {
        var config = plugin.Configuration;
        if (AddButton("Add rule"))
            ImGui.OpenPopup("addRule");
        using (var popup = ImRaii.Popup("addRule"))
        {
            if (popup.Success)
            {
                if (ImGui.Selectable(Lang.Label("Glow on a button")))
                    AddRule(HotbarRuleKind.Glow, currentJob);
                if (ImGui.Selectable(Lang.Label("Progress bar on a button")))
                    AddRule(HotbarRuleKind.Bar, currentJob);
                if (ImGui.Selectable(Lang.Label("Number on a button")))
                    AddRule(HotbarRuleKind.Text, currentJob);
            }
        }
        NextButton("Add group");
        if (AddButton("Add group"))
        {
            var made = new HotbarRuleGroup { Name = Lang.Of("New group"), Job = ruleJob ?? currentJob };
            config.HotbarGroups.Add(made);
            pickedRule = made.Id;
            config.Save();
        }
        NextButton("Paste");
        PasteButton();
        DrawSaid();
        JobFilter(ref ruleJob, currentJob);
        ImGui.Separator();

        var rules = HotbarRules.All(config).FindAll(r => InRuleList(r, currentJob));
        var any = rules.Count > 0;
        foreach (var group in config.HotbarGroups.ToList())
        {
            if (!InRuleList(group, currentJob))
                continue;
            any = true;
            if (ImGui.ArrowButton($"fold{group.Id}", group.Folded ? ImGuiDir.Right : ImGuiDir.Down))
            {
                group.Folded = !group.Folded;
                config.Save();
            }
            ImGui.SameLine();
            if (ListRow(group.Id, group.Name, () => group.Enabled, v => group.Enabled = v, true, false, group.Job, pickedRule == group.Id))
                pickedRule = group.Id;
            RowMenu(group.Id, () => Share.Of(group), () => pickedRule = HotbarRules.DuplicateGroup(group, config).Id, "Delete group (its rules stay)", () => DeleteGroup(group), () =>
            {
                foreach (var rule in HotbarRules.All(config).Where(r => r.GroupId == group.Id))
                    HotbarRules.Remove(rule, config);
                config.HotbarGroups.Remove(group);
            });
            if (group.Folded)
                continue;
            using var indent = ImRaii.PushIndent();
            foreach (var rule in rules.Where(r => r.GroupId == group.Id))
                DrawRuleRow(rule, group);
        }
        foreach (var rule in rules.Where(r => HotbarRules.GroupOf(r, config) == null))
            DrawRuleRow(rule, null);
        if (!any)
            ImGui.TextDisabled(Lang.Of("(nothing yet)"));
        DoAfterList();
    }

    private void DrawRuleRow(IHotbarRule rule, HotbarRuleGroup? group)
    {
        var name = $"{(HotbarRules.KindOf(rule, plugin.Configuration) switch { HotbarRuleKind.Text => Lang.Of("Number"), HotbarRuleKind.Glow => Lang.Of("Glow"), _ => Lang.Of("Bar") })}: {(rule.Name == "" ? Lang.Of("(no name)") : rule.Name)}";
        if (ListRow(rule.Id, name, () => rule.Enabled, v => rule.Enabled = v, false, group is { Enabled: false }, HotbarRules.JobOf(rule, group), pickedRule == rule.Id))
            pickedRule = rule.Id;
        RowMenu(rule.Id, () => Share.Of(rule), () => pickedRule = HotbarRules.Duplicate(rule, plugin.Configuration).Id, "Delete", () => HotbarRules.Remove(rule, plugin.Configuration));
    }

    // The list at the left of Hotbar Rules and Trackers: as wide as it was dragged, but both halves stay usable in a small window.
    private float ListWidth() => Math.Clamp(plugin.Configuration.WindowListWidth, 160f, Math.Max(160f, ImGui.GetContentRegionAvail().X / ImGuiHelpers.GlobalScale - 280f));

    // Beside the button before it, or below when the list is too narrow.
    private static void NextButton(string label)
    {
        var style = ImGui.GetStyle();
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        if (ImGui.GetItemRectMax().X + style.ItemSpacing.X + ImGui.CalcTextSize(Lang.Of(label)).X + style.FramePadding.X * 2 <= right)
            ImGui.SameLine();
    }

    private float gripFrom;

    // The gap between the two halves: drag it to make the list wider or narrower.
    private void DrawGrip()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var width = ImGui.GetItemRectSize().X / scale; // of the list, which was just drawn
        ImGui.SameLine(0f, 0f);
        var from = Theme.Snap(ImGui.GetCursorScreenPos());
        var size = new Vector2(MathF.Round(8 * scale), Math.Max(1f, ImGui.GetContentRegionAvail().Y));
        ImGui.InvisibleButton("grip", size);
        if (ImGui.IsItemActivated())
            gripFrom = width;
        if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            config.WindowListWidth = Math.Clamp(gripFrom + ImGui.GetMouseDragDelta(ImGuiMouseButton.Left).X / scale, 160f, 1200f);
        if (ImGui.IsItemDeactivated())
            config.Save();
        if (ImGui.IsItemHovered() || ImGui.IsItemActive())
        {
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);
            var middle = from.X + MathF.Floor(size.X / 2f) - 1f;
            ImGui.GetWindowDrawList().AddRectFilled(new Vector2(middle, from.Y), new Vector2(middle + 2f, from.Y + size.Y), ImGui.GetColorU32(Theme.Accent));
        }
        ImGui.SameLine(0f, 0f);
    }

    // Which jobs a list shows (also Trackers): null = the one you are on, "" = all.
    private void JobFilter(ref string? filter, string currentJob)
    {
        var jobs = Roles().SelectMany(r => r.Jobs).ToList();
        string NameOf(string job) => jobs.Find(j => j.Abbreviation == job).Name ?? job;
        var current = Lang.With($"Your job ({NameOf(currentJob)})");

        ImGui.SetNextItemWidth(-1);
        using var combo = ImRaii.Combo("##jobFilter", filter switch { null => current, "" => Lang.Of("All jobs"), _ => NameOf(filter) }, ImGuiComboFlags.HeightLarge);
        if (!combo.Success)
            return;
        if (ImGui.Selectable(current, filter == null))
            filter = null;
        if (ImGui.Selectable(Lang.Label("All jobs"), filter == ""))
            filter = "";
        foreach (var (_, abbreviation, name) in jobs)
        {
            using var color = ImRaii.PushColor(ImGuiCol.Text, JobColors.TextOf(abbreviation) ?? Vector4.One);
            if (ImGui.Selectable($"{name}###{abbreviation}", filter == abbreviation))
                filter = abbreviation;
        }
    }

    private void AddRule(HotbarRuleKind kind, string currentJob)
    {
        var config = plugin.Configuration;
        // Into the group that is open now, or the group of the rule that is, if you can see it.
        var picked = HotbarRules.All(config).Find(r => r.Id == pickedRule);
        var group = config.HotbarGroups.Find(g => g.Id == (picked?.GroupId ?? pickedRule));
        if (group != null && !InRuleList(group, currentJob))
            group = null;

        var job = group is { Job: not "" } ? group.Job : string.IsNullOrEmpty(ruleJob) ? currentJob : ruleJob;
        IHotbarRule made = kind == HotbarRuleKind.Glow
            ? new GlowRule { Name = Lang.Of("New glow"), Mode = GlowMode.GameHighlight, OldConditionMoved = true, Conditions = { RuleCondition.New() } }
            : new BarRule { Name = kind == HotbarRuleKind.Text ? Lang.Of("New number") : Lang.Of("New bar"), PresetId = LooksOf(kind == HotbarRuleKind.Text).FirstOrDefault().Id ?? "" };
        made.Job = job;
        made.GroupId = group?.Id ?? "";
        HotbarRules.Add(made, kind, config);
        pickedRule = made.Id;
        if (group != null)
            group.Folded = false; // so you see it
        config.Save();
    }

    // ---------- Right: a group ----------

    private void DrawRuleGroup(HotbarRuleGroup group, string currentJob)
    {
        var config = plugin.Configuration;
        var changed = NameField(() => group.Name, v => group.Name = v);

        changed |= MoveButtons(config.HotbarGroups, group, g => InRuleList(g, currentJob));
        ImGui.SameLine();
        using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
            if (RemoveButton("Delete group"))
            {
                DeleteGroup(group);
                changed = true;
            }
        Tip("Hold Ctrl and click to delete this group. Its rules stay.");
        ImGui.Separator();

        changed |= JobPick(() => group.Job, v => group.Job = v, "Set in each rule");
        ImGui.TextDisabled(Lang.Of("With a job here, every rule in the group is for that job."));

        if (changed)
            config.Save();
    }

    // Its rules stay, out of any group.
    private void DeleteGroup(HotbarRuleGroup group)
    {
        var config = plugin.Configuration;
        foreach (var member in HotbarRules.All(config).Where(r => r.GroupId == group.Id))
            PutInGroup(member, group, "");
        config.HotbarGroups.Remove(group);
    }

    // Out of a group with a job: it keeps that job.
    private static void PutInGroup(IHotbarRule rule, HotbarRuleGroup? from, string to)
    {
        rule.Job = HotbarRules.JobOf(rule, from);
        rule.GroupId = to;
    }

    // ---------- Right: a rule ----------

    private void DrawRule(IHotbarRule rule, string currentJob)
    {
        var config = plugin.Configuration;
        var kind = HotbarRules.KindOf(rule, config);
        var changed = NameField(() => rule.Name, v => rule.Name = v);

        var group = HotbarRules.GroupOf(rule, config);
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo(Lang.Label("Group"), group?.Name ?? Lang.Of("(none)")))
        {
            if (combo.Success)
            {
                if (ImGui.Selectable(Lang.Label("(none)"), group == null))
                {
                    PutInGroup(rule, group, "");
                    changed = true;
                }
                foreach (var g in config.HotbarGroups)
                {
                    if (!ImGui.Selectable($"{g.Name}###{g.Id}", g == group))
                        continue;
                    PutInGroup(rule, group, g.Id);
                    changed = true;
                }
            }
        }
        group = HotbarRules.GroupOf(rule, config);

        changed |= RuleMoveButtons(rule, group, currentJob);
        ImGui.SameLine();
        if (AddButton("Duplicate"))
        {
            pickedRule = HotbarRules.Duplicate(rule, config).Id;
            changed = true;
        }
        ImGui.SameLine();
        using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
            if (RemoveButton("Delete"))
            {
                HotbarRules.Remove(rule, config);
                changed = true;
            }
        Tip("Hold Ctrl and click to delete this rule.");

        DrawRuleState(rule, kind, group, currentJob);

        if (ImGui.BeginTabBar("ruleTabs"))
        {
            changed |= TrackerPage("When", () => DrawRuleWhen(rule, kind, group, currentJob));
            changed |= TrackerPage("Look and button", () => rule is GlowRule glow ? DrawGlowLook(glow) : DrawBarLook((BarRule)rule, kind));
            ImGui.EndTabBar();
        }

        if (changed)
            config.Save();
    }

    // One place up or down, past the nearest one you see in the same group.
    private bool RuleMoveButtons(IHotbarRule rule, HotbarRuleGroup? group, string currentJob)
    {
        var config = plugin.Configuration;
        var near = HotbarRules.All(config).FindAll(r => r == rule || (HotbarRules.GroupOf(r, config) == group && InRuleList(r, currentJob)));
        var index = near.IndexOf(rule);
        IHotbarRule? other = null;
        using (ImRaii.Disabled(index <= 0))
            if (ImGui.Button(Lang.Label("Up")))
                other = near[index - 1];
        ImGui.SameLine();
        using (ImRaii.Disabled(index < 0 || index >= near.Count - 1))
            if (ImGui.Button(Lang.Label("Down")))
                other = near[index + 1];
        if (other == null)
            return false;
        HotbarRules.Swap(rule, other, config);
        return true;
    }

    // What it does right now, and why.
    private void DrawRuleState(IHotbarRule rule, HotbarRuleKind kind, HotbarRuleGroup? group, string currentJob)
    {
        var (shows, why) = (false, "");
        if (!rule.Enabled)
            why = "Switched off.";
        else if (group is { Enabled: false })
            why = "Its group is switched off.";
        else if (!HotbarRules.JobFits(rule, group, currentJob))
            why = "Not for the job you are on.";
        else if (rule is GlowRule glow)
        {
            var result = plugin.RuleEngine.Evaluate(glow);
            (shows, why) = (result.ShouldGlow, result.Explanation);
        }
        else
        {
            var value = plugin.RuleEngine.Measure((BarRule)rule);
            (shows, why) = (value.Show && (kind != HotbarRuleKind.Text || HotbarBars.TextOf(value, false) != ""), value.Explanation);
        }
        ImGui.TextColored(shows ? Green : Grey, shows ? Lang.Of("Showing now") : Lang.Of("Not showing now"));
        ImGui.SameLine();
        ImGui.TextWrapped(Lang.Of(why));
    }

    private bool DrawRuleWhen(IHotbarRule rule, HotbarRuleKind kind, HotbarRuleGroup? group, string currentJob)
    {
        var changed = false;
        var fromGroup = group is { Job: not "" };
        using (ImRaii.Disabled(fromGroup))
            changed |= JobPick(() => HotbarRules.JobOf(rule, group), v => rule.Job = v);
        if (fromGroup)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(Lang.Of("(from its group)"));
        }
        // Resources differ per job.
        var job = HotbarRules.JobOf(rule, group) is { Length: > 0 } own ? own : currentJob;

        if (rule is GlowRule glow)
        {
            if (glow.Mode == GlowMode.GameHighlight)
                changed |= ActionsField(() => glow.HighlightActionName, v => glow.HighlightActionName = v, false);
            else
                ImGui.TextDisabled(Lang.Of("Which button glows is set under \"Look and button\"."));
            ImGui.Spacing();
            ImGui.Text(Lang.Of("Glow when:"));
        }
        else
        {
            var bar = (BarRule)rule;
            changed |= ActionsField(() => bar.Actions, v => bar.Actions = v, true);
            changed |= DrawBarSource(bar, kind, job);
            ImGui.Spacing();
            ImGui.Text(Lang.Of("Only show when:"));
            if (bar.Conditions.Count == 0)
            {
                ImGui.SameLine();
                ImGui.TextDisabled(Lang.Of("(no conditions yet: it shows whenever there is something to show)"));
            }
        }
        using (ImRaii.PushId("conditions"))
            DrawConditions(rule.Conditions, null, job, HotbarRules.Runs(rule, plugin.Configuration, currentJob), ref changed);
        return changed;
    }

    // alsoReplaced: a button counts too while its action looks like one of these.
    private bool ActionsField(Func<string> get, Action<string> set, bool alsoReplaced)
    {
        var changed = false;
        var actions = get();
        ImGui.SetNextItemWidth(300 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputText(Lang.Label("Actions"), ref actions, 256))
        {
            set(actions);
            changed = true;
        }
        Tip("It shows on the buttons of these actions. Type their names, with commas between them.");

        var ids = plugin.RuleEngine.ActionIdsOf(actions);
        if (actions.Trim() == "")
            ImGui.TextColored(Orange, Lang.Of("Type the name of an action: it shows on that action's button."));
        else if (ids.Count == 0)
            ImGui.TextColored(Orange, Lang.Of("There is no action with this name. Check the spelling."));
        else
        {
            ImGui.TextDisabled(Lang.With($"Buttons found on your hotbars: {plugin.SlotLocator.Find(ids, alsoReplaced).Count}"));
            if (alsoReplaced)
                Tip("Some actions turn into another one for a while. Such a button counts while it shows the action you typed.");
        }
        return changed;
    }

    // What a bar or text follows.
    private bool DrawBarSource(BarRule bar, HotbarRuleKind kind, string job)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var isText = kind == HotbarRuleKind.Text;
        var changed = false;
        ImGui.Spacing();
        ImGui.Text(isText ? Lang.Of("The number shows:") : Lang.Of("The bar shows:"));
        using var indent = ImRaii.PushIndent();
        using var id = ImRaii.PushId("source");

        var source = bar.Source;
        var type = (int)source.Type;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.Combo(Lang.Label("What"), ref type, Lang.Choices("Time left of a buff or debuff\0Time left of a cooldown\0Job gauge or MP\0")))
        {
            source.Type = (ConditionType)type;
            changed = true;
        }

        switch (source.Type)
        {
            case ConditionType.Aura:
                DrawAuraPick(source, ref changed);
                break;
            case ConditionType.Cooldown:
                DrawCooldownPick(source, ref changed);
                break;
            default:
                DrawGaugePick(source, job, ref changed);
                changed |= Checkbox(isText ? "Also show 0" : "Also show the empty bar at 0", () => bar.ShowEmpty, v => bar.ShowEmpty = v);
                break;
        }

        if (!isText)
        {
            var full = bar.Full;
            ImGui.SetNextItemWidth(90 * scale);
            if (ImGui.InputFloat(source.Type == ConditionType.Gauge ? Lang.Label("Bar is full at (amount)") : Lang.Label("Bar is full at (seconds)"), ref full, 0, 0, "%.1f"))
            {
                bar.Full = Math.Max(0f, full);
                changed = true;
            }
            ImGui.SameLine();
            ImGui.TextDisabled(source.Type == ConditionType.Gauge ? Lang.Of("(0 = automatic: 100, or your maximum MP)") : Lang.Of("(0 = automatic: the full time)"));
        }
        return changed;
    }

    private bool DrawBarLook(BarRule bar, HotbarRuleKind kind)
    {
        var changed = false;
        var looks = LooksOf(kind == HotbarRuleKind.Text);
        var preset = looks.Find(p => p.Id == bar.PresetId);
        if (preset.Id == null)
            preset = looks.FirstOrDefault();
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        using (var combo = ImRaii.Combo(Lang.Label("Style"), preset.Name ?? ""))
        {
            if (combo.Success)
                foreach (var p in looks)
                {
                    if (!ImGui.Selectable($"{p.Name}###{p.Id}", p.Id == preset.Id))
                        continue;
                    bar.PresetId = p.Id;
                    changed = true;
                }
        }
        ImGui.TextDisabled(Lang.With($"To change colors and sizes: Styles > {(kind == HotbarRuleKind.Text ? Lang.Of("Numbers") : Lang.Of("Bars"))}."));
        return changed;
    }

    private bool DrawGlowLook(GlowRule rule)
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var changed = Choice("On the button itself", GlowMode.GameHighlight, () => rule.Mode, v => rule.Mode = v);
        changed |= Choice("Simple frame drawn over the screen", GlowMode.Overlay, () => rule.Mode, v => rule.Mode = v);
        ImGui.Spacing();

        var autoSlot = rule.Mode == GlowMode.GameHighlight && rule.AutoFindSlot;
        if (rule.Mode == GlowMode.GameHighlight)
        {
            var preset = config.Presets.Find(p => p.Id == rule.PresetId);
            ImGui.SetNextItemWidth(220 * scale);
            using (var combo = ImRaii.Combo(Lang.Label("Style"), preset?.Name ?? Lang.Of("None (as the game does it)")))
            {
                if (combo.Success)
                {
                    if (ImGui.Selectable(Lang.Label("None (as the game does it)"), preset == null))
                    {
                        rule.PresetId = "";
                        changed = true;
                    }
                    foreach (var p in config.Presets)
                    {
                        if (!ImGui.Selectable($"{p.Name}###{p.Id}", p == preset))
                            continue;
                        rule.PresetId = p.Id;
                        changed = true;
                    }
                }
            }
            ImGui.TextDisabled(Lang.Of("To change colors and shapes: Styles > Glows."));

            changed |= Checkbox("Instead of the game's own glow on these buttons", () => rule.ReplaceGameHighlight, v => rule.ReplaceGameHighlight = v);
            var priority = rule.Priority;
            ImGui.SetNextItemWidth(100 * scale);
            if (ImGui.InputInt(Lang.Label("Priority (the highest wins if two rules share a button)"), ref priority))
            {
                rule.Priority = priority;
                changed = true;
            }
            changed |= Checkbox("Find the button automatically", () => rule.AutoFindSlot, v => rule.AutoFindSlot = v);
            if (rule.PresetId != "" && !rule.AutoFindSlot && rule.SlotNodeId <= 0)
                ImGui.TextColored(Orange, Lang.Of("The style needs to know the button: fill in the slot ID below."));
        }
        if (autoSlot)
            return changed;

        ImGui.Spacing();
        ImGui.Text(Lang.Of("Which button glows:"));
        var hotbar = rule.Hotbar;
        ImGui.SetNextItemWidth(100 * scale);
        if (ImGui.InputInt(Lang.Label("Hotbar (1-10)"), ref hotbar))
        {
            rule.Hotbar = Math.Clamp(hotbar, 1, 10);
            changed = true;
        }
        var nodeId = rule.SlotNodeId;
        ImGui.SetNextItemWidth(100 * scale);
        if (ImGui.InputInt(Lang.Label("Slot ID"), ref nodeId))
        {
            rule.SlotNodeId = Math.Max(0, nodeId);
            changed = true;
        }
        var showing = plugin.HotbarGlow.CalibrationHotbar == rule.Hotbar;
        if (ImGui.Button(showing ? Lang.Label("Hide the slot IDs") : Lang.Label("Show the slot IDs on this hotbar")))
            plugin.HotbarGlow.CalibrationHotbar = showing ? 0 : rule.Hotbar;
        return changed;
    }

    // ---------- Presets ----------

    private void DrawHotbarPresets()
    {
        if (!ImGui.BeginTabBar("hotbarPresets"))
            return;
        if (Theme.Tab("Glows"))
        {
            DrawPresetsTab();
            ImGui.EndTabItem();
        }
        if (Theme.Tab("Numbers"))
        {
            DrawTextPresetsTab();
            ImGui.EndTabItem();
        }
        if (Theme.Tab("Bars"))
        {
            DrawBarPresetsTab();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }
}
