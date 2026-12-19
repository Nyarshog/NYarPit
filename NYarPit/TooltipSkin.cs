using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using Lumina.Text.Payloads;
using Lumina.Text.ReadOnly;

namespace NYarPit;

// Reskin > Windows > Tooltips. Borders in screen pixels. The font is that of the windows' labels.
[Serializable]
public class TooltipLook
{
    public bool Enabled { get; set; } = true;
    public bool Small { get; set; } = true; // the one line tooltips of buttons
    public int Border { get; set; } = 1;
    public Vector4 BackColor { get; set; } = new(0.12f, 0.12f, 0.12f, 1f);
    public Vector4 BorderColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 LineColor { get; set; } = new(0.35f, 0.35f, 0.35f, 1f);
    public Vector4 BandColor { get; set; } = new(0.2f, 0.2f, 0.2f, 1f); // behind "Item Level"
}

// The tooltips of items and actions, the small ones of buttons, and the longer texts of a few windows (Frame.None): texts of
// several colors and lines, which ButtonSkin leaves to this class.
//
// Each window gets two groups of ours: boxes and lines right in front of its frame, texts in front of everything. The texts are
// drawn in the background (a tooltip has about 25), so for a moment after it opens there may be none.
// The small one is different: both groups come after the game's text, because Lifestream takes the third piece of that window
// for its text at every click on the map (2026-12-18). Our box then lies over the game's text, so a text that our fonts cannot
// show gets a copy in the game's own font (Plain).
// What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those ours replace, like BagSkin.
public sealed unsafe class TooltipSkin : IDisposable
{
    private enum Frame { None, Tooltip, Small }

    private static readonly (string Name, Frame Frame)[] Windows =
    [
        ("ItemDetail", Frame.Tooltip), ("ActionDetail", Frame.Tooltip), ("Tooltip", Frame.Small),
        ("ItemDetailCompare", Frame.None), ("SelectYesno", Frame.None), ("SelectOk", Frame.None), ("ItemFinder", Frame.None), ("SelectString", Frame.None),
        ("SelectIconString", Frame.None), ("LookingForGroupDetail", Frame.None),
        ("ContactList", Frame.None), ("BlackList", Frame.None), ("MuteList", Frame.None), ("NgWordFilterList", Frame.None), ("CrossWorldLinkshell", Frame.None), ("CircleFinder", Frame.None),
        ("LinkShell", Frame.None), ("InputString", Frame.None), ("TofuInputString", Frame.None), ("WebGuidance", Frame.None),
        ("ContentsFinderMenu", Frame.None), (DutySettings, Frame.None),
        ("ConfigShareMain", Frame.None), ("PlayGuide", Frame.None), ("SupportDesk", Frame.None),
        ("MountNoteBook", Frame.None), ("MinionNoteBook", Frame.None), ("OrnamentNoteBook", Frame.None), ("FishGuide2", Frame.None), ("MiragePrismMiragePlateConfirm", Frame.None),
        ("HousingInteriorPattern", Frame.None),
    ];

    private const string DutySettings = "ContentsFinderSetting";

    // Ours are in the window itself, so they would not be cut off like a text that scrolls.
    private static bool IsScrolling(AtkComponentBase* part)
    {
        for (var i = 0; i < part->UldManager.NodeListCount; i++)
        {
            var node = part->UldManager.NodeList[i];
            var inside = NodeLab.ComponentOf(node);
            if (inside != null && inside->GetComponentType() == ComponentType.ScrollBar && node->IsVisible())
                return true;
        }
        return false;
    }

    public static bool HasRichTexts(string window) => Array.Exists(Windows, w => w.Name == window && w.Frame == Frame.None);

    private const uint MostNodeId = 10_000_000; // the game's copies of lines go over a million here; ours and other plugins' are higher
    private const int WaitForTextMs = 250;      // then the game's text is shown until ours is there
    private const int MostKept = 800;
    private const int MostPieces = 200;
    private const float OutlineWidth = 1.25f;

    private readonly record struct Key(string Raw, int Size, NameplateFont Font, bool Bold, uint Color, uint Edge, RichPlace Place, float Scale);

    private sealed class Piece
    {
        public required OwnPiece Own;
        public object? Shown;
    }

    private sealed class Wait
    {
        public Key Key;
        public long Since;
    }

    private sealed class State(string name, Frame frame)
    {
        public readonly string Name = name;
        public readonly Frame Frame = frame;
        public OwnHolder? Back, Front;
        public OwnText? Plain; // small tooltip only
        public nint Anchor;
        public readonly List<Piece> Boxes = [], Texts = [];
        public int BoxesNeeded, TextsNeeded; // last time
        public readonly Dictionary<nint, Wait> Waits = [];
        public readonly HashSet<nint> Replaced = [], Hidden = [];

        public bool AnyGone => Back is null or { Gone: true } || Front is null or { Gone: true } || Plain is { Gone: true } || Boxes.Exists(p => p.Own.Gone) || Texts.Exists(p => p.Own.Gone);
    }

    private readonly Plugin plugin;
    private readonly State[] states = Windows.Select(w => new State(w.Name, w.Frame)).ToArray();
    private readonly FontPictures fonts = new(System.IO.Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName ?? "", "Fonts"));
    private readonly Dictionary<Key, Task<RichPicture?>> kept = [];
    private readonly HashSet<string> loggedErrors = [];

    public TooltipSkin(Plugin plugin)
    {
        this.plugin = plugin;
        foreach (var (name, _) in Windows)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, name, OnPostUpdate);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, name, OnPreDraw);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnClosing);
        }
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnPostUpdate);
        Plugin.AddonLifecycle.UnregisterListener(OnPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        foreach (var state in states)
            PutBack(state);
        Task.WaitAll(kept.Values.Where(t => !t.IsCompleted).ToArray<Task>(), 2000); // they use the fonts, and never throw
        fonts.Dispose();
    }

    private static AtkUnitBase* Window(string name) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;

    private State? StateOf(string name) => Array.Find(states, s => s.Name == name);

    private bool IsOn(State state)
    {
        var look = plugin.Configuration.ReskinWindows;
        if (!Plugin.KamiReady || !plugin.Configuration.ReskinEnabled || !look.Enabled)
            return false;
        return state.Frame switch
        {
            Frame.Tooltip => look.Tooltips.Enabled,
            Frame.Small => look.Tooltips is { Enabled: true, Small: true },
            _ => look.Inside.Labels && look.Inside.Font != NameplateFont.Axis && !look.Skip.Contains(state.Name),
        };
    }

    // ---------- Every frame ----------

    // Pieces are only added here, between two frames. What they show is decided right before drawing.
    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("TooltipSkin.OnUpdate");
        if (kept.Count > MostKept)
            foreach (var key in kept.Where(k => k.Value.IsCompleted).Select(k => k.Key).ToList())
                kept.Remove(key);
        foreach (var state in states)
        {
            try
            {
                var addon = Window(state.Name);
                if (addon == null)
                    continue; // everything went in OnClosing
                if (!IsOn(state) || CopiedLines.Unsafe(addon))
                {
                    PutBack(state);
                    continue;
                }
                var anchor = addon->IsReady ? FrameOf(addon) : null;
                if (anchor == null)
                    continue;
                if (state.Anchor != 0 && (state.Anchor != (nint)anchor || state.AnyGone))
                    PutBack(state);
                if (state.Anchor == 0)
                {
                    state.Anchor = (nint)anchor;
                    // Not AfterAllSiblings: the game's links of these windows lead that into another group, and ours was never drawn.
                    var front = anchor;
                    for (var i = 0; i < 500 && front->PrevSiblingNode != null && front->PrevSiblingNode->ParentNode == anchor->ParentNode; i++)
                        front = front->PrevSiblingNode;
                    var small = state.Frame == Frame.Small;
                    var last = small || state.Frame == Frame.None; // nothing in Back there. AutoRetainer takes piece 3 of SelectString for its text
                    state.Back = new OwnHolder { IsVisible = true };
                    state.Back.AttachNode(last ? front : anchor, NodePosition.AfterTarget);
                    state.Front = new OwnHolder { IsVisible = true };
                    state.Front.AttachNode(last || front == anchor ? (AtkResNode*)state.Back.Node : front, NodePosition.AfterTarget);
                    if (small)
                    {
                        state.Plain = OwnPieces.NewText();
                        state.Plain.AttachNode(state.Front);
                    }
                }
                Grow(state.Boxes, state.BoxesNeeded, state.Back!);
                Grow(state.Texts, state.TextsNeeded, state.Front!);
            }
            catch (Exception ex)
            {
                LogOnce(ex, $"TooltipSkin: {state.Name} failed.");
                PutBack(state);
            }
        }

        static void Grow(List<Piece> pieces, int needed, OwnHolder holder)
        {
            while (pieces.Count < Math.Min(needed, MostPieces))
            {
                var piece = new Piece { Own = OwnPieces.NewPiece() };
                pieces.Add(piece); // first, so it is cleaned up if attaching fails
                piece.Own.IsVisible = false;
                piece.Own.AttachNode(holder);
            }
        }
    }

    // Where the small tooltip is on screen, with its border. Null: it is closed. Only reads.
    public PixelBox? SmallTooltip()
    {
        var addon = Window("Tooltip");
        if (addon == null || !addon->IsReady || !addon->IsVisible || addon->RootNode == null || !addon->RootNode->IsVisible())
            return null;
        var frame = FrameOf(addon);
        if (frame == null || frame->Width <= 4 || frame->Height <= 4 || PixelSpace.Of(frame) is not { } at)
            return null;
        var ours = StateOf("Tooltip") is { Anchor: not 0 };
        if (ours && IsEmpty(addon))
            return null;
        var border = ours ? Math.Clamp(plugin.Configuration.ReskinWindows.Tooltips.Border, 0, 10) : 0;
        return new PixelBox(at.X(2f) - border, at.Y(2f) - border, at.X(frame->Width - 2f) + border, at.Y(frame->Height - 2f) + border);
    }

    // The small tooltip has no text, or only spaces. Only reads.
    private static bool IsEmpty(AtkUnitBase* addon)
    {
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node == null || node->NodeId >= MostNodeId || node->Type != NodeType.Text || !node->IsVisible())
                continue;
            foreach (var payload in new ReadOnlySeStringSpan(((AtkTextNode*)node)->NodeText.AsSpan()))
                if (payload.Type == ReadOnlySePayloadType.Text ? !string.IsNullOrWhiteSpace(Encoding.UTF8.GetString(payload.Body)) : payload.MacroCode is MacroCode.Icon or MacroCode.Icon2)
                    return false;
        }
        return true;
    }

    // The frame: a part of its own; in the small tooltip it is the picture #3.
    private static AtkResNode* FrameOf(AtkUnitBase* addon)
    {
        if (addon->NameString == "Tooltip")
        {
            var small = NodeLab.FindNode(&addon->UldManager, 3);
            return small != null && small->Type == NodeType.NineGrid ? small : null;
        }
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            var part = node == null ? null : NodeLab.ComponentOf(node);
            if (part != null && part->GetComponentType() == ComponentType.Window)
                return node;
        }
        return null;
    }

    private void OnPostUpdate(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("TooltipSkin.OnPostUpdate");
        if (StateOf(args.AddonName) is { } state)
            HideGamePieces((AtkUnitBase*)args.Addon.Address, state);
    }

    private void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("TooltipSkin.OnPreDraw");
        if (StateOf(args.AddonName) is not { } state || state.Anchor == 0)
            return;
        var addon = (AtkUnitBase*)args.Addon.Address;
        try
        {
            if (addon != null && addon->IsReady && addon->RootNode != null && !state.AnyGone && PixelSpace.Of(addon->RootNode) is { } at)
                Show(addon, state, at);
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"TooltipSkin: showing {state.Name} failed.");
            state.Replaced.Clear();
            foreach (var piece in state.Boxes.Concat(state.Texts))
                if (!piece.Own.Gone)
                    piece.Own.IsVisible = false;
            if (state.Plain is { Gone: false })
                state.Plain.IsVisible = false;
        }
        HideGamePieces(addon, state);
    }

    private void Show(AtkUnitBase* addon, State state, PixelSpace at)
    {
        state.Replaced.Clear();
        var boxes = 0;
        var labels = 0;
        var look = plugin.Configuration.ReskinWindows;
        var tips = look.Tooltips;
        var root = addon->RootNode;
        if (state.Plain != null)
            state.Plain.IsVisible = false;

        // An empty hotbar slot opens the small tooltip without a text: then nothing at all is drawn, the game's frame neither.
        var empty = state.Frame == Frame.Small && IsEmpty(addon);
        if (empty)
        {
            state.Replaced.Add(state.Anchor);
        }
        else if (state.Frame != Frame.None)
        {
            var frame = (AtkResNode*)state.Anchor;
            var inset = state.Frame == Frame.Small ? 2f : 4f; // the visible part of the game's picture (measured)
            var border = Math.Clamp(tips.Border, 0, 10);
            Box(new PixelBox(at.X(frame->X + inset) - border, at.Y(frame->Y + inset) - border, at.X(frame->X + frame->Width - inset) + border, at.Y(frame->Y + frame->Height - inset) + border),
                border, tips.BackColor, tips.BorderColor);
            var part = NodeLab.ComponentOf(frame);
            if (part == null)
                state.Replaced.Add((nint)frame);
            else
                for (var i = 0; i < part->UldManager.NodeListCount; i++)
                    if (part->UldManager.NodeList[i] != null && part->UldManager.NodeList[i]->Type == NodeType.NineGrid)
                        state.Replaced.Add((nint)part->UldManager.NodeList[i]);
        }
        if (!empty)
            Walk(&addon->UldManager, 0);
        (state.BoxesNeeded, state.TextsNeeded) = (boxes, labels);
        for (var i = boxes; i < state.Boxes.Count; i++)
            state.Boxes[i].Own.IsVisible = false;
        for (var i = labels; i < state.Texts.Count; i++)
            state.Texts[i].Own.IsVisible = false;

        void Walk(AtkUldManager* manager, int depth)
        {
            for (var i = 0; i < manager->NodeListCount; i++)
            {
                var node = manager->NodeList[i];
                if (node == null || node->NodeId >= MostNodeId || (nint)node == state.Anchor || node->Width == 0 || !SkinBoxes.IsShown(node))
                    continue;
                var part = NodeLab.ComponentOf(node);
                if (node->Type == NodeType.Text)
                {
                    if (state.Frame == Frame.None && ButtonSkin.IsOnBrightBar(manager, node))
                        continue; // ButtonSkin's: it also draws the bar
                    Label((AtkTextNode*)node);
                    if (state.Plain != null && !state.Replaced.Contains((nint)node))
                        ShowPlain((AtkTextNode*)node);
                }
                else if (part == null && state.Frame == Frame.Tooltip && node->Type is NodeType.NineGrid or NodeType.Image)
                    Line(node, depth);
                else if (part != null && depth < 3 && part->GetComponentType() == ComponentType.Base)
                {
                    if (addon->NameString != DutySettings || !IsScrolling(part))
                        Walk(&part->UldManager, depth + 1);
                }
                else if (part != null && state.Frame == Frame.Tooltip && part->GetComponentType() == ComponentType.Icon)
                    Icon(&part->UldManager);
            }
        }

        void Box(PixelBox box, int border, Vector4 color, Vector4 line)
        {
            if (box.W <= 0 || box.H <= 0)
                return;
            var place = boxes++;
            if (place >= state.Boxes.Count)
                return; // made before the next frame
            var piece = state.Boxes[place];
            Load(piece, (box.W, box.H, border, color, line), box.W, box.H, () => HotbarReskin.DrawSlot(box.W, box.H, border, line, color), false);
            Put(piece.Own, at, root, box.Left, box.Top, box.W, box.H, PixelTint.None);
        }

        // The lines between two parts, and the ones under the large numbers. Flat, one pixel.
        void Line(AtkResNode* node, int depth)
        {
            if (PixelSpace.Of(node) is not { } there)
                return;
            var (left, right) = (there.X(0f), there.X(node->Width));
            if (node->Type == NodeType.NineGrid && node->Width > 200 && node->Height is >= 10 and <= 16)
            {
                // The band behind "Item Level".
                Box(new PixelBox(left, there.Y(-2f), right, there.Y(node->Height + 2f)), 0, tips.BandColor, tips.BandColor);
                state.Replaced.Add((nint)node);
            }
            else if (node->Width >= 100 && (node->Type == NodeType.NineGrid ? node->Height is 4 or 12 : node->Height == 12 && depth > 0))
            {
                var y = there.Y(node->Height / 2f);
                Box(new PixelBox(left, y, right, y + 1), 0, tips.LineColor, tips.LineColor);
                state.Replaced.Add((nint)node);
            }
        }

        // Our border around the picture (40x40), instead of the game's frame (48x48).
        void Icon(AtkUldManager* manager)
        {
            AtkResNode* picture = null;
            for (var i = 0; i < manager->NodeListCount; i++)
            {
                var node = manager->NodeList[i];
                if (node == null || node->NodeId >= MostNodeId || node->Type != NodeType.Image || !SkinBoxes.IsShown(node))
                    continue;
                if (node->Width == 40 && node->Height == 40 && node->X == 2f)
                    picture = node;
                else if (node->Width == 48 && node->Height == 48)
                    state.Replaced.Add((nint)node);
            }
            if (picture == null || PixelSpace.Of(picture) is not { } there)
                return;
            var border = Math.Clamp(tips.Border, 0, 4);
            Box(new PixelBox(there.X(0f) - border, there.Y(0f) - border, there.X(40f) + border, there.Y(40f) + border), border, tips.BackColor, tips.BorderColor);
        }

        // The game's text once more, in its own font, in front of our box.
        void ShowPlain(AtkTextNode* text)
        {
            var from = &text->AtkResNode;
            var raw = text->NodeText.AsSpan();
            if (raw.Length == 0 || PixelSpace.Of(from) is not { } there)
                return;
            var plain = state.Plain!;
            var words = Encoding.Latin1.GetString(raw); // only to see whether it changed
            if (plain.Shown != words)
            {
                plain.String = new ReadOnlySeString(raw.ToArray());
                plain.Shown = words;
            }
            plain.FontType = text->FontType;
            plain.FontSize = text->FontSize;
            plain.LineSpacing = text->LineSpacing;
            plain.TextFlags = text->TextFlags;
            plain.AlignmentType = text->AlignmentType;
            plain.TextColor = ColorOf(PackedOf(text->TextColor.R, text->TextColor.G, text->TextColor.B, text->TextColor.A));
            plain.TextOutlineColor = ColorOf(PackedOf(text->EdgeColor.R, text->EdgeColor.G, text->EdgeColor.B, text->EdgeColor.A));
            plain.Size = new Vector2(from->Width, from->Height);
            plain.Position = at.In(there.Screen.X, there.Screen.Y);
            plain.Scale = there.Scale / at.Scale;
            plain.IsVisible = true;
            var node = (AtkResNode*)plain.Node;
            node->ScreenX = from->ScreenX;
            node->ScreenY = from->ScreenY;
            node->Transform = from->Transform;
            node->Alpha_2 = (byte)(from->Color.A * root->Alpha_2 / 255);
            state.Replaced.Add((nint)text);
        }

        void Label(AtkTextNode* text)
        {
            var font = look.Inside;
            var raw = text->NodeText.AsSpan();
            var alignment = (int)text->AlignmentType;
            if (raw.Length == 0 || font.Font == NameplateFont.Axis || text->FontSize == 0 || alignment is < 0 or > 8 || PixelSpace.Of(&text->AtkResNode) is not { } there)
                return;
            ushort drawnW = 0, drawnH = 0;
            text->GetTextDrawSize(&drawnW, &drawnH, null, 0, -1, false);
            if (drawnW == 0)
                return;
            // Measured 2026-12-17: one line is as high as this, each other one adds the line spacing.
            var first = MathF.Round(text->FontSize * 4f / 3f) + 1f;
            var pitch = text->LineSpacing > 0 ? text->LineSpacing : first;
            var lines = 1 + Math.Max(0, (int)MathF.Round((drawnH - first) / pitch));
            var small = state.Frame == Frame.Small; // its text piece has no real width
            var width = small ? drawnW + 4f : text->AtkResNode.Width;
            var wraps = !small && (text->TextFlags & TextFlags.WordWrap) != 0;
            var scale = there.Scale.Y;
            var edge = (text->TextFlags & (TextFlags.Edge | TextFlags.Emboss | TextFlags.Glare)) != 0 ? PackedOf(text->EdgeColor.R, text->EdgeColor.G, text->EdgeColor.B, text->EdgeColor.A) : 0u;
            if (state.Frame == Frame.None && (text->TextFlags & TextFlags.Glare) != 0)
                edge = PackedOf(0, 0, 0, 255); // no orange glow, see ButtonSkin
            var key = new Key(Encoding.Latin1.GetString(raw), BagSkin.SizeOf(text->FontSize, text->FontType is FontType.TrumpGothic or FontType.Jupiter or FontType.JupiterLarge, font.SizePercent),
                font.Font, font.Bold, PackedOf(text->TextColor.R, text->TextColor.G, text->TextColor.B, text->TextColor.A), edge,
                new RichPlace((int)MathF.Round(width * there.Scale.X), (int)MathF.Round(text->AtkResNode.Height * scale), alignment % 3, alignment / 3,
                    pitch * scale, first * scale, lines, wraps, (int)MathF.Ceiling(Math.Max(width, wraps ? 0f : drawnW) * there.Scale.X)), MathF.Round(scale, 3));

            var node = (nint)text;
            if (!state.Waits.TryGetValue(node, out var wait) || wait.Key != key)
            {
                if (state.Waits.Count > 400)
                    state.Waits.Clear();
                state.Waits[node] = wait = new Wait { Key = key, Since = Environment.TickCount64 };
            }
            if (!kept.TryGetValue(key, out var task))
                kept[key] = task = Task.Run(() => Draw(key));

            var place = labels++;
            var piece = place < state.Texts.Count ? state.Texts[place] : null;
            if (piece == null || !task.IsCompleted)
            {
                if (piece != null)
                    piece.Own.IsVisible = false;
                // A moment without text looks better than the game's font first and then ours.
                if (Environment.TickCount64 - wait.Since < WaitForTextMs)
                    state.Replaced.Add(node);
                return;
            }
            if (task.Result is not { } picture)
            {
                piece.Own.IsVisible = false; // not in our font: the game's stays
                return;
            }
            Load(piece, picture, picture.Width, picture.Height, () => picture.Pixels, true);
            Put(piece.Own, at, root, there.X(0f) + picture.Left, there.Y(0f) + picture.Top, picture.Width, picture.Height, PixelTint.Of(&text->AtkResNode, root));
            state.Replaced.Add(node);
        }
    }

    private static void Load(Piece piece, object look, int w, int h, Func<byte[]> draw, bool blueFirst)
    {
        if (look.Equals(piece.Shown))
            return;
        // A fresh texture: the piece takes it over, and frees the one it had.
        piece.Own.LoadTexture(Plugin.TextureProvider.CreateFromRaw(blueFirst ? RawImageSpecification.Bgra32(w, h) : RawImageSpecification.Rgba32(w, h), draw(), "N'yar'pit tooltip"));
        piece.Own.TextureSize = new Vector2(w, h);
        piece.Shown = look;
    }

    // Screen pixels. The game has worked out already where everything goes in this frame, so that is redone for ours.
    private static void Put(OwnPiece piece, PixelSpace at, AtkResNode* root, int x, int y, int w, int h, PixelTint tint)
    {
        OwnPieces.Fit(piece, at.In(x, y), new Vector2(w, h) / at.Scale, w, h);
        var multiply = Vector3.Clamp(tint.Multiply, Vector3.Zero, new Vector3(2.5f)) * 100f;
        var node = (AtkResNode*)piece.Node;
        node->MultiplyRed = (byte)MathF.Round(multiply.X);
        node->MultiplyGreen = (byte)MathF.Round(multiply.Y);
        node->MultiplyBlue = (byte)MathF.Round(multiply.Z);
        piece.Alpha = Math.Clamp(tint.Alpha, 0f, 1f);
        piece.IsVisible = true;
        node->ScreenX = x;
        node->ScreenY = y;
        node->Transform.M11 = node->Transform.M22 = 1f;
        node->Transform.M12 = node->Transform.M21 = 0f;
        node->Alpha_2 = (byte)(node->Color.A * root->Alpha_2 / 255);
    }

    // ---------- The texts ----------

    private static uint PackedOf(byte r, byte g, byte b, byte a) => (uint)(r | g << 8 | b << 16 | a << 24);

    private static Vector4 ColorOf(uint c) => new Vector4(c & 0xFF, c >> 8 & 0xFF, c >> 16 & 0xFF, c >> 24) / 255f;

    // In the background. Null: our fonts cannot show it.
    private RichPicture? Draw(Key key)
    {
        try
        {
            if (Read(Encoding.Latin1.GetBytes(key.Raw), ColorOf(key.Color)) is not { Count: > 0 } runs)
                return null;
            lock (fonts)
                return fonts.DrawRich(runs, key.Font, key.Size * key.Scale, key.Bold, OutlineWidth * key.Scale, ColorOf(key.Edge), key.Place);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TooltipSkin: drawing a text failed.");
            return null;
        }
    }

    // The game's text with its colors. Null: it has something our fonts do not have (pictures, the game's own signs).
    private List<RichRun>? Read(byte[] raw, Vector4 normal)
    {
        var runs = new List<RichRun>();
        var colors = new Stack<Vector4>();
        foreach (var payload in new ReadOnlySeStringSpan(raw))
        {
            var now = colors.Count > 0 ? colors.Peek() : normal;
            if (payload.Type == ReadOnlySePayloadType.Text)
            {
                var words = Encoding.UTF8.GetString(payload.Body).Replace('\u3000', ' ').Replace('\u00A0', ' ').Replace('\r', '\n').Replace('《', '«').Replace('》', '»')
                    .Replace("\uE03C", runs.Count > 0 && runs[^1].Text.EndsWith(' ') ? "HQ " : " HQ ").Replace("  HQ", " HQ").Replace("\uE049", " gil").Replace("  gil", " gil").Replace("\uE0BB", "").Replace("\uE033", "iL ").Replace("\uE03B", "» "); // last: the glamour mark
                foreach (var c in words)
                {
                    if (c < '\u2E80' && (c >= ' ' || c == '\n'))
                        continue;
                    lock (loggedErrors)
                        if (loggedErrors.Add("sign " + c))
                            Plugin.Log.Information($"TooltipSkin: no sign U+{(int)c:X4} in our fonts, such a text stays the game's.");
                    return null;
                }
                runs.Add(new RichRun(words, now));
                continue;
            }
            switch (payload.MacroCode)
            {
                case MacroCode.NewLine:
                    runs.Add(new RichRun("\n", now));
                    break;
                case MacroCode.NonBreakingSpace:
                    runs.Add(new RichRun(" ", now));
                    break;
                case MacroCode.Hyphen:
                    runs.Add(new RichRun("-", now));
                    break;
                case MacroCode.Icon or MacroCode.Icon2:
                    return null;
                case MacroCode.ColorType:
                    if (payload.TryGetExpression(out var type) && type.TryGetUInt(out var row) && row != 0)
                    {
                        // Red is the highest byte there.
                        var found = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.UIColor>().GetRowOrDefault(row)?.Dark;
                        colors.Push(found is { } c ? new Vector4(c >> 24, c >> 16 & 0xFF, c >> 8 & 0xFF, c & 0xFF) / 255f : now);
                    }
                    else if (colors.Count > 0)
                    {
                        colors.Pop();
                    }
                    break;
                case MacroCode.Color:
                    // Blue is the lowest byte here.
                    if (payload.TryGetExpression(out var value) && value.TryGetUInt(out var bgra))
                        colors.Push(new Vector4(bgra >> 16 & 0xFF, bgra >> 8 & 0xFF, bgra & 0xFF, 255f) / 255f);
                    else if (colors.Count > 0)
                        colors.Pop();
                    break;
                // The rest (outlines, links, places to break a word) shows nothing by itself.
            }
        }
        // Empty lines at the end would push the rest up.
        while (runs.Count > 0 && runs[^1].Text.Trim('\n', ' ') == "")
            runs.RemoveAt(runs.Count - 1);
        return runs;
    }

    // ---------- The game's pieces ----------

    private void HideGamePieces(AtkUnitBase* addon, State state)
    {
        if (addon == null || !addon->IsReady || (state.Replaced.Count == 0 && state.Hidden.Count == 0))
            return;
        try
        {
            BagSkin.HideGamePieces(&addon->UldManager, state.Replaced, state.Hidden, 0, MostNodeId);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TooltipSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (StateOf(args.AddonName) is not { } state)
            return;
        state.Hidden.Clear();
        Remove(state);
    }

    private void PutBack(State state)
    {
        state.Replaced.Clear();
        if (state.Hidden.Count > 0)
            HideGamePieces(Window(state.Name), state);
        state.Hidden.Clear();
        Remove(state);
    }

    private void Remove(State state)
    {
        state.Replaced.Clear();
        state.Waits.Clear();
        state.Anchor = 0;
        try
        {
            foreach (var piece in state.Texts.Concat(state.Boxes))
                if (!piece.Own.Gone)
                    piece.Own.Dispose();
            if (state.Plain is { Gone: false })
                state.Plain.Dispose();
            if (state.Front is { Gone: false })
                state.Front.Dispose();
            if (state.Back is { Gone: false })
                state.Back.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TooltipSkin: removing pieces failed.");
        }
        state.Texts.Clear();
        state.Boxes.Clear();
        state.Front = state.Back = null;
        state.Plain = null;
    }

    private void LogOnce(Exception ex, string what)
    {
        lock (loggedErrors)
            if (!loggedErrors.Add(what + ex.Message))
                return;
        Plugin.Log.Error(ex, what);
    }
}
