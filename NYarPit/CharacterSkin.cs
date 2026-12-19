using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// Reskin > Windows > Character window.
[Serializable]
public class CharacterLook
{
    public bool Arrange { get; set; } = true; // the slots in our order
    public bool PreviewBorder { get; set; } = true; // thin border around the character, its width and color are those of windows
    public bool Bars { get; set; } = true;    // condition below each slot, with its percentage
    public Vector4 GoodColor { get; set; } = new(0.25f, 0.5f, 0.2f, 1f);
    public Vector4 OverColor { get; set; } = new(0.16f, 0.4f, 0.7f, 1f); // the part above 100%
    public Vector4 LowColor { get; set; } = new(0.7f, 0.2f, 0.15f, 1f);
    public int LowPercent { get; set; } = 30;
    public Vector4 BackColor { get; set; } = DefaultColors.Back;
    public int TextSize { get; set; } = 8;
}

// The equipment slots in the Character window: soul crystal and facewear in the top corners, what you wear in two columns of six
// beside the preview, and a bar for the condition below each. And our border around the preview.
//
// What it writes to game pieces: the place (X, Y) of the slots with their two companions (the picture of an empty slot and a small
// mark), put back when off and in Dispose; and Alpha_2 of the game's own bars, the pictures of empty slots and the preview's frame, like SkinBoxes everywhere.
// Simple Tweaks ("Adjust Equipment Positions") moves the soul crystal too. Whatever was there before ours is what is put back.
public sealed unsafe class CharacterSkin : IDisposable
{
    private const string Name = "Character";
    private const uint Slots = 48; // holds all slots (Character.uld)
    private const uint Preview = 72; // the character: the picture of it is #4 inside, the frame in front of that #3

    // Node numbers: the slot, the picture of an empty one, the mark. Item: its place in the equipped items, -1: no condition.
    // Row -1: the top corner.
    private readonly record struct Slot(uint Node, uint Empty, uint Mark, int Item, bool Right, int Row);

    private static readonly Slot[] All =
    [
        new(61, 46, 32, -1, false, -1), // soul crystal
        new(62, 47, 0, -1, true, -1),   // facewear
        new(49, 34, 20, 0, false, 0),   // main hand
        new(51, 36, 22, 2, false, 1),   // head
        new(52, 37, 23, 3, false, 2),   // body
        new(54, 38, 25, 4, false, 3),   // hands
        new(53, 39, 24, 6, false, 4),   // legs
        new(55, 40, 26, 7, false, 5),   // feet
        new(50, 35, 21, 1, true, 0),    // off hand
        new(56, 41, 27, 8, true, 1),    // ears
        new(57, 42, 28, 9, true, 2),    // neck
        new(58, 43, 29, 10, true, 3),   // wrists
        new(59, 44, 30, 11, true, 4),   // rings
        new(60, 45, 31, 12, true, 5),
    ];

    private const float RightColumn = 262f, Corner = -1f, FirstRow = 60f;
    private const float RowHeight = 54f; // six of them, bars included, are as high as the preview
    private const byte EmptyShade = 95; // gray of the pictures in empty slots: clear on our dark slots, but no item
    private const float IconBottom = 44f, BarHeight = 11f;

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes, preview, empties;
    private readonly Dictionary<uint, (Vector2 Before, Vector2 Ours)> moved = [];
    private readonly HashSet<string> loggedErrors = [];

    public CharacterSkin(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        preview = new SkinBoxes(texts);
        empties = new SkinBoxes(texts);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreUpdate, Name, OnPreUpdate);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, Name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Name, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnPreUpdate);
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        var addon = Window();
        MoveBack(addon);
        RemoveBars(addon);
        RemovePreview(addon);
        RemoveEmpties(addon);
        texts.Dispose();
    }

    private static AtkUnitBase* Window() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address;

    private bool IsOn(Func<CharacterLook, bool> part)
    {
        var look = plugin.Configuration.ReskinWindows;
        return plugin.Configuration.ReskinEnabled && look.Enabled && !look.Skip.Contains(Name) && part(look.Character);
    }

    // ---------- Places ----------

    // Before the game works out where everything is on screen.
    private void OnPreUpdate(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("CharacterSkin.OnPreUpdate");
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null || !addon->IsReady)
            return;
        try
        {
            if (!IsOn(l => l.Arrange))
            {
                MoveBack(addon);
                return;
            }
            foreach (var slot in All)
            {
                var node = NodeLab.FindNode(&addon->UldManager, slot.Node);
                if (node == null)
                    continue;
                var cell = new Vector2(slot.Right ? RightColumn : 0f, slot.Row < 0 ? Corner : FirstRow + slot.Row * RowHeight);
                // Where the slot itself is inside its group: the left ones have room for the game's bar in front. Facewear is in no group.
                var group = NodeLab.ComponentOf(node);
                var drag = group != null && group->GetComponentType() == ComponentType.Base ? NodeLab.FindNode(&group->UldManager, 5) : null;
                Move(node, cell + (drag == null ? new Vector2(0f, 1f) : new Vector2(-drag->X, 0f)));
                // The holders of these two are 6 units further than that of the slots.
                Move(NodeLab.FindNode(&addon->UldManager, slot.Empty), cell + new Vector2(0f, 1f));
                if (slot.Mark != 0)
                    Move(NodeLab.FindNode(&addon->UldManager, slot.Mark), cell + new Vector2(18f, 26f));
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterSkin: moving the slots failed.");
        }
    }

    private void Move(AtkResNode* node, Vector2 place)
    {
        if (node == null)
            return;
        var now = new Vector2(node->X, node->Y);
        if (!moved.TryGetValue(node->NodeId, out var known) || known.Ours != now)
            known.Before = now; // the game's, or another plugin's
        moved[node->NodeId] = (known.Before, place);
        if (now != place)
            node->SetPositionFloat(place.X, place.Y);
    }

    private void MoveBack(AtkUnitBase* addon)
    {
        if (moved.Count == 0)
            return;
        try
        {
            if (addon != null && addon->IsReady)
                foreach (var (id, (before, ours)) in moved)
                {
                    var node = NodeLab.FindNode(&addon->UldManager, id);
                    if (node != null && new Vector2(node->X, node->Y) == ours)
                        node->SetPositionFloat(before.X, before.Y);
                }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterSkin: putting the slots back failed.");
        }
        moved.Clear();
    }

    // ---------- Bars ----------

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("CharacterSkin.OnUpdate");
        texts.NewFrame(2, 5);
        var addon = Window();
        UpdatePreview(addon);
        UpdateEmpties(addon);
        if (!Plugin.KamiReady || !IsOn(l => l.Bars))
        {
            RemoveBars(addon);
            return;
        }
        if (addon == null || !addon->IsReady)
            return;
        if (!addon->IsVisible)
        {
            if (!FadingWindows.MayBeDrawn(addon))
                boxes.HideOurs();
            return;
        }
        try
        {
            DrawBars(addon, plugin.Configuration.ReskinWindows.Character);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterSkin: the bars failed.");
            RemoveBars(addon);
        }
    }

    private void UpdatePreview(AtkUnitBase* addon)
    {
        if (!Plugin.KamiReady || !IsOn(l => l.PreviewBorder))
        {
            RemovePreview(addon);
            return;
        }
        if (addon == null || !addon->IsReady || !addon->IsVisible)
            return; // closed: ours is in the preview itself and hides with it
        try
        {
            var part = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, Preview));
            if (part == null || part->GetComponentType() != ComponentType.Preview)
                return;
            var frame = NodeLab.FindNode(&part->UldManager, 3);
            var picture = NodeLab.FindNode(&part->UldManager, 4);
            if (frame == null || picture == null || frame->Type != NodeType.NineGrid || picture->Type != NodeType.Image || PixelSpace.Of(frame->ParentNode) is not { } at)
                return;
            var look = plugin.Configuration.ReskinWindows;
            var border = Math.Clamp(look.Border, 1, 10);
            var box = new PixelBox(at.X(picture->X) - border, at.Y(picture->Y) - border, at.X(picture->X + picture->Width) + border, at.Y(picture->Y + picture->Height) + border);
            preview.Begin(frame, false);
            preview.Replaced.Add((nint)frame);
            preview.Box(at, "border", box, border, Vector4.Zero, look.BorderColor);
            preview.End();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterSkin: the preview's border failed.");
            RemovePreview(addon);
        }
    }

    // The pictures of empty slots (glasses, a ring): the game draws them dark and BEHIND the slots, so our slot background covers
    // them. Ours are light, in front of the slots, and only where nothing is worn.
    private void UpdateEmpties(AtkUnitBase* addon)
    {
        if (!Plugin.KamiReady || !IsOn(_ => true) || plugin.HotbarReskin.BorderOf(BagWindows.NumberOf(Name)) == 0)
        {
            RemoveEmpties(addon);
            return;
        }
        if (addon == null || !addon->IsReady)
            return;
        if (!addon->IsVisible)
        {
            if (!FadingWindows.MayBeDrawn(addon))
                empties.HideOurs();
            return;
        }
        try
        {
            var holder = NodeLab.FindNode(&addon->UldManager, Slots);
            if (holder == null || PixelSpace.Of(holder->ParentNode) is not { } at)
                return;
            // Everything is looked up before anything of ours is added.
            var found = new List<(uint Id, nint Picture, PixelBox Box, TabPicture From)>();
            foreach (var slot in All)
            {
                var node = NodeLab.FindNode(&addon->UldManager, slot.Node);
                var picture = NodeLab.FindNode(&addon->UldManager, slot.Empty);
                var part = NodeLab.ComponentOf(node);
                if (part != null && part->GetComponentType() == ComponentType.Base)
                {
                    node = NodeLab.FindNode(&part->UldManager, 5);
                    part = NodeLab.ComponentOf(node);
                }
                var inside = part == null ? null : HotbarSlots.Inside(part);
                if (inside == null || inside->OwnerNode == null || picture == null || picture->Type != NodeType.Image || !SkinBoxes.IsShown(node) || PixelSpace.Of(node) is not { } there)
                    continue;
                if (inside->OwnerNode->AtkResNode.IsVisible() && ((AtkComponentIcon*)inside)->IconId is not (0 or uint.MaxValue))
                    continue; // something is worn
                var image = (AtkImageNode*)picture;
                if (image->PartsList == null || image->PartsList->Parts == null || image->PartId >= image->PartsList->PartCount)
                    continue;
                var shown = image->PartsList->Parts[image->PartId];
                if (shown.Width != 32 || shown.Height != 32)
                    continue;
                // 32x32 in the middle of the icon's place (40x40 at 2, 3).
                found.Add((slot.Node, (nint)picture, new PixelBox(there.X(6f), there.Y(7f), there.X(38f), there.Y(39f)), new TabPicture("ui/uld/Character_hr1.tex", shown.U * 2, shown.V * 2, 64, 0)));
            }

            empties.Begin(holder, false);
            foreach (var (id, picture, box, from) in found)
            {
                if (DrawEmpty(from, box.W, box.H) is not { } drawn)
                    continue; // the file is still being read
                empties.Replaced.Add(picture);
                empties.Picture(at, "empty " + id, box, (box.W, box.H, from), () => drawn, PixelTint.None);
            }
            empties.End();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterSkin: the pictures of the empty slots failed.");
            RemoveEmpties(addon);
        }
    }

    private readonly Dictionary<(TabPicture, int, int), byte[]> drawnEmpties = [];

    // The shape of the game's picture in light gray. Null: not ready yet.
    private byte[]? DrawEmpty(TabPicture from, int w, int h)
    {
        if (w <= 0 || h <= 0)
            return null;
        if (drawnEmpties.TryGetValue((from, w, h), out var known))
            return known;
        if (PictureTabs.Draw(from, w, h, 0, Vector4.Zero, Vector4.Zero) is not { } pixels)
            return null;
        var most = 1;
        for (var i = 3; i < pixels.Length; i += 4)
            most = Math.Max(most, pixels[i]);
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = pixels[i + 1] = pixels[i + 2] = EmptyShade;
            pixels[i + 3] = (byte)(pixels[i + 3] * 255 / most);
        }
        return drawnEmpties[(from, w, h)] = pixels;
    }

    private void RemoveEmpties(AtkUnitBase* addon)
    {
        try
        {
            empties.PutBack(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterSkin: removing the pictures of the empty slots failed.");
        }
    }

    private void DrawBars(AtkUnitBase* addon, CharacterLook look)
    {
        var holder = NodeLab.FindNode(&addon->UldManager, Slots);
        if (holder == null || PixelSpace.Of(holder->ParentNode) is not { } at)
            return;
        var items = InventoryManager.Instance() == null ? null : InventoryManager.Instance()->GetInventoryContainer(InventoryType.EquippedItems);
        var font = plugin.Configuration.ReskinWindows.Inside;

        // Everything is looked up before anything of ours is added.
        var found = new List<(Slot Slot, nint Node, float DragX, nint A, nint B, nint C)>();
        foreach (var slot in All)
        {
            var node = NodeLab.FindNode(&addon->UldManager, slot.Node);
            var group = node == null ? null : NodeLab.ComponentOf(node);
            if (group == null || group->GetComponentType() != ComponentType.Base)
                continue;
            var drag = NodeLab.FindNode(&group->UldManager, 5);
            found.Add((slot, (nint)node, drag == null ? 0f : drag->X,
                (nint)NodeLab.FindNode(&group->UldManager, 2), (nint)NodeLab.FindNode(&group->UldManager, 3), (nint)NodeLab.FindNode(&group->UldManager, 4)));
        }

        boxes.Begin(holder, false);
        foreach (var (slot, node, dragX, a, b, c) in found)
        {
            foreach (var bar in (nint[])[a, b, c])
                if (bar != 0)
                    boxes.Replaced.Add(bar);
            if (slot.Item < 0 || items == null || slot.Item >= items->Size || !SkinBoxes.IsShown((AtkResNode*)node) || PixelSpace.Of((AtkResNode*)node) is not { } there)
                continue;
            var item = items->GetInventorySlot(slot.Item);
            if (item == null || item->ItemId == 0)
                continue;
            var percent = item->Condition / 300; // 30000 = 100%

            // Right below the picture (40 wide, 2 units into the slot), as wide as its border, and sharing that line.
            var left = there.X(dragX + 2f) - 1;
            var right = there.X(dragX + 42f) + 1;
            var top = there.Y(IconBottom);
            var box = new PixelBox(left, top, right, top + (int)MathF.Round(BarHeight * there.Scale.Y));
            var id = slot.Node.ToString();
            boxes.Box(at, "bar " + id, box, 1, look.BackColor, new Vector4(0f, 0f, 0f, 1f));
            var inside = new PixelBox(box.Left + 1, box.Top + 1, box.Right - 1, box.Bottom - 1);
            Part("full " + id, Math.Min(percent, 100), percent < look.LowPercent ? look.LowColor : look.GoodColor);
            Part("over " + id, Math.Min(percent - 100, 100), look.OverColor);
            boxes.Label(at, "text " + id, $"{percent}%", inside, look.TextSize, font.Font, font.Bold, new Vector4(0.93f, 0.93f, 0.93f, 1f), PixelTint.None, 0f, AlignmentType.Center);

            void Part(string name, int part, Vector4 color)
            {
                if (part > 0)
                    boxes.Fill(at, name, inside with { Right = inside.Left + Math.Max(1, inside.W * part / 100) }, color);
            }
        }
        boxes.End();
    }

    // After the game's update and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("CharacterSkin.OnWindow");
        try
        {
            boxes.HideGamePieces((AtkUnitBase*)args.Addon.Address);
            preview.HideGamePieces((AtkUnitBase*)args.Addon.Address);
            empties.HideGamePieces((AtkUnitBase*)args.Addon.Address);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterSkin: hiding the game's bars failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        moved.Clear();
        RemoveBars(null);
        RemovePreview(null);
        RemoveEmpties(null);
    }

    private void RemovePreview(AtkUnitBase* addon)
    {
        try
        {
            preview.PutBack(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterSkin: removing the preview's border failed.");
        }
    }

    private void RemoveBars(AtkUnitBase* addon)
    {
        try
        {
            boxes.PutBack(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterSkin: removing the bars failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
