using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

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
    public Vector4 Color { get; set; } = Green;

    // The two versions of the icon (owner, 2026-12-17).
    public static readonly Vector4 Green = new(0.36f, 0.80f, 0.62f, 1f), Red = new(0.64f, 0.16f, 0.32f, 1f);
}

// Our own icon on the minimap: a click opens or closes the plugin's window. It is in KamiToolKit's overlay window, not in the
// game's: nothing of the game is written. That overlay is above the game's windows, so it hides while one of them is over it.
// Everything runs on the game's main thread.
public sealed unsafe class PitButton : IDisposable
{
    private static readonly string[] WindowNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private const int MostPictures = 20;

    private readonly record struct Picture(JobIconStyle Style, int Side, int Border, int Rounding, Vector4 Color);

    private readonly Plugin plugin;
    private readonly Dictionary<Picture, Task<byte[]>> pictures = []; // drawn in the background
    private TrackerNode? node;
    private OwnPiece? piece;
    private CollisionNode? zone;
    private Picture? shown;
    private bool hovered, clicked, logged;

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
        var config = plugin.Configuration;
        if (!config.MiscEnabled || !config.MiscMinimapButton.Enabled || plugin.OverlayWindows.Failed || !Plugin.KamiReady || Plugin.ObjectTable.LocalPlayer == null)
        {
            Remove();
            return;
        }
        try
        {
            if (piece is { Gone: true })
                Remove();
            Show(config.MiscMinimapButton);
            // Not in the click itself: the game is still busy with the mouse then.
            if (clicked)
                plugin.ToggleMainUi();
            clicked = false;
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
        if (plugin.MinimapSkin.PlaceOnMap(new MinimapSymbol { Anchor = look.Anchor, X = look.X, Y = look.Y }, new Vector2(side)) is not { } place || IsCovered(place, side))
        {
            if (node != null)
                Hide();
            return;
        }
        if (node == null)
        {
            node = new TrackerNode(OverlayLayer.AboveUserInterface) { Size = new Vector2(side) }; // first, so it is cleaned up if attaching fails
            piece = NewPiece();
            piece.AttachNode(node);
            zone = new CollisionNode { Size = new Vector2(side), IsVisible = true, ShowClickableCursor = true };
            // The tooltip and the zone have to be there before the window gets our node.
            zone.TextTooltip = new Lumina.Text.SeStringBuilder().Append("N'yar'pit").ToReadOnlySeString();
            zone.AddEvent(AtkEventType.MouseOver, () => hovered = true);
            zone.AddEvent(AtkEventType.MouseOut, () => hovered = false);
            zone.AddEvent(AtkEventType.MouseClick, () => clicked = true);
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
                piece!.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(side, side), drawing.GetAwaiter().GetResult(), "N'yar'pit icon"));
                piece.TextureSize = new Vector2(side);
                shown = wanted;
            }
        }
        piece!.IsVisible = shown != null;
        if (shown != null)
            Fit(piece, Vector2.Zero, Vector2.One * side, side, side);
    }

    // One of the game's windows is over it. Only reads.
    private static bool IsCovered(Vector2 place, float side)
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
        clicked = false;
        if (node == null)
            return;
        var holder = node;
        try
        {
            Hide();
            if (piece is { Gone: false })
                piece.Dispose();
            plugin.OverlayWindows.Remove(holder); // the zone goes with it
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Minimap button: removing it failed.");
        }
        (node, piece, zone, shown) = (null, null, null, null);
    }
}
