using Dalamud.Configuration;
using System;

namespace SamplePlugin;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;

    public bool IsConfigWindowMovable { get; set; } = true;
    public bool SomePropertyToBeSavedAndWithADefault { get; set; } = true;
    public bool ReaperShadowOfDeathEnabled { get; set; } = true;
    public float ReaperRefreshThreshold { get; set; } = 30f;
    public string ReaperGlowAddonName { get; set; } = "_ActionBar";
    public int ReaperGlowSlotNodeId { get; set; } = 0;

    // The below exists just to make saving less cumbersome
    public void Save()
    {
        Plugin.PluginInterface.SavePluginConfig(this);
    }
}
