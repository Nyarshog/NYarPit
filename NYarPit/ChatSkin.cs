using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Config;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using Lumina.Data.Files;
using static NYarPit.OwnPieces;

namespace NYarPit;

// Reskin > Chat. Borders in screen pixels.
[Serializable]
public class ChatLook
{
    public bool Enabled { get; set; } = true;
    public SkinPlace Place { get; set; } = new(); // of the bottom left corner. Its scale is not used

    // Of everything together, in screen pixels. Not locked: they follow the game's handle.
    public bool SizeFilled { get; set; } = false; // false: starts from the game's
    public bool SizeLocked { get; set; } = true;
    public int Width { get; set; } = 500;
    public int Height { get; set; } = 400;

    public int Border { get; set; } = 1;
    public Vector4 LineColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 LogColor { get; set; } = new(0.06f, 0.06f, 0.06f, 0.85f);
    public Vector4 BackColor { get; set; } = new(0.12f, 0.12f, 0.12f, 1f);
    public Vector4 SelectedColor { get; set; } = new(0.25f, 0.25f, 0.25f, 1f); // the open tab
    public Vector4 HoverColor { get; set; } = new(0.19f, 0.19f, 0.19f, 1f);
    public Vector4 SignColor { get; set; } = new(0.88f, 0.88f, 0.88f, 1f);
    public Vector4 UnreadColor { get; set; } = new(1f, 0.7f, 0.2f, 1f);
    public Vector4 ScrollColor { get; set; } = new(0.6f, 0.6f, 0.6f, 1f);
    public Vector4 ScrollBackColor { get; set; } = new(0.16f, 0.16f, 0.16f, 1f);

    // The channel you talk in, as a box of its own in front of the prompt.
    public bool Channel { get; set; } = true;
    public bool ChannelColor { get; set; } = true; // the color of Log Text Color

    public NameplateFont Font { get; set; } = NameplateFont.Overpass;
    public bool Bold { get; set; } = false;
    public int TextSize { get; set; } = 11;
}

public class OwnHolder : ResNode
{
    public bool Gone => IsDisposed;
}

// The chat window: log, channel, prompt, tabs and buttons as boxes side by side, with only a line between them.
//
// The game's windows (ChatLog.uld, ChatLogPanel.uld): "ChatLog" has the prompt, tabs and buttons, "ChatLogPanel_0" to "_3" each
// hold the log of one tab, also when it is taken out of the chat as a window of its own. Our pieces sit in two holders right in
// front of the game's background, so behind the log text and what you type, which stay the game's.
//
// What it writes to game pieces: Alpha_2 (what is really drawn) of those that ours replace, like BagSkin; and, to make room for
// the channel, the X and width of the prompt with the width of its text and click zone. The game's values are put back when
// switched off and in Dispose.
//
// Its place: WindowPlacer moves the chat's top piece. The game puts the open tab's messages next to that piece itself, every frame
// (read in its program file: AtkAddonControl.Update); tabs taken out as a window of their own stay where they are.
//
// Its size: the game's own SetSizeFromConfig (read in its program file: it does all that the handle does, with the same limits).
// While the size is locked the handle is switched off (visible flag). The game's size is put back like the rest.
public sealed unsafe class ChatSkin : IDisposable
{
    private const string Chat = "ChatLog";
    private const string SignSheet = "ui/uld/CircleButtons_hr1.tex";
    private const uint MostNodeId = 1_000_000; // higher ones are other plugins' pieces, and ours
    private const int NewTextsPerFrame = 3;
    private const float Side = 4f;          // the game's boxes start this far inside the window
    private const float TextGap = 7f;       // beside the channel's name, and in front of what you type
    private const float SignPart = 0.62f;   // of a button
    private const float LeastPrompt = 80f;

    private static readonly string[] Names = [Chat, "ChatLogPanel_0", "ChatLogPanel_1", "ChatLogPanel_2", "ChatLogPanel_3"];

    // In screen pixels, right and bottom not included.
    private readonly record struct Box(int Left, int Top, int Right, int Bottom)
    {
        public int W => Right - Left;
        public int H => Bottom - Top;
    }

    private readonly record struct PlateLook(int W, int H, int Border, Vector4 Back, Vector4 Line);

    private sealed class Plate
    {
        public OwnPiece Piece = null!;
        public PlateLook? Look;
    }

    private sealed class Sign
    {
        public OwnPiece Piece = null!;
        public (int U, int V, int Side, Vector4 Color)? Shown;
    }

    private sealed class State
    {
        public nint Parent;
        public OwnHolder? Back, Front;
        public readonly Dictionary<string, Plate> Plates = [];
        public readonly Dictionary<string, OwnText> Labels = [];
        public readonly Dictionary<string, Sign> Signs = [];
        public readonly HashSet<string> Used = [];
        public readonly HashSet<nint> Replaced = [], Hidden = [];

        public bool AnyGone => Back is { Gone: true } || Front is { Gone: true } || Plates.Values.Any(p => p.Piece.Gone) || Labels.Values.Any(t => t.AnyGone) || Signs.Values.Any(s => s.Piece.Gone);
    }

    // Where the container of our pieces is on screen.
    private readonly record struct Space(Vector2 Screen, Vector2 Scale)
    {
        public int X(float x) => (int)MathF.Round(Screen.X + x * Scale.X);
        public int Y(float y) => (int)MathF.Round(Screen.Y + y * Scale.Y);
        public Vector2 In(float x, float y) => (new Vector2(x, y) - Screen) / Scale;
    }

    // The prompt as the game had it: its X, and how much wider than the chat each part is.
    private sealed record Prompt(nint Address, float X, int Width, int TextWidth, int ZoneWidth);

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly Dictionary<string, State> windows = Names.ToDictionary(name => name, _ => new State());
    private readonly Dictionary<(int, int), Task<JobSigns>> signs = [];
    private readonly HashSet<string> loggedErrors = [];
    private int updates;
    private Prompt? prompt;
    private float? promptX; // where the prompt should be now. Null: where the game has it
    private (string Words, float Most, string Shown)? shortened;
    private (int Left, int Right, int Bottom)? log; // the place of the log above the prompt
    private readonly WindowPlacer placer = new();

    private (int W, int H)? gameSize; // before ours. In the window's own units, like the next two
    private (int W, int H) asked, got;
    private (int W, int H) settled; // the settings that the chat has now
    private long nextResize, saveAt;
    private nint handle; // switched off by us

    // Not a setting: off again after a reload. TrackerMover draws the handle.
    public bool Unlocked;

    // Everything together, in screen pixels.
    public Vector2 BoxesSize { get; private set; }

    public ChatSkin(Plugin plugin)
    {
        this.plugin = plugin;
        foreach (var name in Names)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, name, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, name, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnClosing);
        }
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreUpdate, Chat, OnBeforeUpdate);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnBeforeUpdate);
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        RemoveAll();
        texts.Dispose();
    }

    private static AtkUnitBase* Window(string name) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("ChatSkin.OnUpdate");
        var look = plugin.Configuration.ReskinChat;
        if (!Plugin.KamiReady || !plugin.Configuration.ReskinEnabled || !look.Enabled)
        {
            RemoveAll();
            return;
        }
        texts.NewFrame(NewTextsPerFrame);
        log = null;
        foreach (var name in Names) // the chat itself first: the logs above it ask where it is
        {
            var state = windows[name];
            var addon = Window(name);
            if (addon == null)
            {
                Remove(state);
                continue;
            }
            if (!addon->IsVisible || !addon->IsReady)
                continue;
            try
            {
                if (state.AnyGone)
                    Remove(state);
                state.Used.Clear();
                state.Replaced.Clear();
                if (name == Chat)
                    UpdateChat((AddonChatLog*)addon, state, look);
                else
                    UpdatePanel((AddonChatLogPanel*)addon, state, look);
                HideUnused(state);
                state.Hidden.UnionWith(state.Replaced);
            }
            catch (Exception ex)
            {
                LogOnce(ex, $"ChatSkin: {name} failed.");
                state.Replaced.Clear();
                Remove(state);
                if (name == Chat)
                    promptX = null;
            }
        }
    }

    // ---------- The chat itself ----------

    private void UpdateChat(AddonChatLog* addon, State state, ChatLook look)
    {
        promptX = null;
        var background = (AtkResNode*)addon->BackgroundNode;
        var root = ((AtkUnitBase*)addon)->RootNode;
        var bar = (AtkResNode*)addon->TabBarStartImageNode;
        var input = addon->TextInput;
        if (background == null || root == null || bar == null || input == null || input->OwnerNode == null || SpaceOf(background->ParentNode) is not { } at)
            return;
        var manager = &((AtkUnitBase*)addon)->UldManager;
        // Once everything of ours has its place.
        if (++updates == 200)
            Plugin.Log.Information($"ChatSkin pieces: {PiecesOf(manager)} | prompt: {PiecesOf(&((AtkComponentBase*)input)->UldManager)}");
        Holders(state, background);

        var line = Math.Clamp(look.Border, 0, 4);
        var under = Under();
        int left = at.X(Side), right = at.X(root->Width - Side) - line;
        int top = at.Y(input->OwnerNode->AtkResNode.Y + 1f), middle = at.Y(bar->Y + 2f), bottom = at.Y(bar->Y + 26f);
        log = (left, right, top);
        BoxesSize = new Vector2(right + line - left, bottom + line - at.Y(Side));
        // The line on the right and below is shared with the next box.
        Box Cell(int from, int to, int above, int below) => new(from, above, to + line, below + line);

        state.Replaced.Add((nint)background);

        // First row: the button for the channels, the channel, the prompt.
        var x = left + middle - top;
        var choose = addon->ChannelSelectDropDown == null ? null : NodeLab.ComponentOf(NodeLab.FindNode(&((AtkComponentBase*)addon->ChannelSelectDropDown)->UldManager, 2));
        PutButton(state, at, "choose", choose, Cell(left, x, top, middle), under, look);

        var label = addon->CurrentChannelTextNode;
        if (look.Channel && label != null)
        {
            var words = ChannelWords(label);
            var most = (right - x) / at.Scale.X - LeastPrompt - 2f * TextGap;
            if (words != "" && most > 20f)
            {
                var color = look.ChannelColor && ChannelColor() is { } own ? own : ColorOf(label);
                var shown = shortened is { } cut && cut.Words == words && cut.Most == most ? cut.Shown : words;
                // As wide as its text: known once the text is drawn.
                var wide = PutLabel(state, at, "channel", shown, new Box(x, top, right, middle), look, color, null, AlignmentType.Left, TextGap);
                if (wide > most && shown.Length > 4)
                    shortened = (words, most, shown[..Math.Max(3, (int)(shown.Length * most / wide) - 2)].TrimEnd('.', ' ') + "...");
                if (wide > 0f)
                {
                    var end = Math.Min(x + (int)MathF.Round((wide + 2f * TextGap) * at.Scale.X), right - 10);
                    PutBox(state, at, "channel", Cell(x, end, top, middle), look.BackColor, look);
                    state.Replaced.Add((nint)label);
                    x = end;
                }
            }
        }
        PutBox(state, at, "prompt", Cell(x, right, top, middle), look.BackColor, look);
        var field = NodeLab.FindNode(&((AtkComponentBase*)input)->UldManager, 17);
        if (field != null && field->Type == NodeType.NineGrid)
            state.Replaced.Add((nint)field);
        var typed = ((AtkComponentInputBase*)input)->AtkTextNode;
        if (look.Channel && typed != null)
            promptX = at.In(x, 0f).X + TextGap - typed->AtkResNode.X;

        // Second row: tabs, buttons, and the rest of the width.
        var tabs = new List<(float X, nint Part)>();
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || node->NodeId >= MostNodeId || !node->IsVisible())
                continue;
            var part = NodeLab.ComponentOf(node);
            if (part != null && part->GetComponentType() == ComponentType.Tab)
                tabs.Add((node->X, (nint)part));
        }
        tabs.Sort((a, b) => a.X.CompareTo(b.X));
        var buttons = new List<(float X, nint Part)>();
        foreach (var id in new uint[] { 9, 10, 12, 13 })
        {
            var node = NodeLab.FindNode(manager, id);
            var part = NodeLab.ComponentOf(node);
            if (part == null || !node->IsVisible() || part->GetComponentType() != ComponentType.Button)
                continue;
            var from = node->X;
            if (id >= 12 && node->ParentNode != null) // these two share a place, one shows at a time
            {
                if (!node->ParentNode->IsVisible())
                    continue;
                from += node->ParentNode->X;
            }
            buttons.Add((from + 2f, (nint)part));
        }
        buttons.Sort((a, b) => a.X.CompareTo(b.X));

        var start = left;
        for (var i = 0; i < tabs.Count; i++)
        {
            var part = (AtkComponentTab*)tabs[i].Part;
            var owner = ((AtkComponentBase*)part)->OwnerNode;
            var end = i + 1 < tabs.Count ? at.X(tabs[i + 1].X) : buttons.Count > 0 ? at.X(buttons[0].X) : at.X(tabs[i].X + (owner == null ? 0 : owner->AtkResNode.Width));
            PutTab(state, at, $"tab {i}", part, owner, Cell(start, end, middle, bottom), under, look);
            start = end;
        }
        for (var i = 0; i < buttons.Count; i++)
        {
            var end = i + 1 < buttons.Count ? at.X(buttons[i + 1].X) : at.X(buttons[i].X + 24f);
            if (i + 1 == buttons.Count && Math.Abs(right - end) < 4)
                end = right; // no sliver of a panel behind it
            PutButton(state, at, $"button {i}", (AtkComponentBase*)buttons[i].Part, Cell(start, end, middle, bottom), under, look);
            start = end;
        }
        if (right > start)
            PutBox(state, at, "rest", Cell(start, right, middle, bottom), look.BackColor, look);
        // The round ends of the game's bar.
        state.Replaced.Add((nint)bar);
        if (addon->TabBarEndImageNode != null)
            state.Replaced.Add((nint)addon->TabBarEndImageNode);
    }

    private void PutTab(State state, Space at, string id, AtkComponentTab* part, AtkComponentNode* owner, Box box, AtkResNode* under, ChatLook look)
    {
        var back = part->IsSelected ? look.SelectedColor : IsOver(under, owner) ? look.HoverColor : look.BackColor;
        PutBox(state, at, id, box, back, look);
        var manager = &((AtkComponentBase*)part)->UldManager;
        var game = NodeLab.FindNode(manager, 5);
        if (game != null && game->Type == NodeType.NineGrid)
            state.Replaced.Add((nint)game);

        var text = part->ButtonTextNode;
        if (text != null && PutLabel(state, at, id, BagSkin.WordsOf(text->NodeText.AsSpan().ToArray()), box, look, ColorOf(text), &text->AtkResNode, AlignmentType.Center, 0f) > 0f)
            state.Replaced.Add((nint)text);

        // New messages: the game's glowing dot.
        var dot = NodeLab.FindNode(manager, 2);
        if (dot == null || dot->Type != NodeType.Image)
            return;
        state.Replaced.Add((nint)dot);
        if (!dot->IsVisible() || dot->Color.A == 0)
            return;
        var side = Math.Max(3, (int)MathF.Round(4f * at.Scale.X));
        int x = box.Left + side, y = (box.Top + box.Bottom - side) / 2;
        var color = look.UnreadColor * new Vector4(new Vector3(Math.Min((int)dot->MultiplyRed, 100) / 100f), dot->Color.A / 255f);
        PutBox(state, at, id + " new", new Box(x, y, x + side, y + side), color, look, false, true);
    }

    private void PutButton(State state, Space at, string id, AtkComponentBase* part, Box box, AtkResNode* under, ChatLook look)
    {
        PutBox(state, at, id, box, part != null && IsOver(under, part->OwnerNode) ? look.HoverColor : look.BackColor, look);
        var picture = part == null ? null : NodeLab.FindNode(&part->UldManager, 2);
        if (picture == null || picture->Type != NodeType.Image)
            return;
        // Where its picture is in the game's sheet. Only numbers are read here, not the texture.
        var image = (AtkImageNode*)picture;
        if (image->PartsList == null || image->PartsList->Parts == null || image->PartId >= image->PartsList->PartCount)
            return;
        var place = image->PartsList->Parts[image->PartId];
        if (PutSign(state, at, id, (place.U, place.V), box, look, picture))
            state.Replaced.Add((nint)picture);
    }

    // ---------- A log ----------

    private void UpdatePanel(AddonChatLogPanel* addon, State state, ChatLook look)
    {
        var part = addon->ChatComponent;
        var grid = part == null ? null : NodeLab.FindNode(&part->UldManager, 5);
        if (grid == null || grid->Type != NodeType.NineGrid || SpaceOf(grid->ParentNode) is not { } at)
            return;
        var manager = &((AtkUnitBase*)addon)->UldManager;
        if (loggedErrors.Add("pieces panel"))
            Plugin.Log.Information($"ChatSkin panel pieces: {PiecesOf(manager)} | {PiecesOf(&part->UldManager)}");
        Holders(state, grid);
        state.Replaced.Add((nint)grid);

        var line = Math.Clamp(look.Border, 0, 4);
        int left = at.X(grid->X + Side), right = at.X(grid->X + grid->Width - Side) - line, top = at.Y(grid->Y + Side), bottom = at.Y(grid->Y + grid->Height - Side) - line;
        var row = NodeLab.FindNode(manager, 3);
        var tab = addon->TabComponent == null ? null : addon->TabComponent->OwnerNode;
        if (row != null && row->IsVisible() && tab != null && tab->AtkResNode.IsVisible())
        {
            // A window of its own: its name and an X below the log.
            bottom = (int)MathF.Round(tab->AtkResNode.ScreenY + 2f * at.Scale.Y);
            var end = (int)MathF.Round(tab->AtkResNode.ScreenY + 26f * at.Scale.Y);
            var close = NodeLab.ComponentOf(NodeLab.FindNode(manager, 6));
            var split = close == null ? right : right - (end - bottom);
            var title = new Box(left, bottom, split + line, end + line);
            PutBox(state, at, "title", title, look.BackColor, look);
            var text = addon->TabLabelNode;
            if (text != null && PutLabel(state, at, "title", BagSkin.WordsOf(text->NodeText.AsSpan().ToArray()), title, look, ColorOf(text), &text->AtkResNode, AlignmentType.Center, 0f) > 0f)
                state.Replaced.Add((nint)text);
            var back = NodeLab.FindNode(&addon->TabComponent->UldManager, 3);
            if (back != null && back->Type == NodeType.NineGrid)
                state.Replaced.Add((nint)back);
            if (addon->TabStartImageNode != null)
                state.Replaced.Add((nint)addon->TabStartImageNode);
            if (close != null)
            {
                var box = new Box(split, bottom, right + line, end + line);
                PutBox(state, at, "close", box, IsOver(Under(), close->OwnerNode) ? look.HoverColor : look.BackColor, look);
                var picture = NodeLab.FindNode(&close->UldManager, 2);
                if (picture != null && picture->Type == NodeType.Image && PutSign(state, at, "close", (168, 56), box, look, picture))
                    state.Replaced.Add((nint)picture);
            }
        }
        else if (log is { } chat)
        {
            (left, right, bottom) = chat;
        }
        PutBox(state, at, "log", new Box(left, top, right + line, bottom + line), look.LogColor, look);

        var scroll = NodeLab.ComponentOf(NodeLab.FindNode(&part->UldManager, 4));
        if (scroll == null || scroll->GetComponentType() != ComponentType.ScrollBar || scroll->OwnerNode == null || !scroll->OwnerNode->AtkResNode.IsVisible())
            return;
        PutScroll(state, at, "track", ((AtkComponentScrollBar*)scroll)->TrackNode, look.ScrollBackColor, look);
        PutScroll(state, at, "thumb", ((AtkComponentScrollBar*)scroll)->ThumbNode, look.ScrollColor, look);
    }

    private static void PutScroll(State state, Space at, string id, AtkComponentNode* node, Vector4 color, ChatLook look)
    {
        var part = NodeLab.ComponentOf((AtkResNode*)node);
        var grid = part == null ? null : NodeLab.FindNode(&part->UldManager, 2);
        if (grid == null || grid->Type != NodeType.NineGrid)
            return;
        state.Replaced.Add((nint)grid);
        if (!node->AtkResNode.IsVisible() || !grid->IsVisible() || SpaceOf(grid->ParentNode) is not { } there)
            return;
        var wide = Math.Max(2, (int)MathF.Round(4f * at.Scale.X));
        var x = there.X(grid->X + grid->Width / 2f) - wide / 2;
        int top = there.Y(grid->Y + 1f), bottom = there.Y(grid->Y + grid->Height - 1f);
        PutBox(state, at, id, new Box(x, top, x + wide, bottom), color, look, false, id == "thumb");
    }

    // ---------- Our pieces ----------

    private static Space? SpaceOf(AtkResNode* parent)
    {
        if (parent == null)
            return null;
        var scale = new Vector2(parent->Transform.M11, parent->Transform.M22);
        return scale.X > 0.1f && scale.X < 20f && scale.Y > 0.1f && scale.Y < 20f ? new Space(new Vector2(parent->ScreenX, parent->ScreenY), scale) : null;
    }

    // Boxes in the back one, texts and signs in the front one, both right in front of the game's background.
    private void Holders(State state, AtkResNode* background)
    {
        if (state.Parent != 0 && state.Parent != (nint)background)
            Remove(state);
        if (state.Back != null && state.Front != null)
            return;
        state.Parent = (nint)background;
        state.Back = new OwnHolder { IsVisible = true };
        state.Back.AttachNode(background, NodePosition.AfterTarget);
        state.Front = new OwnHolder { IsVisible = true };
        state.Front.AttachNode((AtkResNode*)state.Back.Node, NodePosition.AfterTarget);
    }

    private static void PutBox(State state, Space at, string id, Box box, Vector4 back, ChatLook look, bool bordered = true, bool front = false)
    {
        if (box.W <= 0 || box.H <= 0)
            return;
        if (!state.Plates.TryGetValue(id, out var plate))
        {
            state.Plates[id] = plate = new Plate { Piece = NewPiece() }; // first, so it is cleaned up if attaching fails
            plate.Piece.AttachNode((front ? state.Front : state.Back)!);
        }
        var wanted = bordered ? new PlateLook(box.W, box.H, Math.Clamp(look.Border, 0, 4), back, look.LineColor) : new PlateLook(4, 4, 0, back, default);
        if (plate.Look != wanted)
        {
            // A fresh texture: the piece takes it over, and frees the one it had.
            plate.Piece.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(wanted.W, wanted.H), HotbarReskin.DrawSlot(wanted.W, wanted.H, wanted.Border, wanted.Line, wanted.Back), "N'yar'pit chat"));
            plate.Piece.TextureSize = new Vector2(wanted.W, wanted.H);
            plate.Look = wanted;
        }
        Fit(plate.Piece, at.In(box.Left, box.Top), new Vector2(box.W, box.H) / at.Scale, box.W, box.H);
        plate.Piece.IsVisible = true;
        state.Used.Add("box " + id);
    }

    // The width of the text, 0: not drawn yet, or nothing to show.
    private float PutLabel(State state, Space at, string id, string words, Box box, ChatLook look, Vector4 color, AtkResNode* game, AlignmentType alignment, float inset)
    {
        if (words == "")
            return 0f;
        if (!state.Labels.TryGetValue(id, out var text))
        {
            state.Labels[id] = text = NewText();
            text.KeepsOld = true; // better the last one for a moment than a box that disappears
            text.AttachNode(state.Front!);
        }
        var width = texts.Update(text, at.In(box.Left, box.Top) + new Vector2(inset, 0f), new Vector2(box.W, box.H) / at.Scale, 1f, alignment, words,
            Math.Clamp(look.TextSize, 6, 24), look.Font, look.Bold, color, new Vector4(0f, 0f, 0f, 1f));
        if (width <= 0f)
            return 0f;
        if (game != null && text.Picture is { Gone: false, IsVisible: true } picture)
            HotbarReskin.CopyColors(game, picture);
        state.Used.Add("label " + id);
        return width;
    }

    // place: of the round button in the game's sheet. False: not ready yet.
    private bool PutSign(State state, Space at, string id, (int U, int V) place, Box box, ChatLook look, AtkResNode* game)
    {
        if (!signs.TryGetValue(place, out var task))
            signs[place] = task = Task.Run(() => ReadSign(place));
        if (!task.IsCompletedSuccessfully)
        {
            if (task.IsFaulted)
                LogOnce(task.Exception!, "ChatSkin: a button's sign could not be made.");
            return false;
        }
        if (!state.Signs.TryGetValue(id, out var sign))
        {
            state.Signs[id] = sign = new Sign { Piece = NewPiece() };
            sign.Piece.AttachNode(state.Front!);
        }
        var side = Math.Max(6, (int)MathF.Round(Math.Min(box.W, box.H) * SignPart));
        if (side % 2 != box.H % 2)
            side++; // exactly in the middle
        var wanted = (place.U, place.V, side, look.SignColor);
        if (sign.Shown != wanted)
        {
            sign.Piece.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(side, side), task.Result.Draw(JobIconStyle.Sign, side, side, 0, look.SignColor), "N'yar'pit chat sign"));
            sign.Piece.TextureSize = new Vector2(side, side);
            sign.Shown = wanted;
        }
        Fit(sign.Piece, at.In(box.Left + (box.W - side) / 2, box.Top + (box.H - side) / 2), new Vector2(side, side) / at.Scale, side, side);
        HotbarReskin.CopyColors(game, sign.Piece); // darker while it cannot be used
        sign.Piece.IsVisible = true;
        state.Used.Add("sign " + id);
        return true;
    }

    // The light sign of one of the game's round buttons, without the dark round plate. From the game's own file.
    public static JobSigns ReadSign((int U, int V) place, int side = 28, string sheet = SignSheet)
    {
        var file = Plugin.DataManager.GetFile<TexFile>(sheet) ?? throw new InvalidOperationException($"{sheet} not found");
        return LiftSign(file.ImageData, file.Header.Width, place.U * 2, place.V * 2, side * 2, sheet == ButtonSkin.BoardSigns);
    }

    // pixels: 4 bytes each (blue, green, red, alpha). square: the button is one, its sign goes into the corners.
    public static JobSigns LiftSign(byte[] pixels, int width, int left, int top, int size, bool square = false)
    {
        var one = new byte[size * size * 4];
        var radius = size * 0.3125f;
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var from = ((top + y) * width + left + x) * 4;
                var to = (y * size + x) * 4;
                float dx = x - (size - 1) / 2f, dy = y - (size - 1) / 2f;
                var light = (pixels[from] * 0.114f + pixels[from + 1] * 0.587f + pixels[from + 2] * 0.299f) * pixels[from + 3] / (255f * 255f);
                var outside = square ? Math.Max(Math.Abs(dx), Math.Abs(dy)) > size * 0.35f : dx * dx + dy * dy > radius * radius;
                var value = outside ? 0f : Math.Clamp((light - 0.36f) * 0.8f + 0.1f, 0f, 1f);
                one[to] = one[to + 1] = one[to + 2] = (byte)(255f * value);
                one[to + 3] = 255;
            }
        }
        return JobSigns.FromLight(one, size, size);
    }

    private static void HideUnused(State state)
    {
        foreach (var (id, plate) in state.Plates)
            if (!state.Used.Contains("box " + id))
                plate.Piece.IsVisible = false;
        foreach (var (id, text) in state.Labels)
            if (!state.Used.Contains("label " + id))
                text.Hide();
        foreach (var (id, sign) in state.Signs)
            if (!state.Used.Contains("sign " + id))
                sign.Piece.IsVisible = false;
    }

    // ---------- The channel ----------

    // Without the game's own symbols (other worlds, linkshells), which our fonts do not have.
    private static string ChannelWords(AtkTextNode* node)
    {
        var raw = node->NodeText.AsSpan();
        return raw.Length == 0 ? "" : string.Concat(SeString.Parse(raw.ToArray()).TextValue.Where(c => c is not (>= '' and <= '') && !char.IsControl(c))).Trim();
    }

    // The color of the channel in the game's Log Text Color. Null: not known, then the color of the game's own text.
    private static Vector4? ChannelColor()
    {
        var shell = RaptureShellModule.Instance();
        if (shell == null)
            return null;
        // The numbers as the plugin Chat 2 has them.
        UiConfigOption? option = shell->ChatType switch
        {
            0 => UiConfigOption.ColorTell,
            1 => UiConfigOption.ColorSay,
            2 => UiConfigOption.ColorParty,
            3 => UiConfigOption.ColorAlliance,
            4 => UiConfigOption.ColorYell,
            5 => UiConfigOption.ColorShout,
            6 => UiConfigOption.ColorFCompany,
            7 => UiConfigOption.ColorPvPGroup,
            8 => UiConfigOption.ColorBeginner,
            9 => UiConfigOption.ColorCWLS,
            10 => UiConfigOption.ColorCWLS2,
            11 => UiConfigOption.ColorCWLS3,
            12 => UiConfigOption.ColorCWLS4,
            13 => UiConfigOption.ColorCWLS5,
            14 => UiConfigOption.ColorCWLS6,
            15 => UiConfigOption.ColorCWLS7,
            16 => UiConfigOption.ColorCWLS8,
            19 => UiConfigOption.ColorLS1,
            20 => UiConfigOption.ColorLS2,
            21 => UiConfigOption.ColorLS3,
            22 => UiConfigOption.ColorLS4,
            23 => UiConfigOption.ColorLS5,
            24 => UiConfigOption.ColorLS6,
            25 => UiConfigOption.ColorLS7,
            26 => UiConfigOption.ColorLS8,
            _ => null,
        };
        if (option is not { } which || !Plugin.GameConfig.TryGet(which, out uint color))
            return null;
        return new Vector4((color >> 16 & 255) / 255f, (color >> 8 & 255) / 255f, (color & 255) / 255f, 1f);
    }

    private static Vector4 ColorOf(AtkTextNode* text) => new Vector4(text->TextColor.R, text->TextColor.G, text->TextColor.B, text->TextColor.A) / 255f;

    // ---------- The prompt's place ----------

    // Before the game works out where everything is on screen.
    private void OnBeforeUpdate(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("ChatSkin.OnBeforeUpdate");
        try
        {
            var addon = (AddonChatLog*)args.Addon.Address;
            var look = plugin.Configuration.ReskinChat;
            var on = Plugin.KamiReady && plugin.Configuration.ReskinEnabled && look.Enabled && addon->TabBarStartImageNode != null;
            if (on)
                KeepSize(addon, look); // first: the prompt is as wide as the chat
            MovePrompt(addon, promptX);
            if (!on)
                return; // OnUpdate puts it back
            SwitchHandle(addon, look.SizeLocked);
            // The bottom: making the chat higher or lower does not move it.
            if (placer.Apply((AtkUnitBase*)addon, look.Place, new Vector2(Side, addon->TabBarStartImageNode->AtkResNode.Y + 26f), false))
                plugin.Configuration.Save();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ChatSkin: moving the chat or its prompt failed.");
        }
    }

    private void KeepSize(AddonChatLog* addon, ChatLook look)
    {
        var window = (AtkUnitBase*)addon;
        var root = window->RootNode;
        var time = Environment.TickCount64;
        if (saveAt != 0 && time > saveAt)
        {
            saveAt = 0;
            plugin.Configuration.Save();
        }
        if (root == null || !window->IsVisible || !window->IsReady || !(root->Transform.M11 > 0.1f))
            return;
        // What is around our boxes: the window is that much larger.
        var scale = root->Transform.M11;
        var line = Math.Clamp(look.Border, 0, 4);
        var beside = (int)(2f * Side);
        var above = (int)MathF.Round(root->Height - addon->TabBarStartImageNode->AtkResNode.Y - 26f + Side);
        (int W, int H) now = (root->Width, root->Height);
        (int W, int H) wanted = ((int)MathF.Round(look.Width / scale) + beside, (int)MathF.Round((look.Height - line) / scale) + above);

        if (!look.SizeFilled || (now != wanted && !look.SizeLocked && settled == (look.Width, look.Height)))
        {
            // The first time, or the handle was dragged.
            look.Width = (int)MathF.Round((now.W - beside) * scale);
            look.Height = (int)MathF.Round((now.H - above) * scale) + line;
            if (!look.SizeFilled || settled != (look.Width, look.Height))
                saveAt = time + 500; // not for every step of the mouse
            look.SizeFilled = true;
            settled = (look.Width, look.Height);
            return;
        }
        if (now == wanted || (asked == wanted && got == now)) // the second: as near as the game allows
        {
            settled = (look.Width, look.Height);
            return;
        }
        if (time < nextResize)
            return; // all messages get their lines again: not every frame while a setting is dragged
        nextResize = time + 100;
        gameSize ??= now;
        window->SetSizeFromConfig(wanted.W, wanted.H);
        asked = wanted;
        got = (root->Width, root->Height);
        settled = (look.Width, look.Height);
    }

    private void SwitchHandle(AddonChatLog* addon, bool off)
    {
        var button = addon == null ? null : (AtkComponentBase*)addon->ResizeButton;
        var node = button == null ? null : (AtkResNode*)button->OwnerNode;
        if (node == null)
            return;
        if (off && node->IsVisible())
        {
            node->ToggleVisibility(false);
            handle = (nint)node;
        }
        else if (!off && handle != 0)
        {
            if (handle == (nint)node)
                node->ToggleVisibility(true);
            handle = 0;
        }
    }

    private void MovePrompt(AddonChatLog* addon, float? wanted)
    {
        if (addon == null || addon->TextInput == null || ((AtkUnitBase*)addon)->RootNode == null)
            return;
        var input = (AtkComponentInputBase*)addon->TextInput;
        var owner = ((AtkComponentBase*)input)->OwnerNode;
        if (owner == null || input->AtkTextNode == null)
            return;
        var node = &owner->AtkResNode;
        var text = &input->AtkTextNode->AtkResNode;
        var zone = (AtkResNode*)input->CollisionNode;
        int chat = ((AtkUnitBase*)addon)->RootNode->Width;
        if (prompt != null && prompt.Address != (nint)node)
            prompt = null;
        if (prompt == null)
        {
            if (wanted == null)
                return;
            prompt = new Prompt((nint)node, node->X, node->Width - chat, text->Width - chat, zone == null ? 0 : zone->Width - chat);
        }

        // The chat's width can change at any time: always worked out again from it.
        var x = wanted ?? prompt.X;
        var less = (int)MathF.Round(x - prompt.X);
        if (MathF.Abs(node->X - x) > 0.01f)
            node->SetXFloat(x);
        SetWidth(node, chat + prompt.Width - less);
        SetWidth(text, chat + prompt.TextWidth - less);
        if (zone != null && zone != node)
            SetWidth(zone, chat + prompt.ZoneWidth - less);
        if (wanted == null)
            prompt = null;
    }

    private static void SetWidth(AtkResNode* node, int width)
    {
        var value = (ushort)Math.Clamp(width, 10, 4000);
        if (node->Width != value)
            node->SetWidth(value);
    }

    // ---------- The game's pieces ----------

    private static AtkResNode* Under()
    {
        var stage = AtkStage.Instance();
        return stage == null || stage->AtkCollisionManager == null ? null : (AtkResNode*)stage->AtkCollisionManager->IntersectingCollisionNode;
    }

    private static bool IsOver(AtkResNode* under, AtkComponentNode* part)
    {
        for (var depth = 0; under != null && part != null && depth < 5; depth++, under = under->ParentNode)
            if (under == (AtkResNode*)part)
                return true;
        return false;
    }

    // After the game's update (which works out Alpha_2 again) and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("ChatSkin.OnWindow");
        if (!windows.TryGetValue(args.AddonName, out var state) || (state.Replaced.Count == 0 && state.Hidden.Count == 0))
            return;
        try
        {
            if (args.AddonName == Chat && handle != 0) // if the game switched it on again
                SwitchHandle((AddonChatLog*)args.Addon.Address, plugin.Configuration.ReskinChat.SizeLocked);
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (addon == null || !addon->IsReady || !addon->IsVisible)
                return;
            BagSkin.HideGamePieces(&addon->UldManager, state.Replaced, state.Hidden, 0);
            state.Hidden.IntersectWith(state.Replaced); // forget those that no longer exist
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ChatSkin: hiding the game's pieces failed.");
        }
    }

    // The pieces of one part: number, type, place, size, visible, alpha. Once in the log, for when something does not fit.
    private static string PiecesOf(AtkUldManager* manager)
    {
        var text = "";
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node != null)
                text += $" #{node->NodeId}t{(ushort)node->Type}({node->X},{node->Y} {node->Width}x{node->Height} v{(node->IsVisible() ? 1 : 0)} a{node->Color.A})";
        }
        return text;
    }

    // ---------- Cleaning up ----------

    // The game is about to take this window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (!windows.TryGetValue(args.AddonName, out var state))
            return;
        state.Replaced.Clear();
        state.Hidden.Clear();
        Remove(state);
        if (args.AddonName == Chat)
        {
            (prompt, promptX) = (null, null);
            placer.Forget();
            gameSize = null;
            asked = got = default;
            handle = 0;
        }
    }

    private void RemoveAll()
    {
        promptX = null;
        foreach (var (name, state) in windows)
        {
            state.Replaced.Clear();
            try
            {
                var addon = state.Hidden.Count == 0 && (name != Chat || (prompt == null && !placer.Moved && gameSize == null && handle == 0)) ? null : Window(name);
                if (addon != null)
                {
                    BagSkin.HideGamePieces(&addon->UldManager, state.Replaced, state.Hidden, 0);
                    if (name == Chat)
                    {
                        MovePrompt((AddonChatLog*)addon, null);
                        placer.PutBack(addon);
                        SwitchHandle((AddonChatLog*)addon, false);
                        if (gameSize is { } size)
                            addon->SetSizeFromConfig(size.W, size.H);
                    }
                }
            }
            catch (Exception ex)
            {
                LogOnce(ex, "ChatSkin: putting the game's pieces back failed.");
            }
            state.Hidden.Clear();
            Remove(state);
        }
        prompt = null;
        gameSize = null;
        asked = got = default;
        handle = 0;
    }

    private void Remove(State state)
    {
        state.Parent = 0;
        try
        {
            foreach (var text in state.Labels.Values)
                text.DisposeAll();
            foreach (var sign in state.Signs.Values)
                if (!sign.Piece.Gone)
                    sign.Piece.Dispose();
            foreach (var plate in state.Plates.Values)
                if (!plate.Piece.Gone)
                    plate.Piece.Dispose();
            if (state.Front is { Gone: false })
                state.Front.Dispose();
            if (state.Back is { Gone: false })
                state.Back.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ChatSkin: removing pieces failed.");
        }
        state.Labels.Clear();
        state.Signs.Clear();
        state.Plates.Clear();
        state.Front = state.Back = null;
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
