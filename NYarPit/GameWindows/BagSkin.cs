using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using static NYarPit.OwnPieces;

namespace NYarPit;

// Reskin > Bags.
[Serializable]
public class BagLook
{
    public bool Enabled { get; set; } = true;
    public SlotSkinChoice Slots { get; set; } = new(); // drawn by HotbarReskin

    // The buttons for Items, Key Items and the pages.
    public bool Tabs { get; set; } = true;
    public int TabBorder { get; set; } = 1; // in screen pixels
    public Vector4 TabColor { get; set; } = new(0.12f, 0.12f, 0.12f, 1f);
    public Vector4 TabBorderColor { get; set; } = new(0f, 0f, 0f, 1f);
    // Brackets like on our nameplates, sizes in screen pixels: half inside on the selected one, just outside under the mouse.
    public NameplateCorners TabSelectedCorners { get; set; } = new() { Size = 8 };
    public NameplateCorners TabHoverCorners { get; set; } = new() { Size = 8 };

    // The Armoury Chest's icons on both sides (BoardIcons), on the same plates as the buttons.
    public bool Board { get; set; } = true;
    public Vector4 BoardColor { get; set; } = new(0.88f, 0.88f, 0.88f, 1f);

    // The panel around the Armoury Chest's slots, with the border of the buttons.
    public bool Panel { get; set; } = true;
    public Vector4 PanelColor { get; set; } = new(0.12f, 0.12f, 0.12f, 1f);

    // The X: only copied once into Reskin > Windows, which now draws it on every window (WindowSkin).
    public bool Close { get; set; } = true;
    public int CloseSize { get; set; } = 20;
    public int CloseBorder { get; set; } = 1;
    public int CloseRounding { get; set; } = 0;
    public Vector4 CloseColor { get; set; } = new(0.88f, 0.88f, 0.88f, 1f);
    public Vector4 CloseHighlight { get; set; } = new(1f, 0.35f, 0.3f, 1f);
    public Vector4 CloseBack { get; set; } = new(0.12f, 0.12f, 0.12f, 1f);
    public Vector4 CloseBorderColor { get; set; } = new(0f, 0f, 0f, 1f);

    public bool Texts { get; set; } = true;
    public NameplateFont Font { get; set; } = NameplateFont.Overpass;
    public bool Bold { get; set; } = false;
    public int SizePercent { get; set; } = 100;
}

// The bag windows' buttons and texts. The slots are HotbarReskin's, the frame and X WindowSkin's.
//
// Our own pieces sit right beside the game's, in the same part of the window, so they move, fade and close with it.
// What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those that ours replace, like HotbarReskin. A text we
// cannot show (the game's own symbols, Japanese) stays the game's.
public sealed unsafe class BagSkin : IDisposable
{
    private const int NewTextsPerFrame = 3, NewTextsMs = 10;
    private const uint MostNodeId = 1_000_000; // higher ones are other plugins' pieces, and ours
    private const string SignSheet = "ui/uld/Inventory.tex";

    private const float BoardSign = 30f; // of 40
    private const uint PanelId = 122, PanelTitleId = 121; // ArmouryBoard.uld

    // Tab: Items, Key Items, pages. Toggle: the small bags' single button. Button: one with a text. Board: the Armoury Chest's icons. Panel: the one around its slots.
    private enum Kind { Text, Tab, Toggle, Button, Board, Panel }

    // A game piece that gets ours. Other: hidden together with it.
    private readonly record struct Found(Kind Kind, nint Node, nint Part, bool Shown, nint Other = 0);

    private readonly record struct PlateLook(int W, int H, int Border, Vector4 Back, Vector4 Line);

    private sealed class Entry
    {
        public OwnPiece? Piece, Sign;
        public CornerPieces? Corners;
        public PlateLook? Look;
        public (int Picture, int Side, Vector4 Color)? SignShown; // Armoury Chest
        public OwnText? Text;
        public byte[] Raw = [];
        public string Words = "";
        // The text as it was when ours was last updated. Null: ours does not show, or is not right yet.
        public TextSeen? Last;

        public bool AnyGone => Piece is { Gone: true } || Sign is { Gone: true } || Corners is { AnyGone: true } || Text is { AnyGone: true };
    }

    // Everything a text of ours depends on, besides its words.
    private readonly record struct TextSeen(uint Color, uint Edge, byte Size, byte Alignment, TextFlags Flags, Vector4 Box, HotbarReskin.Tint Tint, NameplateFont Font, bool Bold, int Percent);

    private sealed class WindowState
    {
        public long Frame; // when Replaced was last filled
        public readonly Dictionary<nint, Entry> Entries = []; // by the game piece
        public readonly HashSet<nint> Replaced = [], Hidden = [];
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly Dictionary<string, WindowState> windows = BagWindows.All.ToDictionary(name => name, _ => new WindowState());
    private readonly HashSet<string> loggedErrors = [];
    private long frameNumber;

    public BagSkin(Plugin plugin)
    {
        this.plugin = plugin;
        foreach (var name in BagWindows.All)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, name, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, name, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnClosing);
        }
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        foreach (var (name, window) in windows)
        {
            PutBack(name, window);
            RemoveAll(window);
        }
        texts.Dispose();
    }

    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (!windows.TryGetValue(args.AddonName, out var window))
            return;
        window.Replaced.Clear();
        window.Hidden.Clear();
        RemoveAll(window);
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("BagSkin.OnUpdate");
        frameNumber++;
        if (BagSpeedTest.Paused)
            return;
        var started = BagSpeedTest.Start();
        UpdateAll();
        BagSpeedTest.Stop("bag texts and buttons, update", started);
    }

    private void UpdateAll()
    {
        texts.NewFrame(NewTextsPerFrame, NewTextsMs);
        var look = plugin.Configuration.ReskinBags;
        var on = Plugin.KamiReady && plugin.Configuration.ReskinEnabled && look.Enabled && !BagSpeedTest.RestOff;
        foreach (var (name, window) in windows)
        {
            if (!on && window.Entries.Count == 0)
            {
                window.Replaced.Clear();
                continue;
            }
            var addon = on ? BagWindows.Window(name) : null;
            if (addon == null)
            {
                window.Replaced.Clear();
                RemoveAll(window);
                continue;
            }
            // Closed bags stay in memory: so do our pieces, and opening them again shows ours at once.
            if (!addon->IsVisible)
                continue;
            try
            {
                Update(name, window, addon, look);
            }
            catch (Exception ex)
            {
                LogOnce(ex, $"BagSkin: {name} failed.");
                window.Replaced.Clear();
                RemoveAll(window);
            }
        }
    }

    private void Update(string name, WindowState window, AtkUnitBase* addon, BagLook look)
    {
        // First all of them, then the changes: a new piece moves the game's list.
        var found = new List<Found>();
        Collect(&addon->UldManager, true, 0, look, found);
        if (look.Tabs && (name == "Inventory" || name == "InventoryEvent"))
            CollectToggle(addon, found);
        AtkTextNode* titleLook = null;
        if (name == BagWindows.Armoury)
        {
            var panel = NodeLab.FindNode(&addon->UldManager, PanelId);
            if (look.Panel && panel != null && panel->Type == NodeType.NineGrid)
                found.Add(new Found(Kind.Panel, (nint)panel, 0, panel->IsVisible()));
            var frame = addon->WindowNode == null ? null : addon->WindowNode->Component;
            var title = frame == null ? null : NodeLab.FindNode(&frame->UldManager, 3);
            if (title != null && title->Type == NodeType.Text)
                titleLook = (AtkTextNode*)title;
        }

        var stage = AtkStage.Instance();
        var under = stage == null || stage->AtkCollisionManager == null ? null : (AtkResNode*)stage->AtkCollisionManager->IntersectingCollisionNode;
        window.Replaced.Clear();
        var seen = new HashSet<nint>();
        foreach (var item in found)
        {
            seen.Add(item.Node);
            if (window.Entries.TryGetValue(item.Node, out var entry) && entry.AnyGone)
            {
                Remove(window, item.Node);
                entry = null;
            }
            if (!item.Shown)
            {
                if (entry != null)
                    Hide(entry);
                continue;
            }
            if (entry == null)
                window.Entries[item.Node] = entry = new Entry();

            var node = (AtkResNode*)item.Node;
            var ours = item.Kind switch
            {
                Kind.Text => UpdateText(entry, (AtkTextNode*)node, titleLook != null && node->NodeId == PanelTitleId ? titleLook : (AtkTextNode*)node, look),
                Kind.Panel => UpdatePanel(entry, node, look),
                Kind.Board => UpdateBoard(entry, node, item, under, look),
                _ => UpdateTab(entry, node, item, under, look, name),
            };
            if (!ours)
            {
                Hide(entry);
                continue;
            }
            window.Replaced.Add(item.Node);
            if (item.Other != 0)
                window.Replaced.Add(item.Other);
        }
        foreach (var node in window.Entries.Keys.Where(n => !seen.Contains(n)).ToList())
            Remove(window, node);
        window.Hidden.UnionWith(window.Replaced);
        window.Frame = frameNumber;
    }

    // ---------- What is in a window ----------

    private static void Collect(AtkUldManager* manager, bool shown, int depth, BagLook look, List<Found> found)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || node->NodeId >= MostNodeId)
                continue;
            if (node->Type == NodeType.Text)
            {
                if (look.Texts)
                    found.Add(new Found(Kind.Text, (nint)node, 0, shown && node->IsVisible()));
                continue;
            }
            var part = NodeLab.ComponentOf(node);
            if (part == null || depth >= 4)
                continue;
            var visible = shown && node->IsVisible();
            var type = part->GetComponentType();
            if (type == ComponentType.RadioButton && !(look.Board && CollectBoard(part, visible, found)) && look.Tabs)
                CollectTab(part, visible, found);
            if (type == ComponentType.Button && look.Tabs)
                CollectButton(part, visible, found);
            Collect(&part->UldManager, visible, depth + 1, look, found);
        }
    }

    // Two backgrounds, normal and selected: ours goes in front of both, behind the text or sign.
    private static void CollectTab(AtkComponentBase* part, bool shown, List<Found> found)
    {
        AtkResNode* front = null;
        AtkResNode* back = null;
        for (var i = 0; i < part->UldManager.NodeListCount; i++)
        {
            var node = part->UldManager.NodeList[i];
            if (node == null || node->Type != NodeType.NineGrid)
                continue;
            if (front == null || node->NodeId < front->NodeId)
            {
                back = front;
                front = node;
            }
            else
            {
                back = node;
            }
        }
        if (front != null && back != null)
        {
            found.Add(new Found(Kind.Tab, (nint)front, (nint)part, shown, (nint)back));
            return;
        }
        // The pages of the small retainer window: a number on one square picture (#3).
        var picture = NodeLab.FindNode(&part->UldManager, 3);
        if (front == null && picture != null && picture->Type == NodeType.Image && picture->Width == 24)
            found.Add(new Found(Kind.Tab, (nint)picture, (nint)part, shown));
    }

    // The Armoury Chest: a number (in #2), the icon #5 (in #4) and the golden background #6.
    private static bool CollectBoard(AtkComponentBase* part, bool shown, List<Found> found)
    {
        var icon = NodeLab.FindNode(&part->UldManager, 5);
        var back = NodeLab.FindNode(&part->UldManager, 6);
        if (icon == null || back == null || icon->Type != NodeType.Image || back->Type != NodeType.Image || icon->Width != 40 || back->Width != 60)
            return false;
        found.Add(new Found(Kind.Board, (nint)back, (nint)part, shown, (nint)icon));
        return true;
    }

    // The game's long buttons, like Entrust Duplicates of the retainers: one background (#3) and a text (#2).
    private static void CollectButton(AtkComponentBase* part, bool shown, List<Found> found)
    {
        var back = NodeLab.FindNode(&part->UldManager, 3);
        var text = NodeLab.FindNode(&part->UldManager, 2);
        if (back != null && text != null && back->Type == NodeType.NineGrid && text->Type == NodeType.Text && back->Height == 28)
            found.Add(new Found(Kind.Button, (nint)back, (nint)part, shown));
    }

    // The smallest form of the bags: one button (#13) that goes to the key items, and there back to the items. One picture.
    private static void CollectToggle(AtkUnitBase* addon, List<Found> found)
    {
        var node = NodeLab.FindNode(&addon->UldManager, 13);
        var part = NodeLab.ComponentOf(node);
        var picture = part == null || part->GetComponentType() != ComponentType.Button ? null : NodeLab.FindNode(&part->UldManager, 2);
        if (picture != null && picture->Type == NodeType.Image)
            found.Add(new Found(Kind.Toggle, (nint)picture, (nint)part, node->IsVisible()));
    }

    // ---------- Ours ----------

    private static bool UpdateTab(Entry entry, AtkResNode* node, Found item, AtkResNode* under, BagLook look, string name)
    {
        var part = (AtkComponentBase*)item.Part;
        var parent = node->ParentNode;
        if (part->OwnerNode == null || parent == null)
            return false;
        // The game's overlap a bit: ours are narrower, so there is a gap between them, with room for the brackets.
        var size = new Vector2(part->OwnerNode->AtkResNode.Width, part->OwnerNode->AtkResNode.Height);
        var corner = item.Kind == Kind.Tab && size.X > 30f ? new Vector2(6f, 1f) : new Vector2(3f, 2f);
        if (item.Kind == Kind.Button)
            size.Y = 26f; // the rest is the game's shadow
        if (PlaceOf(parent, corner, size - 2f * corner) is not { } place)
            return false;

        var selected = item.Kind == Kind.Tab && ((AtkComponentRadioButton*)part)->IsSelected;
        PlateAndCorners(entry, node, place, look, selected, under != null && under->ParentNode == parent, true);
        if (item.Kind != Kind.Toggle)
            return true;

        // The game's own sign from the same file: the bag with ! (key items), or the plain bag.
        if (entry.Sign == null)
        {
            entry.Sign = new OwnPiece { IsVisible = false, WrapMode = WrapMode.Stretch, Size = new Vector2(22f) };
            entry.Sign.TexturePath = SignSheet;
            entry.Sign.TextureCoordinates = new Vector2(name == "Inventory" ? 0f : 44f, 218f);
            entry.Sign.TextureSize = new Vector2(22f);
            entry.Sign.AttachNode((AtkResNode*)entry.Piece!.Node, NodePosition.AfterTarget);
        }
        entry.Sign.Position = new Vector2(MathF.Round((size.X - 22f) / 2f), MathF.Round((size.Y - 22f) / 2f));
        HotbarReskin.CopyColors(node, entry.Sign);
        entry.Sign.IsVisible = true;
        return true;
    }

    // False: our icon is not ready yet.
    private static bool UpdateBoard(Entry entry, AtkResNode* back, Found item, AtkResNode* under, BagLook look)
    {
        var parent = back->ParentNode;
        var icon = (AtkImageNode*)item.Other;
        var holder = icon->AtkResNode.ParentNode;
        if (parent == null || holder == null)
            return false;
        // Left ones have their number on the left, right ones on the right; the icon is on the other side.
        var corner = new Vector2(holder->X > 10f ? 6f : 8f, 3f);
        var size = new Vector2(46f, 42f);
        if (PlaceOf(parent, corner, size) is not { } place)
            return false;
        var inHolder = corner + (size - new Vector2(BoardSign)) / 2f - new Vector2(holder->X, holder->Y);
        if (PlaceOf(holder, inHolder, new Vector2(BoardSign)) is not { } signPlace)
            return false;

        var wanted = ((int)icon->PartId, signPlace.W, look.BoardColor);
        if (entry.SignShown != wanted)
        {
            if (BoardIcons.Draw(wanted.Item1, wanted.W, wanted.BoardColor) is not { } drawn)
                return false;
            if (entry.Sign == null)
            {
                entry.Sign = NewPiece(); // first, so it is cleaned up if attaching fails
                entry.Sign.IsVisible = false;
                entry.Sign.AttachNode(&icon->AtkResNode, NodePosition.AfterTarget);
            }
            entry.Sign.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(wanted.W, wanted.W), drawn, "N'yar'pit armoury"));
            entry.Sign.TextureSize = new Vector2(wanted.W, wanted.W);
            entry.SignShown = wanted;
        }
        Fit(entry.Sign!, signPlace.Position, new Vector2(signPlace.Size.X), signPlace.W, signPlace.W);
        HotbarReskin.CopyColors(&icon->AtkResNode, entry.Sign!);
        entry.Sign!.IsVisible = true;

        var selected = ((AtkComponentRadioButton*)item.Part)->IsSelected;
        // The game darkens its background on those not selected: ours always looks the same.
        PlateAndCorners(entry, back, place, look, selected, under != null && under->ParentNode == parent, false);
        return true;
    }

    // The visible part of the game's panel inside its picture: 6 from the left and right, 3 from the top, 9 from the bottom.
    private static bool UpdatePanel(Entry entry, AtkResNode* panel, BagLook look)
    {
        var size = new Vector2(panel->Width - 12f, panel->Height - 12f);
        if (panel->ParentNode == null || size.X < 10f || size.Y < 10f || PlaceOf(panel->ParentNode, new Vector2(panel->X + 6f, panel->Y + 3f), size) is not { } place)
            return false;
        var wanted = new PlateLook(place.W, place.H, Math.Clamp(look.TabBorder, 0, 6), look.PanelColor, look.TabBorderColor);
        Plate(entry, panel, wanted, place, false, () => HotbarReskin.DrawSlot(wanted.W, wanted.H, wanted.Border, wanted.Line, wanted.Back));
        return true;
    }

    private static void PlateAndCorners(Entry entry, AtkResNode* node, PixelPlace place, BagLook look, bool selected, bool hovered, bool gameColors)
    {
        var wanted = new PlateLook(place.W, place.H, Math.Clamp(look.TabBorder, 0, 6), look.TabColor, look.TabBorderColor);
        Plate(entry, node, wanted, place, gameColors, () => HotbarReskin.DrawSlot(wanted.W, wanted.H, wanted.Border, wanted.Line, wanted.Back));
        var corners = selected ? look.TabSelectedCorners : look.TabHoverCorners;
        if (corners.Show && (selected || hovered))
        {
            // Counted in screen pixels from the button's corner, so they are as sharp as its border.
            entry.Corners ??= new CornerPieces(node);
            entry.Corners.Layout(place.Position, place.Size.X / place.W, Vector2.Zero, new Vector2(place.W, place.H), selected, corners);
        }
        else
        {
            entry.Corners?.Hide();
        }
    }

    private static void Plate(Entry entry, AtkResNode* node, PlateLook wanted, PixelPlace place, bool gameColors, Func<byte[]> draw)
    {
        if (entry.Piece == null)
        {
            entry.Piece = NewPiece(); // first, so it is cleaned up if attaching fails
            entry.Piece.IsVisible = false;
            entry.Piece.AttachNode(node, NodePosition.AfterTarget);
        }
        if (entry.Look != wanted)
        {
            // A fresh texture: the piece takes it over, and frees the one it had.
            entry.Piece.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(wanted.W, wanted.H), draw(), "N'yar'pit bags"));
            entry.Piece.TextureSize = new Vector2(wanted.W, wanted.H);
            entry.Look = wanted;
        }
        Fit(entry.Piece, place.Position, place.Size, place.W, place.H);
        if (gameColors)
            HotbarReskin.CopyColors(node, entry.Piece);
        else
            entry.Piece.AddColor = Vector3.Zero;
        WithoutTint(entry.Piece, TintAround(node->ParentNode));
        // The game fades between its two backgrounds; ours is always there.
        entry.Piece.Alpha = 1f;
        entry.Piece.IsVisible = true;
    }

    private readonly record struct PixelPlace(Vector2 Position, Vector2 Size, int W, int H);

    // A box inside parent, moved to whole screen pixels so its border is sharp. Null: the place on screen is not known yet.
    private static PixelPlace? PlaceOf(AtkResNode* parent, Vector2 corner, Vector2 size)
    {
        var scale = new Vector2(parent->Transform.M11, parent->Transform.M22);
        if (!(scale.X > 0.1f && scale.X < 20f && scale.Y > 0.1f && scale.Y < 20f))
            return null;
        var (position, box, w, h) = Pixels(new Vector2(parent->ScreenX, parent->ScreenY), scale, corner, size);
        return new PixelPlace(position, box, w, h);
    }

    public static (Vector2 Position, Vector2 Size, int W, int H) Pixels(Vector2 screen, Vector2 scale, Vector2 corner, Vector2 size)
    {
        var from = screen + corner * scale;
        from = new Vector2(MathF.Round(from.X), MathF.Round(from.Y));
        var (w, h) = (Math.Max(4, (int)MathF.Round(size.X * scale.X)), Math.Max(4, (int)MathF.Round(size.Y * scale.Y)));
        return ((from - screen) / scale, new Vector2(w, h) / scale, w, h);
    }

    // style: the text whose colors and outline it gets (the category above the Armoury Chest's slots looks like the window's title).
    // False: the game's text stays.
    private bool UpdateText(Entry entry, AtkTextNode* node, AtkTextNode* style, BagLook look)
    {
        var raw = node->NodeText.AsSpan();
        if (!raw.SequenceEqual(entry.Raw))
        {
            entry.Raw = raw.ToArray();
            entry.Words = WordsOf(entry.Raw);
            entry.Last = null;
        }
        if (entry.Words == "" || look.Font == NameplateFont.Axis || node->AtkResNode.ScaleX != 1f || node->AtkResNode.ScaleY != 1f)
            return false;

        var now = new TextSeen(style->TextColor.RGBA, style->EdgeColor.RGBA, node->FontSize, node->AlignmentFontType, style->TextFlags,
            new Vector4(node->AtkResNode.X, node->AtkResNode.Y, node->AtkResNode.Width, node->AtkResNode.Height), HotbarReskin.TintOf(&node->AtkResNode), look.Font, look.Bold, look.SizePercent);
        if (entry.Last == now)
            return true; // nothing has changed: ours is still right
        entry.Last = null;
        BagSpeedTest.Count("bag texts redone");

        if (entry.Text == null)
        {
            entry.Text = NewText(); // first, so it is cleaned up if attaching fails
            // Behind all others in the list, like its picture: AutoRetainer finds "Entrust Duplicates" by its number in the window.
            entry.Text.AttachNode(&node->AtkResNode, NodePosition.AfterAllSiblings);
        }
        var size = SizeOf(node->FontSize, node->FontType is FontType.TrumpGothic or FontType.Jupiter or FontType.JupiterLarge, look.SizePercent);
        var (position, box, alignment) = BoxOf(new Vector2(node->AtkResNode.X, node->AtkResNode.Y), new Vector2(node->AtkResNode.Width, node->AtkResNode.Height), (int)node->AlignmentType, node->FontSize);
        var outlined = (style->TextFlags & (TextFlags.Edge | TextFlags.Emboss | TextFlags.Glare)) != 0;
        // Glare: the orange glow of "66/140". Black like the item amounts (the owner's choice).
        var outline = (style->TextFlags & TextFlags.Glare) != 0 ? new Vector4(0f, 0f, 0f, 1f) : outlined ? ColorOf(style->EdgeColor.R, style->EdgeColor.G, style->EdgeColor.B, style->EdgeColor.A) : Vector4.Zero;
        var color = ColorOf(style->TextColor.R, style->TextColor.G, style->TextColor.B, style->TextColor.A);
        var width = texts.Update(entry.Text, position, box, 1f, alignment, entry.Words, size, look.Font, look.Bold, color, outline);
        // Nothing for a few frames instead of the game's text, see ButtonSkin.
        if (entry.Text.IsWaiting)
            return true;
        // Not in our font, or it waits too long.
        if (width <= 0f || entry.Text.Picture is not { Gone: false, IsVisible: true } picture)
            return false;
        HotbarReskin.CopyColors(&node->AtkResNode, picture);
        // An older drawing may still show until the new one is ready.
        if (entry.Text.PictureLook == new PictureLook(entry.Words, look.Font, size, look.Bold, color, outline))
            entry.Last = now;
        return true;
    }

    private static Vector4 ColorOf(byte r, byte g, byte b, byte a) => new Vector4(r, g, b, a) / 255f;

    // The letters of the game's title fonts are much narrower: as large as those, ours would be too wide.
    public static int SizeOf(int size, bool titleFont, int percent) => Math.Clamp((int)MathF.Round(size * (titleFont ? 0.75f : 1f) * percent / 100f), 6, 64);

    // The game has nine alignments, our texts are in the middle of a box: so a box as high as one line. alignment: 0 to 8, by row.
    public static (Vector2 Position, Vector2 Size, AlignmentType Alignment) BoxOf(Vector2 position, Vector2 size, int alignment, int fontSize)
    {
        var line = MathF.Round(fontSize * 1.5f);
        var column = (alignment % 3) switch { 0 => AlignmentType.Left, 1 => AlignmentType.Center, _ => AlignmentType.Right };
        return (alignment / 3) switch
        {
            0 => (position, new Vector2(size.X, line), column),
            1 => (position, size, column),
            _ => (position + new Vector2(0f, size.Y - line), new Vector2(size.X, line), column),
        };
    }

    // Nothing for what we do not show: icons inside the text, or several lines.
    public static string WordsOf(byte[] raw)
    {
        if (raw.Length == 0)
            return "";
        var text = SeString.Parse(GameLanguage.WithoutBreaks(raw));
        var words = text.TextValue;
        return text.Payloads.Any(p => p.Type == PayloadType.Icon) || words.Contains('\n') || words.Contains('\r') ? "" : words.Trim();
    }

    // ---------- The game's pieces ----------

    // After the game's update (which works out Alpha_2 again) and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("BagSkin.OnWindow");
        if (!windows.TryGetValue(args.AddonName, out var window) || (window.Replaced.Count == 0 && window.Hidden.Count == 0))
            return;
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (!FadingWindows.MayBeDrawn(addon))
                return; // not drawn: put back or hidden again when it shows
            var started = BagSpeedTest.Start();
            // Found earlier in this same frame, and nothing to put back: no need to look through the window again.
            if (window.Frame == frameNumber && window.Hidden.Count == window.Replaced.Count)
            {
                foreach (var node in window.Replaced)
                    ((AtkResNode*)node)->Alpha_2 = 0;
            }
            else
            {
                HideGamePieces(&addon->UldManager, window.Replaced, window.Hidden, 0);
                window.Hidden.IntersectWith(window.Replaced); // forget those that no longer exist
            }
            BagSpeedTest.Stop("bag texts and buttons, hide the game's", started);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "BagSkin: hiding the game's pieces failed.");
        }
    }

    private void PutBack(string name, WindowState window)
    {
        window.Replaced.Clear();
        try
        {
            var addon = window.Hidden.Count == 0 ? null : BagWindows.Window(name);
            if (addon != null)
                HideGamePieces(&addon->UldManager, window.Replaced, window.Hidden, 0);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "BagSkin: putting the game's pieces back failed.");
        }
        window.Hidden.Clear();
    }

    // Looks through the window every time: only pieces that are really there are ever written to.
    public static void HideGamePieces(AtkUldManager* manager, HashSet<nint> replaced, HashSet<nint> hidden, int depth, uint mostNodeId = MostNodeId)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || node->NodeId >= mostNodeId)
                continue;
            if (replaced.Contains((nint)node))
            {
                hidden.Add((nint)node);
                node->Alpha_2 = 0;
            }
            else if (hidden.Remove((nint)node) && node->Alpha_2 == 0)
            {
                var around = node->ParentNode == null ? 255 : node->ParentNode->Alpha_2;
                node->Alpha_2 = (byte)(node->Color.A * around / 255);
            }
            var part = NodeLab.ComponentOf(node);
            if (part != null && depth < 4)
                HideGamePieces(&part->UldManager, replaced, hidden, depth + 1, mostNodeId);
        }
    }

    // ---------- Cleaning up ----------

    private static void Hide(Entry entry)
    {
        if (entry.Piece is { Gone: false })
            entry.Piece.IsVisible = false;
        if (entry.Sign is { Gone: false })
            entry.Sign.IsVisible = false;
        entry.Corners?.Hide();
        entry.Text?.Hide();
        entry.Last = null;
    }

    private void RemoveAll(WindowState window)
    {
        foreach (var node in window.Entries.Keys.ToList())
            Remove(window, node);
    }

    private void Remove(WindowState window, nint node)
    {
        if (!window.Entries.Remove(node, out var entry))
            return;
        try
        {
            entry.Text?.DisposeAll();
            entry.Corners?.DisposeAll();
            if (entry.Sign is { Gone: false })
                entry.Sign.Dispose();
            if (entry.Piece is { Gone: false })
                entry.Piece.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "BagSkin: removing pieces failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
