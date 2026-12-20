using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using static NYarPit.OwnPieces;

namespace NYarPit;

// Reskin > Windows. Borders and sizes in screen pixels.
[Serializable]
public class WindowLook
{
    public bool Enabled { get; set; } = true;

    public bool Frame { get; set; } = true;
    public int Border { get; set; } = 1;
    public Vector4 BackColor { get; set; } = new(0.19f, 0.19f, 0.19f, 1f);
    public Vector4 TitleColor { get; set; } = new(0.14f, 0.14f, 0.14f, 1f);
    public Vector4 BorderColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 ActiveBorderColor { get; set; } = new(0.45f, 0.45f, 0.45f, 1f); // the window you are using

    public bool Close { get; set; } = true;
    public int CloseSize { get; set; } = 20;
    public int CloseBorder { get; set; } = 1;
    public int CloseRounding { get; set; } = 0;
    public Vector4 CloseColor { get; set; } = new(0.88f, 0.88f, 0.88f, 1f);
    public Vector4 CloseHighlight { get; set; } = new(1f, 0.35f, 0.3f, 1f);
    public Vector4 CloseBack { get; set; } = new(0.12f, 0.12f, 0.12f, 1f);
    public Vector4 CloseBorderColor { get; set; } = new(0f, 0f, 0f, 1f);

    public bool DutyBarInside { get; set; } = true; // DutyFinderBar
    public bool TeleportShortcuts { get; set; } = true; // TeleportShortcuts
    public int TicketTextSize { get; set; } = 9; // how many tickets, on their icon
    public DebuffTextAnchor TicketTextAnchor { get; set; } = DebuffTextAnchor.BottomRight;
    public int TicketTextX { get; set; } = 0;
    public int TicketTextY { get; set; } = 0;

    public WindowButtonLook Inside { get; set; } = new(); // ButtonSkin
    public TooltipLook Tooltips { get; set; } = new();    // TooltipSkin
    public CharacterLook Character { get; set; } = new(); // CharacterSkin
    public MapLook Map { get; set; } = new();             // MapSkin
    public TownLook Town { get; set; } = new();           // TownSkin

    // Windows that keep the game's look (the game's own names for them). An array: a saved list would be added to the default.
    public string[] Skip { get; set; } = [];
}

// The frame, background and X of the game's windows.
//
// Nearly every normal window (about 480) has its own copy of the same window part, with the same 12 or 13 pieces in it (read in
// the .uld files). Only a part with exactly those pieces gets our frame: tooltips, menus, the map and windows with a frame of
// their own keep the game's. Our pieces sit inside that part, in front of the game's background and behind the title.
//
// What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those that ours replace, like BagSkin.
public sealed unsafe class WindowSkin : IDisposable
{
    // The glamour plates: a frame with colored art of its own.
    public const string Plates = "MiragePrismMiragePlate";
    public const string Connecting = "TitleConnect"; // "Connecting to the ... data center."
    private const string Sharing = "ConfigShareMain";
    private const float PlatesSide = 8f, PlatesTitle = 28f;

    private const uint MostNodeId = 1_000_000; // higher ones are other plugins' pieces, and ours
    private const int NewWindowsPerFrame = 4;

    // The visible part of the game's frame inside its picture (WindowA_BgNormal), and the title's height.
    private const float Side = 6f, Top = 6f, Bottom = 14f, TitleHeight = 30f;

    // Back to front.
    private enum Piece { Back, Title, Line, Above, Below, Left, Right }

    private struct Parts
    {
        public AtkResNode* Grid, ActiveGrid, Gradation, TitleLine, TitleText; // the normal frame, or all null
        public AtkResNode* Cross; // the X's picture
        public AtkResNode* Ring;  // the round plate behind it, in some windows
        public AtkResNode* Art, MoreArt, Glass, Rim; // what else lies on the background of the strategy boards
        public bool DarkTitle;    // made for a light frame: we write it again in light letters
        public (float Side, float Top, float Bottom, float Title) Edge; // the invisible part around the frame, and the height of the title strip
        public bool HasCross; // the game shows its X
    }

    private readonly record struct Seen(Vector2 Position, Vector2 Scale, int W, int H, int TitleH, int Border, Vector4 Back, Vector4 Title, Vector4 Line, Vector3 Tint);

    private readonly record struct CrossLook(int Side, int Border, int Rounding, Vector4 Sign, Vector4 Back, Vector4 Line);

    private sealed class Entry
    {
        public string Name = "";
        public nint Part; // the window part our pieces are in
        public readonly OwnPiece?[] Frame = new OwnPiece?[Enum.GetValues<Piece>().Length];
        public Seen? Last;
        public OwnPiece? Cross;
        public OwnText? Title; // where the game's title is dark on light art
        public byte[]? TitleShown;
        public CrossLook? CrossShown;
        // Ours shows now, and: the game's has been hidden by us.
        public bool FrameOn, CrossOn, FrameHidden, CrossHidden;
        // Just opened: the game's are hidden while ours are on their way, for at most this many frames more.
        public int Fresh;
        public bool WantsFrame, WantsCross;
        public bool HideFrame => FrameOn || (Fresh > 0 && WantsFrame);
        public bool HideCross => CrossOn || (Fresh > 0 && WantsCross);

        public bool AnyGone => Cross is { Gone: true } || Title is { Gone: true } || Array.Exists(Frame, p => p is { Gone: true });
    }

    private readonly Plugin plugin;
    private readonly Dictionary<nint, Entry> entries = []; // by window
    private readonly HashSet<string> listening = [];
    private readonly HashSet<string> loggedErrors = [];

    // For the settings: the windows on screen now whose frame we can replace.
    public IReadOnlyList<string> OnScreen { get; private set; } = [];

    public WindowSkin(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += OnUpdate;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, OnFirstDraw);
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnFirstDraw);
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        RemoveAll(true);
    }

    private static AtkUnitManager* Manager()
    {
        var manager = RaptureAtkUnitManager.Instance();
        return manager == null ? null : &manager->AtkUnitManager;
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("WindowSkin.OnUpdate");
        var look = plugin.Configuration.ReskinWindows;
        if (!Plugin.KamiReady || !plugin.Configuration.ReskinEnabled || !look.Enabled)
        {
            RemoveAll();
            OnScreen = [];
            return;
        }
        try
        {
            var manager = Manager();
            if (manager == null)
                return;
            var stage = AtkStage.Instance();
            var under = stage == null || stage->AtkCollisionManager == null ? null : (AtkResNode*)stage->AtkCollisionManager->IntersectingCollisionNode;
            var names = new List<string>();
            var newLeft = NewWindowsPerFrame;
            var units = manager->AllLoadedUnitsList.Entries;
            var count = Math.Min((int)manager->AllLoadedUnitsList.Count, units.Length);
            for (var i = 0; i < count; i++)
            {
                var addon = units[i].Value;
                if (addon != null && addon->IsVisible && addon->IsReady)
                    CopiedLines.Report(addon);
                // Closed windows that stay in memory keep our pieces: opening them again shows ours at once.
                if (addon == null || addon->WindowNode == null || !addon->IsVisible || !addon->IsReady)
                    continue;
                Update(addon, look, under, names, ref newLeft);
            }
            OnScreen = names;
        }
        catch (Exception ex)
        {
            LogOnce(ex, "WindowSkin: update failed.");
        }
    }

    private void Update(AtkUnitBase* addon, WindowLook look, AtkResNode* under, List<string> names, ref int newLeft)
    {
        var key = (nint)addon;
        var parts = Find(addon);
        if (parts.Grid == null && parts.Cross == null)
            return;
        // Once per window: its real pieces, to find out why ours does not fit it.
        if (parts.Grid == null && loggedErrors.Add("pieces " + addon->NameString))
            Plugin.Log.Information($"WindowSkin pieces of {addon->NameString}: {PiecesOf(addon)}");
        var part = (nint)addon->WindowNode->Component;
        var name = addon->NameString;
        if (parts.Grid != null)
            names.Add(name);

        if (entries.TryGetValue(key, out var entry) && (entry.AnyGone || entry.Part != part || entry.Name != name))
        {
            Remove(key);
            entry = null;
        }
        // Adding pieces now could crash the game: it keeps its own look.
        if ((entry == null || !listening.Contains(name)) && (CopiedLines.Unsafe(addon) || newLeft-- <= 0))
            return;
        if (entry == null || !listening.Contains(name))
        {
            // Before anything of ours goes in: we must hear about it when the game takes this window apart.
            if (listening.Add(name))
            {
                Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, name, OnWindow);
                Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, name, OnWindow);
                Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnClosing);
            }
            if (entry == null)
                entries[key] = entry = new Entry { Name = name, Part = part };
        }

        try
        {
            var wanted = !look.Skip.Contains(name);
            var canAdd = !CopiedLines.Unsafe(addon);
            entry.FrameOn = wanted && look.Frame && (canAdd || entry.Frame[^1] != null) && parts.Grid != null && UpdateFrame(entry, parts, look);
            if (!entry.FrameOn)
                HideFrame(entry);
            entry.CrossOn = wanted && look.Close && (canAdd || entry.Cross != null) && parts.HasCross && UpdateCross(entry, parts.Cross, under, look);
            if (!entry.CrossOn && entry.Cross is { Gone: false })
                entry.Cross.IsVisible = false;
            if (entry.FrameOn || !entry.WantsFrame)
                entry.Fresh = 0; // ours is there
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"WindowSkin: {name} failed.");
            entry.Fresh = 0;
            entry.FrameOn = entry.CrossOn = false;
            HideFrame(entry);
            if (entry.Cross is { Gone: false })
                entry.Cross.IsVisible = false;
        }
    }

    // ---------- What is in a window ----------

    private static Parts Find(AtkUnitBase* addon)
    {
        var parts = new Parts { Edge = (Side, Top, Bottom, TitleHeight) };
        var component = NodeLab.ComponentOf((AtkResNode*)addon->WindowNode);
        if (component == null || component->GetComponentType() != ComponentType.Window)
            return parts;

        const int most = 15;
        var nodes = stackalloc AtkResNode*[most + 1];
        for (var i = 0; i <= most; i++)
            nodes[i] = null;
        var highest = 0u;
        for (var i = 0; i < component->UldManager.NodeListCount; i++)
        {
            var node = component->UldManager.NodeList[i];
            if (node == null || node->NodeId >= MostNodeId)
                continue;
            highest = Math.Max(highest, node->NodeId);
            if (node->NodeId <= most)
                nodes[node->NodeId] = node;
        }

        if (highest == 9 && addon->NameString == Plates)
        {
            FindPlates(nodes, ref parts);
            return parts;
        }

        // #7 = the X, a button with one picture of 28x28. Also in many windows with another frame.
        var isBoards = highest == 15 && Array.IndexOf(TofuSkin.Windows, addon->NameString) >= 0;
        var crossId = (highest == 11 && addon->NameString == Sharing) || isBoards ? 6 : 7;
        var button = NodeLab.ComponentOf(nodes[crossId]);
        if (button != null && button->GetComponentType() == ComponentType.Button)
        {
            var picture = NodeLab.FindNode(&button->UldManager, 2);
            if (picture == null) // windows made with KamiToolKit (ours, other plugins'): another number
                picture = FirstImage(&button->UldManager);
            if (picture != null && picture->Type == NodeType.Image && picture->Width == 28)
            {
                parts.Cross = picture;
                parts.HasCross = nodes[crossId]->IsVisible() && picture->IsVisible() && (nodes[2] == null || nodes[2]->Type != NodeType.Res || nodes[2]->IsVisible());
            }
        }

        if (highest is 10 or 11)
            FindSmall(addon, (int)highest, nodes, ref parts);

        // A message at the title screen: one background (#2), no title, no X. Its visible part is 2 smaller all around (measured).
        if (highest == 3 && addon->NameString == Connecting && Is(nodes[2], NodeType.NineGrid))
        {
            parts.Edge = (2f, 2f, 2f, 0f);
            parts.Grid = parts.Gradation = nodes[2];
            return parts;
        }

        // The strategy boards (recorded 2026-12-18): back to front #13 the background, #12 a color, #11 a large faint picture, #9 a shine
        // at the top, #8 the edge, #7 the line, #3 the title.
        if (isBoards && Is(nodes[13], NodeType.NineGrid) && Is(nodes[12], NodeType.Image) && Is(nodes[11], NodeType.Image)
            && Is(nodes[9], NodeType.NineGrid) && Is(nodes[8], NodeType.NineGrid) && Is(nodes[7], NodeType.NineGrid) && Is(nodes[2], NodeType.Res) && Is(nodes[3], NodeType.Text))
        {
            parts.Edge = (1f, 1f, 1f, 30f);
            parts.Grid = parts.Gradation = nodes[13];
            parts.Art = nodes[12];
            parts.MoreArt = nodes[11];
            parts.Glass = nodes[9];
            parts.Rim = nodes[8];
            parts.DarkTitle = true;
            parts.TitleLine = nodes[7];
            parts.TitleText = nodes[2]->IsVisible() ? nodes[3] : null;
            return parts;
        }

        // The normal frame. 13 pieces: with a line (#8) under the title; 12: without.
        if (highest is not (12 or 13))
            return parts;
        var first = (int)highest - 4; // the gradation, then the two frames, then the two click zones
        // Piece #1 of the files, the container, is the window part itself in game: not in the list.
        if (Is(nodes[2], NodeType.Res) && Is(nodes[3], NodeType.Text) && Is(nodes[4], NodeType.Text)
            && NodeLab.ComponentOf(nodes[5]) != null && NodeLab.ComponentOf(nodes[6]) != null && button != null
            && (highest == 12 || Is(nodes[8], NodeType.NineGrid))
            && Is(nodes[first], NodeType.Image) && Is(nodes[first + 1], NodeType.NineGrid) && Is(nodes[first + 2], NodeType.NineGrid)
            && Is(nodes[first + 3], NodeType.Collision) && Is(nodes[first + 4], NodeType.Collision))
        {
            parts.Gradation = nodes[first];
            parts.ActiveGrid = nodes[first + 1];
            parts.Grid = nodes[first + 2];
            parts.TitleLine = highest == 13 ? nodes[8] : null;
            parts.TitleText = nodes[2]->IsVisible() ? nodes[3] : null;
        }
        // The same without the gradation but with the line, seen in this window only (recorded 2026-12-18).
        else if (highest == 12 && addon->NameString == "PvpProfile" && Is(nodes[2], NodeType.Res) && Is(nodes[3], NodeType.Text)
            && Is(nodes[8], NodeType.NineGrid) && Is(nodes[9], NodeType.NineGrid) && Is(nodes[10], NodeType.NineGrid) && Is(nodes[11], NodeType.Collision))
        {
            parts.ActiveGrid = nodes[9];
            parts.Grid = parts.Gradation = nodes[10];
            parts.TitleLine = nodes[8];
            parts.TitleText = nodes[2]->IsVisible() ? nodes[3] : null;
        }
        return parts;
    }

    // Three plain frames without a picture of their own, from the owner's recordings (2026-12-19). Each only for its window: others
    // could have the same pieces and artwork.
    private static void FindSmall(AtkUnitBase* addon, int highest, AtkResNode** nodes, ref Parts parts)
    {
        if (!Is(nodes[9], NodeType.NineGrid) || !Is(nodes[2], NodeType.Res) && !Is(nodes[3], NodeType.Res))
            return;
        switch (addon->NameString, highest)
        {
            // WindowB, #8 = the line, #3 = the title.
            case ("LicenseViewer", 11) when Is(nodes[8], NodeType.NineGrid) && Is(nodes[3], NodeType.Text):
                parts.Edge = (2f, 2f, 2f, 30f);
                parts.Grid = parts.Gradation = nodes[9];
                parts.TitleLine = nodes[8];
                parts.TitleText = nodes[2]->IsVisible() ? nodes[3] : null;
                break;
            // DawnWindow: the share codes of the strategy boards, from their layout files.
            case (TofuSkin.Import or TofuSkin.Export, 11) when Is(nodes[8], NodeType.NineGrid) && Is(nodes[3], NodeType.Text):
                parts.Edge = (2f, 2f, 2f, 30f);
                parts.Grid = parts.Gradation = nodes[9];
                parts.TitleLine = nodes[8];
                parts.TitleText = nodes[2]->IsVisible() ? nodes[3] : null;
                break;
            // WebLauncherWindow, #8 = the same with a glow while in use, #4 = the title in group #3.
            case (Sharing, 11) when Is(nodes[8], NodeType.NineGrid) && Is(nodes[4], NodeType.Text) && Is(nodes[3], NodeType.Res):
                parts.Edge = (3f, 3f, 3f, 30f);
                parts.Grid = parts.Gradation = nodes[9];
                parts.ActiveGrid = nodes[8];
                parts.TitleText = nodes[3]->IsVisible() ? nodes[4] : null;
                break;
            // The normal frame without a title; the golden one is outside of this part (#14).
            case ("PlayGuide", 10) when Is(nodes[8], NodeType.Image) && Is(nodes[10], NodeType.Collision):
                parts.Grid = nodes[9];
                parts.Gradation = nodes[8];
                var golden = NodeLab.FindNode(&addon->UldManager, 14);
                parts.ActiveGrid = Is(golden, NodeType.NineGrid) && golden->Width == nodes[9]->Width && golden->Height == nodes[9]->Height ? golden : null;
                break;
        }
    }

    // #7 = the art, #6 = the line under the title, #5 = the X (picture #2, round plate #3), #3 = the title, #4 = the subtitle (MiragePrismPlate.uld).
    private static void FindPlates(AtkResNode** nodes, ref Parts parts)
    {
        var button = NodeLab.ComponentOf(nodes[5]);
        if (!Is(nodes[2], NodeType.Res) || !Is(nodes[3], NodeType.Text) || !Is(nodes[4], NodeType.Text) || button == null
            || !Is(nodes[6], NodeType.NineGrid) || !Is(nodes[7], NodeType.NineGrid) || !Is(nodes[8], NodeType.Collision) || !Is(nodes[9], NodeType.Collision))
            return;
        parts.DarkTitle = true;
        parts.Edge = (PlatesSide, PlatesSide, PlatesSide, PlatesTitle);
        parts.Grid = parts.Gradation = nodes[7];
        parts.TitleLine = nodes[6];
        parts.TitleText = nodes[2]->IsVisible() ? nodes[3] : null;
        var picture = NodeLab.FindNode(&button->UldManager, 2);
        if (!Is(picture, NodeType.Image) || picture->Width != 28)
            return;
        parts.Cross = picture;
        parts.Ring = NodeLab.FindNode(&button->UldManager, 3);
        parts.HasCross = nodes[5]->IsVisible() && picture->IsVisible() && nodes[2]->IsVisible();
    }

    // The one drawn first: ours comes after the game's.
    private static AtkResNode* FirstImage(AtkUldManager* manager)
    {
        const int most = 16;
        var node = manager->RootNode;
        for (var i = 0; i < most && node != null && node->NextSiblingNode != null; i++)
            node = node->NextSiblingNode;
        for (var i = 0; i < most && node != null; i++, node = node->PrevSiblingNode)
            if (node->Type == NodeType.Image)
                return node;
        return null;
    }

    private static string PiecesOf(AtkUnitBase* addon)
    {
        var text = "";
        var manager = &addon->WindowNode->Component->UldManager;
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            text += node == null ? " null" : $" #{node->NodeId}t{(ushort)node->Type}({node->X},{node->Y} {node->Width}x{node->Height} v{(node->IsVisible() ? 1 : 0)} a{node->Color.A})";
        }
        return text;
    }

    private static bool Is(AtkResNode* node, NodeType type) => node != null && node->Type == type;

    // ---------- Ours ----------

    // False: the place on screen is not known yet.
    private static bool UpdateFrame(Entry entry, Parts parts, WindowLook look)
    {
        var grid = parts.Grid;
        var parent = grid->ParentNode;
        if (parent == null)
            return false;
        var scale = new Vector2(parent->Transform.M11, parent->Transform.M22);
        var (side, top, bottom, titleSize) = parts.Edge;
        var size = new Vector2(grid->Width - 2f * side, grid->Height - top - bottom);
        if (!(scale.X > 0.1f && scale.X < 20f && scale.Y > 0.1f && scale.Y < 20f) || size.X < 8f || size.Y < 8f)
            return false;
        var (position, _, w, h) = BagSkin.Pixels(new Vector2(parent->ScreenX, parent->ScreenY), scale, new Vector2(grid->X + side, grid->Y + top), size);

        // The game shows its golden frame on the window you are using, and we only ever change Alpha_2, never Color.A.
        var active = parts.ActiveGrid != null && parts.ActiveGrid->IsVisible() && parts.ActiveGrid->Color.A > 0;
        var hasTitle = parts.TitleText != null && parts.TitleText->IsVisible() && ((AtkTextNode*)parts.TitleText)->NodeText.AsSpan().Length > 0;
        var titleHeight = hasTitle ? Math.Min((int)MathF.Round(titleSize * scale.Y), h) : 0;
        var tint = TintAround(parent);
        var now = new Seen(position, scale, w, h, titleHeight, Math.Clamp(look.Border, 0, 10), look.BackColor, look.TitleColor, active ? look.ActiveBorderColor : look.BorderColor, tint);
        if (parts.DarkTitle && hasTitle)
            UpdateTitle(entry, (AtkTextNode*)parts.TitleText);
        else if (entry.Title is { Gone: false })
            entry.Title.IsVisible = false;
        if (entry.Last == now)
            return true; // nothing has changed: ours is still right

        for (var i = 0; i < entry.Frame.Length; i++)
        {
            if (entry.Frame[i] != null)
                continue;
            var piece = entry.Frame[i] = NewPiece(); // first, so it is cleaned up if attaching fails
            piece.IsVisible = false;
            // In front of the game's background, each in front of the one before, all behind the title and buttons.
            piece.AttachNode(i == 0 ? parts.Gradation : (AtkResNode*)entry.Frame[i - 1]!.Node, NodePosition.AfterTarget);
        }

        // Everything counted in screen pixels from the corner of the visible part; the border goes around it.
        void Put(Piece which, int x, int y, int width, int height, Vector4 color)
        {
            var piece = entry.Frame[(int)which]!;
            var show = width > 0 && height > 0 && color.W > 0f;
            if (show)
            {
                Look(piece, position + new Vector2(x, y) / scale, new Vector2(width, height), 1f, color);
                piece.Scale = Vector2.One / scale;
                WithoutTint(piece, tint);
            }
            piece.IsVisible = show;
        }

        var border = now.Border;
        Put(Piece.Back, 0, titleHeight, w, h - titleHeight, look.BackColor);
        Put(Piece.Title, 0, 0, w, titleHeight - 1, look.TitleColor);
        Put(Piece.Line, 0, titleHeight - 1, w, titleHeight > 0 ? 1 : 0, look.BorderColor);
        Put(Piece.Above, -border, -border, w + 2 * border, border, now.Line);
        Put(Piece.Below, -border, h, w + 2 * border, border, now.Line);
        Put(Piece.Left, -border, 0, border, h, now.Line);
        Put(Piece.Right, w, 0, border, h, now.Line);
        entry.Last = now;
        return true;
    }

    // The game's title again, with the colors of a normal window's (rows 2 and 7 of the game's UIColor, read in their layout files).
    private static void UpdateTitle(Entry entry, AtkTextNode* text)
    {
        if (entry.Title == null)
        {
            entry.Title = NewText(); // first, so it is cleaned up if attaching fails
            entry.Title.IsVisible = false;
            entry.Title.AttachNode(&text->AtkResNode, NodePosition.AfterTarget);
        }
        var raw = text->NodeText.AsSpan();
        if (entry.TitleShown == null || !raw.SequenceEqual(entry.TitleShown))
        {
            entry.TitleShown = raw.ToArray();
            entry.Title.String = new Lumina.Text.ReadOnly.ReadOnlySeString(entry.TitleShown);
            entry.Title.FontType = text->FontType;
            entry.Title.FontSize = text->FontSize;
            entry.Title.LineSpacing = text->LineSpacing;
            entry.Title.AlignmentType = text->AlignmentType;
            entry.Title.TextFlags = TextFlags.Emboss;
            entry.Title.TextColor = UiColor(2, new Vector4(0.93f, 0.93f, 0.93f, 1f));
            entry.Title.TextOutlineColor = UiColor(7, new Vector4(0f, 0f, 0f, 1f));
        }
        var node = &text->AtkResNode;
        entry.Title.Position = new Vector2(node->X, node->Y);
        entry.Title.Size = new Vector2(node->Width, node->Height);
        entry.Title.IsVisible = true;
    }

    private static Vector4 UiColor(uint row, Vector4 otherwise)
    {
        if (!Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.UIColor>().TryGetRow(row, out var color))
            return otherwise;
        var c = color.Dark; // RRGGBBAA
        return new Vector4(c >> 24, c >> 16 & 0xFF, c >> 8 & 0xFF, 255f) / 255f;
    }

    private static bool UpdateCross(Entry entry, AtkResNode* picture, AtkResNode* under, WindowLook look)
    {
        var parent = picture->ParentNode;
        if (parent == null)
            return false;
        var scale = new Vector2(parent->Transform.M11, parent->Transform.M22);
        if (!(scale.X > 0.1f && scale.X < 20f && scale.Y > 0.1f && scale.Y < 20f))
            return false;
        var side = Math.Clamp(look.CloseSize, 10, 28);
        var corner = new Vector2(picture->X, picture->Y) + new Vector2((28f - side) / 2f);
        var (position, _, pixels, _) = BagSkin.Pixels(new Vector2(parent->ScreenX, parent->ScreenY), scale, corner, new Vector2(side));

        if (entry.Cross == null)
        {
            entry.Cross = NewPiece(); // first, so it is cleaned up if attaching fails
            entry.Cross.IsVisible = false;
            entry.Cross.AttachNode(picture, NodePosition.AfterTarget);
        }
        var sign = under != null && under->ParentNode == parent ? look.CloseHighlight : look.CloseColor;
        var wanted = new CrossLook(pixels, Math.Clamp(look.CloseBorder, 0, 6), look.CloseRounding, sign, look.CloseBack, look.CloseBorderColor);
        if (entry.CrossShown != wanted)
        {
            // A fresh texture: the piece takes it over, and frees the one it had.
            var drawn = MinimapIcons.DrawButton(MinimapButton.Close, pixels, wanted.Border, wanted.Rounding, wanted.Sign, wanted.Back, wanted.Line);
            entry.Cross.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(pixels, pixels), drawn, "N'yar'pit close"));
            entry.Cross.TextureSize = new Vector2(pixels, pixels);
            entry.CrossShown = wanted;
        }
        Fit(entry.Cross, position, new Vector2(pixels, pixels) / scale, pixels, pixels);
        HotbarReskin.CopyColors(picture, entry.Cross);
        WithoutTint(entry.Cross, TintAround(parent));
        entry.Cross.IsVisible = true;
        return true;
    }

    private static void HideFrame(Entry entry)
    {
        foreach (var piece in entry.Frame)
            if (piece is { Gone: false })
                piece.IsVisible = false;
        if (entry.Title is { Gone: false })
            entry.Title.IsVisible = false;
        entry.Last = null;
    }

    // ---------- The game's pieces ----------

    // All windows, right before drawing. A window that opens is drawn once before OnUpdate sees it: the game's frame showed for
    // that one frame (owner, 2026-12-18). Here the game's is only hidden; ours is added in OnUpdate, as always.
    private void OnFirstDraw(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("WindowSkin.OnFirstDraw");
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null || addon->WindowNode == null || !addon->IsVisible || !addon->IsReady)
            return;
        try
        {
            if (!entries.TryGetValue((nint)addon, out var entry))
            {
                var look = plugin.Configuration.ReskinWindows;
                if (!Plugin.KamiReady || !plugin.Configuration.ReskinEnabled || !look.Enabled)
                    return;
                var parts = Find(addon);
                if (parts.Grid == null && parts.Cross == null)
                    return;
                var name = addon->NameString;
                if (look.Skip.Contains(name) || CopiedLines.Unsafe(addon))
                    return;
                entries[(nint)addon] = entry = new Entry
                {
                    Name = name, Part = (nint)addon->WindowNode->Component, Fresh = 10,
                    WantsFrame = look.Frame && parts.Grid != null, WantsCross = look.Close && parts.HasCross,
                };
            }
            if (entry.Fresh <= 0)
                return; // OnWindow does the rest
            entry.Fresh--;
            HideGamePieces(addon, entry);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "WindowSkin: hiding the game's frame at opening failed.");
        }
    }

    // After the game's update (which works out Alpha_2 again) and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("WindowSkin.OnWindow");
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null || !entries.TryGetValue((nint)addon, out var entry))
            return;
        try
        {
            if (addon->WindowNode == null || !FadingWindows.MayBeDrawn(addon))
                return;
            HideGamePieces(addon, entry);
            if (type == AddonEvent.PreDraw)
                FadingWindows.LogDrawn(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "WindowSkin: hiding the game's pieces failed.");
        }
    }

    // Hides or puts back. The pieces are looked up every time, never kept between frames.
    private static void HideGamePieces(AtkUnitBase* addon, Entry entry)
    {
        var (frame, cross) = (entry.HideFrame, entry.HideCross);
        if (!frame && !cross && !entry.FrameHidden && !entry.CrossHidden)
            return;
        var parts = Find(addon);
        if (parts.Grid != null)
        {
            HideOrRestore(parts.Grid, frame, entry.FrameHidden);
            HideOrRestore(parts.ActiveGrid, frame, entry.FrameHidden);
            HideOrRestore(parts.Gradation, frame, entry.FrameHidden);
            HideOrRestore(parts.TitleLine, frame, entry.FrameHidden);
            HideOrRestore(parts.Art, frame, entry.FrameHidden);
            HideOrRestore(parts.MoreArt, frame, entry.FrameHidden);
            HideOrRestore(parts.Glass, frame, entry.FrameHidden);
            HideOrRestore(parts.Rim, frame, entry.FrameHidden);
            if (parts.DarkTitle)
                HideOrRestore(parts.TitleText, frame && entry.Title is { IsVisible: true }, entry.FrameHidden);
        }
        HideOrRestore(parts.Cross, cross, entry.CrossHidden);
        HideOrRestore(parts.Ring, cross, entry.CrossHidden);
        entry.FrameHidden = frame;
        entry.CrossHidden = cross;
    }

    private static void HideOrRestore(AtkResNode* node, bool hide, bool hidden)
    {
        if (node == null)
            return;
        if (hide)
        {
            node->Alpha_2 = 0;
        }
        else if (hidden && node->Alpha_2 == 0)
        {
            var around = node->ParentNode == null ? 255 : node->ParentNode->Alpha_2;
            node->Alpha_2 = (byte)(node->Color.A * around / 255);
        }
    }

    // ---------- Cleaning up ----------

    // The game is about to take this window apart.
    private void OnClosing(AddonEvent type, AddonArgs args) => Remove(args.Addon.Address);

    // Every window that is still there gets the game's pieces back.
    // Ours stay, hidden, where removing them could crash the game (CopiedLines), except when the plugin unloads.
    private void RemoveAll(bool unloading = false)
    {
        if (entries.Count == 0)
            return;
        var keep = new HashSet<nint>();
        try
        {
            var manager = Manager();
            if (manager != null)
            {
                var units = manager->AllLoadedUnitsList.Entries;
                var count = Math.Min((int)manager->AllLoadedUnitsList.Count, units.Length);
                for (var i = 0; i < count; i++)
                {
                    var addon = units[i].Value;
                    if (addon == null || addon->WindowNode == null || !entries.TryGetValue((nint)addon, out var entry) || entry.Part != (nint)addon->WindowNode->Component)
                        continue;
                    entry.FrameOn = entry.CrossOn = false;
                    entry.Fresh = 0;
                    HideGamePieces(addon, entry);
                    if (unloading || !CopiedLines.Unsafe(addon))
                        continue;
                    keep.Add((nint)addon);
                    HideFrame(entry);
                    if (entry.Cross is { Gone: false })
                        entry.Cross.IsVisible = false;
                }
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "WindowSkin: putting the game's pieces back failed.");
        }
        foreach (var key in entries.Keys.Where(k => !keep.Contains(k)).ToList())
            Remove(key);
    }

    private void Remove(nint key)
    {
        if (!entries.Remove(key, out var entry))
            return;
        try
        {
            if (entry.Cross is { Gone: false })
                entry.Cross.Dispose();
            if (entry.Title is { Gone: false })
                entry.Title.Dispose();
            for (var i = entry.Frame.Length - 1; i >= 0; i--)
                if (entry.Frame[i] is { Gone: false } piece)
                    piece.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "WindowSkin: removing pieces failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
