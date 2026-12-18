using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// Pieces of one window that we put elsewhere, by node number, and where the game has them.
internal sealed unsafe class MovedPieces
{
    private readonly Dictionary<uint, (MapWindow.Spot Game, MapWindow.Spot Ours)> moved = [];

    // The window is gone.
    public void Clear() => moved.Clear();

    // Whatever is not as we left it comes from the game.
    public MapWindow.Spot GameOf(AtkResNode* node, uint id)
    {
        var now = MapWindow.Of(node);
        return !moved.TryGetValue(id, out var known) ? now
            : new MapWindow.Spot(now.X == known.Ours.X ? known.Game.X : now.X, now.Y == known.Ours.Y ? known.Game.Y : now.Y, now.Scale == known.Ours.Scale ? known.Game.Scale : now.Scale);
    }

    public void Move(AtkResNode* node, uint id, MapWindow.Spot ours)
    {
        moved[id] = (GameOf(node, id), ours);
        if (MapWindow.Of(node) != ours)
            MapWindow.Put(node, ours);
    }

    public void Back(AtkUnitBase* addon, uint id)
    {
        if (!moved.Remove(id, out var known))
            return;
        var node = addon == null ? null : NodeLab.FindNode(&addon->UldManager, id);
        if (node != null && MapWindow.Of(node) == known.Ours)
            MapWindow.Put(node, known.Game);
    }
}
