using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using Lumina.Excel.Sheets;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// The zoom slider lying down, for the top bar: the game's is upright. Ours only shows its value, and gives it a new one
// with the game's own function (SetValue), which then zooms as if the game's slider was dragged.
public sealed unsafe class MapZoomBar : IDisposable
{
    private const uint Slider = 16;
    private const float KnobWide = 8f, KnobTall = 15f, RailTall = 5f;

    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private CollisionNode? zone;
    private bool dragging;

    public MapZoomBar() => boxes = new SkinBoxes(texts);

    public void Dispose()
    {
        Remove();
        texts.Dispose();
    }

    // left, middle, length: of the rail, in the units of the group the slider is in.
    public void Update(AtkUnitBase* addon, WindowButtonLook look, float left, float middle, float length)
    {
        var node = NodeLab.FindNode(&addon->UldManager, Slider);
        var slider = (AtkComponentSlider*)NodeLab.ComponentOf(node);
        if (slider == null || node->ParentNode == null || PixelSpace.Of(node->ParentNode) is not { } at)
            return;
        var most = slider->MaxValue - slider->MinValue;
        if (most <= 0)
            return;
        Run(node, at, look, left, middle, length, Now(), part =>
        {
            var wanted = slider->MinValue + (int)MathF.Round(part * most);
            if (wanted != slider->Value)
                slider->SetValue(wanted, true);
            return Now();
        });

        float Now() => (slider->Value - slider->MinValue) / (float)most;
    }

    // now: where the knob is, 0 to 1. set: it is dragged there, gives back where it is then.
    public void Run(AtkResNode* node, PixelSpace at, WindowButtonLook look, float left, float middle, float length, float now, Func<float, float> set)
    {
        boxes.Begin(node, false);
        if (zone == null)
        {
            zone = new CollisionNode { Size = new Vector2(length, KnobTall), IsVisible = true, ShowClickableCursor = true };
            zone.AddEvent(AtkEventType.MouseDown, (_, _, _, _, data) => dragging |= data != null && data->MouseData.ButtonId == 0);
            zone.AttachNode(node, NodePosition.AfterTarget);
        }
        zone.Position = new Vector2(left, middle - KnobTall / 2f);

        ref var cursor = ref UIInputData.Instance()->CursorInputs;
        dragging &= (cursor.MouseButtonHeldFlags & MouseButtonFlags.LBUTTON) != 0 && SkinBoxes.IsShown(node->ParentNode);
        if (dragging)
        {
            now = set(Math.Clamp((at.In(cursor.PositionX, 0f).X - left - KnobWide / 2f) / (length - KnobWide), 0f, 1f));
        }

        var border = Math.Clamp(look.Border, 0, 6);
        var from = left + (length - KnobWide) * Math.Clamp(now, 0f, 1f);
        boxes.Box(at, "rail", BoxOf(at, left, middle, length, RailTall), border, look.Color, look.BorderColor);
        boxes.Box(at, "knob", BoxOf(at, from, middle, KnobWide, KnobTall), border, look.SignColor, look.BorderColor);
        boxes.End();
    }

    private static PixelBox BoxOf(PixelSpace at, float left, float middle, float wide, float tall)
    {
        var (x, y) = (at.X(left), at.Y(middle - tall / 2f));
        return new PixelBox(x, y, x + Math.Max(4, (int)MathF.Round(wide * at.Scale.X)), y + Math.Max(4, (int)MathF.Round(tall * at.Scale.Y)));
    }

    public void Remove()
    {
        dragging = false;
        var old = zone;
        zone = null;
        old?.Dispose();
        boxes.PutBack(null);
    }
}

// Our own icons on a map (the big one, and that of the Aethernet window), right above it: aether currents you do not have yet, and the aetherytes in front of all others.
// Aetherytes are our own copy of the game's icons.
// Not by changing the order of the game's icons: those are copies of a template, and the game crashes when their order is
// not its own (CopiedLines). Writes nothing to the game's pieces.
public sealed unsafe class MapAetherytes
{
    private const int CurrentIcon = 60653; // the green sign of aether currents, seen in the game's files
    private const float CurrentPicture = 48f, CurrentSide = 32f; // in its file, on the map

    // Place: on the map, from its middle, at full size (2048).
    private readonly record struct Current(uint Id, Vector2 Place);

    // In the window's units. From, Part: what of the icon's picture is inside the map.
    private readonly record struct Shown(uint Icon, Vector2 At, Vector2 Size, Vector2 From, Vector2 Part, float Alpha);

    private readonly HashSet<uint> icons = [];
    private readonly List<Shown> wanted = [];
    private readonly List<OwnIcon> pieces = [];
    private OwnHolder? holder;
    private nint anchor;
    private readonly uint mapId; // the piece that cuts the map off
    private readonly Task<Dictionary<uint, List<Current>>> currents; // per map. The sheets are large
    private bool logged;

    public MapAetherytes(uint map, bool withCurrents)
    {
        mapId = map;
        currents = withCurrents ? Task.Run(FindCurrents) : Task.FromResult(new Dictionary<uint, List<Current>>());
        // 3 = aetheryte, 4 = aethernet
        foreach (var rows in Plugin.DataManager.GetSubrowExcelSheet<MapMarker>())
            foreach (var row in rows)
                if (row.DataType is 3 or 4 && row.Icon != 0)
                    icons.Add(row.Icon);
    }

    public bool Is(uint icon) => icons.Contains(icon);

    public void Begin() => wanted.Clear();

    // The game knows each current of a zone, the object that stands for it, and where that is. Those of quests have no place.
    private static Dictionary<uint, List<Current>> FindCurrents()
    {
        var found = new Dictionary<uint, List<Current>>();
        var objects = new Dictionary<uint, uint>(); // object -> current
        var wanted = Plugin.DataManager.GetExcelSheet<AetherCurrentCompFlgSet>().SelectMany(s => s.AetherCurrents)
            .Where(c => c.RowId != 0 && c.ValueNullable is { } row && row.Quest.RowId == 0).Select(c => c.RowId).ToHashSet();
        foreach (var thing in Plugin.DataManager.GetExcelSheet<EObj>())
            if (wanted.Remove(thing.Data.RowId))
                objects[thing.RowId] = thing.Data.RowId;
        foreach (var level in Plugin.DataManager.GetExcelSheet<Level>())
        {
            if (!objects.Remove(level.Object.RowId, out var id) || level.Map.ValueNullable is not { } map)
                continue;
            if (!found.TryGetValue(map.RowId, out var list))
                found[map.RowId] = list = [];
            list.Add(new Current(id, (new Vector2(level.X, level.Z) + new Vector2(map.OffsetX, map.OffsetY)) * map.SizeFactor / 100f));
        }
        return found;
    }

    // Only reads. percent: the scale of the icons.
    public void AddCurrents(AddonAreaMap* addon, AtkResNode* marker, int percent)
    {
        if (currents.IsFaulted && !logged)
        {
            logged = true;
            Plugin.Log.Error(currents.Exception, "MapWindow: no aether currents.");
        }
        var map = NodeLab.FindNode(&addon->AtkUnitBase.UldManager, mapId);
        var agent = AgentMap.Instance();
        var player = PlayerState.Instance();
        if (map == null || marker == null || agent == null || player == null || !currents.IsCompletedSuccessfully
            || !currents.Result.TryGetValue(agent->SelectedMapId, out var list))
            return;
        ref var area = ref addon->AreaMap;
        var side = CurrentSide * Math.Clamp(percent, 20, 400) / 100f;
        foreach (var current in list)
        {
            if (player->IsAetherCurrentUnlocked(current.Id))
                continue;
            // Where the game would put an icon (read in its program file, 2026-12-18).
            var middle = new Vector2(area.Width, area.Height) + (current.Place - new Vector2(area.X, area.Y)) * area.MarkerPositionScaling;
            AddFrom(map, marker->ParentNode, CurrentIcon, middle - new Vector2(side / 2f), new Vector2(side), new Vector2(CurrentPicture), 1f);
        }
    }

    // marker: the game's piece for this icon, after it was put in its place.
    public void Add(AtkUnitBase* addon, AtkResNode* marker, uint icon)
    {
        var map = NodeLab.FindNode(&addon->UldManager, mapId);
        var image = PictureOf(marker);
        if (map == null || image == null || !SkinBoxes.IsShown(image))
            return;
        var part = PartOf((AtkImageNode*)image);
        if (part == Vector2.Zero)
            return;

        AddFrom(map, image, icon, Vector2.Zero, new Vector2(image->Width, image->Height), part, 1f);
    }

    // at, size: in node. part: how large the picture is in its file.
    private void AddFrom(AtkResNode* map, AtkResNode* node, uint icon, Vector2 at, Vector2 size, Vector2 part, float alpha)
    {
        // From there up to the map, piece by piece.
        for (var depth = 0; node != map; depth++, node = node->ParentNode)
        {
            if (node == null || depth > 8)
                return; // not in the map after all
            var (origin, scale) = (new Vector2(node->OriginX, node->OriginY), new Vector2(node->ScaleX, node->ScaleY));
            at = new Vector2(node->X, node->Y) + origin + (at - origin) * scale;
            size *= scale;
            alpha *= node->Color.A / 255f;
        }
        if (size.X < 1f || size.Y < 1f)
            return;
        // The map cuts its icons off at its edge, ours are above it.
        var from = Vector2.Max(at, Vector2.Zero);
        var to = Vector2.Min(at + size, new Vector2(map->Width, map->Height));
        if (to.X - from.X < 1f || to.Y - from.Y < 1f)
            return;
        wanted.Add(new Shown(icon, new Vector2(map->X, map->Y) + from, to - from, (from - at) / size * part, (to - from) / size * part, alpha));
    }

    public void Place()
    {
        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            if (piece.Gone)
                continue;
            if (i >= wanted.Count)
            {
                piece.IsVisible = false;
                continue;
            }
            var (icon, at, size, from, part, alpha) = wanted[i];
            NameplateBars.UpdateIcon(piece, (int)icon, at, size, 1f);
            if (piece.TextureCoordinates != from)
                piece.TextureCoordinates = from;
            if (piece.TextureSize != part)
                piece.TextureSize = part;
            piece.Alpha = alpha;
        }
    }

    // Not while the game is busy with the window: adding pieces makes its list again.
    public void MakePieces(AtkUnitBase* addon)
    {
        var map = NodeLab.FindNode(&addon->UldManager, mapId);
        if (map == null || CopiedLines.Unsafe(addon))
            return;
        if (anchor != 0 && (anchor != (nint)map || holder is null or { Gone: true } || pieces.Any(p => p.Gone)))
            Remove();
        if (wanted.Count == 0)
            return;
        if (holder == null)
        {
            holder = new OwnHolder { IsVisible = true };
            anchor = (nint)map;
            holder.AttachNode(map, NodePosition.AfterTarget);
        }
        while (pieces.Count < wanted.Count)
        {
            var piece = new OwnIcon { IsVisible = false, WrapMode = WrapMode.Stretch };
            pieces.Add(piece); // first, so it is cleaned up if attaching fails
            piece.AttachNode(holder);
        }
    }

    public void Remove()
    {
        anchor = 0;
        wanted.Clear();
        foreach (var piece in pieces)
            if (!piece.Gone)
                piece.Dispose();
        pieces.Clear();
        if (holder is { Gone: false })
            holder.Dispose();
        holder = null;
    }

    // The icon itself: the picture in front, the lowest number.
    private static AtkResNode* PictureOf(AtkResNode* marker)
    {
        var component = NodeLab.ComponentOf(marker);
        if (component == null)
            return null;
        AtkResNode* found = null;
        var manager = &component->UldManager;
        for (var i = 0; manager->NodeList != null && i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node != null && node->Type == NodeType.Image && node->IsVisible() && (found == null || node->NodeId < found->NodeId))
                found = node;
        }
        return found;
    }

    // How large the picture is in its file.
    private static Vector2 PartOf(AtkImageNode* image)
    {
        var list = image->PartsList;
        if (list == null || list->Parts == null || image->PartId >= list->PartCount)
            return Vector2.Zero;
        var part = list->Parts[image->PartId];
        return new Vector2(part.Width, part.Height);
    }
}
