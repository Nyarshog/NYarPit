using System;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Where one of the game's windows stands while its reskin is on, instead of Edit HUD's place.
// X and Y: the top left corner of our boxes, from the middle of the screen, in pixels.
[Serializable]
public class SkinPlace
{
    public bool Filled { get; set; } = false; // false: starts from the game's place and size
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public int Scale { get; set; } = 100; // percent

    public float Size() => Math.Clamp(Scale, 30, 400) / 100f;
}

// Moves one of the game's windows, for the reskins that can be moved in Edit HUD.
//
// Like the minimap: only X, Y and scale of the window's top piece are written, right before the game works out where everything
// is on screen, so the mouse follows. The window's own values, which Edit HUD changes and saves, are never touched. So Edit HUD
// cannot change our place, and ours never gets into the game's HUD layout. Put back with PutBack.
public sealed unsafe class WindowPlacer
{
    // Edit HUD is open. It may save where a window is on screen then (seen with the XP bar, 2026-12-17), so nothing of the game
    // should be far away or moved without need at that time.
    public static bool EditingHud
    {
        get
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("_HudLayoutWindow").Address;
            return addon != null && addon->IsVisible;
        }
    }

    private readonly record struct Values(float X, float Y, float ScaleX, float ScaleY);

    private (nint Node, Values Game, Values Ours)? moved;

    public bool Moved => moved != null;

    // In PreUpdate of the window. corner: of our boxes, in the window's own units. True: the place was just filled in, to be saved.
    // ownSize false: as large as the game has it.
    public bool Apply(AtkUnitBase* addon, SkinPlace place, Vector2 corner, bool ownSize = true)
    {
        var root = addon == null ? null : addon->RootNode;
        if (root == null)
            return false;
        var middle = HotbarLayout.ScreenMiddle();
        var filled = false;
        if (!place.Filled)
        {
            if (moved != null)
            {
                PutBack(addon); // the game's place is on screen from the next time on
                return false;
            }
            if (!addon->IsVisible || !addon->IsReady || !(root->Transform.M11 > 0.1f))
                return false; // as soon as the window shows
            var from = new Vector2(root->ScreenX, root->ScreenY) + corner * root->Transform.M11 - middle;
            place.X = (int)MathF.Round(from.X);
            place.Y = (int)MathF.Round(from.Y);
            place.Scale = Math.Clamp((int)MathF.Round(root->Transform.M11 * 100f), 30, 400);
            place.Filled = filled = true;
        }
        var now = Of(root);
        var game = GameOf(root, now);
        var scale = ownSize ? place.Size() : game.ScaleX;
        var top = middle + new Vector2(place.X, place.Y) - corner * scale;
        // The game scales a piece around its origin.
        var ours = new Values(top.X - root->OriginX * (1f - scale), top.Y - root->OriginY * (1f - scale), scale, scale);
        if (now != ours)
            Put(root, ours);
        moved = ((nint)root, game, Of(root));
        return filled;
    }

    public void PutBack(AtkUnitBase* addon)
    {
        var root = addon == null ? null : addon->RootNode;
        if (root != null && moved is { } known && known.Node == (nint)root)
            Put(root, GameOf(root, Of(root)));
        moved = null;
    }

    // The window is being taken apart.
    public void Forget() => moved = null;

    // Values that are not ours any more were written by the game.
    private Values GameOf(AtkResNode* node, Values now)
        => moved is { } known && known.Node == (nint)node
            ? new Values(now.X != known.Ours.X ? now.X : known.Game.X, now.Y != known.Ours.Y ? now.Y : known.Game.Y,
                now.ScaleX != known.Ours.ScaleX ? now.ScaleX : known.Game.ScaleX, now.ScaleY != known.Ours.ScaleY ? now.ScaleY : known.Game.ScaleY)
            : now;

    private static Values Of(AtkResNode* node) => new(node->X, node->Y, node->ScaleX, node->ScaleY);

    private static void Put(AtkResNode* node, Values values)
    {
        node->SetPositionFloat(values.X, values.Y);
        node->SetScale(values.ScaleX, values.ScaleY);
    }
}
