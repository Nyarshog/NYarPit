using System;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace SamplePlugin;

// Filter and scale of the game's icons on a map: the big map (MapWindow) and the one of the Aethernet window (TownIcons).
//
// What it writes to the game: scale of the icons, and Alpha_2 (what is really drawn) of those that are filtered out, never their
// own alpha: see ShowIcon.
public sealed unsafe class MapIcons
{
    private readonly HashSet<nint> faded = [];
    private readonly Dictionary<nint, (float Game, float Ours)> scaled = [];
    private readonly SortedSet<uint> seenIcons = [];
    private HashSet<uint> hidden = [];
    private uint[]? hiddenFrom;

    public IReadOnlyCollection<uint> SeenIcons => seenIcons;
    public bool Touched => faded.Count > 0 || scaled.Count > 0;

    // The window is gone.
    public void Forget()
    {
        faded.Clear();
        scaled.Clear();
    }

    // iconOf: which icon the game gave the window for this place in the list, 0 = none or unknown. percentOf: its scale, null when
    // all is put back. shown: what else to do with it (place, icon, piece, filtered out). False: there was nothing to do yet.
    public bool Run(Atk2DAreaMap* map, int count, Func<int, uint> iconOf, uint[] filter, Func<uint, int>? percentOf, Action<int, uint, nint, bool>? shown, bool repair)
    {
        if (filter != hiddenFrom)
            (hidden, hiddenFrom) = ([.. filter], filter);
        var markers = map->MarkerMemory;
        var seen = new HashSet<nint>();
        for (var i = 0; markers != null && i < Math.Min(count, map->MarkerMemorySize); i++)
        {
            var node = NodeOf(markers[i].NodeContainer);
            if (node == null)
                continue;
            var icon = iconOf(i);
            if (icon != 0 && node->IsVisible())
                seenIcons.Add(icon);
            var hide = icon != 0 && hidden.Contains(icon);
            seen.Add((nint)node);
            if (repair)
                RepairIcon(node);
            ScaleIcon(node, (byte*)&markers[i], percentOf == null || icon == 0 ? 100 : percentOf(icon));
            if (icon != 0)
                shown?.Invoke(i, icon, (nint)node, hide);
            if (hide)
            {
                faded.Add((nint)node);
                ShowIcon(node, false);
            }
            else if (faded.Remove((nint)node))
                ShowIcon(node, true);
        }
        // No longer there: forget them, never write to an old address.
        faded.IntersectWith(seen);
        foreach (var address in scaled.Keys.Where(a => !seen.Contains(a)).ToList())
            scaled.Remove(address);
        return seen.Count > 0;
    }

    // The game makes the map's icons again for every map, as copies of one of them. An icon that is made invisible by its own
    // alpha can be that one: then all copies are invisible too, until the game is restarted (2026-12-18). Alpha_2 is worked out
    // again by the game from that alpha, so it is safe, but must be written every frame.
    private static void ShowIcon(AtkResNode* node, bool show)
    {
        node->Alpha_2 = show ? node->Color.A : (byte)0;
        var part = NodeLab.ComponentOf(node);
        for (var i = 0; part != null && part->UldManager.NodeList != null && i < part->UldManager.NodeListCount; i++)
            if (part->UldManager.NodeList[i] is var piece && piece != null)
                piece->Alpha_2 = show ? piece->Color.A : (byte)0;
    }

    // Once: what an earlier version left invisible. In AreaMap.uld every piece of these icons has alpha 255, and no animation goes to 0.
    private static void RepairIcon(AtkResNode* node)
    {
        if (node->Color.A == 0)
            node->Color.A = 255;
        var part = NodeLab.ComponentOf(node);
        for (var i = 0; part != null && part->UldManager.NodeList != null && i < part->UldManager.NodeListCount; i++)
            if (part->UldManager.NodeList[i] is var piece && piece != null && piece->Color.A == 0)
                piece->Color.A = 255;
    }

    // The game gives an icon its scale when it puts it in its place, and turns it around its middle: so it stays there.
    // Only icons with one size at every zoom: areas and circles must keep the size of what they mark.
    private void ScaleIcon(AtkResNode* node, byte* marker, int percent)
    {
        // Not in ClientStructs: read from the game's own code that places the icons (2026-12-18).
        const uint circle = 1u << 21, withTheMap = 1u << 25;
        if (*(float*)(marker + 0x8) != 0f || (*(uint*)(marker + 0xC) & (circle | withTheMap)) != 0)
            percent = 100;
        var now = node->ScaleX;
        var game = scaled.TryGetValue((nint)node, out var known) && Math.Abs(now - known.Ours) < 0.001f ? known.Game : now;
        var ours = game * Math.Clamp(percent, 20, 400) / 100f;
        if (Math.Abs(now - ours) > 0.001f)
            node->SetScale(ours, ours);
        if (percent == 100)
            scaled.Remove((nint)node);
        else
            scaled[(nint)node] = (game, ours);
    }

    // Not in ClientStructs: read from the game's own code for the map (2026-12-18).
    internal static AtkResNode* NodeOf(MapMarkerNodeContainer* container)
    {
        var node = container == null ? null : *(AtkResNode**)((byte*)container + 0x70);
        return node != null && (ushort)node->Type >= 1000 ? node : null;
    }
}
