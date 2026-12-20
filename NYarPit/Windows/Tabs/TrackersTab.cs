using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Trackers: icons on the screen that follow auras, cooldowns and resources. Left: the list of groups and auras.
// Right: the settings of the one picked, in tabs.
public partial class MainWindow
{
    private static readonly string[] OverlayLayerNames = ["Behind everything", "Behind the interface", "Above the interface", "In front of everything"];
    private static readonly string[] TrackerLayoutNames = ["Each where you put it", "Side by side (only those that show)"];
    private static readonly Vector4 Orange = new(1f, 0.6f, 0.15f, 1f), Green = PitButtonLook.Green, Grey = new(0.7f, 0.7f, 0.7f, 1f);

    private string pickedTracker = ""; // ID of a group or aura
    private string? trackerJob;         // which jobs the list shows: null = the one you are on, "" = all

    private void DrawTrackers(string currentJob)
    {
        var config = plugin.Configuration;
        var trackers = plugin.Trackers;
        var scale = ImGuiHelpers.GlobalScale;
        if (trackers.Failed)
            ImGui.TextColored(Orange, Lang.Of("Trackers could not start, see /xllog."));

        Checkbox("Unlock positions", () => trackers.Unlocked, v => trackers.Unlocked = v);
        Tip("Shows all trackers, so you can drag them with the mouse. Drag a group by its name. They lock again when you close this window.");
        ImGui.SameLine();
        if (Dropdown("Drawn", OverlayLayerNames, () => config.TrackerLayer, v => config.TrackerLayer = v, scale))
            config.Save();
        ImGui.Separator();

        var group = config.TrackerGroups.Find(g => g.Id == pickedTracker);
        var tracker = config.Trackers.Find(t => t.Id == pickedTracker);

        using (ImRaii.PushColor(ImGuiCol.ChildBg, Theme.Card))
        {
            if (ImGui.BeginChild("trackerList", new Vector2(ListWidth() * scale, 0), true))
                DrawTrackerList(group, tracker, currentJob);
            ImGui.EndChild();
        }
        DrawGrip();
        if (ImGui.BeginChild("trackerSettings", Vector2.Zero, true))
        {
            using var id = ImRaii.PushId(pickedTracker);
            using var wrap = ImRaii.TextWrapPos(0f); // long grey texts go on on the next line
            if (group != null)
                DrawTrackerGroup(group, currentJob);
            else if (tracker != null)
                DrawTracker(tracker, currentJob);
            else
                ImGui.TextWrapped(config.Trackers.Count == 0 ? Lang.Of("A tracker is an icon or a bar that you can put anywhere on the screen. It shows how long a buff, a debuff or a cooldown still runs, or how full a job gauge is.\n\nPress \"Add tracker\" to make your first one.") : Lang.Of("Pick a tracker or a group on the left to change it, or press \"Add tracker\"."));
        }
        ImGui.EndChild();

        // The one open here always shows, to see what you change.
        if (config.TrackersEnabled && (group != null || tracker != null))
            trackers.Preview(pickedTracker);
    }

    // ---------- Left: the list ----------

    private bool InTrackerList(Tracker tracker, TrackerGroup? group, string currentJob) => trackerJob == "" || Trackers.JobFits(tracker, group, trackerJob ?? currentJob);

    // A group without a job is there when it has something to show, or nothing at all yet.
    private bool InTrackerList(TrackerGroup group, string currentJob)
    {
        if (trackerJob == "" || group.Job == (trackerJob ?? currentJob))
            return true;
        if (group.Job != "")
            return false;
        var members = plugin.Configuration.Trackers.FindAll(t => t.GroupId == group.Id);
        return members.Count == 0 || members.Exists(t => InTrackerList(t, group, currentJob));
    }

    private void DrawTrackerList(TrackerGroup? pickedGroup, Tracker? picked, string currentJob)
    {
        var config = plugin.Configuration;
        if (AddButton("Add tracker"))
        {
            // Into the group that is open now, or the group of the aura that is, if you can see it.
            var into = pickedGroup ?? config.TrackerGroups.Find(g => g.Id == picked?.GroupId);
            if (into != null && !InTrackerList(into, currentJob))
                into = null;
            var made = new Tracker { Name = Lang.Of("New tracker"), GroupId = into?.Id ?? "", Job = into is { Job: not "" } ? into.Job : trackerJob ?? currentJob };
            config.Trackers.Add(made);
            pickedTracker = made.Id;
            if (into != null)
                into.Folded = false; // so you see it
            config.Save();
        }
        NextButton("Add group");
        if (AddButton("Add group"))
        {
            var made = new TrackerGroup { Name = Lang.Of("New group"), Job = trackerJob ?? currentJob };
            config.TrackerGroups.Add(made);
            pickedTracker = made.Id;
            config.Save();
        }
        NextButton("Paste");
        PasteButton();
        DrawSaid();
        JobFilter(ref trackerJob, currentJob);
        ImGui.Separator();

        foreach (var group in config.TrackerGroups)
        {
            if (!InTrackerList(group, currentJob))
                continue;
            if (ImGui.ArrowButton($"fold{group.Id}", group.Folded ? ImGuiDir.Right : ImGuiDir.Down))
            {
                group.Folded = !group.Folded;
                config.Save();
            }
            ImGui.SameLine();
            if (ListRow(group.Id, group.Name, () => group.Enabled, v => group.Enabled = v, true, false, group.Job, pickedTracker == group.Id))
                pickedTracker = group.Id;
            RowMenu(group.Id, () => Share.Of(group), () => DuplicateGroup(group), "Delete group (its trackers stay)", () => DeleteGroup(group), () =>
            {
                config.Trackers.RemoveAll(t => t.GroupId == group.Id);
                config.TrackerGroups.Remove(group);
            });
            if (group.Folded)
                continue;
            using var indent = ImRaii.PushIndent();
            foreach (var tracker in config.Trackers.Where(t => t.GroupId == group.Id && InTrackerList(t, group, currentJob)))
            {
                if (ListRow(tracker.Id, tracker.Name, () => tracker.Enabled, v => tracker.Enabled = v, false, !group.Enabled, Trackers.JobOf(tracker, group), pickedTracker == tracker.Id))
                    pickedTracker = tracker.Id;
                TrackerMenu(tracker);
            }
        }
        foreach (var tracker in config.Trackers.Where(t => !config.TrackerGroups.Exists(g => g.Id == t.GroupId) && InTrackerList(t, null, currentJob)))
        {
            if (ListRow(tracker.Id, tracker.Name, () => tracker.Enabled, v => tracker.Enabled = v, false, false, tracker.Job, pickedTracker == tracker.Id))
                pickedTracker = tracker.Id;
            TrackerMenu(tracker);
        }
        DoAfterList();
    }

    private void TrackerMenu(Tracker tracker)
        => RowMenu(tracker.Id, () => Share.Of(tracker), () => Duplicate(tracker), "Delete", () => plugin.Configuration.Trackers.Remove(tracker));

    private void Duplicate(Tracker tracker)
    {
        var copy = RuleShare.Clone(tracker);
        copy.Id = Guid.NewGuid().ToString();
        copy.Name += " (copy)";
        var list = plugin.Configuration.Trackers;
        list.Insert(list.IndexOf(tracker) + 1, copy);
        pickedTracker = copy.Id;
    }

    private void DuplicateGroup(TrackerGroup group)
    {
        var config = plugin.Configuration;
        var copy = RuleShare.Clone(group);
        copy.Id = Guid.NewGuid().ToString();
        copy.Name += " (copy)";
        config.TrackerGroups.Insert(config.TrackerGroups.IndexOf(group) + 1, copy);
        foreach (var tracker in config.Trackers.Where(t => t.GroupId == group.Id).ToList())
        {
            var member = RuleShare.Clone(tracker);
            member.Id = Guid.NewGuid().ToString();
            member.GroupId = copy.Id;
            config.Trackers.Add(member);
        }
        pickedTracker = copy.Id;
    }

    // Its auras stay, out of any group.
    private void DeleteGroup(TrackerGroup group)
    {
        foreach (var member in plugin.Configuration.Trackers.Where(t => t.GroupId == group.Id))
            PutInGroup(member, group, "");
        plugin.Configuration.TrackerGroups.Remove(group);
    }

    private bool ListRow(string id, string name, Func<bool> get, Action<bool> set, bool isGroup, bool groupOff, string job, bool picked)
    {
        using var pushed = ImRaii.PushId(id);
        if (Checkbox("##on", get, set))
            plugin.Configuration.Save();
        ImGui.SameLine();
        using var color = ImRaii.PushColor(ImGuiCol.Text, !get() || groupOff ? Grey : JobColors.TextOf(job) ?? (isGroup ? Cyan : Vector4.One));
        // A space before it: room for the line of the picked one. Too long: cut, the whole name in a tip.
        var full = name == "" ? Lang.Of("(no name)") : name;
        var (shown, room) = ($" {full}", ImGui.GetContentRegionAvail().X);
        while (shown.Length > 5 && ImGui.CalcTextSize(shown).X > room)
            shown = shown.TrimEnd('.')[..^1].TrimEnd() + "...";
        var clicked = ImGui.Selectable($"{shown}###row", picked);
        if (shown != $" {full}" && ImGui.IsItemHovered())
            ImGui.SetTooltip(full);
        if (picked)
        {
            var from = ImGui.GetItemRectMin();
            ImGui.GetWindowDrawList().AddRectFilled(from, new Vector2(from.X + MathF.Round(2 * ImGuiHelpers.GlobalScale), ImGui.GetItemRectMax().Y), ImGui.GetColorU32(Theme.Accent));
        }
        return clicked;
    }

    // ---------- Right: a group ----------

    private void DrawTrackerGroup(TrackerGroup group, string currentJob)
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var changed = NameField(() => group.Name, v => group.Name = v);

        changed |= MoveButtons(config.TrackerGroups, group, g => InTrackerList(g, currentJob));
        ImGui.SameLine();
        using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
            if (RemoveButton("Delete group"))
            {
                DeleteGroup(group);
                changed = true;
            }
        Tip("Hold Ctrl and click to delete this group. Its trackers stay.");
        ImGui.Separator();

        changed |= JobPick(() => group.Job, v => group.Job = v);
        changed |= ScreenPlace(() => group.X, v => group.X = v, () => group.Y, v => group.Y = v);
        changed |= Dropdown("Arrangement", TrackerLayoutNames, () => group.Layout, v => group.Layout = v, scale);
        if (group.Layout == TrackerLayout.Row)
        {
            changed |= Dropdown("Direction", DebuffGrowthNames, () => group.Growth, v => group.Growth = v, scale);
            changed |= SliderInt("Spacing", () => group.Gap, v => group.Gap = v, 0, 40, scale);
            ImGui.TextDisabled(Lang.Of("In the order of the list on the left."));
        }
        else
        {
            ImGui.TextDisabled(Lang.Of("The X and Y of each tracker are counted from the group's position."));
        }

        if (changed)
            config.Save();
    }

    // ---------- Right: an aura ----------

    private void DrawTracker(Tracker tracker, string currentJob)
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var changed = Choice("Icon", TrackerKind.Icon, () => tracker.Kind, v => tracker.Kind = v);
        ImGui.SameLine();
        changed |= Choice("Progress bar", TrackerKind.Bar, () => tracker.Kind, v => tracker.Kind = v);
        if (changed)
            ShowEmptyAmounts(tracker);
        changed |= NameField(() => tracker.Name, v => tracker.Name = v);

        var group = config.TrackerGroups.Find(g => g.Id == tracker.GroupId);
        ImGui.SetNextItemWidth(220 * scale);
        using (var combo = ImRaii.Combo(Lang.Label("Group"), group?.Name ?? Lang.Of("(none)")))
        {
            if (combo.Success)
            {
                if (ImGui.Selectable(Lang.Label("(none)"), group == null))
                {
                    PutInGroup(tracker, group, "");
                    changed = true;
                }
                foreach (var g in config.TrackerGroups)
                {
                    if (!ImGui.Selectable($"{g.Name}###{g.Id}", g == group))
                        continue;
                    PutInGroup(tracker, group, g.Id);
                    changed = true;
                }
            }
        }

        changed |= MoveButtons(config.Trackers, tracker, t => t.GroupId == tracker.GroupId && InTrackerList(t, group, currentJob));
        ImGui.SameLine();
        if (AddButton("Duplicate"))
        {
            Duplicate(tracker);
            changed = true;
        }
        ImGui.SameLine();
        using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
            if (RemoveButton("Delete"))
            {
                config.Trackers.Remove(tracker);
                changed = true;
            }
        Tip("Hold Ctrl and click to delete this tracker.");

        DrawTrackerState(tracker, group, currentJob);

        if (ImGui.BeginTabBar("trackerTabs"))
        {
            changed |= TrackerPage("Look", () => DrawTrackerDisplay(tracker, group));
            changed |= TrackerPage("When", () => DrawTrackerRules(tracker, group, currentJob));
            changed |= TrackerPage("Text", () => DrawTrackerText(tracker));
            changed |= TrackerPage("Cooldown Swipe", () => DrawTrackerSwipe(tracker));
            if (tracker.Kind == TrackerKind.Bar)
                changed |= TrackerPage("Marks", () => DrawTrackerTicks(tracker));
            changed |= TrackerPage("Glow", () => DrawTrackerGlow(tracker, group, currentJob));
            ImGui.EndTabBar();
        }

        if (changed)
            config.Save();
    }

    // Out of a group with a job: for every job again.
    private static void PutInGroup(Tracker tracker, TrackerGroup? from, string to)
    {
        if (from is { Job: not "" } && from.Id != to)
            tracker.Job = "";
        tracker.GroupId = to;
    }

    private static bool TrackerPage(string name, Func<bool> draw)
    {
        if (!Theme.Tab(name))
            return false;
        ImGui.Spacing();
        var changed = draw();
        ImGui.EndTabItem();
        return changed;
    }

    // What it does right now, and why.
    private void DrawTrackerState(Tracker tracker, TrackerGroup? group, string currentJob)
    {
        var (shows, why) = (false, "");
        if (!tracker.Enabled || group is { Enabled: false })
            why = "Switched off.";
        else if (!Trackers.JobFits(tracker, group, currentJob))
            why = "Not for the job you are on.";
        else
        {
            var value = plugin.RuleEngine.Measure(tracker, currentJob);
            (shows, why) = (Trackers.IsWanted(tracker, value), value.Explanation);
            if (shows && tracker.Conditions.Count > 0)
            {
                var result = plugin.RuleEngine.EvaluateAll(tracker.Conditions);
                (shows, why) = (result.ShouldGlow, result.Explanation);
            }
        }
        ImGui.TextColored(shows ? Green : Grey, shows ? Lang.Of("Showing now") : Lang.Of("Not showing now (you see an example)"));
        ImGui.SameLine();
        ImGui.TextWrapped(Lang.Of(why));
    }

    private bool DrawTrackerDisplay(Tracker tracker, TrackerGroup? group)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var look = tracker.Look;
        var changed = false;

        if (group is { Layout: TrackerLayout.Row })
            ImGui.TextDisabled(Lang.Of("Its group decides where it is."));
        else
            changed |= ScreenPlace(() => tracker.X, v => tracker.X = v, () => tracker.Y, v => tracker.Y = v);

        if (tracker.Kind == TrackerKind.Bar)
            changed |= DrawTrackerBar(tracker);
        else
        {
            changed |= SliderInt("Icon size", () => look.Size, v => look.Size = Math.Clamp(v, 8, 256), 16, 128, scale);
            changed |= PictureField(tracker);
            changed |= BorderLook(look, scale);
        }
        changed |= Percent("Opacity", () => tracker.Opacity, v => tracker.Opacity = v, scale);
        if (tracker.ShowWhen != TrackerShow.Active)
            changed |= Percent("Opacity while there is nothing to show", () => tracker.InactiveOpacity, v => tracker.InactiveOpacity = v, scale);
        changed |= Checkbox("Clicks go through it", () => tracker.ClickThrough, v => tracker.ClickThrough = v);
        ImGui.SameLine();
        ImGui.TextDisabled(Lang.Of("(off: you can point at it to see its name)"));
        return changed | DrawTrackerLayers(tracker);
    }

    private bool DrawTrackerBar(Tracker tracker)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var bar = tracker.Bar;
        var changed = SliderInt("Width", () => bar.Width, v => bar.Width = Math.Clamp(v, 8, 1000), 40, 600, scale);
        changed |= SliderInt("Height", () => bar.Height, v => bar.Height = Math.Clamp(v, 4, 200), 4, 80, scale);
        changed |= SliderInt("Border width", () => bar.Padding, v => bar.Padding = Math.Max(0, v), 0, 10, scale);
        changed |= Color("Background", () => bar.BackColor, v => bar.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Fill", () => bar.FillColor, v => bar.FillColor = v);
        changed |= Checkbox("Start from the right", () => bar.FromRight, v => bar.FromRight = v);
        changed |= Checkbox("Fills up over time (off: empties)", () => bar.FillUp, v => bar.FillUp = v);
        changed |= ElementFold("Icon", () => bar.ShowIcon, v => bar.ShowIcon = v, () =>
        {
            var c = Choice("Left", false, () => bar.IconRight, v => bar.IconRight = v);
            ImGui.SameLine();
            c |= Choice("Right", true, () => bar.IconRight, v => bar.IconRight = v);
            c |= SliderInt("Spacing", () => bar.IconGap, v => bar.IconGap = Math.Max(0, v), 0, 20, scale);
            c |= PictureField(tracker);
            return c | BorderLook(tracker.Look, scale);
        });
        return changed;
    }

    private bool PictureField(Tracker tracker)
    {
        var changed = false;
        var picture = tracker.Picture;
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputTextWithHint(Lang.Label("Picture"), Lang.Of("automatic"), ref picture, 64))
        {
            tracker.Picture = picture;
            changed = true;
        }
        Tip("Empty: the picture of what it shows. Or type the name of an action, buff or debuff, or the number of an icon.");
        if (plugin.Trackers.PictureOf(tracker) == 0)
            ImGui.TextColored(Orange, picture.Trim() != "" ? Lang.Of("There is no action, buff or debuff with this name.") : Lang.Of("No picture yet: choose what it shows under \"When\", or type a name here."));

        return changed;
    }

    // The front layer first, like a pile seen from above.
    private static bool DrawTrackerLayers(Tracker tracker)
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Text(Lang.Of("Layers"));
        ImGui.SameLine();
        ImGui.TextDisabled(Lang.Of("(the top one is in front)"));

        var (moved, step) = ((TrackerPart?)null, 0);
        foreach (var part in tracker.LayerOrder().Reverse())
        {
            if (!tracker.HasLayer(part))
                continue;
            using var id = ImRaii.PushId((int)part);
            using (ImRaii.Disabled(!tracker.MoveLayer(part, 1, false)))
                if (ImGui.ArrowButton("up", ImGuiDir.Up))
                    (moved, step) = (part, 1);
            ImGui.SameLine(0f, ImGui.GetStyle().ItemInnerSpacing.X);
            using (ImRaii.Disabled(!tracker.MoveLayer(part, -1, false)))
                if (ImGui.ArrowButton("down", ImGuiDir.Down))
                    (moved, step) = (part, -1);
            ImGui.SameLine();
            ImGui.Text(part.ToString());
        }
        return moved is { } what && tracker.MoveLayer(what, step, true);
    }

    private bool DrawTrackerRules(Tracker tracker, TrackerGroup? group, string currentJob)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var source = tracker.Source;
        var changed = false;
        var fromGroup = group is { Job: not "" };
        using (ImRaii.Disabled(fromGroup))
            changed |= JobPick(() => Trackers.JobOf(tracker, group), v => tracker.Job = v);
        if (fromGroup)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(Lang.Of("(from its group)"));
        }
        // Resources differ per job.
        var job = Trackers.JobOf(tracker, group) is { Length: > 0 } own ? own : currentJob;

        ImGui.Spacing();
        ImGui.Text(Lang.Of("Shows:"));
        using (ImRaii.PushIndent())
        using (ImRaii.PushId("source"))
        {
            var type = (int)source.Type;
            ImGui.SetNextItemWidth(220 * scale);
            if (ImGui.Combo(Lang.Label("What"), ref type, Lang.Choices("Buff or debuff\0Cooldown\0Job gauge or MP\0")))
            {
                source.Type = (ConditionType)type;
                ShowEmptyAmounts(tracker);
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
                    break;
            }
        }

        var names = source.Type switch
        {
            ConditionType.Aura => new[] { "It is there", "It is missing", "Always" },
            ConditionType.Cooldown => ["On cooldown", "Ready", "Always"],
            _ => ["Above 0", "At 0", "Always"],
        };
        changed |= Dropdown("Show when", names, () => tracker.ShowWhen, v => tracker.ShowWhen = v, scale);
        if (source.Type == ConditionType.Aura)
            Tip("Always: whether it is there or not. For something on your target, only while you have a living target of the chosen kind.");

        ImGui.Spacing();
        ImGui.Text(Lang.Of("And only when:"));
        if (tracker.Conditions.Count == 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(Lang.Of("(no conditions)"));
        }
        using (ImRaii.PushId("conditions"))
            DrawConditions(tracker.Conditions, null, job, Trackers.JobFits(tracker, group, currentJob), ref changed);
        return changed;
    }

    // The bar of a resource starts as always there, also at 0. "Show when" can still be changed afterwards.
    private static void ShowEmptyAmounts(Tracker tracker)
    {
        if (tracker is { Kind: TrackerKind.Bar, Source.Type: ConditionType.Gauge, ShowWhen: TrackerShow.Active })
            tracker.ShowWhen = TrackerShow.Always;
    }

    private bool DrawTrackerText(Tracker tracker)
    {
        var changed = false;
        var bar = tracker.Bar;
        if (tracker.Kind == TrackerKind.Bar)
        {
            changed |= BarTextFold("Name", bar.NameText, () => bar.NamePlace, v => bar.NamePlace = v, () => bar.NameX, v => bar.NameX = v, () => bar.NameY, v => bar.NameY = v);
            changed |= BarTextFold("Time left, or amount", bar.TimeText, () => bar.TimePlace, v => bar.TimePlace = v, () => bar.TimeX, v => bar.TimeX = v, () => bar.TimeY, v => bar.TimeY = v,
                () => Checkbox("Hide at 0", () => bar.TimeHideAtZero, v => bar.TimeHideAtZero = v));
        }
        else
            changed |= TimeLook(tracker.Look, ImGuiHelpers.GlobalScale);
        changed |= Checkbox("One decimal below 10 seconds (3.4)", () => tracker.Tenths, v => tracker.Tenths = v);
        ImGui.Spacing();
        changed |= StackLook(tracker.Look, ImGuiHelpers.GlobalScale);
        ImGui.TextDisabled(tracker.Kind == TrackerKind.Bar ? Lang.Of("Stacks: how many stacks a buff has, or how many charges an action has.") : Lang.Of("Stacks: how many stacks a buff has, how many charges an action has, or how full a gauge is."));
        return changed;
    }

    private bool BarTextFold(string label, NameplateText text, Func<BarTextPlace> getPlace, Action<BarTextPlace> setPlace, Func<int> getX, Action<int> setX, Func<int> getY, Action<int> setY, Func<bool>? more = null)
        => ElementFold(label, () => text.Show, v => text.Show = v, () =>
        {
            var scale = ImGuiHelpers.GlobalScale;
            var c = Dropdown("Horizontal position", BarTextPlaceNames, getPlace, setPlace, scale);
            c |= SliderInt("X", getX, setX, -100, 100, scale);
            c |= SliderInt("Y", getY, setY, -50, 50, scale);
            c |= DrawTextLook(text);
            return c | (more != null && more());
        });

    private static bool DrawTrackerSwipe(Tracker tracker)
    {
        var scale = ImGuiHelpers.GlobalScale;
        if (tracker.Kind == TrackerKind.Bar)
            ImGui.TextDisabled(tracker.Bar.ShowIcon ? Lang.Of("The swipe is on the bar's icon.") : Lang.Of("The swipe is on the bar's icon, which is switched off under \"Look\"."));
        var changed = SwipeLook(tracker.Look);
        var look = tracker.Look;
        changed |= Checkbox("Line on the moving edge", () => look.Edge, v => look.Edge = v);
        using (ImRaii.Disabled(!look.Edge))
        using (ImRaii.PushIndent())
        {
            changed |= Color("Line color", () => look.EdgeColor, v => look.EdgeColor = v);
            changed |= SliderInt("Line width", () => look.EdgeWidth, v => look.EdgeWidth = Math.Clamp(v, 1, 8), 1, 8, scale);
        }
        var isAmount = tracker.Source.Type == ConditionType.Gauge;
        var full = tracker.Full;
        ImGui.Spacing();
        ImGui.SetNextItemWidth(90 * scale);
        if (ImGui.InputFloat(isAmount ? Lang.Label("Full at (amount)") : Lang.Label("Full at (seconds)"), ref full, 0, 0, "%.1f"))
        {
            tracker.Full = Math.Max(0f, full);
            changed = true;
        }
        ImGui.SameLine();
        ImGui.TextDisabled(isAmount ? Lang.Of("(0 = automatic: 100, or your maximum MP)") : Lang.Of("(0 = automatic)"));
        return changed;
    }

    private static bool DrawTrackerTicks(Tracker tracker)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var isAmount = tracker.Source.Type == ConditionType.Gauge;
        var ticks = tracker.Bar.Ticks;
        var changed = false;
        ImGui.TextDisabled(isAmount ? Lang.Of("Lines on the bar that mark an amount, such as what an action costs.") : Lang.Of("Lines on the bar that mark a moment, such as when to renew a buff."));

        TrackerTick? remove = null;
        for (var i = 0; i < ticks.Count; i++)
        {
            var tick = ticks[i];
            using var id = ImRaii.PushId(i);
            changed |= ElementFold(Lang.With($"Mark {i + 1}"), () => tick.Show, v => tick.Show = v, () =>
            {
                var c = Choice(isAmount ? "Amount" : "Seconds left", TickUnit.Value, () => tick.Unit, v => tick.Unit = v);
                ImGui.SameLine();
                c |= Choice("% of the bar", TickUnit.Percent, () => tick.Unit, v => tick.Unit = v);
                var at = tick.At;
                ImGui.SetNextItemWidth(90 * scale);
                if (ImGui.InputFloat(Lang.Label("At"), ref at, 0, 0, "%.1f"))
                {
                    tick.At = Math.Max(0f, at);
                    c = true;
                }
                c |= SliderInt("Thickness", () => tick.Thickness, v => tick.Thickness = Math.Clamp(v, 1, 50), 1, 10, scale);
                c |= SliderInt("Length (%)", () => tick.LengthPercent, v => tick.LengthPercent = Math.Clamp(v, 1, 100), 10, 100, scale);
                return c | Color("Color", () => tick.Color, v => tick.Color = v);
            });
            using (ImRaii.PushIndent())
                if (RemoveButton("Remove mark"))
                    remove = tick;
        }

        if (remove != null)
        {
            ticks.Remove(remove);
            changed = true;
        }
        ImGui.Spacing();
        if (AddButton("Add mark"))
        {
            ticks.Add(new TrackerTick { At = isAmount ? 50f : 5f });
            changed = true;
        }
        ImGui.TextDisabled(Lang.Of("A mark beyond the end of the bar does not show."));
        return changed;
    }

    private bool DrawTrackerGlow(Tracker tracker, TrackerGroup? group, string currentJob)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = Checkbox("Glow", () => tracker.Glow, v => tracker.Glow = v);
        using var off = ImRaii.Disabled(!tracker.Glow);

        // "Game ants" presets recolor the game's own ants on a hotbar: not possible here.
        var presets = plugin.Configuration.Presets.Where(Trackers.CanGlow).ToList();
        var preset = presets.Find(p => p.Id == tracker.GlowPresetId) ?? presets.FirstOrDefault();
        ImGui.SetNextItemWidth(220 * scale);
        using (var combo = ImRaii.Combo(Lang.Label("Style"), preset?.Name ?? Lang.Of("(none)")))
        {
            if (combo.Success)
                foreach (var p in presets)
                {
                    if (!ImGui.Selectable($"{p.Name}###{p.Id}", p == preset))
                        continue;
                    tracker.GlowPresetId = p.Id;
                    changed = true;
                }
        }
        ImGui.TextDisabled(Lang.Of("These are the styles of Hotbar Rules > Styles > Glows, except those with the game's own dashes."));
        if (preset == null)
            ImGui.TextColored(Orange, Lang.Of("There is none you can use: make one there with \"Our glow\" or \"My own picture\"."));

        ImGui.Spacing();
        ImGui.Text(Lang.Of("Glow when:"));
        if (tracker.GlowConditions.Count == 0)
        {
            ImGui.SameLine();
            ImGui.TextDisabled(Lang.Of("(no conditions yet: it glows the whole time it shows)"));
        }
        var job = Trackers.JobOf(tracker, group) is { Length: > 0 } own ? own : currentJob;
        using (ImRaii.PushId("glowConditions"))
            DrawConditions(tracker.GlowConditions, null, job, Trackers.JobFits(tracker, group, currentJob), ref changed);
        return changed;
    }

    // ---------- Small parts ----------

    private static bool NameField(Func<string> get, Action<string> set)
    {
        var name = get();
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (!ImGui.InputText(Lang.Label("Name"), ref name, 64))
            return false;
        set(name);
        return true;
    }

    // Moves one place up or down, past the nearest one of the same list part.
    private static bool MoveButtons<T>(List<T> list, T item, Func<T, bool> sameList) where T : class
    {
        var index = list.IndexOf(item);
        var before = index <= 0 ? -1 : list.FindLastIndex(index - 1, t => sameList(t));
        var after = index < 0 ? -1 : list.FindIndex(index + 1, t => sameList(t));
        var target = -1;
        using (ImRaii.Disabled(before < 0))
            if (ImGui.Button(Lang.Label("Up")))
                target = before;
        ImGui.SameLine();
        using (ImRaii.Disabled(after < 0))
            if (ImGui.Button(Lang.Label("Down")))
                target = after;
        if (target < 0)
            return false;
        (list[index], list[target]) = (list[target], list[index]);
        return true;
    }

    private static bool ScreenPlace(Func<int> getX, Action<int> setX, Func<int> getY, Action<int> setY)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var half = ImGui.GetMainViewport().Size / 2f;
        var changed = SliderInt("X", getX, setX, -(int)half.X, (int)half.X, scale);
        changed |= SliderInt("Y", getY, setY, -(int)half.Y, (int)half.Y, scale);
        return changed;
    }

    private static bool Percent(string label, Func<float> get, Action<float> set, float scale)
        => SliderInt(label, () => (int)MathF.Round(get() * 100f), v => set(Math.Clamp(v, 0, 100) / 100f), 0, 100, scale);

    private bool JobPick(Func<string> get, Action<string> set, string none = "Every job")
    {
        var changed = false;
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        var jobs = Roles().SelectMany(r => r.Jobs).ToList();
        using var combo = ImRaii.Combo(Lang.Label("Job"), get() == "" ? Lang.Of(none) : jobs.Find(j => j.Abbreviation == get()).Name ?? get());
        if (!combo.Success)
            return false;
        if (ImGui.Selectable(none, get() == ""))
        {
            set("");
            changed = true;
        }
        foreach (var (_, abbreviation, name) in jobs)
        {
            if (!ImGui.Selectable(name, get() == abbreviation))
                continue;
            set(abbreviation);
            changed = true;
        }
        return changed;
    }
}
