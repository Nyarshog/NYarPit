using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Hotbars > Ants & Glows > one tab per job: the rules list.
public partial class MainWindow
{
    private void DrawJobTab(string job, string currentJob)
    {
        var config = plugin.Configuration;

        ImGui.Spacing();
        if (job != currentJob)
            ImGui.TextDisabled("You are not on this job. These rules only run while you are.");

        var forceTest = plugin.HotbarGlow.ForceGlowTest;
        if (ImGui.Checkbox("Test: make every rule glow (for checking slots)", ref forceTest))
            plugin.HotbarGlow.ForceGlowTest = forceTest;

        ImGui.Separator();

        var removeIndex = -1;
        for (var i = 0; i < config.Rules.Count; i++)
        {
            var rule = config.Rules[i];
            if (rule.Job != job)
                continue;

            using var id = ImRaii.PushId(i);
            if (DrawRule(rule, currentJob))
                removeIndex = i;
        }

        if (removeIndex >= 0)
        {
            config.Rules.RemoveAt(removeIndex);
            config.Save();
        }

        ImGui.Spacing();
        if (ImGui.Button("Add rule"))
        {
            config.Rules.Add(new GlowRule { Job = job, OldConditionMoved = true, Conditions = { RuleCondition.New() } });
            config.Save();
        }
    }

    // Returns true if the user asked to delete this rule.
    private bool DrawRule(GlowRule rule, string currentJob)
    {
        // Delete button left of the rule header. Needs Ctrl held, so a missed click on the header cannot delete a rule.
        var delete = false;
        var ctrl = ImGui.GetIO().KeyCtrl;
        using (ImRaii.Disabled(!ctrl))
        {
            if (ImGui.Button("Delete###deleteRule"))
                delete = true;
        }
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Hold Ctrl and click to delete this rule.");
        ImGui.SameLine();

        if (!ImGui.CollapsingHeader($"{rule.Name}###header"))
            return delete;

        // Everything of this rule is indented, so it reads as "inside" the rule.
        var indent = 20f * ImGuiHelpers.GlobalScale;
        ImGui.Indent(indent);

        var config = plugin.Configuration;
        var changed = false;

        var enabled = rule.Enabled;
        if (ImGui.Checkbox("Enabled", ref enabled))
        {
            rule.Enabled = enabled;
            changed = true;
        }

        var name = rule.Name;
        if (ImGui.InputText("Name", ref name, 64))
        {
            rule.Name = name;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.Text(rule.Conditions.Count > 1 ? "Conditions (AND is checked before OR: \"A and B or C\" = (A and B) or C):" : "Condition:");

        var removeCondition = -1;
        for (var c = 0; c < rule.Conditions.Count; c++)
        {
            using var conditionId = ImRaii.PushId($"condition{c}");
            if (DrawCondition(rule.Conditions[c], c, rule.Job, rule.Enabled && currentJob == rule.Job, ref changed))
                removeCondition = c;
        }

        if (removeCondition >= 0)
        {
            rule.Conditions.RemoveAt(removeCondition);
            changed = true;
        }

        if (ImGui.Button("Add condition"))
        {
            rule.Conditions.Add(RuleCondition.New());
            changed = true;
        }

        ImGui.Spacing();

        if (ImGui.CollapsingHeader("Glow settings###glowSettings"))
        {
        ImGui.Indent(indent);

        const string overlayLabel = "Overlay (my own glow)";
        const string nativeLabel = "Game highlight (marching ants)";

        using (var modeCombo = ImRaii.Combo("Glow mode", rule.Mode == GlowMode.Overlay ? overlayLabel : nativeLabel))
        {
            if (modeCombo.Success)
            {
                if (ImGui.Selectable(overlayLabel, rule.Mode == GlowMode.Overlay))
                {
                    rule.Mode = GlowMode.Overlay;
                    changed = true;
                }

                if (ImGui.Selectable(nativeLabel, rule.Mode == GlowMode.GameHighlight))
                {
                    rule.Mode = GlowMode.GameHighlight;
                    changed = true;
                }
            }
        }

        if (rule.Mode == GlowMode.GameHighlight)
        {
            var highlightName = rule.HighlightActionName;
            if (ImGui.InputText("Actions (Comma separated)", ref highlightName, 256))

            {
                rule.HighlightActionName = highlightName;
                changed = true;
            }
            var replace = rule.ReplaceGameHighlight;
            if (ImGui.Checkbox("Replace the game's own ants for this action", ref replace))
            {
                rule.ReplaceGameHighlight = replace;
                changed = true;
            }
            var currentPreset = config.Presets.Find(p => p.Id == rule.PresetId);
            using (var presetCombo = ImRaii.Combo("Appearance preset", currentPreset?.Name ?? "None (game default)"))
            {
                if (presetCombo.Success)
                {
                    if (ImGui.Selectable("None (game default)", currentPreset == null))
                    {
                        rule.PresetId = "";
                        changed = true;
                    }

                    foreach (var preset in config.Presets)
                    {
                        if (ImGui.Selectable($"{preset.Name}##{preset.Id}", preset.Id == rule.PresetId))
                        {
                            rule.PresetId = preset.Id;
                            changed = true;
                        }
                    }
                }
            }

            var priority = rule.Priority;
            ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
            if (ImGui.InputInt("Priority (if two rules share a slot)", ref priority))
            {
                rule.Priority = priority;
                changed = true;
            }

            var autoFind = rule.AutoFindSlot;
            if (ImGui.Checkbox("Find the slot automatically (ignores Hotbar and Slot node ID below)", ref autoFind))
            {
                rule.AutoFindSlot = autoFind;
                changed = true;
            }

            if (rule.PresetId != "" && !rule.AutoFindSlot && rule.SlotNodeId <= 0)
                ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f), "Set the Slot node ID below: the tint needs it.");
        }
        ImGui.Spacing();
        // Greyed out when the slot is found automatically (only Game highlight mode finds slots).
        var autoSlot = rule.Mode == GlowMode.GameHighlight && rule.AutoFindSlot;
        ImGui.Text(autoSlot ? "Where to glow: (found automatically)" : "Where to glow:");
        using (ImRaii.Disabled(autoSlot))
        {

        var hotbar = rule.Hotbar;
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("Hotbar (1-10)", ref hotbar))
        {
            rule.Hotbar = Math.Clamp(hotbar, 1, 10);
            changed = true;
        }

        var nodeId = rule.SlotNodeId;
        ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt("Slot node ID", ref nodeId))
        {
            rule.SlotNodeId = Math.Max(0, nodeId);
            changed = true;
        }

        var showing = plugin.HotbarGlow.CalibrationHotbar == rule.Hotbar;
        if (ImGui.Button(showing ? "Hide node IDs" : "Show node IDs on this hotbar"))
            plugin.HotbarGlow.CalibrationHotbar = showing ? 0 : rule.Hotbar;
        }

        ImGui.Unindent(indent);
        ImGui.Spacing();
        }

        if (rule.Enabled && currentJob == rule.Job)
        {
            var result = plugin.RuleEngine.Evaluate(rule);
            var color = result.ShouldGlow ? new Vector4(0.4f, 1f, 0.4f, 1f) : new Vector4(0.7f, 0.7f, 0.7f, 1f);
            ImGui.TextColored(color, result.ShouldGlow ? "GLOW" : "No glow");
            ImGui.SameLine();
            ImGui.TextWrapped(result.Explanation);
        }

        if (changed)
            config.Save();

        ImGui.Spacing();
        ImGui.Unindent(indent);
        return delete;
    }

    // One condition, in its own foldable header. Returns true if the user asked to remove it.
    private bool DrawCondition(RuleCondition condition, int index, string job, bool showLive, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;

        // From the 2nd condition on: how it joins the one before (AND / OR).
        if (index > 0)
        {
            var join = (int)condition.Join;
            ImGui.SetNextItemWidth(80 * scale);
            if (ImGui.Combo("###join", ref join, "AND\0OR\0"))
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
            live = result.Value.ShouldGlow ? "  [true]" : "  [false]";
        }

        if (!ImGui.CollapsingHeader($"{index + 1}. {ConditionSummary(condition, job)}{live}###header", ImGuiTreeNodeFlags.DefaultOpen))
            return false;

        var indent = 20f * scale;
        ImGui.Indent(indent);
        var remove = false;

        var type = (int)condition.Type;
        ImGui.SetNextItemWidth(160 * scale);
        if (ImGui.Combo("Type", ref type, "Aura (buff / debuff)\0Cooldown\0Resource (gauge, MP)\0"))
        {
            condition.Type = (ConditionType)type;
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
        }

        if (result != null)
        {
            var color = result.Value.ShouldGlow ? new Vector4(0.4f, 1f, 0.4f, 1f) : new Vector4(0.7f, 0.7f, 0.7f, 1f);
            ImGui.TextColored(color, result.Value.ShouldGlow ? "True:" : "False:");
            ImGui.SameLine();
            ImGui.TextWrapped(result.Value.Explanation);
        }

        if (ImGui.Button("Remove condition"))
            remove = true;

        ImGui.Unindent(indent);
        ImGui.Spacing();
        return remove;
    }

    private void DrawAuraEditor(RuleCondition c, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;

        // Name and ID: typing one fills the other.
        var name = c.StatusName;
        ImGui.SetNextItemWidth(200 * scale);
        if (ImGui.InputText("Status name", ref name, 64))
        {
            c.StatusName = name;
            var ids = plugin.RuleEngine.GetStatusIds(name);
            c.StatusId = ids.Count == 1 ? ids.First() : 0;
            changed = true;
        }
        ImGui.SameLine();
        var id = (int)c.StatusId;
        ImGui.SetNextItemWidth(100 * scale);
        if (ImGui.InputInt("Status ID", ref id, 0))
        {
            c.StatusId = (uint)Math.Max(0, id);
            if (c.StatusId > 0)
                c.StatusName = RuleEngine.StatusNameOf(c.StatusId);
            changed = true;
        }
        if (DrawIdHint(c.StatusName, c.StatusId, plugin.RuleEngine.GetStatusIds(c.StatusName), "statuses") is { } statusPick)
        {
            c.StatusId = statusPick;
            changed = true;
        }

        var on = (int)c.AuraOn;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.Combo("On", ref on, "Target\0Player (me)\0"))
        {
            c.AuraOn = (AuraOwner)on;
            changed = true;
        }
        if (c.AuraOn == AuraOwner.Target)
        {
            ImGui.SameLine();
            var kind = (int)c.TargetKind;
            ImGui.SetNextItemWidth(100 * scale);
            if (ImGui.Combo("Target kind", ref kind, "Hostile\0Friendly\0Any\0"))
            {
                c.TargetKind = (TargetKind)kind;
                changed = true;
            }
        }

        var mine = c.OnlyMine;
        if (ImGui.Checkbox("Only if I applied it", ref mine))
        {
            c.OnlyMine = mine;
            changed = true;
        }

        var state = (int)c.AuraState;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.Combo("State", ref state, "Present\0Missing\0"))
        {
            c.AuraState = (AuraState)state;
            changed = true;
        }

        if (c.AuraState == AuraState.Present)
        {
            var check = c.CheckAuraTime;
            if (ImGui.Checkbox("Check time left", ref check))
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
                if (ImGui.InputFloat("seconds###auraSeconds", ref seconds, 0, 0, "%.1f"))
                {
                    c.AuraSeconds = Math.Max(0f, seconds);
                    changed = true;
                }

                var missing = c.MissingCountsAsTrue;
                if (ImGui.Checkbox("Also true when the aura is missing", ref missing))
                {
                    c.MissingCountsAsTrue = missing;
                    changed = true;
                }
            }
        }
    }

    private void DrawCooldownEditor(RuleCondition c, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;

        var name = c.ActionName;
        ImGui.SetNextItemWidth(200 * scale);
        if (ImGui.InputText("Action name", ref name, 64))
        {
            c.ActionName = name;
            var ids = plugin.RuleEngine.GetActionIds(name);
            c.ActionId = ids.Count == 1 ? ids.First() : 0;
            changed = true;
        }
        ImGui.SameLine();
        var id = (int)c.ActionId;
        ImGui.SetNextItemWidth(100 * scale);
        if (ImGui.InputInt("Action ID", ref id, 0))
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
        if (ImGui.Checkbox("Follow the action when it changes form (e.g. Blood Stalk -> Unveiled Gibbet)", ref follow))
        {
            c.FollowActionChanges = follow;
            changed = true;
        }

        var state = (int)c.CooldownState;
        ImGui.SetNextItemWidth(120 * scale);
        if (ImGui.Combo("State", ref state, "Off cooldown\0On cooldown\0"))
        {
            c.CooldownState = (CooldownState)state;
            changed = true;
        }

        var checkTime = c.CheckRemaining;
        if (ImGui.Checkbox("Check time left###checkRemaining", ref checkTime))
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
            if (ImGui.InputFloat("seconds (until the next charge)###remainingSeconds", ref seconds, 0, 0, "%.1f"))
            {
                c.RemainingSeconds = Math.Max(0f, seconds);
                changed = true;
            }
        }

        var checkCharges = c.CheckCharges;
        if (ImGui.Checkbox("Check charges###checkCharges", ref checkCharges))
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
            if (ImGui.InputFloat("charges (0.5 = half a charge)###charges", ref charges, 0, 0, "%.2f"))
            {
                c.Charges = Math.Max(0f, charges);
                changed = true;
            }
        }
    }
    private static void DrawGaugeEditor(RuleCondition c, string job, ref bool changed)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var values = RuleEngine.GaugeValuesFor(job);
        if (values.Count == 0)
        {
            ImGui.TextDisabled($"No resources found for {job}.");
            return;
        }

        // A value from another job (or none yet): start on this job's first value.
        if (!values.Exists(v => v.Field == c.GaugeField))
        {
            c.GaugeField = values[0].Field;
            changed = true;
        }

        ImGui.SetNextItemWidth(260 * scale);
        using (var combo = ImRaii.Combo("Resource", RuleEngine.GaugeLabel(job, c.GaugeField)))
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

        CompareField("###gaugeCompare", c.GaugeCompare, v => { c.GaugeCompare = v; }, ref changed);
        ImGui.SameLine();
        var amount = c.GaugeAmount;
        ImGui.SetNextItemWidth(90 * scale);
        if (ImGui.InputFloat("Amount", ref amount, 0, 0, "%.1f"))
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
            ImGui.TextDisabled("Values: " + string.Join(", ", names));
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
            ImGui.TextColored(new Vector4(1f, 0.6f, 0.15f, 1f), $"No {what} with this name (check the spelling, or type the ID).");
            return null;
        }

        if (idsForName.Count == 1)
        {
            return idsForName.First(); // name typed before IDs existed: fill the ID in
        }

        ImGui.TextDisabled($"{idsForName.Count} {what} share this name (all are checked). Pick one:");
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
        var join = "";
        switch (c.Type)
        {
            case ConditionType.Aura:
                var status = c.StatusName != "" ? c.StatusName : c.StatusId > 0 ? $"status {c.StatusId}" : "(status?)";
                var on = c.AuraOn == AuraOwner.Player ? "me" : "target";
                if (c.AuraState == AuraState.Missing)
                    return join + $"Aura: {status} missing on {on}";
                if (!c.CheckAuraTime)
                    return join + $"Aura: {status} on {on}";
                return join + $"Aura: {status} on {on} {RuleEngine.Symbol(c.AuraTimeCompare)} {c.AuraSeconds:0.#}s" +
                       (c.MissingCountsAsTrue ? " (or missing)" : "");

            case ConditionType.Cooldown:
                var action = c.ActionName != "" ? c.ActionName : c.ActionId > 0 ? $"action {c.ActionId}" : "(action?)";
                var text = $"Cooldown: {action} {(c.CooldownState == CooldownState.OffCooldown ? "off cooldown" : "on cooldown")}";
                if (c.CheckRemaining)
                    text += $", time left {RuleEngine.Symbol(c.RemainingCompare)} {c.RemainingSeconds:0.#}s";
                if (c.CheckCharges)
                    text += $", charges {RuleEngine.Symbol(c.ChargesCompare)} {c.Charges:0.##}";
                return join + text;

            case ConditionType.Gauge:
                return join + $"Resource: {RuleEngine.GaugeLabel(job, c.GaugeField)} {RuleEngine.Symbol(c.GaugeCompare)} {c.GaugeAmount:0.#}";
        }

        return c.Type.ToString();
    }
}
