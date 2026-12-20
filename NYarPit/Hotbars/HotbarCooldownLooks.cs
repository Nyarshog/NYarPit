using System;
using System.Numerics;

namespace NYarPit;

// Hotbar Rules > Misc. "Cooldown swipe": our swipe instead of the game's, with a line on its moving side.
[Serializable]
public class CooldownSwipeLook
{
    public bool Enabled { get; set; } = true;
    public Vector4 Color { get; set; } = new(0f, 0f, 0f, 0.8f);
    // Off: covered at first, then cleared. On: the other way round, like the debuffs.
    public bool FillUp { get; set; } = false;
    public bool CounterClockwise { get; set; } = false;
    public bool Edge { get; set; } = true;
    public Vector4 EdgeColor { get; set; } = new(1f, 1f, 1f, 1f);
    public int EdgeWidth { get; set; } = 2;
}

// Hotbar Rules > Misc. "Cooldown text" and "Charges text": our text instead of the game's.
[Serializable]
public class SlotTextLook
{
    public bool Enabled { get; set; } = false;
    public BarAnchor Anchor { get; set; } = BarAnchor.Middle;
    public BarTextPlace Place { get; set; } = BarTextPlace.Center;
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public int Size { get; set; } = 18;
    public NameplateFont Font { get; set; } = NameplateFont.Overpass;
    public bool Bold { get; set; } = false;
    public Vector4 Color { get; set; } = new(1f, 1f, 1f, 1f);
    public Vector4 OutlineColor { get; set; } = new(0f, 0f, 0f, 1f);
    // Charges only: the color when none are left (the game shows a red 0).
    public Vector4 EmptyColor { get; set; } = new(1f, 0.3f, 0.3f, 1f);
}
