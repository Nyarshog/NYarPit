using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;

namespace SamplePlugin;

// The icons on the map of the Aethernet window: filter, scale, shards in front of the others (MapIcons and MapAetherytes, as on
// the big map). And the crosshair: the game's is its aim for a controller, always in the middle of the map. The game moves the
// map so that the shard picked in the list comes there, but not when the map stops at its edge, or is dragged or zoomed. So with
// a mouse ours stands on that shard itself.
//
// What it writes to the game: what MapIcons does, and Alpha_2 of that crosshair. And a HOOK on the window's own test whether an
// icon is under the mouse (clicks and tooltips), which only changes the answer: a shard in front also gets the click.
public sealed unsafe class TownIcons : IDisposable
{
    private const uint Map = 21, Ring = 17;
    private const int Numbers = 149;               // the window's list of numbers
    private const int Count = 11, First = 15, Step = 9; // in it: how many icons, the picture of the first one, to the next
    private const int PickedX = 4, PickedY = 5;    // and the place the map goes to: the shard picked in the list
    private const int WithController = 0x5A9;      // in the window: the crosshair aims

    private static readonly Vector2 RingMiddle = new(15.75f, 14.75f), RingSize = new(32f); // in its picture

    private delegate byte IsIconAtDelegate(byte* marker, short x, short y, uint kinds);

    private readonly MapIcons icons = new();
    private readonly MapAetherytes aetherytes = new(Map, false);
    private readonly Hook<IsIconAtDelegate>? isIconAt;
    private readonly List<int> inFront = [];
    private readonly HashSet<int> filtered = [];
    private readonly HashSet<string> loggedErrors = [];
    private byte* markers; // of the open window
    private int markerCount, markerSize;
    private OwnPiece? ring;
    private bool ringHidden; // the game's

    public IReadOnlyCollection<uint> SeenIcons => icons.SeenIcons;

    public TownIcons()
    {
        try
        {
            // Not in ClientStructs: read from the game's own code (2026-12-18). Only this window uses it.
            isIconAt = Plugin.GameInterop.HookFromSignature<IsIconAtDelegate>("4C 8B 19 4D 85 DB 74 37 44 8B 51 0C 41 8B C2 C1 E8 15 A8 01 75 21", OnIsIconAt);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "TownIcons: no hook, icons over an aethernet shard get its clicks.");
        }
    }

    public void Dispose()
    {
        isIconAt?.Dispose();
        RemovePieces();
    }

    // After the game placed its icons: before its update, after it and right before drawing.
    public void Run(AddonTeleportTown* addon, TownLook look)
    {
        inFront.Clear();
        filtered.Clear();
        aetherytes.Begin();
        var map = &addon->AreaMap;
        markers = (byte*)map->MarkerMemory;
        markerCount = markers == null ? 0 : map->MarkerMemorySize;
        markerSize = (int)((byte*)(map->MarkerMemory + 1) - (byte*)map->MarkerMemory);
        Go(addon, look.HiddenIcons, icon => look.ShardsInFront && look.ShardOwnScale && aetherytes.Is(icon) ? look.ShardScale : look.IconScale, (i, icon, node, hide) =>
        {
            if (hide)
            {
                filtered.Add(i);
            }
            else if (look.ShardsInFront && aetherytes.Is(icon) && ((AtkResNode*)node)->IsVisible())
            {
                aetherytes.Add((AtkUnitBase*)addon, (AtkResNode*)node, icon);
                inFront.Add(i);
            }
        });
        aetherytes.Place();
        PlaceRing(addon, look.RingOnShard);
        Switch(inFront.Count > 0 || filtered.Count > 0);
    }

    private void Go(AddonTeleportTown* addon, uint[] filter, Func<uint, int>? percentOf, Action<int, uint, nint, bool>? shown)
    {
        var numbers = NumbersOf();
        if (numbers == null)
            return;
        var size = numbers->AtkArrayData.Size;
        // The pieces stay when a town has fewer icons, so all are looked at: those after the last one have none.
        var used = numbers->IntArray[Count];
        icons.Run(&addon->AreaMap, addon->AreaMap.MarkerMemorySize, i => i < used && First + i * Step < size ? (uint)Math.Max(0, numbers->IntArray[First + i * Step]) : 0,
            filter, percentOf, shown, false);
    }

    private static NumberArrayData* NumbersOf()
    {
        var stage = AtkStage.Instance();
        var numbers = stage == null ? null : stage->GetNumberArrayData((NumberArrayType)Numbers);
        return numbers == null || numbers->IntArray == null || numbers->AtkArrayData.Size <= First ? null : numbers;
    }

    private void PlaceRing(AddonTeleportTown* addon, bool on)
    {
        var game = NodeLab.FindNode(&addon->AtkUnitBase.UldManager, Ring);
        var ours = ring is { Gone: false } ? ring : null;
        on &= ours != null && *((byte*)addon + WithController) == 0;
        if (game != null && (on || ringHidden))
            game->Alpha_2 = on ? (byte)0 : game->Color.A;
        ringHidden = on;
        if (ours == null)
            return;
        var map = NodeLab.FindNode(&addon->AtkUnitBase.UldManager, Map);
        var numbers = NumbersOf();
        if (!on || map == null || numbers == null)
        {
            ours.IsVisible = false;
            return;
        }
        // Where the game puts an icon with that place, from the corner of the map's piece.
        ref var area = ref addon->AreaMap;
        var picked = new Vector2(numbers->IntArray[PickedX], numbers->IntArray[PickedY]);
        var at = new Vector2(area.Width, area.Height) + (picked - new Vector2(area.X, area.Y)) * area.MarkerPositionScaling;
        ours.IsVisible = at.X > 0f && at.Y > 0f && at.X < map->Width && at.Y < map->Height;
        ours.Position = new Vector2(map->X, map->Y) + at - RingMiddle;
    }

    // Not while the game is busy with the window: adding pieces makes its list again. The caller has asked CopiedLines.
    public void MakePieces(AtkUnitBase* addon, TownLook look)
    {
        if (look.ShardsInFront)
            aetherytes.MakePieces(addon);
        else
            aetherytes.Remove();
        if (!look.RingOnShard || ring is { Gone: true })
            RemoveRing();
        if (!look.RingOnShard || ring != null)
            return;
        var game = NodeLab.FindNode(&addon->UldManager, Ring);
        if (game == null)
            return;
        ring = new OwnPiece { IsVisible = false, WrapMode = WrapMode.Stretch, Size = RingSize };
        ring.TexturePath = "ui/uld/AreaMap.tex";
        ring.TextureCoordinates = new Vector2(252f, 0f);
        ring.TextureSize = RingSize;
        ring.AttachNode(game, NodePosition.AfterTarget);
    }

    public void RemovePieces()
    {
        aetherytes.Remove();
        RemoveRing();
    }

    private void RemoveRing()
    {
        var old = ring;
        ring = null;
        if (old is { Gone: false })
            old.Dispose();
    }

    // The game's icons and crosshair again.
    public void PutBack(AddonTeleportTown* addon)
    {
        Switch(false);
        if (addon != null && addon->AtkUnitBase.IsReady)
        {
            if (ringHidden)
                PlaceRing(addon, false);
            if (icons.Touched)
                Go(addon, [], null, null);
        }
        Forget();
    }

    // The window is gone.
    public void Forget()
    {
        Switch(false);
        inFront.Clear();
        filtered.Clear();
        icons.Forget();
        markers = null;
        markerCount = 0;
        ringHidden = false;
    }

    private void Switch(bool on)
    {
        if (isIconAt == null || isIconAt.IsDisposed || isIconAt.IsEnabled == on)
            return;
        if (on)
            isIconAt.Enable();
        else
            isIconAt.Disable();
    }

    // The game asks this for one icon after the other and takes the first yes. 4 and 14: it looks for what is under the mouse;
    // others: it asks again about the one it has.
    private byte OnIsIconAt(byte* marker, short x, short y, uint kinds)
    {
        var found = isIconAt!.Original(marker, x, y, kinds);
        try
        {
            if (found == 0 || kinds is not (4 or 14) || markers == null || marker < markers || marker >= markers + markerCount * markerSize)
                return found;
            var index = (int)((marker - markers) / markerSize);
            if (filtered.Contains(index))
                return 0;
            if (inFront.Contains(index))
                return found;
            foreach (var shard in inFront)
                if (shard < markerCount && isIconAt.Original(markers + shard * markerSize, x, y, 4) != 0)
                    return 0;
        }
        catch (Exception ex)
        {
            if (loggedErrors.Add(ex.Message))
                Plugin.Log.Error(ex, "TownIcons: finding the icon under the mouse failed.");
        }
        return found;
    }
}
