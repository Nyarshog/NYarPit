using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Fate;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;

namespace NYarPit;

// Reskin > Misc. > Duty List.
[Serializable]
public class DutyListLook
{
    public bool Enabled { get; set; } = true;
    // X: the edge with the icons, so the right one unless ToRight.
    public SkinPlace Place { get; set; } = new();
    public bool ToRight { get; set; } = false; // icons on the left, the text runs to the right of them
    public NameplateFont Font { get; set; } = NameplateFont.Overpass;
    public bool Bold { get; set; } = false;
    public int TextSize { get; set; } = 100; // percent of the game's, which has several sizes
    public Vector4 OutlineColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 QuestColor { get; set; } = new(1f, 0.8f, 0.32f, 1f); // quest names and headings: as the minimap's cog while it is on (owner, 2026-12-19)

    // The Level Sync button and the bars. Borders in screen pixels.
    public int Border { get; set; } = 1;
    public Vector4 LineColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 BackColor { get; set; } = new(0.12f, 0.12f, 0.12f, 0.9f);
    public Vector4 HoverColor { get; set; } = new(0.25f, 0.25f, 0.25f, 1f);
    public Vector4 SyncedColor { get; set; } = new(0.13f, 0.32f, 0.45f, 1f); // the button while you are synced
    public int BarHeight { get; set; } = 14;
    public bool GameBarColor { get; set; } = true; // the game uses several, such as for who is winning
    public Vector4 BarColor { get; set; } = new(0.17f, 0.72f, 0.9f, 1f);
    public bool BarPercent { get; set; } = true;
    public bool BarNumber { get; set; } = false; // what you handed in, where a FATE counts that
    public int BarTextSize { get; set; } = 11;
    public int BarGap { get; set; } = 6; // between a short bar and the text beside it
}

// The duty list (window "_ToDoList", ToDoList.uld): its texts in our font, in the game's colors except for quest names. No boxes, except for the Level
// Sync button (template #12) and the bars (#11 the long one of FATEs, #2 and #3 short ones with their number on them). Those are
// behind the game's pieces, so a sign or text of the game stays in front. A bar's value is the ScaleX of its fill (read in the
// game's program file).
//
// NEVER put a piece of ours in this window: that crashed the game (CopiedLines). Ours are in KamiToolKit's overlay window, in screen
// pixels, behind everything.
//
// The game makes a line for each quest, objective, timer... as a copy of one of its templates #2 to #12, and every template holds
// a left and a right aligned form of its text. So the texts are looked up each frame instead of by number.
//
// Direction: the game has both itself, and picks by the half of the screen the window is in (read in its program file: OnMove sets
// RightAligned and has the list made again). New write: RightAligned, right before the game makes the list. After a change the
// game's own OnMove is called, the same that Edit HUD causes. When switched off the game picks again.
public sealed unsafe class ToDoSkin : IDisposable
{
    public const float Wide = 400f; // the window, in its own units

    private const string Window = "_ToDoList";
    private const uint MostNodeId = 1_000_000; // higher ones are other plugins' pieces, and ours
    private static readonly string[] OverlayNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private const int NewTextsPerFrame = 3;
    private const int MostTries = 3;
    private const uint ButtonKind = 12, LongBarKind = 11;
    private const string QuestRow = "/7"; // copies of template #7: 70001 and on
    // Sheet Addon: "Duty Information" (in a duty) and "Duty Finder" (while waiting in the queue; there are two of it, which one is used here is not known).
    private static readonly Lazy<HashSet<string>> headings = new(() => new uint[] { 10057, 2500, 2832 }
        .Select(row => Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(row)?.Text.ExtractText() ?? "").Where(words => words != "").ToHashSet());

    // Lines null: something our fonts cannot show (colors, icons), so the game's text stays.
    private sealed record Words(byte[] Raw, int Width, string[]? Lines);

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes, behind; // texts; behind them: button and bars
    private TrackerNode? holder; // of both
    private readonly WindowPlacer placer = new();
    private readonly Dictionary<string, Words> known = [];
    private readonly Dictionary<string, float> widths = []; // of what we drew last, in screen pixels
    private readonly HashSet<string> loggedErrors = [];
    private bool turned; // we picked the direction
    private int tries;

    // Not a setting: off again after a reload. TrackerMover draws the handle.
    public bool Unlocked;

    // In the window's own units.
    public Vector2 BoxesSize { get; private set; } = new(Wide, 80f);

    public ToDoSkin(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        behind = new SkinBoxes(texts);
        // Registered before KamiToolKit's own listeners (made later), so our pieces are gone before its windows are.
        foreach (var name in OverlayNames)
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnOverlayClosing);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreRequestedUpdate, Window, OnListChanging);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostRequestedUpdate, Window, OnListChanged);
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
        Plugin.AddonLifecycle.UnregisterListener(OnOverlayClosing);
        Plugin.AddonLifecycle.UnregisterListener(OnListChanging);
        Plugin.AddonLifecycle.UnregisterListener(OnListChanged);
        Plugin.AddonLifecycle.UnregisterListener(OnBeforeUpdate);
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        PutBack(Addon());
        texts.Dispose();
    }

    private static AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Window).Address;

    private bool IsOn => Plugin.KamiReady && plugin.Configuration.ReskinEnabled && plugin.Configuration.ReskinDutyList.Enabled;

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("ToDoSkin.OnUpdate");
        var addon = Addon();
        if (!IsOn)
        {
            PutBack(addon);
            return;
        }
        if (addon == null || !addon->IsReady || !addon->IsVisible || !SkinBoxes.IsShown(addon->RootNode))
        {
            if (holder != null)
                holder.IsVisible = false;
            return;
        }
        try
        {
            texts.NewFrame(NewTextsPerFrame);
            Update(addon, plugin.Configuration.ReskinDutyList);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ToDoSkin failed.");
            boxes.PutBack(addon);
            behind.PutBack(addon);
            RemoveHolder();
        }
    }

    private void Update(AtkUnitBase* addon, DutyListLook look)
    {
        var root = addon->RootNode;
        if (PixelSpace.Of(root) is not { } window || plugin.OverlayWindows.Failed || Plugin.ObjectTable.LocalPlayer == null)
            return;
        if (holder == null)
        {
            holder = new TrackerNode(OverlayLayer.BehindUserInterface) { Size = new Vector2(Wide, 80f) };
            plugin.OverlayWindows.Add(holder);
        }
        holder.IsVisible = true;
        // As soon as KamiToolKit's window is ready.
        var ours = (AtkResNode*)holder.Node;
        if (ours == null || ours->ParentNode == null || PixelSpace.Of(ours) is not { } at)
            return;
        var zoom = window.Scale.Y; // how large the game's window is drawn
        BoxesSize = new Vector2(Wide, Math.Max((int)root->Height, 30));

        var found = new List<(string Id, nint Text)>();
        Find(&addon->UldManager, "", 0, found);
        var parts = new List<(string Id, uint Kind, nint Part)>();
        FindParts(&addon->UldManager, parts);
        foreach (var kind in parts.Select(p => p.Kind).Distinct())
            if (loggedErrors.Add($"part {kind}"))
                Plugin.Log.Information($"ToDoSkin: template {kind}: {string.Concat(parts.Where(p => p.Kind == kind).Select(p => SkinBoxes.PiecesOf(&((AtkComponentBase*)p.Part)->UldManager) + " |"))}");
        if (found.Count > 0 && loggedErrors.Add("pieces"))
            Plugin.Log.Information($"ToDoSkin: right {((AddonToDoList*)addon)->RightAligned}, pieces: {SkinBoxes.PiecesOf(&addon->UldManager)}");

        boxes.Begin(ours, NodePosition.AsLastChild);
        widths.Clear();
        var shortBars = ShortBars(parts);
        var numbered = new HashSet<string>(); // short bars that have a number of the game on them
        foreach (var (id, text) in found)
        {
            var shift = 0f;
            foreach (var (row, bar) in shortBars)
            {
                if (id.StartsWith(row) && Beside((AtkTextNode*)text, bar, Math.Clamp(look.BarGap, 0, 40) * zoom) is { } away)
                    shift = away;
                else if (id.StartsWith(row))
                    numbered.Add(row);
            }
            PutText(at, id, (AtkTextNode*)text, zoom, shift, look);
        }
        behind.Begin(ours, NodePosition.AsFirstChild);
        foreach (var (id, kind, part) in parts)
        {
            if (kind == ButtonKind)
                PutButton(at, id, (AtkComponentBase*)part, look);
            else
                PutBar(at, id, kind, (AtkComponentBase*)part, zoom, numbered.Contains(RowOf((AtkComponentBase*)part)), look);
        }
        boxes.End();
        behind.End();
    }

    // Copies of a template: its number, then four more digits.
    private static void FindParts(AtkUldManager* manager, List<(string, uint, nint)> parts)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || node->NodeId >= MostNodeId || !SkinBoxes.IsShown(node))
                continue;
            var kind = node->NodeId >= 10000 ? node->NodeId / 10000 : node->NodeId;
            var part = kind is ButtonKind or LongBarKind or 2 or 3 ? NodeLab.ComponentOf(node) : null;
            if (part != null)
                parts.Add(($"part {node->NodeId}", kind, (nint)part));
        }
    }

    // As the numbers of the texts in this line begin.
    private static string RowOf(AtkComponentBase* row) => $"/{row->OwnerNode->AtkResNode.NodeId}/";

    private static List<(string Row, PixelBox Box)> ShortBars(List<(string Id, uint Kind, nint Part)> parts)
    {
        var bars = new List<(string, PixelBox)>();
        foreach (var (_, kind, part) in parts)
        {
            var row = (AtkComponentBase*)part;
            var frame = kind is 2 or 3 ? NodeLab.FindNode(&row->UldManager, 3) : null;
            if (frame != null && frame->Type == NodeType.NineGrid && SkinBoxes.IsShown(frame) && BoxOf(frame) is { } box)
                bars.Add((RowOf(row), box));
        }
        return bars;
    }

    // How far a text must move to leave this much room between it and the bar. Null: it is the number on the bar.
    private static float? Beside(AtkTextNode* text, PixelBox bar, float gap)
    {
        if (BoxOf(&text->AtkResNode) is not { } box)
            return 0f;
        var middle = (bar.Left + bar.Right) / 2;
        // The edge its words begin or end at, the only one that is sure: the room for them is wider than they are.
        return ((int)text->AlignmentType % 3) switch
        {
            2 => box.Right <= middle ? Math.Min(0f, bar.Left - gap - box.Right) : box.Left >= bar.Left - 2 ? null : 0f,
            0 => box.Left >= middle ? Math.Max(0f, bar.Right + gap - box.Left) : box.Left >= bar.Left - 2 ? null : 0f,
            _ => box.Left >= bar.Left - 2 && box.Right <= bar.Right + 2 ? null : 0f,
        };
    }

    // Where a piece is on screen. Null: not known yet.
    private static PixelBox? BoxOf(AtkResNode* node)
    {
        var (x, y) = (node->Transform.M11, node->Transform.M22);
        if (!(x > 0.1f) || !(y > 0.1f))
            return null;
        return new PixelBox((int)MathF.Round(node->ScreenX), (int)MathF.Round(node->ScreenY),
            (int)MathF.Round(node->ScreenX + node->Width * x), (int)MathF.Round(node->ScreenY + node->Height * y));
    }

    private void PutButton(PixelSpace at, string id, AtkComponentBase* row, DutyListLook look)
    {
        var part = NodeLab.ComponentOf(NodeLab.FindNode(&row->UldManager, 4));
        var zone = part == null ? null : NodeLab.FindNode(&part->UldManager, 7); // what answers the mouse
        if (zone == null || part->GetComponentType() != ComponentType.CheckBox || !SkinBoxes.IsShown((AtkResNode*)part->OwnerNode) || BoxOf(zone) is not { } box)
            return;
        var color = ((AtkComponentCheckBox*)part)->IsChecked ? look.SyncedColor : look.BackColor;
        if (SkinBoxes.IsOver((AtkResNode*)part->OwnerNode))
            color = look.HoverColor;
        behind.Box(at, id, box, Math.Clamp(look.Border, 0, 4), color, look.LineColor);
        foreach (var number in new uint[] { 2, 4, 6 })
            Replace(&part->UldManager, number);
    }

    private void PutBar(PixelSpace at, string id, uint kind, AtkComponentBase* row, float zoom, bool numbered, DutyListLook look)
    {
        var fill = NodeLab.FindNode(&row->UldManager, 2);
        var frame = NodeLab.FindNode(&row->UldManager, kind == LongBarKind ? 4u : 3u);
        if (fill == null || frame == null || fill->Type != NodeType.NineGrid || frame->Type != NodeType.NineGrid || !SkinBoxes.IsShown(frame) || BoxOf(frame) is not { } place)
            return;
        var border = Math.Clamp(look.Border, 0, 4);
        var tall = Math.Max(2 * border + 1, (int)MathF.Round(Math.Clamp(look.BarHeight, 4, 30) * zoom));
        var top = (place.Top + place.Bottom - tall) / 2;
        var box = new PixelBox(place.Left, top, place.Right, top + tall);
        var part = fill->IsVisible() ? Math.Clamp(fill->ScaleX, 0f, 1f) : 0f;
        behind.Box(at, id, box, border, look.BackColor, look.LineColor);
        var inside = new PixelBox(box.Left + border, box.Top + border, box.Left + border + (int)MathF.Round((box.W - 2 * border) * part), box.Bottom - border);
        behind.Fill(at, id + " fill", inside, look.GameBarColor && ColorOfGame(frame) is { } own ? own : look.BarColor);
        foreach (var number in new uint[] { 2, 3, 4 })
            Replace(&row->UldManager, number);

        if (numbered)
            return; // the game's own number is on it, and is in our font already
        var percent = (int)MathF.Round(part * 100f);
        var words = (look.BarNumber && kind == LongBarKind ? NumberOf(percent) : null) ?? (look.BarPercent ? $"{percent}%" : "");
        boxes.Label(at, id + " number", words, box, (int)MathF.Round(look.BarTextSize * zoom), look.Font, look.Bold, Vector4.One, PixelTint.None, 0f, AlignmentType.Center, look.OutlineColor);
    }

    private void Replace(AtkUldManager* manager, uint number)
    {
        var node = NodeLab.FindNode(manager, number);
        if (node != null && node->Type == NodeType.NineGrid)
            behind.Replaced.Add((nint)node);
    }

    // Null: the game did not color it.
    private static Vector4? ColorOfGame(AtkResNode* node)
        => node->Color is { R: > 250, G: > 250, B: > 250 } ? null : new Vector4(node->Color.R / 255f, node->Color.G / 255f, node->Color.B / 255f, 1f);

    // The only number besides the percentage that the game gets for a FATE: the items you handed in. Null: this bar has none.
    private static string? NumberOf(int percent)
    {
        var manager = FateManager.Instance();
        var fate = manager == null ? null : manager->CurrentFate;
        return fate == null || fate->Progress != percent || (fate->EventItem == 0 && fate->TurnInEventItem == 0) ? null : $"{fate->HandInCount}";
    }

    private static void Find(AtkUldManager* manager, string path, int depth, List<(string, nint)> found)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || node->NodeId >= MostNodeId || !node->IsVisible())
                continue;
            var id = $"{path}/{node->NodeId}";
            if (node->Type == NodeType.Text)
            {
                if (((AtkTextNode*)node)->NodeText.AsSpan().Length > 0 && SkinBoxes.IsShown(node))
                    found.Add((id, (nint)node));
                continue;
            }
            var part = NodeLab.ComponentOf(node);
            if (part != null && depth < 3)
                Find(&part->UldManager, id, depth + 1, found);
        }
    }

    // How wide we draw this line of the list, in screen pixels. Null: we do not.
    public float? WidthOf(string line) => holder is { IsVisible: true } && widths.TryGetValue(line, out var wide) ? wide : null;

    private void PutText(PixelSpace at, string id, AtkTextNode* text, float zoom, float shift, DutyListLook look)
    {
        var node = &text->AtkResNode;
        var scale = new Vector2(node->Transform.M11, node->Transform.M22);
        if (!(scale.X > 0.1f) || !(scale.Y > 0.1f))
            return; // its place on screen is not known yet
        var raw = text->NodeText.AsSpan();
        var before = known.GetValueOrDefault(id);
        var words = before;
        if (words == null || words.Width != node->Width || !raw.SequenceEqual(words.Raw))
            known[id] = words = new Words(raw.ToArray(), node->Width, LinesOf(text));
        if (words.Lines is not { Length: > 0 } lines)
            return;

        // Numbered like a phone's keys: 0 to 2 at the top, 3 to 5 in the middle, 6 to 8 at the bottom; left, middle, right.
        var (side, height) = ((int)text->AlignmentType % 3, (int)text->AlignmentType / 3);
        var step = (text->LineSpacing > 0 ? text->LineSpacing : text->FontSize + 4) * scale.Y;
        float left = node->ScreenX + shift, right = left + node->Width * scale.X, tall = node->Height * scale.Y;
        // Our font can be a bit wider: there is room on the side the text runs to.
        if (side != 0)
            left -= Wide * scale.X;
        if (side != 2)
            right += Wide * scale.X;
        var top = node->ScreenY + (height switch { 0 => 0f, 1 => (tall - step * lines.Length) / 2f, _ => tall - step * lines.Length });

        var size = (int)MathF.Round(text->FontSize * Math.Clamp(look.TextSize, 50, 200) / 100f * zoom);
        var tint = PixelTint.Of(node, null); // with the whole window's: ours are not inside it
        // The game only tells a quest's name from its objectives by the color of the glow around it, which ours does not have.
        var color = SkinBoxes.ColorOf(text);
        if ((id.StartsWith(QuestRow) && id.IndexOf('/', 1) == 6) || headings.Value.Contains(string.Join(" ", lines)))
            color = look.QuestColor with { W = look.QuestColor.W * color.W };
        var all = true;
        for (var i = 0; i < lines.Length; i++)
        {
            var box = new PixelBox((int)MathF.Round(left), (int)MathF.Round(top + i * step), (int)MathF.Round(right), (int)MathF.Round(top + (i + 1) * step));
            var align = side switch { 0 => AlignmentType.Left, 1 => AlignmentType.Center, _ => AlignmentType.Right };
            var wide = boxes.Label(at, $"{id} {i}", lines[i], box, size, look.Font, look.Bold, color, tint, 0f, align, look.OutlineColor);
            all &= wide > 0f;
            if (wide > 0f)
                widths[lines[i]] = wide * at.Scale.X;
        }
        if (all) // the game's stays until ours is drawn
            boxes.Replaced.Add((nint)text);
    }

    private static string[]? LinesOf(AtkTextNode* text)
    {
        var parsed = SeString.Parse(GameLanguage.WithoutBreaks(text->NodeText.AsSpan().ToArray()));
        if (parsed.Payloads.Any(p => p.Type is PayloadType.Icon or PayloadType.UIForeground or PayloadType.UIGlow))
            return null;
        var lines = parsed.TextValue.Replace("\r\n", "\n").Split(['\n', '\r']).Select(l => l.Trim()).Where(l => l != "").ToArray();
        if (lines.Length != 1 || text->LineSpacing == 0)
            return lines;

        // A long one that the game breaks itself: as many lines, so it fits in the same room.
        ushort width = 0, height = 0;
        text->GetTextDrawSize(&width, &height, null, 0, -1, false);
        return Break(lines[0], Math.Clamp((int)MathF.Round((float)height / text->LineSpacing), 1, 4));
    }

    // Between words, in lines about as long as each other.
    public static string[] Break(string line, int count)
    {
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        count = Math.Min(count, words.Length);
        if (count <= 1)
            return [line];
        // The shortest length that needs no more lines than this.
        for (var most = line.Length / count; ; most++)
        {
            var lines = new List<string>();
            foreach (var word in words)
            {
                if (lines.Count > 0 && lines[^1].Length + 1 + word.Length <= most)
                    lines[^1] += " " + word;
                else
                    lines.Add(word);
            }
            if (lines.Count <= count)
                return [.. lines];
        }
    }

    // ---------- Place and direction ----------

    // Right before the game makes its list.
    private void OnListChanging(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("ToDoSkin.OnListChanging");
        var addon = (AddonToDoList*)args.Addon.Address;
        if (!IsOn || addon == null)
            return;
        addon->RightAligned = !plugin.Configuration.ReskinDutyList.ToRight;
        addon->XPosition = (ushort)((AtkUnitBase*)addon)->X; // it took it from the top piece, so maybe ours, and makes it the window's own
        turned = true;
    }

    private void OnListChanged(AddonEvent type, AddonArgs args) => Place((AtkUnitBase*)args.Addon.Address);

    // Before the game works out where everything is on screen.
    private void OnBeforeUpdate(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("ToDoSkin.OnBeforeUpdate");
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (!IsOn || addon == null)
            return; // OnUpdate puts it back
        try
        {
            if (((AddonToDoList*)addon)->RightAligned != plugin.Configuration.ReskinDutyList.ToRight)
                tries = 0;
            else if (tries < MostTries && addon->IsVisible && addon->IsReady)
            {
                tries++;
                addon->OnMove(); // makes the list again, through OnListChanging
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ToDoSkin: turning the list failed.");
        }
        Place(addon);
    }

    private void Place(AtkUnitBase* addon)
    {
        if (!IsOn)
            return;
        try
        {
            var look = plugin.Configuration.ReskinDutyList;
            if (placer.Apply(addon, look.Place, new Vector2(look.ToRight ? 0f : Wide, 0f)))
                plugin.Configuration.Save();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ToDoSkin: moving the window failed.");
        }
    }

    // ---------- The game's pieces ----------

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("ToDoSkin.OnWindow");
        try
        {
            boxes.HideGamePieces((AtkUnitBase*)args.Addon.Address);
            behind.HideGamePieces((AtkUnitBase*)args.Addon.Address);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ToDoSkin: hiding the game's pieces failed.");
        }
    }

    private void OnOverlayClosing(AddonEvent type, AddonArgs args) => PutBack(Addon());

    private void RemoveHolder()
    {
        if (holder == null)
            return;
        var old = holder;
        holder = null;
        try
        {
            plugin.OverlayWindows.Remove(old);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ToDoSkin: removing our pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        placer.Forget();
        turned = false;
        tries = 0;
        PutBack(null);
    }

    private void PutBack(AtkUnitBase* addon)
    {
        try
        {
            placer.PutBack(addon);
            boxes.PutBack(addon);
            behind.PutBack(addon);
            RemoveHolder();
            known.Clear();
            widths.Clear();
            if (turned)
            {
                turned = false;
                tries = 0;
                if (addon != null && addon->IsReady)
                    addon->OnMove(); // the game picks the direction again
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ToDoSkin: putting the game's pieces back failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
