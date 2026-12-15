using System;
using System.Numerics;

namespace SamplePlugin;

// Saved by number: never reorder.
public enum UnitTextContent
{
    Name = 0,
    HpPercentAndShort = 1, // 100% | 184K
    HpPercent = 2,
    HpAmount = 3,          // 184,213
    HpShort = 4,           // 184K
    ManaAmount = 5,
    ManaPercent = 6,
    Level = 7,
}

public enum UnitTextPlace { TopLeft = 0, Top = 1, TopRight = 2, Left = 3, Center = 4, Right = 5, BottomLeft = 6, Bottom = 7, BottomRight = 8 }

// One text on a unit frame, placed inside the health bar.
[Serializable]
public class UnitText
{
    public UnitTextContent Content { get; set; } = UnitTextContent.Name;
    public UnitTextPlace Place { get; set; } = UnitTextPlace.TopLeft;
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public NameplateText Look { get; set; } = new() { Size = 9, Font = NameplateFont.Overpass };
}

// Unit Frames: one frame. The default look is measured on the owner's screenshot (2026-12-15).
[Serializable]
public class UnitFrame
{
    public bool Enabled { get; set; } = true;
    public bool HideGameFrame { get; set; } = true;
    // Left click targets, right click opens the game's menu. Off: clicks go through the frame.
    public bool Clickable { get; set; } = true;
    // The middle of the frame, from the middle of the screen, in pixels.
    public int X { get; set; } = -260;
    public int Y { get; set; } = 240;
    public int Width { get; set; } = 205;  // with the border
    public int Height { get; set; } = 49;
    public int Border { get; set; } = 1;   // also between health and mana
    public Vector4 BorderColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 BackColor { get; set; } = new(0.12f, 0.12f, 0.12f, 1f); // where health or mana is missing
    public int ShadePercent { get; set; } = 100;
    public bool UseJobColor { get; set; } = true;
    public JobColorMode JobColorMode { get; set; } = JobColorMode.Job;
    public Vector4 HealthColor { get; set; } = new(0.35f, 0.75f, 0.35f, 1f);
    public bool ShowMana { get; set; } = true;
    public int ManaHeight { get; set; } = 5;
    public Vector4 ManaColor { get; set; } = new(0f, 0.636f, 0.988f, 1f);
    // An array, not a list: saved entries would be added to a list's default ones.
    public UnitText[] Texts { get; set; } =
    [
        new() { Content = UnitTextContent.Name, Place = UnitTextPlace.TopLeft },
        new() { Content = UnitTextContent.HpPercentAndShort, Place = UnitTextPlace.BottomLeft },
        new() { Content = UnitTextContent.ManaAmount, Place = UnitTextPlace.BottomRight },
    ];
}
