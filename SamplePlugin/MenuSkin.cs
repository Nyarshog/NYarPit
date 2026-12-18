using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using KamiToolKit.UI.Overlays.UiOverlay;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// Reskin > Main Menu. Border and gap in screen pixels.
[Serializable]
public class MenuLook
{
    public bool Enabled { get; set; } = true;
    public SkinPlace Place { get; set; } = new(); // X and Y: of the anchor
    public UnitTextPlace Anchor { get; set; } = UnitTextPlace.TopLeft; // this corner or side stays where it is when the size changes
    public bool AnchorMade { get; set; } = false;
    public int Border { get; set; } = 1;
    public int Gap { get; set; } = 0; // 0: side by side, sharing a line like the chat's boxes
    public int SignPercent { get; set; } = 68; // of a button
    public Vector4 BackColor { get; set; } = new(0.12f, 0.12f, 0.12f, 1f);
    public Vector4 HoverColor { get; set; } = new(0.25f, 0.25f, 0.25f, 1f);
    public Vector4 LineColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 SignColor { get; set; } = new(0.88f, 0.88f, 0.88f, 1f);
    public Vector4 NewColor { get; set; } = new(0.4f, 1f, 0.4f, 1f); // the game's green dot

    // Where the anchor is in the boxes: 0,0 = top left, 1,1 = bottom right.
    public Vector2 AnchorPart() => (MinimapLook.Direction(Anchor) + Vector2.One) / 2f;

    // Another anchor: nothing moves on screen. size: of all boxes, in the window's own units.
    public void SetAnchor(UnitTextPlace anchor, Vector2 size)
    {
        var before = AnchorPart();
        Anchor = anchor;
        var move = (AnchorPart() - before) * size * Place.Size();
        Place.X += (int)MathF.Round(move.X);
        Place.Y += (int)MathF.Round(move.Y);
    }

    // Once: X was that of the game's first button, also with the main scenario button in front of it.
    public void MakeAnchor(bool scenarioInFront)
    {
        if (AnchorMade)
            return;
        AnchorMade = true;
        if (scenarioInFront)
            Place.X -= (int)MathF.Round(MenuSkin.ButtonWide * Place.Size());
    }
}

// The seven buttons of the main menu (window "_MainCommand", MainCommand.uld): our box and sign on each.
//
// A button (#2 to #8) has its picture in #5 and the green dot for something new in #3 (inside #2); #9 to #15 are the shadows.
// Our pieces are in a holder right in front of the last shadow, so behind the buttons themselves, which still get the clicks.
// What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those that ours replace, like BagSkin.
public sealed unsafe class MenuSkin : IDisposable
{
    private const string Window = "_MainCommand";
    private const uint FirstButton = 2, FirstShadow = 9, LastShadow = 15;

    private readonly record struct BoxLook(int W, int H, int Border, Vector4 Back, Vector4 Line);

    private sealed class Entry
    {
        public OwnPiece? Box, Sign, Dot;
        public BoxLook? BoxShown;
        public (int Picture, int Side, Vector4 Color)? SignShown;

        public OwnPiece?[] All => [Box, Sign, Dot];
    }

    private readonly Plugin plugin;
    private readonly Entry[] entries = [new(), new(), new(), new(), new(), new(), new()];
    private readonly HashSet<nint> replaced = [], hidden = [];
    private readonly HashSet<string> loggedErrors = [];
    private readonly WindowPlacer placer = new();
    private OwnHolder? holder;

    // The main scenario button (ScenarioWindow), at one end of the game's seven.
    private const int ScenarioSign = 100; // not one of MenuSigns
    private Entry scenario = new();
    // The menu's window does not answer the mouse outside its own seven buttons: the click zone is in our overlay window.
    private TrackerNode? zoneHolder;
    private CollisionNode? scenarioZone;
    private string scenarioTooltip = "";
    private bool scenarioClicked;

    // Our boxes: the first starts 1 inside the window, and they are 30 apart. In the window's own units.
    private static readonly Vector2 Corner = new(1f, 1f);
    private static readonly Vector2 BoxesSize = new(210f, 30f);
    public const float ButtonWide = 30f;

    // Not a setting: off again after a reload. TrackerMover draws the handle.
    public bool Unlocked;

    // All boxes, with the main scenario button. In the window's own units.
    public (Vector2 From, Vector2 Size) Boxes()
        => !plugin.ScenarioWindow.Merged ? (Corner, BoxesSize)
            : (Corner - new Vector2(plugin.Configuration.ReskinScenario.MenuLeft ? ButtonWide : 0f, 0f), BoxesSize + new Vector2(ButtonWide, 0f));

    public MenuSkin(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreUpdate, Window, OnBeforeUpdate);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, Window, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Window, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Window, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnBeforeUpdate);
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        PutBack();
    }

    private static AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Window).Address;

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("MenuSkin.OnUpdate");
        var look = plugin.Configuration.ReskinMainMenu;
        if (!Plugin.KamiReady || !plugin.Configuration.ReskinEnabled || !look.Enabled)
        {
            if (holder != null || hidden.Count > 0 || placer.Moved)
                PutBack();
            return;
        }
        var addon = Addon();
        if (addon == null)
        {
            Remove();
            return;
        }
        if (!addon->IsVisible || !addon->IsReady)
        {
            HideZone(); // the rest is inside the menu and goes with it
            return;
        }
        if (scenarioClicked)
        {
            scenarioClicked = false;
            plugin.ScenarioWindow.Toggle();
        }
        replaced.Clear();
        try
        {
            if (holder is { Gone: true } || Array.Exists(entries, e => Array.Exists(e.All, p => p is { Gone: true })) || Array.Exists(scenario.All, p => p is { Gone: true }))
                Remove();
            Update(addon, look);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "MenuSkin failed.");
            replaced.Clear();
            Remove();
        }
        hidden.UnionWith(replaced);
    }

    private void Update(AtkUnitBase* addon, MenuLook look)
    {
        var last = NodeLab.FindNode(&addon->UldManager, LastShadow);
        var parent = last == null ? null : last->ParentNode;
        if (parent == null)
            return;
        var scale = new Vector2(parent->Transform.M11, parent->Transform.M22);
        if (!(scale.X > 0.1f && scale.X < 20f && scale.Y > 0.1f && scale.Y < 20f))
            return;
        var screen = new Vector2(parent->ScreenX, parent->ScreenY);
        if (holder == null)
        {
            holder = new OwnHolder { IsVisible = true };
            holder.AttachNode(last, NodePosition.AfterTarget);
        }

        var stage = AtkStage.Instance();
        var under = stage == null || stage->AtkCollisionManager == null ? null : (AtkResNode*)stage->AtkCollisionManager->IntersectingCollisionNode;
        var border = Math.Clamp(look.Border, 0, 6);
        var gap = Math.Clamp(look.Gap, 0, 12);
        UpdateScenario();
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            var node = NodeLab.FindNode(&addon->UldManager, FirstButton + (uint)i);
            var part = NodeLab.ComponentOf(node);
            var picture = part == null ? null : NodeLab.FindNode(&part->UldManager, 5);
            if (picture == null || picture->Type != NodeType.Image || !node->IsVisible())
            {
                foreach (var piece in entry.All)
                    if (piece != null)
                        piece.IsVisible = false;
                continue;
            }

            // The buttons are 32 wide and 30 apart: boxes of 30, the line between two is shared.
            int X(float x) => (int)MathF.Round(screen.X + x * scale.X);
            int left = X(node->X + 1f), right = X(node->X + 31f) + (gap > 0 ? -gap : border);
            int top = (int)MathF.Round(screen.Y + (node->Y + 1f) * scale.Y), bottom = (int)MathF.Round(screen.Y + (node->Y + 31f) * scale.Y) + (gap > 0 ? -gap : border);
            int w = right - left, h = bottom - top;
            if (w < 8 || h < 8)
                continue;
            var over = false;
            for (var up = under; up != null && !over; up = up->ParentNode)
                over = up == node;

            entry.Box ??= Piece();
            var box = new BoxLook(w, h, border, over ? look.HoverColor : look.BackColor, look.LineColor);
            if (entry.BoxShown != box)
            {
                Show(entry.Box, HotbarReskin.DrawSlot(w, h, border, box.Line, box.Back), w, h);
                entry.BoxShown = box;
            }
            Place(entry.Box, left, top, w, h);

            var side = Math.Max(8, (int)MathF.Round(Math.Min(w, h) * Math.Clamp(look.SignPercent, 30, 100) / 100f));
            if (side % 2 != h % 2)
                side--; // exactly in the middle
            entry.Sign ??= Piece();
            var sign = ((int)((AtkImageNode*)picture)->PartId, side, look.SignColor);
            if (sign.Item1 is < 1 or > MenuSigns.Count)
            {
                entry.Sign.IsVisible = entry.Box.IsVisible = false;
                continue; // not one we know: the game's stays
            }
            if (entry.SignShown != sign)
            {
                Show(entry.Sign, MenuSigns.Draw(sign.Item1, side, look.SignColor), side, side);
                entry.SignShown = sign;
            }
            Place(entry.Sign, left + (w - side) / 2, top + (h - side) / 2, side, side);
            HotbarReskin.CopyColors(picture, entry.Sign); // lighter or darker when the game's is
            replaced.Add((nint)picture);

            // Something new: the game's dot pulses by its alpha.
            var around = NodeLab.FindNode(&part->UldManager, 2);
            var dot = NodeLab.FindNode(&part->UldManager, 3);
            var isNew = around != null && dot != null && dot->Type == NodeType.Image && around->IsVisible() && dot->IsVisible();
            if (isNew)
            {
                var small = Math.Max(4, (int)MathF.Round(5f * scale.X));
                entry.Dot ??= Piece();
                Place(entry.Dot, right - border - 2 - small, top + border + 2, small, small);
                Look(entry.Dot, entry.Dot.Position, entry.Dot.Size, 1f, look.NewColor with { W = look.NewColor.W * around->Color.A * dot->Color.A / (255f * 255f) });
                replaced.Add((nint)dot);
            }
            else if (entry.Dot != null)
            {
                entry.Dot.IsVisible = false;
            }
        }
        for (var id = FirstShadow; id <= LastShadow; id++)
        {
            var shadow = NodeLab.FindNode(&addon->UldManager, id);
            if (shadow != null && shadow->Type == NodeType.Image)
                replaced.Add((nint)shadow);
        }

        // Like the others: 30 further than the game's first or last button.
        void UpdateScenario()
        {
            var next = NodeLab.FindNode(&addon->UldManager, plugin.Configuration.ReskinScenario.MenuLeft ? FirstButton : FirstButton + (uint)entries.Length - 1);
            var meteor = plugin.ScenarioWindow.Merged ? plugin.ScenarioSkin.Meteor() : null;
            if (next == null || meteor == null || !next->IsVisible() || plugin.OverlayWindows.Failed)
            {
                HideScenario();
                return;
            }
            var start = next->X + (plugin.Configuration.ReskinScenario.MenuLeft ? -30f : 30f);
            int left = (int)MathF.Round(screen.X + (start + 1f) * scale.X), right = (int)MathF.Round(screen.X + (start + 31f) * scale.X) + (gap > 0 ? -gap : border);
            int top = (int)MathF.Round(screen.Y + (next->Y + 1f) * scale.Y), bottom = (int)MathF.Round(screen.Y + (next->Y + 31f) * scale.Y) + (gap > 0 ? -gap : border);
            int w = right - left, h = bottom - top;
            if (w < 8 || h < 8)
                return;
            if (scenarioZone == null)
            {
                zoneHolder = new TrackerNode(OverlayLayer.BehindUserInterface) { Size = new Vector2(1f) }; // first, so it is cleaned up if attaching fails
                scenarioZone = new CollisionNode { Size = new Vector2(1f), IsVisible = true, ShowClickableCursor = true };
                // The tooltip and the zone have to be there before the window gets our node.
                scenarioTooltip = plugin.ScenarioWindow.Tooltip;
                scenarioZone.TextTooltip = new Lumina.Text.SeStringBuilder().Append(scenarioTooltip).ToReadOnlySeString();
                scenarioZone.AddEvent(AtkEventType.MouseClick, () => scenarioClicked = true);
                scenarioZone.AttachNode(zoneHolder);
                plugin.OverlayWindows.Add(zoneHolder);
            }
            // In screen pixels there.
            if (zoneHolder!.Position != new Vector2(left, top))
                zoneHolder.Position = new Vector2(left, top);
            if (scenarioZone.Size != new Vector2(w, h))
                scenarioZone.Size = new Vector2(w, h);
            zoneHolder.IsVisible = true;
            if (!scenarioZone.IsVisible)
                scenarioZone.IsVisible = true;
            var over = under == (AtkResNode*)scenarioZone.Node;
            var words = plugin.ScenarioWindow.Tooltip;
            if (scenarioTooltip != words)
            {
                scenarioTooltip = words;
                scenarioZone.TextTooltip = new Lumina.Text.SeStringBuilder().Append(words).ToReadOnlySeString();
                if (over)
                    scenarioZone.ShowTextTooltip();
            }

            scenario.Box ??= Piece();
            var box = new BoxLook(w, h, border, over ? look.HoverColor : look.BackColor, look.LineColor);
            if (scenario.BoxShown != box)
            {
                Show(scenario.Box, HotbarReskin.DrawSlot(w, h, border, box.Line, box.Back), w, h);
                scenario.BoxShown = box;
            }
            Place(scenario.Box, left, top, w, h);
            var side = Math.Max(8, (int)MathF.Round(Math.Min(w, h) * Math.Clamp(look.SignPercent, 30, 100) / 100f));
            if (side % 2 != h % 2)
                side--; // exactly in the middle
            scenario.Sign ??= Piece();
            var sign = (ScenarioSign, side, look.SignColor);
            if (scenario.SignShown != sign)
            {
                Show(scenario.Sign, meteor.Draw(JobIconStyle.Sign, side, side, 0, look.SignColor), side, side);
                scenario.SignShown = sign;
            }
            Place(scenario.Sign, left + (w - side) / 2, top + (h - side) / 2, side, side);
        }

        OwnPiece Piece()
        {
            var piece = NewPiece();
            piece.AttachNode(holder!);
            return piece;
        }

        void Show(OwnPiece piece, byte[] pixels, int w, int h)
        {
            // A fresh texture: the piece takes it over, and frees the one it had.
            piece.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(w, h), pixels, "N'yar'pit main menu"));
            piece.TextureSize = new Vector2(w, h);
        }

        void Place(OwnPiece piece, int x, int y, int w, int h)
        {
            Fit(piece, (new Vector2(x, y) - screen) / scale, new Vector2(w, h) / scale, w, h);
            piece.IsVisible = true;
        }
    }

    private void HideScenario()
    {
        foreach (var piece in scenario.All)
            if (piece != null)
                piece.IsVisible = false;
        HideZone();
    }

    private void HideZone()
    {
        if (scenarioZone is { IsVisible: true })
        {
            scenarioZone.HideTextTooltip();
            scenarioZone.IsVisible = false;
        }
    }

    // Before the game works out where everything is on screen.
    private void OnBeforeUpdate(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("MenuSkin.OnBeforeUpdate");
        var look = plugin.Configuration.ReskinMainMenu;
        if (!Plugin.KamiReady || !plugin.Configuration.ReskinEnabled || !look.Enabled)
            return; // OnUpdate puts it back
        try
        {
            var (from, size) = Boxes();
            if (placer.Apply((AtkUnitBase*)args.Addon.Address, look.Place, from + look.AnchorPart() * size))
                plugin.Configuration.Save();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "MenuSkin: moving the window failed.");
        }
    }

    // After the game's update (which works out Alpha_2 again) and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("MenuSkin.OnWindow");
        if (replaced.Count == 0 && hidden.Count == 0)
            return;
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon == null || !addon->IsReady || !addon->IsVisible)
                return;
            BagSkin.HideGamePieces(&addon->UldManager, replaced, hidden, 0);
            hidden.IntersectWith(replaced); // forget those that no longer exist
        }
        catch (Exception ex)
        {
            LogOnce(ex, "MenuSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        replaced.Clear();
        hidden.Clear();
        placer.Forget();
        Remove();
    }

    private void PutBack()
    {
        replaced.Clear();
        try
        {
            var addon = hidden.Count == 0 && !placer.Moved ? null : Addon();
            placer.PutBack(addon);
            if (addon != null)
                BagSkin.HideGamePieces(&addon->UldManager, replaced, hidden, 0);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "MenuSkin: putting the game's pieces back failed.");
        }
        hidden.Clear();
        Remove();
    }

    private void Remove()
    {
        try
        {
            foreach (var entry in entries)
                foreach (var piece in entry.All)
                    if (piece is { Gone: false })
                        piece.Dispose();
            foreach (var piece in scenario.All)
                if (piece is { Gone: false })
                    piece.Dispose();
            if (holder is { Gone: false })
                holder.Dispose();
            HideZone();
            if (zoneHolder != null)
                plugin.OverlayWindows.Remove(zoneHolder);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "MenuSkin: removing pieces failed.");
        }
        holder = null;
        scenarioZone = null;
        zoneHolder = null;
        scenarioClicked = false;
        scenario = new Entry();
        for (var i = 0; i < entries.Length; i++)
            entries[i] = new Entry();
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
