using System;
using System.Globalization;
using System.Numerics;
using Dalamud.Interface.Textures;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// The castbar of one unit frame, made of our own pieces in the frame's holder. Same options as the nameplates' castbar,
// with the shading of the unit frame's bars.
public sealed unsafe class UnitCastbar
{
    public const int Gap = 2; // under the frame

    // Back to front.
    private readonly OwnPiece glow = NewPiece(), back = NewPiece(), fill = NewPiece();
    private readonly OwnText name = NewText(), time = NewText(), total = NewText();
    private (int Width, int Height, int Size) glowDrawn;
    private (int Height, int Percent) shaded;

    public bool AnyGone => glow.Gone || back.Gone || fill.Gone || name.AnyGone || time.AnyGone || total.AnyGone;

    public void Attach(AtkResNode* holder)
    {
        glow.IsVisible = back.IsVisible = fill.IsVisible = false;
        time.KeepsOld = true; // changes ten times a second: better the last one for a moment than nothing
        glow.AttachNode(holder, NodePosition.AsLastChild);
        back.AttachNode(holder, NodePosition.AsLastChild);
        fill.AttachNode(holder, NodePosition.AsLastChild);
        name.AttachNode(holder, NodePosition.AsLastChild);
        time.AttachNode(holder, NodePosition.AsLastChild);
        total.AttachNode(holder, NodePosition.AsLastChild);
    }

    public void Hide()
    {
        if (!glow.Gone) glow.IsVisible = false;
        if (!back.Gone) back.IsVisible = false;
        if (!fill.Gone) fill.IsVisible = false;
        name.Hide();
        time.Hide();
        total.Hide();
    }

    public void DisposeAll()
    {
        name.DisposeAll();
        time.DisposeAll();
        total.DisposeAll();
        if (!fill.Gone) fill.Dispose();
        if (!back.Gone) back.Dispose();
        if (!glow.Gone) glow.Dispose();
    }

    public static Vector2 SizeOf(NameplateCastbar style) => new(Math.Max(4, style.Width), Math.Max(2, style.Height));

    // Top left corner, from the top left corner of the frame (which is at "corner" from the middle of the screen).
    // Attached: centered under the frame, then moved by X/Y.
    public static Vector2 PlaceOf(UnitFrame frame, Vector2 corner)
    {
        var bar = frame.ActiveCastbar;
        var size = SizeOf(bar);
        return frame.CastbarAttached
            ? new Vector2(MathF.Floor((frame.Width - size.X) / 2f) + bar.X, frame.Height + Gap + bar.Y)
            : new Vector2(bar.X - MathF.Floor(size.X / 2f), bar.Y - MathF.Floor(size.Y / 2f)) - corner;
    }

    public void Layout(ShownCast cast, NameplateCastbar style, Vector2 corner, int shadePercent, OwnTexts texts)
    {
        var size = SizeOf(style);
        var pad = Math.Clamp(style.Padding, 0, (int)(MathF.Min(size.X, size.Y) - 1f) / 2);
        var special = cast.Interruptible && style.UseInterruptColors;

        Look(back, corner, size, 1f, special ? style.InterruptBackColor : style.BackColor);
        back.IsVisible = true;
        var inside = new Vector4(corner.X + pad, corner.Y + pad, size.X - 2 * pad, size.Y - 2 * pad);
        shaded = UnitFrames.Fill(fill, inside, Math.Clamp(cast.Current / cast.Total, 0f, 1f), special ? style.InterruptFillColor : style.FillColor, shadePercent, true, shaded);
        LayoutGlow(cast.Interruptible && style.Glow, corner, size, style);

        var label = style.NameText;
        if (label.Show && cast.Name != "")
            texts.Update(name, corner + new Vector2(label.Inset, 0f), new Vector2(MathF.Max(1f, size.X - label.Inset), size.Y), 1f, AlignmentType.Left,
                NameplateBars.ShortName(cast.Name, label.ShortenNames, label.ShortenOver), label.Size, label.Font, label.Bold, label.Color, label.OutlineColor);
        else
            name.Hide();

        // "1.2" and "/ 2.5" apart: only the first one changes, and its numbers are the same for every cast.
        var clock = style.TimeText;
        if (!clock.Show)
        {
            time.Hide();
            total.Hide();
            return;
        }
        var end = size.X - clock.Inset;
        var totalWidth = texts.Update(total, corner, new Vector2(MathF.Max(1f, end), size.Y), 1f, AlignmentType.Right, "/ " + Tenths(cast.Total), clock.Size, clock.Font, clock.Bold, clock.Color, clock.OutlineColor);
        var space = MathF.Round(clock.Size * 0.3f);
        texts.Update(time, corner, new Vector2(MathF.Max(1f, end - totalWidth - space), size.Y), 1f, AlignmentType.Right, Tenths(cast.Current), clock.Size, clock.Font, clock.Bold, clock.Color, clock.OutlineColor);
    }

    private void LayoutGlow(bool show, Vector2 corner, Vector2 bar, NameplateCastbar style)
    {
        if (!show)
        {
            glow.IsVisible = false;
            return;
        }

        var size = Math.Clamp(style.GlowSize, 1, 64);
        var full = bar + new Vector2(2 * size);
        var wanted = ((int)bar.X, (int)bar.Y, size);
        if (glowDrawn != wanted)
        {
            // A fresh texture: the piece takes it over, and frees the one it had.
            glow.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32((int)full.X, (int)full.Y), GlowSheet.Draw((int)bar.X, (int)bar.Y, size), "N'yar'pit glow"));
            glow.TextureSize = full;
            glowDrawn = wanted;
        }
        Look(glow, corner - new Vector2(size), full, 1f, style.GlowColor with { W = style.GlowColor.W * GlowSheet.Pulse(style.GlowPulse) });
        glow.IsVisible = true;
    }

    private static string Tenths(float seconds) => (MathF.Floor(seconds * 10f + 0.001f) / 10f).ToString("0.0", CultureInfo.InvariantCulture);
}
