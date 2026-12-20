using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// The editor of conditions (Hotbar Rules and Trackers), and the green and red buttons.
public partial class MainWindow
{
    // Every button that adds something has green text, every button that removes something has red text.
    internal static bool AddButton(string label) => ColoredButton(label, PitButtonLook.Green);
    private static bool RemoveButton(string label) => ColoredButton(label, new Vector4(1f, 0.4f, 0.4f, 1f));

    private static bool ColoredButton(string label, Vector4 color)
    {
        using var text = ImRaii.PushColor(ImGuiCol.Text, color);
        return ImGui.Button(Lang.Label(label));
    }

    // What the user asked to do with a condition. Done after the list is drawn, not while going through it.
    private enum ConditionEdit { None, Remove, Wrap, ToGroup, TakeOut, Ungroup }

    // The group picked in "Move to group".
    private RuleCondition? moveTo;

    // A list of conditions: the rule's own, or those inside a group (then parent = the rule's list).
    private void DrawConditions(List<RuleCondition> conditions, List<RuleCondition>? parent, string job, bool showLive, ref bool changed)
    {
        if (conditions.Count > 1)
            ImGui.TextDisabled(Lang.Of("In short: ") + ReadsAs(conditions));

        var edit = ConditionEdit.None;
        var target = -1;
        for (var c = 0; c < conditions.Count; c++)
        {
            using var conditionId = ImRaii.PushId($"condition{c}");
            var asked = DrawCondition(conditions, c, parent, job, showLive, ref changed);
            if (asked != ConditionEdit.None)
                (edit, target) = (asked, c);
        }

        if (edit != ConditionEdit.None)
        {
            ApplyEdit(conditions, parent, target, edit);
            changed = true;
        }

        if (AddButton("Add condition"))
        {
            conditions.Add(RuleCondition.New());
            changed = true;
        }

        if (parent != null)
            return; // no groups inside groups

        ImGui.SameLine();
        if (AddButton("Add group"))
        {
            conditions.Add(RuleCondition.NewGroup(RuleCondition.New()));
            changed = true;
        }
    }

    private void ApplyEdit(List<RuleCondition> conditions, List<RuleCondition>? parent, int index, ConditionEdit edit)
    {
        var condition = conditions[index];
        switch (edit)
        {
            case ConditionEdit.Remove:
                conditions.RemoveAt(index);
                break;

            case ConditionEdit.Wrap: // the group takes its place, and its AND/OR
                var group = RuleCondition.NewGroup(condition);
                group.Join = condition.Join;
                conditions[index] = group;
                break;

            case ConditionEdit.ToGroup when moveTo != null: // to the end of that group
                conditions.RemoveAt(index);
                moveTo.Conditions.Add(condition);
                moveTo = null;
                break;

            case ConditionEdit.Ungroup: // its conditions take its place
                if (condition.Conditions.Count > 0)
                    condition.Conditions[0].Join = condition.Join;
                conditions.RemoveAt(index);
                conditions.InsertRange(index, condition.Conditions);
                break;

            case ConditionEdit.TakeOut when parent != null: // to just after its group
                conditions.RemoveAt(index);
                parent.Insert(parent.FindIndex(g => ReferenceEquals(g.Conditions, conditions)) + 1, condition);
                break;
        }
    }

    // "(1 and 2) or G1": how AND/OR are read, with brackets where both are used.
    private static string ReadsAs(List<RuleCondition> conditions)
    {
        var parts = new List<List<string>>();
        for (var i = 0; i < conditions.Count; i++)
        {
            if (i == 0 || conditions[i].Join == ConditionJoin.Or)
                parts.Add([]);
            parts[^1].Add(RuleEngine.LabelOf(conditions, i));
        }

        return string.Join(Lang.Of(" OR "), parts.Select(p => p.Count > 1 && parts.Count > 1 ? $"({string.Join(Lang.Of(" AND "), p)})" : string.Join(Lang.Of(" AND "), p)));
    }

    // One condition or group, in its own foldable header.
    private ConditionEdit DrawCondition(List<RuleCondition> conditions, int index, List<RuleCondition>? parent, string job, bool showLive, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var condition = conditions[index];

        // From the 2nd condition on: how it joins the one before (AND / OR).
        if (index > 0)
        {
            var join = (int)condition.Join;
            ImGui.SetNextItemWidth(80 * scale);
            if (ImGui.Combo("###join", ref join, Lang.Choices("AND (both)\0OR (one of them)\0")))
            {
                condition.Join = (ConditionJoin)join;
                changed = true;
            }
        }

        // Live result in the header (only while the rule can run), so it is visible even when folded.
        var live = "";
        GlowResult? result = null;
        if (showLive)
        {
            result = plugin.RuleEngine.EvaluateCondition(condition);
            live = result.Value.ShouldGlow ? Lang.Of("  [yes]") : Lang.Of("  [no]");
        }

        if (!Theme.Fold($"{RuleEngine.LabelOf(conditions, index)}. {ConditionSummary(condition, job)}{live}###header", ImGuiTreeNodeFlags.DefaultOpen))
            return ConditionEdit.None;

        var indent = 20f * scale;
        ImGui.Indent(indent);
        var edit = ConditionEdit.None;

        if (condition.Type == ConditionType.Group)
        {
            DrawConditions(condition.Conditions, conditions, job, showLive, ref changed);
            ImGui.SameLine();
            if (ImGui.Button(Lang.Label("Ungroup")))
                edit = ConditionEdit.Ungroup;
            ImGui.SameLine();
            if (RemoveButton("Remove group"))
                edit = ConditionEdit.Remove;
            ImGui.Unindent(indent);
            ImGui.Spacing();
            return edit;
        }

        var type = Array.IndexOf(PickableTypes, condition.Type);
        ImGui.SetNextItemWidth(160 * scale);
        if (ImGui.Combo(Lang.Label("Type"), ref type, Lang.Choices("Buff or debuff\0Cooldown\0Job gauge or MP\0HP\0Enemies nearby\0In or out of combat\0")))
        {
            condition.Type = PickableTypes[type];
            changed = true;
        }

        switch (condition.Type)
        {
            case ConditionType.Aura:
                DrawAuraEditor(condition, ref changed);
                break;
            case ConditionType.Cooldown:
                DrawCooldownEditor(condition, ref changed);
                break;
            case ConditionType.Gauge:
                DrawGaugeEditor(condition, job, ref changed);
                break;
            case ConditionType.Health:
                DrawHealthEditor(condition, ref changed);
                break;
            case ConditionType.Enemies:
                DrawEnemiesEditor(condition, ref changed);
                break;
            case ConditionType.Combat:
                var combat = (int)condition.CombatState;
                ImGui.SetNextItemWidth(160 * scale);
                if (ImGui.Combo(Lang.Label("State"), ref combat, Lang.Choices("In combat\0Not in combat\0")))
                {
                    condition.CombatState = (CombatState)combat;
                    changed = true;
                }
                break;
        }

        if (result != null)
        {
            var color = result.Value.ShouldGlow ? PitButtonLook.Green : new Vector4(0.7f, 0.7f, 0.7f, 1f);
            ImGui.TextColored(color, result.Value.ShouldGlow ? Lang.Of("Right now, yes:") : Lang.Of("Right now, no:"));
            ImGui.SameLine();
            ImGui.TextWrapped(result.Value.Explanation);
        }

        if (RemoveButton("Remove condition"))
            edit = ConditionEdit.Remove;
        ImGui.SameLine();
        if (parent != null)
        {
            if (ImGui.Button(Lang.Label("Move out of the group")))
                edit = ConditionEdit.TakeOut;
        }
        else
        {
            if (ImGui.Button(Lang.Label("Move into a new group")))
                edit = ConditionEdit.Wrap;
        }

        // Any other group of this rule (nothing shown if there is none).
        var ruleList = parent ?? conditions;
        if (ruleList.Any(g => g.Type == ConditionType.Group && !ReferenceEquals(g.Conditions, conditions)))
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(160 * scale);
            using var groups = ImRaii.Combo("###moveToGroup", Lang.Of("Move to group..."));
            if (groups.Success)
            {
                for (var g = 0; g < ruleList.Count; g++)
                {
                    var group = ruleList[g];
                    if (group.Type != ConditionType.Group || ReferenceEquals(group.Conditions, conditions))
                        continue;
                    if (ImGui.Selectable($"{RuleEngine.LabelOf(ruleList, g)}. {ConditionSummary(group, job)}###group{g}"))
                    {
                        moveTo = group;
                        edit = ConditionEdit.ToGroup;
                    }
                }
            }
        }

        ImGui.Unindent(indent);
        ImGui.Spacing();
        return edit;
    }

    // Which aura, on whom. Also used by Hotbar Rules > Bars.
    private void DrawAuraPick(RuleCondition c, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;

        // Name and ID: typing one fills the other.
        var name = c.StatusName;
        ImGui.SetNextItemWidth(200 * scale);
        if (ImGui.InputText(Lang.Label("Buff or debuff"), ref name, 64))
        {
            c.StatusName = name;
            var ids = plugin.RuleEngine.GetStatusIds(name);
            c.StatusId = ids.Count == 1 ? ids.First() : 0;
            changed = true;
        }
        ImGui.SameLine();
        var id = (int)c.StatusId;
        ImGui.SetNextItemWidth(100 * scale);
        if (ImGui.InputInt(Lang.Label("ID (not needed)"), ref id, 0))
        {
            c.StatusId = (uint)Math.Max(0, id);
            if (c.StatusId > 0)
                c.StatusName = RuleEngine.StatusNameOf(c.StatusId);
            changed = true;
        }
        if (DrawIdHint(c.StatusName, c.StatusId, plugin.RuleEngine.GetStatusIds(c.StatusName), "buffs or debuffs") is { } statusPick)
        {
            c.StatusId = statusPick;
            changed = true;
        }

        DrawWho(c, ref changed);

        var mine = c.OnlyMine;
        if (Theme.Check("Only if it is mine", ref mine))
        {
            c.OnlyMine = mine;
            changed = true;
        }
    }

    // In the order of the dropdown. Groups are made with a button.
    private static readonly ConditionType[] PickableTypes = [ConditionType.Aura, ConditionType.Cooldown, ConditionType.Gauge, ConditionType.Health, ConditionType.Enemies, ConditionType.Combat];

    private static void DrawWho(RuleCondition c, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var on = (int)c.AuraOn;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.Combo(Lang.Label("On whom"), ref on, Lang.Choices("Target\0Me\0")))
        {
            c.AuraOn = (AuraOwner)on;
            changed = true;
        }
        if (c.AuraOn == AuraOwner.Target)
        {
            ImGui.SameLine();
            var kind = (int)c.TargetKind;
            ImGui.SetNextItemWidth(100 * scale);
            if (ImGui.Combo(Lang.Label("Which target"), ref kind, Lang.Choices("Enemies\0Allies\0Any\0")))
            {
                c.TargetKind = (TargetKind)kind;
                changed = true;
            }
        }
    }

    private static void DrawHealthEditor(RuleCondition c, ref bool changed)
    {
        DrawWho(c, ref changed);
        CompareField("###healthCompare", c.HealthCompare, v => { c.HealthCompare = v; }, ref changed);
        ImGui.SameLine();
        var percent = c.HealthPercent;
        ImGui.SetNextItemWidth(90 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputFloat(Lang.Label("% HP###healthPercent"), ref percent, 0, 0, "%.1f"))
        {
            c.HealthPercent = Math.Clamp(percent, 0f, 100f);
            changed = true;
        }
    }

    private static void DrawEnemiesEditor(RuleCondition c, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;
        CompareField("###enemyCompare", c.EnemyCompare, v => { c.EnemyCompare = v; }, ref changed);
        ImGui.SameLine();
        var count = c.EnemyCount;
        ImGui.SetNextItemWidth(90 * scale);
        if (ImGui.InputInt(Lang.Label("enemies###enemyCount"), ref count, 1))
        {
            c.EnemyCount = Math.Clamp(count, 0, 100);
            changed = true;
        }

        var range = c.EnemyRange;
        ImGui.SetNextItemWidth(90 * scale);
        if (ImGui.InputFloat(Lang.Label("yalms around###enemyRange"), ref range, 0, 0, "%.1f"))
        {
            c.EnemyRange = Math.Clamp(range, 0f, 100f);
            changed = true;
        }
        Tip("Measured like the radius in an action's tooltip: up to the edge of each enemy.");
        ImGui.SameLine();
        var around = (int)c.EnemiesAround;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.Combo("###enemiesAround", ref around, Lang.Choices("Target\0Me\0")))
        {
            c.EnemiesAround = (AuraOwner)around;
            changed = true;
        }

        var fighting = c.OnlyFighting;
        if (Theme.Check("Only enemies that are in combat", ref fighting))
        {
            c.OnlyFighting = fighting;
            changed = true;
        }
    }

    private void DrawAuraEditor(RuleCondition c, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;
        DrawAuraPick(c, ref changed);

        var state = (int)c.AuraState;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.Combo(Lang.Label("State"), ref state, Lang.Choices("Is there\0Is missing\0")))
        {
            c.AuraState = (AuraState)state;
            changed = true;
        }

        if (c.AuraState == AuraState.Present)
        {
            var check = c.CheckAuraTime;
            if (Theme.Check("Check time left", ref check))
            {
                c.CheckAuraTime = check;
                changed = true;
            }
            if (c.CheckAuraTime)
            {
                ImGui.SameLine();
                CompareField("###auraCompare", c.AuraTimeCompare, v => { c.AuraTimeCompare = v; }, ref changed);
                ImGui.SameLine();
                var seconds = c.AuraSeconds;
                ImGui.SetNextItemWidth(90 * scale);
                if (ImGui.InputFloat(Lang.Label("seconds###auraSeconds"), ref seconds, 0, 0, "%.1f"))
                {
                    c.AuraSeconds = Math.Max(0f, seconds);
                    changed = true;
                }

                var missing = c.MissingCountsAsTrue;
                if (Theme.Check("Also when it is missing", ref missing))
                {
                    c.MissingCountsAsTrue = missing;
                    changed = true;
                }
            }
        }
    }

    private void DrawCooldownPick(RuleCondition c, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;

        var name = c.ActionName;
        ImGui.SetNextItemWidth(200 * scale);
        if (ImGui.InputText(Lang.Label("Action name"), ref name, 64))
        {
            c.ActionName = name;
            var ids = plugin.RuleEngine.GetActionIds(name);
            c.ActionId = ids.Count == 1 ? ids.First() : 0;
            changed = true;
        }
        ImGui.SameLine();
        var id = (int)c.ActionId;
        ImGui.SetNextItemWidth(100 * scale);
        if (ImGui.InputInt(Lang.Label("ID (not needed)"), ref id, 0))
        {
            c.ActionId = (uint)Math.Max(0, id);
            if (c.ActionId > 0)
                c.ActionName = RuleEngine.ActionNameOf(c.ActionId);
            changed = true;
        }
        if (DrawIdHint(c.ActionName, c.ActionId, plugin.RuleEngine.GetActionIds(c.ActionName), "actions") is { } actionPick)
        {
            c.ActionId = actionPick;
            changed = true;
        }

        var follow = c.FollowActionChanges;
        if (Theme.Check("Also when it turns into another action (Blood Stalk -> Unveiled Gibbet)", ref follow))
        {
            c.FollowActionChanges = follow;
            changed = true;
        }
    }

    private void DrawCooldownEditor(RuleCondition c, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;
        DrawCooldownPick(c, ref changed);

        var state = (int)c.CooldownState;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.Combo(Lang.Label("State"), ref state, Lang.Choices("Ready\0On cooldown\0")))
        {
            c.CooldownState = (CooldownState)state;
            changed = true;
        }

        var checkTime = c.CheckRemaining;
        if (Theme.Check("Check time left###checkRemaining", ref checkTime))
        {
            c.CheckRemaining = checkTime;
            changed = true;
        }
        if (c.CheckRemaining)
        {
            ImGui.SameLine();
            CompareField("###remainingCompare", c.RemainingCompare, v => { c.RemainingCompare = v; }, ref changed);
            ImGui.SameLine();
            var seconds = c.RemainingSeconds;
            ImGui.SetNextItemWidth(90 * scale);
            if (ImGui.InputFloat(Lang.Label("seconds (until the next charge)###remainingSeconds"), ref seconds, 0, 0, "%.1f"))
            {
                c.RemainingSeconds = Math.Max(0f, seconds);
                changed = true;
            }
        }

        var checkCharges = c.CheckCharges;
        if (Theme.Check("Check charges###checkCharges", ref checkCharges))
        {
            c.CheckCharges = checkCharges;
            changed = true;
        }
        if (c.CheckCharges)
        {
            ImGui.SameLine();
            CompareField("###chargesCompare", c.ChargesCompare, v => { c.ChargesCompare = v; }, ref changed);
            ImGui.SameLine();
            var charges = c.Charges;
            ImGui.SetNextItemWidth(90 * scale);
            if (ImGui.InputFloat(Lang.Label("charges (0.5 = half a charge)###charges"), ref charges, 0, 0, "%.2f"))
            {
                c.Charges = Math.Max(0f, charges);
                changed = true;
            }
        }
    }
    private static void DrawGaugePick(RuleCondition c, string job, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var values = RuleEngine.GaugeValuesFor(job);
        if (values.Count == 0)
        {
            ImGui.TextDisabled(Lang.With($"Nothing found for {job}."));
            return;
        }

        // A value from another job (or none yet): start on this job's first value.
        if (!values.Exists(v => v.Field == c.GaugeField))
        {
            c.GaugeField = values[0].Field;
            changed = true;
        }

        ImGui.SetNextItemWidth(260 * scale);
        using (var combo = ImRaii.Combo(Lang.Label("Which one"), RuleEngine.GaugeLabel(job, c.GaugeField)))
        {
            if (combo.Success)
            {
                foreach (var v in values)
                {
                    if (ImGui.Selectable(v.Label, v.Field == c.GaugeField))
                    {
                        c.GaugeField = v.Field;
                        changed = true;
                    }
                }
            }
        }
    }

    private static void DrawGaugeEditor(RuleCondition c, string job, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var values = RuleEngine.GaugeValuesFor(job);
        DrawGaugePick(c, job, ref changed);

        CompareField("###gaugeCompare", c.GaugeCompare, v => { c.GaugeCompare = v; }, ref changed);
        ImGui.SameLine();
        var amount = c.GaugeAmount;
        ImGui.SetNextItemWidth(90 * scale);
        if (ImGui.InputFloat(Lang.Label("Amount"), ref amount, 0, 0, "%.1f"))
        {
            c.GaugeAmount = amount;
            changed = true;
        }

        // Named states (like a Bard song): list what each number means.
        var picked = values.Find(v => v.Field == c.GaugeField);
        if (picked != null && picked.ValueType.IsEnum)
        {
            var names = Enum.GetValues(picked.ValueType).Cast<object>()
                .Select(e => $"{Convert.ChangeType(e, Enum.GetUnderlyingType(picked.ValueType))} = {e}");
            ImGui.TextDisabled(Lang.Of("Possible values: ") + string.Join(", ", names));
        }
    }

    // A small "<  <=  =  >=  >" dropdown.
    private static void CompareField(string id, Compare value, Action<Compare> set, ref bool changed)
    {
        var index = (int)value;
        ImGui.SetNextItemWidth(60 * ImGuiHelpers.GlobalScale);
        if (ImGui.Combo(id, ref index, "<\0<=\0=\0>=\0>\0"))
        {
            set((Compare)index);
            changed = true;
        }
    }

    // Under the name/ID fields: says when the name is unknown or shared by several entries (then pick one).
    // Returns an ID when one gets picked.
    private static uint? DrawIdHint(string name, uint id, HashSet<uint> idsForName, string what)
    {
        if (id > 0 || name == "")
            return null;

        if (idsForName.Count == 0)
        {
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f), Lang.With($"There are no {Lang.Of(what)} with this name. Check the spelling, or type the ID."));
            return null;
        }

        if (idsForName.Count == 1)
        {
            return idsForName.First(); // name typed before IDs existed: fill the ID in
        }

        ImGui.TextDisabled(Lang.With($"{idsForName.Count} {Lang.Of(what)} share this name ({(what == "actions" ? Lang.Of("only the first is used") : Lang.Of("all are checked"))}). Pick one:"));
        foreach (var candidate in idsForName.OrderBy(i => i).Take(8))
        {
            ImGui.SameLine();
            if (ImGui.SmallButton(candidate.ToString()))
                return candidate;
        }

        return null;
    }

    private static string ConditionSummary(RuleCondition c, string job)
    {
        switch (c.Type)
        {
            case ConditionType.Aura:
                var status = c.StatusName != "" ? c.StatusName : c.StatusId > 0 ? $"{Lang.Of("status")} {c.StatusId}" : Lang.Of("(which one?)");
                var on = c.AuraOn == AuraOwner.Player ? Lang.Of("me") : Lang.Of("target");
                if (c.AuraState == AuraState.Missing)
                    return Lang.With($"{status} is missing on {on}");
                if (!c.CheckAuraTime)
                    return Lang.With($"{status} on {on}");
                return Lang.With($"{status} on {on} {RuleEngine.Symbol(c.AuraTimeCompare)} {c.AuraSeconds:0.#}s") +
                       (c.MissingCountsAsTrue ? Lang.Of(" (or missing)") : "");

            case ConditionType.Cooldown:
                var action = c.ActionName != "" ? c.ActionName : c.ActionId > 0 ? $"{Lang.Of("action")} {c.ActionId}" : Lang.Of("(which action?)");
                var text = Lang.With($"Cooldown: {action} {(c.CooldownState == CooldownState.OffCooldown ? Lang.Of("ready") : Lang.Of("on cooldown"))}");
                if (c.CheckRemaining)
                    text += Lang.With($", time left {RuleEngine.Symbol(c.RemainingCompare)} {c.RemainingSeconds:0.#}s");
                if (c.CheckCharges)
                    text += Lang.With($", charges {RuleEngine.Symbol(c.ChargesCompare)} {c.Charges:0.##}");
                return text;

            case ConditionType.Gauge:
                return $"{RuleEngine.GaugeLabel(job, c.GaugeField)} {RuleEngine.Symbol(c.GaugeCompare)} {c.GaugeAmount:0.#}";

            case ConditionType.Combat:
                return c.CombatState == CombatState.InCombat ? Lang.Of("In combat") : Lang.Of("Not in combat");

            case ConditionType.Enemies:
                return Lang.With($"Enemies: {RuleEngine.Symbol(c.EnemyCompare)} {c.EnemyCount} within {c.EnemyRange:0.#} yalms of {(c.EnemiesAround == AuraOwner.Player ? Lang.Of("me") : Lang.Of("target"))}{(c.OnlyFighting ? Lang.Of(", in combat") : "")}");

            case ConditionType.Health:
                return $"{(c.AuraOn == AuraOwner.Player ? Lang.Of("My HP") : Lang.Of("HP of the target"))} {RuleEngine.Symbol(c.HealthCompare)} {c.HealthPercent:0.#}%";

            case ConditionType.Group:
                return c.Conditions.Count == 0
                    ? Lang.Of("Group (empty)")
                    : Lang.Of("Group: ") + string.Join("", c.Conditions.Select((inner, i) => (i == 0 ? "" : inner.Join == ConditionJoin.Or ? Lang.Of(" OR ") : Lang.Of(" AND ")) + ConditionSummary(inner, job)));
        }

        return c.Type.ToString();
    }
}
