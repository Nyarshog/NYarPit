using System;
using System.Collections.Generic;
using System.Numerics;

namespace NYarPit;

// Saved in the settings file: never reorder, only add at the end.
public enum BarAnchor { Top = 0, Middle = 1, Bottom = 2 }
public enum BarTextPlace { Left = 0, Center = 1, Right = 2 }

// Hotbar Rules > Bars and Hotbar Rules > Texts: a progress bar, or only its number, on the hotbar buttons of some actions.
[Serializable]
public class BarRule : IHotbarRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string GroupId { get; set; } = "";
    public int Order { get; set; } = 0;
    public string Name { get; set; } = "New bar";
    public bool Enabled { get; set; } = true;
    public string Job { get; set; } = "";
    // The buttons it shows on: action names, comma separated. Also matches the action a button currently looks like.
    public string Actions { get; set; } = "";
    // What the bar follows. Only the "which aura / cooldown / resource" fields are used, not its comparisons.
    public RuleCondition Source { get; set; } = new() { Type = ConditionType.Aura, AuraOn = AuraOwner.Player, Upgraded = true };
    // Bars only.
    // The value of a full bar (seconds or amount). 0 = automatic.
    public float Full { get; set; } = 0f;
    // Resources only: keep the empty bar at 0.
    public bool ShowEmpty { get; set; } = false;
    // Extra conditions to show it, like the glow rules. None = whenever there is something to show.
    public List<RuleCondition> Conditions { get; set; } = new();
    public string PresetId { get; set; } = "";
}

// The look of bars. Sizes in the hotbar's own units (an icon is 40x40).
[Serializable]
public class BarPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "New bar style";
    public int Width { get; set; } = 40;
    public int Height { get; set; } = 10;
    public int Padding { get; set; } = 1;
    public BarAnchor Anchor { get; set; } = BarAnchor.Top;
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public Vector4 BackColor { get; set; } = DefaultColors.Back;
    public Vector4 FillColor { get; set; } = new(0xE9 / 255f, 0x72 / 255f, 0x72 / 255f, 1f);
    public bool FromRight { get; set; } = false;
    // Off: empties as the time runs out. On: fills up instead.
    public bool FillUp { get; set; } = false;
    // Content and shortening are not used here.
    public NameplateText Text { get; set; } = new() { Size = 10, Font = NameplateFont.Overpass, Inset = 3 };
    public BarTextPlace TextPlace { get; set; } = BarTextPlace.Center;
    public int TextX { get; set; } = 0;
    public int TextY { get; set; } = 0;
    // Times under 10 seconds as "3.4".
    public bool Tenths { get; set; } = true;
}

// The look of texts (Hotbar Rules > Texts).
[Serializable]
public class TextPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "New number style";
    public BarAnchor Anchor { get; set; } = BarAnchor.Middle;
    public BarTextPlace Place { get; set; } = BarTextPlace.Center;
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public int Size { get; set; } = 16;
    public NameplateFont Font { get; set; } = NameplateFont.Overpass;
    public bool Bold { get; set; } = false;
    public Vector4 Color { get; set; } = new(1f, 1f, 1f, 1f);
    public Vector4 OutlineColor { get; set; } = new(0f, 0f, 0f, 1f);
    // The color of the job you are on, or its role, instead of Color.
    public bool UseJobColor { get; set; } = true;
    public JobColorMode JobColorMode { get; set; } = JobColorMode.Job;
    public bool Tenths { get; set; } = true;
}
