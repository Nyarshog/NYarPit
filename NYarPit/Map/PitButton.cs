using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using static NYarPit.OwnPieces;

namespace NYarPit;

// Misc. > Button on the minimap. Sizes in screen pixels.
[Serializable]
public class PitButtonLook
{
    public bool Enabled { get; set; } = true;
    // This corner or side of the button sits on the same one of the map, border included. X and Y: from there.
    public UnitTextPlace Anchor { get; set; } = UnitTextPlace.BottomLeft;
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public int Side { get; set; } = 32; // with the border
    public int Border { get; set; } = 1;
    public int Rounding { get; set; } = 0; // of the corners, 100 = a circle
    public JobIconStyle Style { get; set; } = JobIconStyle.DarkSquare;
    public Vector4 Color { get; set; } = Red;

    // The two versions of the icon (owner, 2026-12-17). Red is the plugin's main color (2026-12-19).
    public static readonly Vector4 Green = new(0.36f, 0.80f, 0.62f, 1f), Red = new(0.64f, 0.16f, 0.32f, 1f);
}

// Our own icon on the minimap: a click opens or closes the plugin's window, a right click reloads the game's UI (UiReloader),
// and dragging it puts our own button on a hotbar (PitAction). It is in KamiToolKit's overlay window, not in the
// game's: nothing of the game is written. That overlay is above the game's windows, so it hides while one of them is over it.
// It is also above the game's small tooltip: what that covers is left out of our picture, so it looks as if it is behind it.
// Everything runs on the game's main thread.
public sealed unsafe class PitButton : IDisposable
{
    private static readonly string[] WindowNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private const int MostPictures = 20;
    private const float DragFrom = 6f; // pixels, less is a click
    private const int AfterDragMs = 250; // a click that only is the end of dragging
    private const int DraggedSide = 40;

    private readonly record struct Picture(JobIconStyle Style, int Side, int Border, int Rounding, Vector4 Color);

    private readonly Plugin plugin;
    private readonly Dictionary<Picture, Task<byte[]>> pictures = []; // drawn in the background
    private TrackerNode? node;
    private readonly OwnPiece?[] pieces = new OwnPiece?[4]; // the first one, or up to four strips around a tooltip
    private CollisionNode? zone;
    private Picture? shown;
    private bool hovered, clicked, rightClicked, logged;

    // Dragging: where the button was pressed, and our icon that follows the mouse.
    private Vector2? pressedAt;
    private bool dragging;
    private long draggedUntil;
    private TrackerNode? ghost;
    private OwnPiece? ghostPiece;
    private JobPicture? ghostShown;

    public PitButton(Plugin plugin)
    {
        this.plugin = plugin;
        // Registered before KamiToolKit's own listeners (made later), so our pieces are gone before the windows are.
        foreach (var name in WindowNames)
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnWindowsClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindowsClosing);
        Remove();
    }

    private void OnWindowsClosing(AddonEvent type, AddonArgs args) => Remove();

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("PitButton.OnUpdate");
        var config = plugin.Configuration;
        if (!config.MiscEnabled || !config.MiscMinimapButton.Enabled || plugin.OverlayWindows.Failed || !Plugin.KamiReady || Plugin.ObjectTable.LocalPlayer == null)
        {
            Remove();
            return;
        }
        try
        {
            if (pieces.Any(p => p is { Gone: true }))
                Remove();
            Show(config.MiscMinimapButton);
            // Not in the click itself: the game is still busy with the mouse then.
            if (clicked)
                plugin.ToggleMainUi();
            clicked = false;
            if (rightClicked)
                plugin.UiReloader.Start(); // says in the chat why not, if it cannot be done now
            rightClicked = false;
            Drag();
        }
        catch (Exception ex)
        {
            if (!logged)
                Plugin.Log.Error(ex, "Minimap button failed.");
            logged = true;
            Remove();
        }
    }

    private void Show(PitButtonLook look)
    {
        var side = Math.Clamp(look.Side, 12, 200);
        if (plugin.MinimapSkin.PlaceOnMap(new MinimapSymbol { Anchor = look.Anchor, X = look.X, Y = look.Y }, new Vector2(side)) is not { } place || (!dragging && IsCovered(place, side)))
        {
            if (node != null)
                Hide();
            return;
        }
        if (node == null)
        {
            node = new TrackerNode(OverlayLayer.AboveUserInterface) { Size = new Vector2(side) }; // first, so it is cleaned up if attaching fails
            for (var i = 0; i < pieces.Length; i++)
            {
                pieces[i] = NewPiece();
                pieces[i]!.IsVisible = false;
                pieces[i]!.AttachNode(node);
            }
            zone = new CollisionNode { Size = new Vector2(side), IsVisible = true, ShowClickableCursor = true };
            // The tooltip and the zone have to be there before the window gets our node.
            zone.TextTooltip = new Lumina.Text.SeStringBuilder().Append("N'yar'pit").AppendNewLine().Append(Lang.Of("Click: open or close")).AppendNewLine().Append(Lang.Of("Right click: reload the game's UI"))
                .AppendNewLine().Append(Lang.Of("Drag: put it on a hotbar")).ToReadOnlySeString();
            zone.AddEvent(AtkEventType.MouseOver, () => hovered = true);
            zone.AddEvent(AtkEventType.MouseOut, () => hovered = false);
            zone.AddEvent(AtkEventType.MouseDown, (_, _, _, _, data) =>
            {
                if (data != null && data->MouseData.ButtonId == 0)
                    pressedAt = Mouse();
            });
            zone.AddEvent(AtkEventType.MouseClick, (_, _, _, _, data) =>
            {
                if (data == null || dragging || Environment.TickCount64 < draggedUntil)
                    return;
                clicked |= data->MouseData.ButtonId == 0;
                rightClicked |= data->MouseData.ButtonId == 1;
            });
            zone.AttachNode(node);
            plugin.OverlayWindows.Add(node);
        }
        if (node.Position != place)
            node.Position = place;
        if (node.Size != new Vector2(side))
            node.Size = zone!.Size = new Vector2(side);
        node.IsVisible = true;

        // Lighter under the mouse. The old picture stays until the new one is drawn.
        var color = look.Color;
        if (hovered)
            color = new Vector4(Vector3.Lerp(new Vector3(color.X, color.Y, color.Z), Vector3.One, 0.45f), color.W);
        var wanted = new Picture(look.Style, side, look.Style == JobIconStyle.Sign ? 0 : Math.Clamp(look.Border, 0, side / 4), look.Style == JobIconStyle.Sign ? 0 : Math.Clamp(look.Rounding, 0, 100), color);
        if (shown != wanted)
        {
            if (!pictures.TryGetValue(wanted, out var drawing))
            {
                if (pictures.Count >= MostPictures)
                    pictures.Clear();
                pictures[wanted] = drawing = Task.Run(() => PluginIcon.Draw(wanted.Style, wanted.Side, wanted.Border, wanted.Rounding, wanted.Color));
            }
            if (drawing.IsCompleted)
            {
                // Each its own texture: a piece frees the one it has.
                foreach (var piece in pieces)
                    piece!.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(side, side), drawing.GetAwaiter().GetResult(), "N'yar'pit icon"));
                shown = wanted;
            }
        }
        ShowParts(place, side);
    }

    private void ShowParts(Vector2 place, int side)
    {
        // What the tooltip covers, in pixels of our picture.
        var (left, top, right, bottom) = (0, 0, 0, 0);
        if (plugin.TooltipSkin?.SmallTooltip() is { } tooltip)
        {
            var (x, y) = ((int)MathF.Round(place.X), (int)MathF.Round(place.Y));
            (left, right) = (Math.Clamp(tooltip.Left - x, 0, side), Math.Clamp(tooltip.Right - x, 0, side));
            (top, bottom) = (Math.Clamp(tooltip.Top - y, 0, side), Math.Clamp(tooltip.Bottom - y, 0, side));
        }
        if (right <= left || bottom <= top)
            (left, top, right, bottom) = (0, side, 0, side); // not covered: the first strip is all of it
        Part(0, 0, 0, side, top);
        Part(1, 0, bottom, side, side - bottom);
        Part(2, 0, top, left, bottom - top);
        Part(3, right, top, side - right, bottom - top);

        void Part(int index, int x, int y, int w, int h)
        {
            var piece = pieces[index]!;
            piece.IsVisible = shown != null && w > 0 && h > 0;
            if (!piece.IsVisible)
                return;
            Fit(piece, new Vector2(x, y), new Vector2(w, h), w, h);
            if (piece.TextureCoordinates != new Vector2(x, y))
                piece.TextureCoordinates = new Vector2(x, y);
            if (piece.TextureSize != new Vector2(w, h))
                piece.TextureSize = new Vector2(w, h);
        }
    }

    private static Vector2 Mouse()
    {
        ref var cursor = ref UIInputData.Instance()->CursorInputs;
        return new Vector2(cursor.PositionX, cursor.PositionY);
    }

    private void Drag()
    {
        if (pressedAt is not { } from)
            return;
        var mouse = Mouse();
        var held = (UIInputData.Instance()->CursorInputs.MouseButtonHeldFlags & MouseButtonFlags.LBUTTON) != 0;
        if (held && !dragging && Vector2.Distance(from, mouse) > DragFrom && !plugin.PitAction.Failed)
        {
            dragging = true;
            zone?.HideTextTooltip();
        }
        if (held)
        {
            if (dragging)
                ShowGhost(mouse);
            return;
        }
        var dropped = dragging;
        StopDragging();
        if (!dropped)
            return;
        draggedUntil = Environment.TickCount64 + AfterDragMs;
        if (!IsCovered(mouse, 1f))
            plugin.PitAction.PutOn(ButtonAt(mouse));
    }

    private void ShowGhost(Vector2 mouse)
    {
        if (ghost == null)
        {
            ghost = new TrackerNode(OverlayLayer.Foreground) { Size = new Vector2(DraggedSide) };
            ghostPiece = NewPiece();
            ghostPiece.AttachNode(ghost);
            plugin.OverlayWindows.Add(ghost);
        }
        var ready = plugin.JobIcons.Put(ghostPiece!, ref ghostShown, plugin.JobIcons.OurLook(plugin.Configuration).PictureOf(JobIcons.OurSign, DraggedSide, DraggedSide));
        ghost.Position = mouse - new Vector2(DraggedSide / 2f);
        ghost.IsVisible = ghostPiece!.IsVisible = ready;
        Fit(ghostPiece, Vector2.Zero, Vector2.One * DraggedSide, DraggedSide, DraggedSide);
    }

    private void StopDragging()
    {
        pressedAt = null;
        dragging = false;
        if (ghost == null)
            return;
        var old = ghost;
        if (ghostPiece is { Gone: false })
            ghostPiece.Dispose();
        (ghost, ghostPiece, ghostShown) = (null, null, null);
        plugin.OverlayWindows.Remove(old);
    }

    // The hotbar button under the mouse, cross hotbars included. Only reads. Null: none.
    private static RaptureHotbarModule.HotbarSlot* ButtonAt(Vector2 mouse)
    {
        for (var hotbar = 1; hotbar <= HotbarSlots.All; hotbar++)
        {
            var addon = hotbar == HotbarSlots.Pet ? null : HotbarSlots.Window(hotbar); // the game fills that one itself
            if (addon == null || !addon->IsReady || !addon->IsVisible)
                continue;
            var buttons = HotbarSlots.Of(hotbar, addon);
            for (var i = 0; i < buttons.Count; i++)
            {
                var node = ((AtkComponentBase*)buttons[i].Part)->OwnerNode;
                if (node == null)
                    continue;
                ref var box = ref node->AtkResNode;
                if (mouse.X >= box.ScreenX && mouse.X < box.ScreenX + box.Width * box.Transform.M11
                    && mouse.Y >= box.ScreenY && mouse.Y < box.ScreenY + box.Height * box.Transform.M22)
                    return HotbarSlots.Content(hotbar, addon, i);
            }
        }
        return null;
    }

    // One of the game's windows is over it. Only reads.
    public static bool IsCovered(Vector2 place, float side)
    {
        ref var units = ref RaptureAtkUnitManager.Instance()->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < units.Count; i++)
        {
            var addon = units.Entries[i].Value;
            if (addon == null || !addon->IsVisible || addon->WindowNode == null || addon->RootNode == null)
                continue;
            var root = addon->RootNode;
            if (root->ScreenX < place.X + side && root->ScreenX + root->Width * root->Transform.M11 > place.X
                && root->ScreenY < place.Y + side && root->ScreenY + root->Height * root->Transform.M22 > place.Y)
                return true;
        }
        return false;
    }

    private void Hide()
    {
        if (hovered)
            zone?.HideTextTooltip();
        hovered = false;
        node!.IsVisible = false;
    }

    private void Remove()
    {
        clicked = rightClicked = false;
        try
        {
            StopDragging();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Minimap button: stopping to drag failed.");
        }
        if (node == null)
            return;
        var holder = node;
        try
        {
            Hide();
            foreach (var piece in pieces)
                if (piece is { Gone: false })
                    piece.Dispose();
            plugin.OverlayWindows.Remove(holder); // the zone goes with it
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Minimap button: removing it failed.");
        }
        Array.Clear(pieces);
        (node, zone, shown) = (null, null, null);
    }
}
