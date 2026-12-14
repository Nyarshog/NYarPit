using Dalamud.Configuration;
using System;
using System.Collections.Generic;
using System.Numerics;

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
    public string PresetId { get; set; } = "";
    public int Priority { get; set; } = 0;
    public bool AutoFindSlot { get; set; } = true;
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
    public List<AppearancePreset> Presets { get; set; } = new();

    public void EnsureDefaults()
    {
        if (Presets.Count == 0)
        {
            Presets.Add(new AppearancePreset { Name = "Ready (soft green)", Color = new Vector4(0.35f, 1f, 0.5f, 1f), Intensity = 0.55f });
            Presets.Add(new AppearancePreset { Name = "Cap warning (strong yellow)", Color = new Vector4(1f, 0.85f, 0.1f, 1f), Intensity = 1f });
            Save();
        }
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
[Serializable]
public class AppearancePreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "New preset";
    public Vector4 Color { get; set; } = new Vector4(1f, 0.85f, 0.1f, 1f);
    public float Intensity { get; set; } = 1f;

    // "Game ants" recolors the game's ants. "My image" shows our own image piece instead (ants turned off while it shows).
    public GlowImageMode ImageMode { get; set; } = GlowImageMode.GameAnts;

    // For "My image": a full path to a PNG/JPG on disk, or a game path (then U/V/TexWidth/TexHeight pick the picture).
    public string ImagePath { get; set; } = "ui/uld/IconA_Frame.tex";
    public int U { get; set; } = 96;
    public int V { get; set; } = 96;
    public int TexWidth { get; set; } = 48;
    public int TexHeight { get; set; } = 48;

    // On-screen size, centered on the 48x48 ants box, then nudged. 44x44 nudge (0,-1) fits a 42x42 frame PNG.
    public int PieceWidth { get; set; } = 44;
    public int PieceHeight { get; set; } = 44;
    public int OffsetX { get; set; } = 0;
    public int OffsetY { get; set; } = -1;
}

public enum GlowImageMode
{
    GameAnts,
    MyImage,
}
