using System;
using System.Collections.Generic;
using System.Linq;

namespace NYarPit;

// What glows (GlowRule), bars and texts (BarRule) have in common: one list in Hotbar Rules > Rules, in groups.
// They are still saved in three lists (Configuration.Rules, Bars and Texts).
public interface IHotbarRule
{
    string Id { get; set; }
    string Name { get; set; }
    bool Enabled { get; set; }
    string GroupId { get; set; } // "" = not in a group
    string Job { get; set; }     // "" = every job. The job of its group, if that has one, goes first
    int Order { get; set; }      // place in the list, over the three kinds together
    List<RuleCondition> Conditions { get; set; }
}

public enum HotbarRuleKind { Glow, Bar, Text }

// Hotbar Rules: a group of glows, bars and texts. Only for order: it has no place of its own on the screen.
[Serializable]
public class HotbarRuleGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "New group";
    public bool Enabled { get; set; } = true;
    public bool Folded { get; set; } = false; // in the list of the settings window
    // Job abbreviation; "" = every rule has its own. Otherwise it replaces the job of each rule in it.
    public string Job { get; set; } = "";
}

public static class HotbarRules
{
    // In the order of the list. Rules from before the list have no order yet: glows, bars, texts.
    public static List<IHotbarRule> All(Configuration config)
        => config.Rules.Cast<IHotbarRule>().Concat(config.Bars).Concat(config.Texts).OrderBy(r => r.Order).ToList();

    public static HotbarRuleGroup? GroupOf(IHotbarRule rule, Configuration config)
        => rule.GroupId == "" ? null : config.HotbarGroups.Find(g => g.Id == rule.GroupId);

    public static string JobOf(IHotbarRule rule, HotbarRuleGroup? group) => group is { Job: not "" } ? group.Job : rule.Job;

    public static bool JobFits(IHotbarRule rule, HotbarRuleGroup? group, string job)
        => JobOf(rule, group) is var wanted && (wanted == "" || wanted == job);

    // Switched on, its group too, and for this job.
    public static bool Runs(IHotbarRule rule, Configuration config, string job)
        => rule.Enabled && GroupOf(rule, config) is var group && group is not { Enabled: false } && JobFits(rule, group, job);

    public static HotbarRuleKind KindOf(IHotbarRule rule, Configuration config)
        => rule is GlowRule ? HotbarRuleKind.Glow : rule is BarRule bar && config.Texts.Contains(bar) ? HotbarRuleKind.Text : HotbarRuleKind.Bar;

    public static void Remove(IHotbarRule rule, Configuration config)
    {
        if (rule is GlowRule glow)
            config.Rules.Remove(glow);
        else if (rule is BarRule bar && !config.Bars.Remove(bar))
            config.Texts.Remove(bar);
    }

    // At the end of the list.
    public static void Add(IHotbarRule rule, HotbarRuleKind kind, Configuration config)
    {
        rule.Order = All(config).Select(r => r.Order + 1).DefaultIfEmpty(0).Max();
        Store(rule, kind, config);
    }

    // Right below the original.
    public static IHotbarRule Duplicate(IHotbarRule rule, Configuration config)
    {
        IHotbarRule copy = rule is GlowRule glow ? RuleShare.Clone(glow) : RuleShare.Clone((BarRule)rule);
        copy.Id = Guid.NewGuid().ToString();
        copy.Name += " (copy)";
        Renumber(config, 2);
        copy.Order = rule.Order + 1;
        Store(copy, KindOf(rule, config), config);
        return copy;
    }

    // With copies of all its rules.
    public static HotbarRuleGroup DuplicateGroup(HotbarRuleGroup group, Configuration config)
    {
        var copy = RuleShare.Clone(group);
        copy.Id = Guid.NewGuid().ToString();
        copy.Name += " (copy)";
        config.HotbarGroups.Insert(config.HotbarGroups.IndexOf(group) + 1, copy);
        foreach (var rule in All(config).Where(r => r.GroupId == group.Id))
        {
            IHotbarRule member = rule is GlowRule glow ? RuleShare.Clone(glow) : RuleShare.Clone((BarRule)rule);
            member.Id = Guid.NewGuid().ToString();
            member.GroupId = copy.Id;
            Add(member, KindOf(rule, config), config);
        }
        return copy;
    }

    public static void Swap(IHotbarRule one, IHotbarRule other, Configuration config)
    {
        Renumber(config, 1);
        (one.Order, other.Order) = (other.Order, one.Order);
    }

    private static void Renumber(Configuration config, int step)
    {
        var all = All(config);
        for (var i = 0; i < all.Count; i++)
            all[i].Order = i * step;
    }

    private static void Store(IHotbarRule rule, HotbarRuleKind kind, Configuration config)
    {
        if (rule is GlowRule glow)
            config.Rules.Add(glow);
        else if (rule is BarRule bar)
            (kind == HotbarRuleKind.Text ? config.Texts : config.Bars).Add(bar);
    }
}
