using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// Reskin > Hotbar > Position and size: one hotbar. Our own values, next to the game's: Edit HUD never changes them.
[Serializable]
public class HotbarPlace
{
    public bool Enabled { get; set; }
    // The values below were copied from the game's hotbar once, so switching it on changes nothing at first.
    public bool Filled { get; set; }
    // The middle of the hotbar, from the middle of the screen, in pixels.
    public int X { get; set; }
    public int Y { get; set; }
    public int Scale { get; set; } = 100;
    public int PerRow { get; set; } = 12;
    // Before the scale. The game's: 40 wide and high, 5 apart.
    public int IconWidth { get; set; } = 40;
    public int IconHeight { get; set; } = 40;
    public int SpacingX { get; set; } = 5;
    public int SpacingY { get; set; } = 5;
}

// Moves and resizes the BUTTONS of hotbars 1 to 10, inside their window. The window's own values (what Edit HUD moves, scales and
// saves) are never touched: so Edit HUD cannot change our settings, and ours never end up in the game's. Wherever the window
// goes, the buttons are put back on our places.
//
// Clicks: the game only looks at a window's buttons while the mouse is inside the window: the place of its top piece (read in
// its code, and asked in the running game, 2026-12-17). So when our buttons are not all inside it, the top piece goes along
// with them, like in WindowPlacer, and is made larger if it has to be. Hotbars do not block what is under them.
//
// What it writes: X, Y, ScaleX and ScaleY of the 12 buttons, the window's top piece, the padlock, the hotbar number and its click zone. On buttons
// that are not square also of their texts, so letters keep their shape. The game's values are remembered, and written back
// when switched off and in Dispose. If the game writes new ones (another shape in Edit HUD), those are remembered instead.
//
// Timing: before the window's update, so that the game itself works out where everything is on screen. The game's shapes are
// an animation, which may write its places again during that update: then right after it, places on screen included.
public sealed unsafe class HotbarLayout : IDisposable
{
    // Inside a button of 72x72: the icon.
    private const float ZoneMargin = 4f; // a button's click zone is that much larger than the icon, on each side
    private static readonly Vector2 IconCorner = new(16f, 17f);
    private const float IconSide = 40f;
    private static readonly uint[] InnerTexts = [8, 9, 10]; // cost and countdown, unknown, charges

    private record struct Place(float X, float Y, float ScaleX, float ScaleY);

    private sealed class Moved
    {
        public int Hotbar;
        public Place Game, Ours;
    }

    private readonly Plugin plugin;
    private readonly Dictionary<nint, Moved> moved = new();
    private readonly HashSet<int> placed = new();      // hotbars we may have moved: only those need putting back
    private readonly HashSet<nint> seenPieces = new(); // used again by every Apply
    private readonly HashSet<int> textsMoved = new();  // hotbars whose texts were once unstretched: only those need a look when square
    private readonly HashSet<string> loggedErrors = new();

    public HotbarLayout(Plugin plugin)
    {
        this.plugin = plugin;
        for (var i = 1; i <= HotbarSlots.Normal; i++)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreUpdate, HotbarSlots.WindowOf(i), OnHotbar);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, HotbarSlots.WindowOf(i), OnHotbar);
        }
    }

    // Must run on the game's main thread (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(OnHotbar);
        for (var hotbar = 1; hotbar <= HotbarSlots.Normal && moved.Count > 0; hotbar++)
        {
            try
            {
                var addon = HotbarSlots.Window(hotbar);
                if (addon != null)
                    Restore(hotbar, addon);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, $"HotbarLayout: putting hotbar {hotbar} back failed.");
            }
        }
        moved.Clear();
    }

    private HotbarPlace? PlaceOf(int hotbar)
    {
        var config = plugin.Configuration;
        if (!config.HotbarLooksEnabled || hotbar < 1 || hotbar > config.ReskinHotbarPlaces.Length)
            return null;
        var place = config.ReskinHotbarPlaces[hotbar - 1];
        return place is { Enabled: true, Filled: true } ? place : null;
    }

    // How a button is stretched, the smaller side = 1. (1, 1): square.
    public Vector2 StretchOf(int hotbar) => PlaceOf(hotbar) is { } place ? StretchOf(PixelsOf(place).Icon) : Vector2.One;

    private static Vector2 StretchOf(Vector2 icon) => icon / MathF.Min(icon.X, icon.Y);

    // For our own texts inside buttons: undoes the stretch.
    public Vector2 TextFix(int hotbar) => Vector2.One / StretchOf(hotbar);

    // ---------- Where everything goes ----------

    private static (Vector2 Icon, Vector2 Gap) PixelsOf(HotbarPlace place)
    {
        var scale = Math.Clamp(place.Scale, 20, 400) / 100f;
        return (new Vector2(MathF.Max(8f, MathF.Round(Math.Clamp(place.IconWidth, 10, 200) * scale)), MathF.Max(8f, MathF.Round(Math.Clamp(place.IconHeight, 10, 200) * scale))),
            new Vector2(MathF.Round(Math.Clamp(place.SpacingX, -20, 400) * scale), MathF.Round(Math.Clamp(place.SpacingY, -20, 400) * scale)));
    }

    // The icon of button `index` (0 to 11) on screen, in whole pixels.
    public static (Vector2 Corner, Vector2 Size) IconOnScreen(HotbarPlace place, int index, Vector2 screenMiddle)
    {
        var (icon, gap) = PixelsOf(place);
        var perRow = Math.Clamp(place.PerRow, 1, 12);
        var rows = (12 + perRow - 1) / perRow;
        var whole = new Vector2(perRow, rows) * icon + new Vector2(perRow - 1, rows - 1) * gap;
        var first = screenMiddle + new Vector2(place.X, place.Y) - whole / 2f;
        first = new Vector2(MathF.Round(first.X), MathF.Round(first.Y));
        return (first + new Vector2(index % perRow, index / perRow) * (icon + gap), icon);
    }

    // The other way around: settings that give what the game shows. corners: of the icons on screen.
    public static void FillFrom(HotbarPlace place, Vector2 first, Vector2 last, Vector2 step, float scale, int perRow, Vector2 screenMiddle)
    {
        place.IconWidth = place.IconHeight = (int)IconSide;
        place.Scale = Math.Clamp((int)MathF.Round(scale * 100f), 20, 400);
        place.PerRow = Math.Clamp(perRow, 1, 12);
        // A single row or column has no second step: the game's distance.
        place.SpacingX = step.X > 0 ? (int)MathF.Round(step.X / scale - IconSide) : 5;
        place.SpacingY = step.Y > 0 ? (int)MathF.Round(step.Y / scale - IconSide) : 5;
        var middle = (first + last + new Vector2(IconSide * scale)) / 2f - screenMiddle;
        place.X = (int)MathF.Round(middle.X);
        place.Y = (int)MathF.Round(middle.Y);
        place.Filled = true;
    }

    public static Vector2 ScreenMiddle()
    {
        var stage = AtkStage.Instance();
        return stage == null ? Vector2.Zero : new Vector2(MathF.Round(stage->ScreenSize.Width / 2f), MathF.Round(stage->ScreenSize.Height / 2f));
    }

    // Copies the game's own place and size into the settings. False: the hotbar is not on screen.
    public bool CopyFromGame(int hotbar, HotbarPlace place)
    {
        try
        {
            var addon = HotbarSlots.Window(hotbar);
            if (addon == null || !addon->IsVisible)
                return false;
            var corners = new List<Vector2>();
            var scale = 1f;
            var root = addon->RootNode;
            if (root == null || !(root->Transform.M11 > 0.1f))
                return false;
            var gameRoot = GamePlace(root); // ours may be elsewhere
            foreach (var id in HotbarSlots.NodeIds(addon))
            {
                var node = NodeLab.FindNode(&addon->UldManager, id);
                var around = node == null ? null : node->ParentNode;
                if (around == null || around->ParentNode != root)
                    return false;
                var game = GamePlace(node);
                var zoom = around->ScaleX * gameRoot.ScaleX;
                var aroundCorner = CornerOf(root, gameRoot) + CornerOf(around, Read(around)) * gameRoot.ScaleX;
                corners.Add(aroundCorner + (CornerOf(node, game) + IconCorner * game.ScaleX) * zoom);
                scale = game.ScaleX * zoom;
            }
            if (corners.Count != 12)
                return false;

            var perRow = ((AddonActionBarX*)addon)->ActionBarLayout switch
            {
                ActionBarLayout.Layout6X2 => 6,
                ActionBarLayout.Layout4X3 => 4,
                ActionBarLayout.Layout3X4 => 3,
                ActionBarLayout.Layout2X6 => 2,
                ActionBarLayout.Layout1X12 => 1,
                _ => 12,
            };
            var step = new Vector2(perRow > 1 ? corners[1].X - corners[0].X : 0f, perRow < 12 ? corners[perRow].Y - corners[0].Y : 0f);
            FillFrom(place, corners[0], corners[11], step, scale, perRow, ScreenMiddle());
            return true;
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"HotbarLayout: reading hotbar {hotbar} failed.");
            return false;
        }
    }

    // ---------- Writing ----------

    private void OnHotbar(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("HotbarLayout.OnHotbar");
        try
        {
            var hotbar = HotbarSlots.HotbarOf(args.AddonName);
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (hotbar == 0 || hotbar > HotbarSlots.Normal || addon == null)
                return;
            FillWhenShown(hotbar);
            if (PlaceOf(hotbar) is { } place)
            {
                placed.Add(hotbar);
                Apply(hotbar, addon, place, type == AddonEvent.PostUpdate);
            }
            else if (placed.Contains(hotbar))
            {
                Restore(hotbar, addon);
                placed.Remove(hotbar);
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "HotbarLayout failed.");
        }
    }

    // Ticked while the hotbar was hidden: starts from the game's place as soon as it shows.
    private void FillWhenShown(int hotbar)
    {
        var config = plugin.Configuration;
        if (!config.HotbarLooksEnabled || hotbar > config.ReskinHotbarPlaces.Length || config.ReskinHotbarPlaces[hotbar - 1] is not { Enabled: true, Filled: false } place)
            return;
        if (CopyFromGame(hotbar, place))
            config.Save();
    }

    private void Apply(int hotbar, AtkUnitBase* addon, HotbarPlace place, bool afterUpdate)
    {
        Span<nint> buttons = stackalloc nint[12];
        if (HotbarSlots.ButtonNodes(addon, buttons) != 12)
            return;
        for (var i = 0; i < 12; i++)
        {
            var node = (AtkResNode*)buttons[i];
            // Not worked out yet (a window just made): the next frame.
            if (node == null || node->ParentNode == null || !(node->ParentNode->Transform.M11 > 0.1f) || !(node->ParentNode->Transform.M22 > 0.1f))
                return;
        }

        var seen = seenPieces;
        seen.Clear();
        var middle = ScreenMiddle();
        var stretch = StretchOf(PixelsOf(place).Icon);
        if (stretch != Vector2.One)
            textsMoved.Add(hotbar);
        var texts = textsMoved.Contains(hotbar);
        KeepClickable(hotbar, addon->RootNode, place, middle, afterUpdate, seen);

        // Where the game has its first and last button (their own places inside the window), and where ours are.
        var gameFirst = new Vector2(float.MaxValue);
        var gameLast = new Vector2(float.MinValue);
        var ourFirst = new Vector2(float.MaxValue);
        var ourLast = new Vector2(float.MinValue);

        for (var i = 0; i < 12; i++)
        {
            var node = (AtkResNode*)buttons[i];
            var around = node->ParentNode;
            var zoom = new Vector2(around->Transform.M11, around->Transform.M22);
            var (corner, size) = IconOnScreen(place, i, middle);
            var scale = size / IconSide / zoom;
            var inside = (corner - new Vector2(around->ScreenX, around->ScreenY)) / zoom - IconCorner * scale;

            var game = GamePlace(node);
            gameFirst = Vector2.Min(gameFirst, new Vector2(game.X, game.Y));
            gameLast = Vector2.Max(gameLast, new Vector2(game.X, game.Y));
            ourFirst = Vector2.Min(ourFirst, inside);
            ourLast = Vector2.Max(ourLast, inside);

            Put(hotbar, node, inside, scale, afterUpdate, seen);
            if (texts)
                UnstretchTexts(hotbar, node, stretch, afterUpdate, seen);
        }

        // The padlock and the number keep their distance to the nearest end of the hotbar.
        var ourScale = new Vector2(MathF.Min(((AtkResNode*)buttons[0])->ScaleX, ((AtkResNode*)buttons[0])->ScaleY));
        var gameScale = GamePlace((AtkResNode*)buttons[0]).ScaleX;
        var ratio = gameScale > 0.01f ? ourScale / gameScale : ourScale;
        var bar = (AddonActionBarX*)addon;
        // The buttons have a container of their own; these are placed in the window itself.
        var container = ((AtkResNode*)buttons[0])->ParentNode;
        foreach (var address in (ReadOnlySpan<nint>)[(nint)bar->PadlockNode, (nint)bar->HotbarNumIconNode, (nint)bar->HotbarNumIconCollisionNode])
        {
            var node = (AtkResNode*)address;
            if (node == null || seen.Contains(address))
                continue;
            // Only those beside the container: a part of another one moves with it.
            if (node->ParentNode != container->ParentNode)
                continue;
            var game = GamePlace(node);
            var origin = new Vector2(container->X, container->Y);
            var at = new Vector2(game.X, game.Y) - origin;
            var to = new Vector2(Follow(at.X, gameFirst.X, gameLast.X, ourFirst.X, ourLast.X, ratio.X), Follow(at.Y, gameFirst.Y, gameLast.Y, ourFirst.Y, ourLast.Y, ratio.Y)) + origin;
            Put(hotbar, node, to, new Vector2(game.ScaleX, game.ScaleY) * ratio, afterUpdate, seen);
        }

        // Pieces that no longer exist (window made again): forget them, never write to their old address. Once per frame is enough.
        if (!afterUpdate)
            Forget(hotbar, seen);
    }

    // The window's top piece, around all our buttons. The buttons are placed on screen again after the update, so they do not
    // move with it. Left alone while the game's own place already has them all.
    private void KeepClickable(int hotbar, AtkResNode* root, HotbarPlace place, Vector2 middle, bool afterUpdate, HashSet<nint> seen)
    {
        if (root == null || root->Width == 0 || root->Height == 0)
            return;
        if (afterUpdate)
        {
            if (moved.ContainsKey((nint)root))
                seen.Add((nint)root);
            return;
        }
        var game = GamePlace(root);
        var scale = new Vector2(game.ScaleX, game.ScaleY);
        if (!(scale.X > 0.1f) || !(scale.Y > 0.1f))
            return;
        var (first, size) = IconOnScreen(place, 0, middle);
        var last = first + size;
        for (var i = 1; i < 12; i++)
            last = Vector2.Max(last, IconOnScreen(place, i, middle).Corner + size);
        var margin = size * (ZoneMargin / IconSide);
        if (!WindowPlacer.EditingHud && WindowFor(CornerOf(root, game), new Vector2(root->Width, root->Height) * scale, first - margin, last + margin) is { } ours)
        {
            Put(hotbar, root, ours.Corner, scale * ours.Larger, false, seen);
        }
        else if (moved.Remove((nint)root, out var piece))
        {
            Write(root, NewGame(piece, Read(root)));
        }
    }

    // Null: the window has the buttons already. Else its new corner, and how many times larger.
    public static (Vector2 Corner, float Larger)? WindowFor(Vector2 corner, Vector2 size, Vector2 first, Vector2 last)
    {
        if (first.X >= corner.X && first.Y >= corner.Y && last.X <= corner.X + size.X && last.Y <= corner.Y + size.Y)
            return null;
        var needed = last - first + new Vector2(2f);
        var larger = MathF.Max(1f, MathF.Max(needed.X / size.X, needed.Y / size.Y));
        var to = (first + last - size * larger) / 2f;
        return (new Vector2(MathF.Floor(to.X), MathF.Floor(to.Y)), larger);
    }

    private static float Follow(float at, float gameFirst, float gameLast, float ourFirst, float ourLast, float ratio)
        => at >= gameLast && gameLast > gameFirst ? ourLast + (at - gameLast) * ratio : ourFirst + (at - gameFirst) * ratio;

    // Letters on a stretched button keep their shape: each text stays at the same side of the button.
    private void UnstretchTexts(int hotbar, AtkResNode* button, Vector2 stretch, bool afterUpdate, HashSet<nint> seen)
    {
        var whole = NodeLab.ComponentOf(button);
        var part = whole == null ? null : NodeLab.ComponentOf(NodeLab.FindNode(&whole->UldManager, 3));
        if (part == null)
            return;
        Unstretch(hotbar, NodeLab.FindNode(&whole->UldManager, 2), IconCorner, stretch, afterUpdate, seen); // the key
        var inside = HotbarSlots.Inside(part);
        if (inside == null)
            return;
        foreach (var id in InnerTexts)
            Unstretch(hotbar, NodeLab.FindNode(&inside->UldManager, id), new Vector2(4f, 3f), stretch, afterUpdate, seen);
    }

    // icon: the icon's corner, as this text's place is counted.
    private void Unstretch(int hotbar, AtkResNode* text, Vector2 icon, Vector2 stretch, bool afterUpdate, HashSet<nint> seen)
    {
        if (text == null || (stretch == Vector2.One && !moved.ContainsKey((nint)text)))
            return;
        var game = GamePlace(text);
        var corner = new Vector2(game.X, game.Y);
        var size = new Vector2(text->Width * game.ScaleX, text->Height * game.ScaleY);
        var fix = Vector2.One / stretch;
        var side = Vector2.Clamp((corner + size / 2f - icon) / IconSide, Vector2.Zero, Vector2.One);
        Put(hotbar, text, corner + size * (Vector2.One - fix) * side, new Vector2(game.ScaleX, game.ScaleY) * fix, afterUpdate, seen);
    }

    // corner: where the piece's top left should be. A piece grows around its own origin, so X and Y differ from that.
    private void Put(int hotbar, AtkResNode* node, Vector2 corner, Vector2 scale, bool afterUpdate, HashSet<nint> seen)
    {
        var address = (nint)node;
        seen.Add(address);
        var now = Read(node);
        if (!moved.TryGetValue(address, out var piece))
            moved[address] = piece = new Moved { Hotbar = hotbar, Game = now, Ours = now };
        else
            piece.Game = NewGame(piece, now);

        var ours = new Place(corner.X - node->OriginX * (1f - scale.X), corner.Y - node->OriginY * (1f - scale.Y), scale.X, scale.Y);
        piece.Ours = ours;
        if (now == ours)
            return;
        Write(node, ours);
        if (afterUpdate)
            PlaceOnScreen(node, node->ParentNode);
    }

    // Values that are not ours any more were written by the game.
    private static Place NewGame(Moved piece, Place now) => new(
        now.X != piece.Ours.X ? now.X : piece.Game.X,
        now.Y != piece.Ours.Y ? now.Y : piece.Game.Y,
        now.ScaleX != piece.Ours.ScaleX ? now.ScaleX : piece.Game.ScaleX,
        now.ScaleY != piece.Ours.ScaleY ? now.ScaleY : piece.Game.ScaleY);

    private Place GamePlace(AtkResNode* node)
    {
        var now = Read(node);
        return moved.TryGetValue((nint)node, out var piece) ? NewGame(piece, now) : now;
    }

    private static Vector2 CornerOf(AtkResNode* node, Place place)
        => new(place.X + node->OriginX * (1f - place.ScaleX), place.Y + node->OriginY * (1f - place.ScaleY));

    private static Place Read(AtkResNode* node) => new(node->X, node->Y, node->ScaleX, node->ScaleY);

    // The game's own functions: they also mark the piece as changed, so the game works out its place on screen again.
    private static void Write(AtkResNode* node, Place place)
    {
        node->SetPositionFloat(place.X, place.Y);
        node->SetScale(place.ScaleX, place.ScaleY);
    }

    private void Restore(int hotbar, AtkUnitBase* addon)
    {
        foreach (var node in PiecesOf(addon))
        {
            if (!moved.Remove(node, out var piece))
                continue;
            Write((AtkResNode*)node, NewGame(piece, Read((AtkResNode*)node)));
        }
        Forget(hotbar, []);
        textsMoved.Remove(hotbar);
    }

    private void Forget(int hotbar, HashSet<nint> seen)
    {
        List<nint>? gone = null;
        foreach (var (address, piece) in moved)
            if (piece.Hotbar == hotbar && !seen.Contains(address))
                (gone ??= []).Add(address);
        foreach (var address in gone ?? [])
            moved.Remove(address);
    }

    // Everything we may have moved in a window, looked up again.
    private static List<nint> PiecesOf(AtkUnitBase* addon)
    {
        var bar = (AddonActionBarX*)addon;
        var result = new List<nint> { (nint)addon->RootNode, (nint)bar->PadlockNode, (nint)bar->HotbarNumIconNode, (nint)bar->HotbarNumIconCollisionNode };
        foreach (var id in HotbarSlots.NodeIds(addon))
        {
            var button = NodeLab.FindNode(&addon->UldManager, id);
            var whole = NodeLab.ComponentOf(button);
            if (whole == null)
                continue;
            result.Add((nint)button);
            result.Add((nint)NodeLab.FindNode(&whole->UldManager, 2));
            var inside = HotbarSlots.Inside(NodeLab.ComponentOf(NodeLab.FindNode(&whole->UldManager, 3)));
            if (inside == null)
                continue;
            foreach (var text in InnerTexts)
                result.Add((nint)NodeLab.FindNode(&inside->UldManager, text));
        }
        result.RemoveAll(p => p == nint.Zero);
        return result;
    }

    // After the window's update the game has already worked out the places on screen (like on nameplates): done again for this
    // piece and everything inside it. Turned pieces are left to the game's next update.
    private static void PlaceOnScreen(AtkResNode* node, AtkResNode* around, int depth = 0)
    {
        if (around == null || depth > 12 || node->Rotation != 0f)
            return;
        node->Transform.M11 = around->Transform.M11 * node->ScaleX;
        node->Transform.M22 = around->Transform.M22 * node->ScaleY;
        node->ScreenX = around->ScreenX + (node->X + node->OriginX * (1f - node->ScaleX)) * around->Transform.M11;
        node->ScreenY = around->ScreenY + (node->Y + node->OriginY * (1f - node->ScaleY)) * around->Transform.M22;

        var component = NodeLab.ComponentOf(node);
        if (component != null)
        {
            // Its outermost pieces; what is inside those follows from them.
            var pieces = &component->UldManager;
            for (var i = 0; i < pieces->NodeListCount; i++)
            {
                var child = pieces->NodeList[i];
                if (child != null && child != node && (child == pieces->RootNode || child->ParentNode == null || child->ParentNode == node))
                    PlaceOnScreen(child, node, depth + 1);
            }
            return;
        }
        for (var child = node->ChildNode; child != null; child = child->PrevSiblingNode)
            PlaceOnScreen(child, node, depth + 1);
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
