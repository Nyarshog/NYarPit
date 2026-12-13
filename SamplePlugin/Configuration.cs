using Dalamud.Configuration;
using System;
using System.Collections.Generic;

namespace SamplePlugin;

public enum ConditionType
{
    TargetStatusMissingOrExpiring,
    ActionOffCooldown,
    ReaperSoulAtLeast,
}
public enum GlowMode
{
    Overlay,
    GameHighlight,
}

[Serializable]
public class GlowRule
{
    public string Name { get; set; } = "New rule";
    public bool Enabled { get; set; } = true;
    public string Job { get; set; } = "RPR";
    public ConditionType Condition { get; set; } = ConditionType.ActionOffCooldown;
    public string StatusName { get; set; } = "";
    public string ActionName { get; set; } = "";
    public float Threshold { get; set; } = 30f;
    public int Hotbar { get; set; } = 1;
    public int SlotNodeId { get; set; } = 0;
    public GlowMode Mode { get; set; } = GlowMode.Overlay;
    public string HighlightActionName { get; set; } = "";
    public bool ReplaceGameHighlight { get; set; } = false;
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;

    public bool IsConfigWindowMovable { get; set; } = true;
    public bool SomePropertyToBeSavedAndWithADefault { get; set; } = true;

    // Old settings from the first version. Only used once, to build the starting rules.
    public bool ReaperShadowOfDeathEnabled { get; set; } = true;
    public float ReaperRefreshThreshold { get; set; } = 30f;
    public string ReaperGlowAddonName { get; set; } = "_ActionBar";
    public int ReaperGlowSlotNodeId { get; set; } = 0;

    public List<GlowRule> Rules { get; set; } = new();

    public void EnsureDefaults()
    {
        if (Rules.Count > 0)
            return;

        Rules.Add(new GlowRule
        {
            Name = "Shadow of Death",
            Enabled = ReaperShadowOfDeathEnabled,
            Condition = ConditionType.TargetStatusMissingOrExpiring,
            StatusName = "Death's Design",
            Threshold = ReaperRefreshThreshold,
            Hotbar = 1,
            SlotNodeId = ReaperGlowSlotNodeId,
        });

        Rules.Add(new GlowRule
        {
            Name = "Gluttony",
            Condition = ConditionType.ActionOffCooldown,
            ActionName = "Gluttony",
        });

        Rules.Add(new GlowRule
        {
            Name = "Blood Stalk",
            Condition = ConditionType.ReaperSoulAtLeast,
            Threshold = 90f,
        });

        Save();
    }

    // The below exists just to make saving less cumbersome
    public void Save()
    {
        Plugin.PluginInterface.SavePluginConfig(this);
    }
}
