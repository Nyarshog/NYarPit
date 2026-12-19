using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// The window "Duty Ready" (ContentsFinderConfirm.uld): light paper in a golden frame with ornaments, without the window part other
// windows have. Here: our flat background and border, the line below the name, the duty's sign and picture, the X. Buttons and texts are ButtonSkin's,
// the class icon is in JobIconWindows. Follows the switches of the window frames, no settings of its own.
//
// What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those ours replace (SkinBoxes).
public sealed unsafe class DutyReadySkin : IDisposable
{
    public const string Name = "ContentsFinderConfirm";

    // Paper: the background. Ornaments: the golden frame around it. Ring: the round one around the duty's sign. Dot: behind the level.
    private const uint Sign = 13, Ring = 14, Dot = 17, Cross = 19, FirstOrnament = 20, LastOrnament = 35, LineAbove = 50, Art = 52, LineBelow = 61, Paper = 66;
    private const int SignValue = 2; // which of the window's values is the icon number of the sign (recorded 2026-12-18: 61801)

    // The outside of the golden frame, from the paper's place (measured on its pictures).
    private const float Side = 10f, Top = 8f, Bottom = 14f;
    private const float ArtEdge = 2f; // the pictures of duties fade out at their edges

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private readonly HashSet<string> loggedErrors = [];
    private (object Look, byte[] Pixels)? sign; // the last one drawn

    // Our dark background is there: ButtonSkin then makes the dark letters light.
    public bool Shown { get; private set; }

    public DutyReadySkin(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, Name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Name, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        PutBack(Addon());
        texts.Dispose();
    }

    private static AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address;

    // Without our own letters the game's dark ones need the light paper.
    private bool IsOn()
    {
        var look = plugin.Configuration.ReskinWindows;
        return Plugin.KamiReady && plugin.Configuration.ReskinEnabled && look is { Enabled: true, Frame: true, Inside.Labels: true }
            && look.Inside.Font != NameplateFont.Axis && !look.Skip.Contains(Name);
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("DutyReadySkin.OnUpdate");
        var addon = Addon();
        if (addon == null)
            return; // everything went in OnClosing
        if (!IsOn() || CopiedLines.Unsafe(addon))
        {
            PutBack(addon);
            return;
        }
        if (!addon->IsReady || !addon->IsVisible)
            return; // closed: ours are in the window itself and hide with it
        try
        {
            Draw(addon, plugin.Configuration.ReskinWindows);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "DutyReadySkin: update failed.");
            PutBack(addon);
        }
    }

    private void Draw(AtkUnitBase* addon, WindowLook look)
    {
        // Everything is looked up before anything of ours is added.
        var manager = &addon->UldManager;
        var paper = NodeLab.FindNode(manager, Paper);
        var above = NodeLab.FindNode(manager, LineAbove);
        var below = NodeLab.FindNode(manager, LineBelow);
        var art = NodeLab.FindNode(manager, Art);
        var button = NodeLab.FindNode(manager, Cross);
        if (paper == null || paper->Type != NodeType.NineGrid || paper->ParentNode == null || above == null || above->Type != NodeType.Image)
        {
            if (loggedErrors.Add("pieces"))
                Plugin.Log.Information($"DutyReadySkin: other pieces than we know, the game's look stays: {SkinBoxes.PiecesOf(manager)}");
            PutBack(addon);
            return;
        }
        if (PixelSpace.Of(paper->ParentNode) is not { } at)
            return;
        var box = new PixelBox(at.X(paper->X + Side), at.Y(paper->Y + Top), at.X(paper->X + paper->Width - Side), at.Y(paper->Y + paper->Height - Bottom));
        if (box.W < 60 || box.H < 60)
            return;
        var ornaments = new List<nint>();
        for (var id = FirstOrnament; id <= LastOrnament; id++)
            if (NodeLab.FindNode(manager, id) is var piece && piece != null && piece->Type is NodeType.Image or NodeType.NineGrid)
                ornaments.Add((nint)piece);
        var crossSign = MapSkin.ImageOf(button, 2);
        var crossRing = MapSkin.ImageOf(button, 3);
        var dot = NodeLab.FindNode(manager, Dot);

        boxes.Begin(paper, false);
        boxes.Replaced.Add((nint)paper);
        boxes.Replaced.UnionWith(ornaments);
        boxes.Replaced.Add((nint)above);
        if (dot != null && dot->Type == NodeType.Image)
            boxes.Replaced.Add((nint)dot);

        // The name of the duty is in the title strip.
        var strip = at.Y(above->Y + 1f);
        MapSkin.Plain(boxes, at, "back", box with { Top = strip }, 0, look.BackColor, look.BorderColor, PixelTint.None);
        MapSkin.DrawAround(boxes, at, box, strip, look, PixelTint.None);
        if (below != null && below->Type == NodeType.Image)
        {
            var y = at.Y(below->Y + 2f);
            if (SkinBoxes.IsShown(below))
                MapSkin.Plain(boxes, at, "below the rest", new PixelBox(box.Left, y, box.Right, y + 1), 0, look.BorderColor, look.BorderColor, PixelTint.None);
            boxes.Replaced.Add((nint)below);
        }

        // Behind the picture, so the border shows through where that fades out.
        if (art != null && art->Type == NodeType.Image && SkinBoxes.IsShown(art) && PixelSpace.Of(art) is { } there)
            MapSkin.Plain(boxes, at, "art", new PixelBox(there.X(ArtEdge), there.Y(ArtEdge), there.X(art->Width - ArtEdge), there.Y(art->Height - ArtEdge)), 0, look.BorderColor, look.BorderColor, PixelTint.None);

        DrawSign(addon, at, look);
        MapSkin.DrawCross(boxes, at, paper->ParentNode, crossSign, crossRing, button, look);
        boxes.End();
        Shown = true;
    }

    // What kind of duty it is: the game's picture without its round frame, in our border, half above the window like the game's.
    private void DrawSign(AtkUnitBase* addon, PixelSpace at, WindowLook look)
    {
        var node = NodeLab.FindNode(&addon->UldManager, Sign);
        var ring = NodeLab.FindNode(&addon->UldManager, Ring);
        if (node == null || node->Type != NodeType.Image || !SkinBoxes.IsShown(node) || PixelSpace.Of(node) is not { } there
            || addon->AtkValues == null || SignValue >= addon->AtkValuesCount || addon->AtkValues[SignValue].Type is not (AtkValueType.Int or AtkValueType.UInt))
            return;
        var icon = addon->AtkValues[SignValue].UInt;
        var box = new PixelBox(there.X(0f), there.Y(0f), there.X(node->Width), there.Y(node->Height));
        if (icon is 0 or > 999_999 || box.W < 8 || box.H < 8)
            return;
        var inside = look.Inside;
        var border = Math.Clamp(inside.Border, 0, 6);
        object wanted = (icon, box.W, box.H, border, inside.BorderColor, inside.Color);
        if (sign is not { } known || !known.Look.Equals(wanted))
        {
            byte[]? pixels = null;
            try
            {
                pixels = PictureTabs.Draw(new TabPicture($"ui/icon/{icon / 1000 * 1000:D6}/{icon:D6}_hr1.tex", 0, 0, 64, 6), box.W, box.H, border, inside.BorderColor, inside.Color);
            }
            catch (Exception ex)
            {
                LogOnce(ex, $"DutyReadySkin: the sign {icon} could not be made.");
            }
            if (pixels == null)
                return; // the game's stays (a little longer)
            sign = known = (wanted, pixels);
        }
        var drawn = known.Pixels;
        boxes.Picture(at, "sign", box, wanted, () => drawn, PixelTint.None);
        boxes.Replaced.Add((nint)node);
        if (ring != null && ring->Type == NodeType.Image)
            boxes.Replaced.Add((nint)ring);
    }

    // After the game's update and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("DutyReadySkin.OnWindow");
        try
        {
            boxes.HideGamePieces((AtkUnitBase*)args.Addon.Address);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "DutyReadySkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args) => PutBack(null);

    private void PutBack(AtkUnitBase* addon)
    {
        Shown = false;
        try
        {
            boxes.PutBack(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "DutyReadySkin: putting the game's pieces back failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
