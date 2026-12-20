using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// Reskin > Misc. > Click Menus. Border in screen pixels.
[Serializable]
public class ClickMenuLook
{
    public bool Enabled { get; set; } = true;
    public int Border { get; set; } = 1;
    public Vector4 BackColor { get; set; } = new(0.12f, 0.12f, 0.12f, 1f);
    public Vector4 TitleColor { get; set; } = new(0.06f, 0.06f, 0.06f, 1f);
    public Vector4 HoverColor { get; set; } = new(0.25f, 0.25f, 0.25f, 1f);
    public Vector4 LineColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 CheckColor { get; set; } = new(1f, 0.7f, 0.2f, 1f); // the check at the channel in use
    public NameplateFont Font { get; set; } = NameplateFont.Overpass;
    public bool Bold { get; set; } = false;
    public int TextSize { get; set; } = 13;
}

// The menus of a right click and of the main menu's buttons: a flat box, our font, and a flat line under the mouse.
//
// Windows "ContextMenu" and "AddonContextSub" (a menu opened from a menu) use ContextMenu.uld, "AddonContextMenuTitle" uses
// ContextMenuTitle.uld: the background is #2 in the window part; title #2 and line #3; a list with a button per line, in it
// the text #3, the background #6 and the highlight #7 (shown by its alpha). Texts with colors or symbols in them, such as
// those other plugins add, stay the game's: our fonts cannot show those.
//
// The chat's menu of channels is no window but a part of "ChatLog": list #3 in the drop down #3, with its own background #3 and
// lines with a check #2, the text #3, the background #4 and the highlight #5.
public sealed unsafe class ClickMenuSkin : IDisposable
{
    private const uint MostNodeId = 1_000_000; // higher ones are other plugins' pieces, and ours
    private const int NewTextsPerFrame = 6;

    private static readonly string[] Names = ["ContextMenu", "AddonContextSub", "AddonContextMenuTitle", Chat];
    private const string Chat = "ChatLog";

    // The visible part of the game's background inside its picture (WindowH_Bg).
    private const float Side = 6f, Top = 5f, Below = 9f;

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly Dictionary<string, SkinBoxes> windows;
    private readonly HashSet<string> loggedErrors = [];

    public ClickMenuSkin(Plugin plugin)
    {
        this.plugin = plugin;
        windows = Names.ToDictionary(name => name, _ => new SkinBoxes(texts));
        foreach (var name in Names)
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
        foreach (var (name, boxes) in windows)
            PutBack(boxes, Window(name));
        texts.Dispose();
    }

    private static AtkUnitBase* Window(string name) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("ClickMenuSkin.OnUpdate");
        var look = plugin.Configuration.ReskinClickMenus;
        var on = Plugin.KamiReady && plugin.Configuration.ReskinEnabled && look.Enabled;
        texts.NewFrame(NewTextsPerFrame);
        foreach (var (name, boxes) in windows)
        {
            var addon = Window(name);
            if (!on)
            {
                PutBack(boxes, addon);
                continue;
            }
            if (addon == null)
                continue;
            if (!addon->IsVisible || !addon->IsReady)
            {
                // Ours still has the lines of the last time: not shown until they are right again.
                boxes.HideOurs();
                continue;
            }
            try
            {
                if (name == Chat)
                    UpdateChat(addon, boxes, look);
                else
                    Update(name, addon, boxes, look);
            }
            catch (Exception ex)
            {
                LogOnce(ex, $"ClickMenuSkin: {name} failed.");
                PutBack(boxes, addon);
            }
        }
    }

    // The menu of channels, open or closed.
    private void UpdateChat(AtkUnitBase* addon, SkinBoxes boxes, ClickMenuLook look)
    {
        var drop = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, 3));
        var list = drop == null ? null : NodeLab.FindNode(&drop->UldManager, 3);
        var part = NodeLab.ComponentOf(list);
        var grid = part == null ? null : NodeLab.FindNode(&part->UldManager, 3);
        if (grid == null || grid->Type != NodeType.NineGrid || !SkinBoxes.IsShown(list) || PixelSpace.Of(grid->ParentNode) is not { } at)
        {
            boxes.HideOurs();
            return;
        }
        if (loggedErrors.Add("pieces chat"))
            Plugin.Log.Information($"ClickMenuSkin pieces of the channels: list ({list->X},{list->Y} {list->Width}x{list->Height}) {SkinBoxes.PiecesOf(&part->UldManager)}");
        var rows = new List<(string, nint)>(); // before anything of ours is added, see RowsOf
        AddRows(rows, part, "");
        boxes.Begin(grid, false);
        boxes.Replaced.Add((nint)grid);
        // The visible part of this background (ListB).
        var frame = new PixelBox(at.X(grid->X + 5f), at.Y(grid->Y + 2f), at.X(grid->X + grid->Width - 5f), at.Y(grid->Y + grid->Height - 8f));
        boxes.Box(at, "frame", frame, Math.Clamp(look.Border, 0, 4), look.BackColor, look.LineColor);
        PutRows(boxes, at, grid->ParentNode, frame, rows, 4, 5, 2, look.TextSize - 1, look);
        boxes.End();
    }

    private void Update(string name, AtkUnitBase* addon, SkinBoxes boxes, ClickMenuLook look)
    {
        var manager = &addon->UldManager;
        if (loggedErrors.Add("pieces " + name))
            Plugin.Log.Information($"ClickMenuSkin pieces of {name}: {SkinBoxes.PiecesOf(manager)}");
        var window = (AtkResNode*)addon->WindowNode;
        var inside = NodeLab.ComponentOf(window);
        var grid = inside == null ? null : NodeLab.FindNode(&inside->UldManager, 2);
        if (grid == null || grid->Type != NodeType.NineGrid || PixelSpace.Of(window->ParentNode) is not { } at)
            return;
        var around = window->ParentNode;
        var rows = RowsOf(manager, window);
        boxes.Begin(window, false);
        boxes.Replaced.Add((nint)grid);

        var line = Math.Clamp(look.Border, 0, 4);
        float x = window->X + grid->X, y = window->Y + grid->Y;
        var frame = new PixelBox(at.X(x + Side), at.Y(y + Top), at.X(x + grid->Width - Side), at.Y(y + grid->Height - Below));
        boxes.Box(at, "frame", frame, line, look.BackColor, look.LineColor);

        var title = (AtkTextNode*)NodeLab.FindNode(manager, 2);
        var under = NodeLab.FindNode(manager, 3);
        if (title != null && title->AtkResNode.Type == NodeType.Text && under != null && under->Type == NodeType.NineGrid && SkinBoxes.IsShown(&title->AtkResNode))
        {
            var box = frame with { Bottom = at.Y(under->Y + under->Height / 2f) + line };
            boxes.Box(at, "title", box, line, look.TitleColor, look.LineColor);
            boxes.Replaced.Add((nint)under);
            PutText(boxes, at, around, "title", title, box, look.TextSize, look);
        }
        PutRows(boxes, at, around, frame, rows, 6, 7, 0, look.TextSize, look);
        boxes.End();
    }

    // backId, highlightId, checkId (0: none): the pieces inside a line.
    private static void PutRows(SkinBoxes boxes, PixelSpace at, AtkResNode* around, PixelBox frame, List<(string Id, nint Row)> rows, uint backId, uint highlightId, uint checkId, int size, ClickMenuLook look)
    {
        var line = Math.Clamp(look.Border, 0, 4);
        foreach (var (id, address) in rows)
        {
            var row = (AtkResNode*)address;
            var part = NodeLab.ComponentOf(row);
            var text = (AtkTextNode*)NodeLab.FindNode(&part->UldManager, 3);
            var back = NodeLab.FindNode(&part->UldManager, backId);
            var highlight = NodeLab.FindNode(&part->UldManager, highlightId);
            if (text == null || text->AtkResNode.Type != NodeType.Text || highlight == null || highlight->Type != NodeType.NineGrid)
                continue;
            boxes.Replaced.Add((nint)highlight);
            if (back != null && back->Type == NodeType.NineGrid)
                boxes.Replaced.Add((nint)back);
            int above = (int)MathF.Round(row->ScreenY), below = (int)MathF.Round(row->ScreenY + row->Height * at.Scale.Y);
            if (!row->IsVisible() || above < frame.Top || below > frame.Bottom)
                continue;

            if (highlight->IsVisible())
                boxes.Fill(at, id, new PixelBox(frame.Left + line, above, frame.Right - line, below), look.HoverColor with { W = look.HoverColor.W * PixelTint.Of(highlight, around).Alpha });
            PutText(boxes, at, around, id, text, new PixelBox(0, above, frame.Right - line, below), size, look);

            var check = checkId == 0 ? null : NodeLab.FindNode(&part->UldManager, checkId);
            if (check == null || check->Type != NodeType.Image)
                continue;
            boxes.Replaced.Add((nint)check);
            if (!check->IsVisible() || check->Color.A == 0)
                continue;
            var side = (int)MathF.Round(12f * at.Scale.Y);
            int left = (frame.Left + (int)MathF.Round(text->AtkResNode.ScreenX) - side) / 2, top = (above + below - side) / 2;
            boxes.Picture(at, "check " + id, new PixelBox(left, top, left + side, top + side), (side, look.CheckColor), () => MenuSigns.Draw(MenuSigns.Check, side, look.CheckColor), PixelTint.Of(check, around));
        }
    }

    // box: its left side is where the game's text starts.
    private static void PutText(SkinBoxes boxes, PixelSpace at, AtkResNode* around, string id, AtkTextNode* text, PixelBox box, int size, ClickMenuLook look)
    {
        var words = PlainWords(text->NodeText.AsSpan().ToArray());
        if (!text->AtkResNode.IsVisible() || words == "")
            return;
        var from = box with { Left = (int)MathF.Round(text->AtkResNode.ScreenX) };
        // In the game's colors: it shows what cannot be used in grey.
        if (boxes.Label(at, id, words, from, size, look.Font, look.Bold, SkinBoxes.ColorOf(text), PixelTint.Of(&text->AtkResNode, around), 0f) > 0f)
            boxes.Replaced.Add((nint)text);
    }

    // The lines of the menu, all found BEFORE anything of ours is added: each new piece of ours goes into the window's own list
    // of pieces, so adding them while going through that list never ends (it froze the game, 2026-12-16).
    private static List<(string Id, nint Row)> RowsOf(AtkUldManager* manager, AtkResNode* window)
    {
        var found = new List<(string, nint)>();
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var list = manager->NodeList[i];
            var part = list == null || list == window || list->NodeId >= MostNodeId || !list->IsVisible() ? null : NodeLab.ComponentOf(list);
            if (part != null)
                AddRows(found, part, $"{list->NodeId} ");
        }
        return found;
    }

    private static void AddRows(List<(string, nint)> found, AtkComponentBase* list, string id)
    {
        for (var i = 0; i < list->UldManager.NodeListCount; i++)
        {
            var row = list->UldManager.NodeList[i];
            if (row != null && row->NodeId < MostNodeId && NodeLab.ComponentOf(row) != null)
                found.Add(($"{id}{row->NodeId}", (nint)row));
        }
    }

    // Nothing for a text with colors, icons or the game's own symbols in it.
    internal static string PlainWords(byte[] raw)
    {
        if (raw.Length == 0)
            return "";
        var text = SeString.Parse(GameLanguage.WithoutBreaks(raw));
        var words = text.TextValue;
        return text.Payloads.All(p => p.Type == PayloadType.RawText) && words.All(c => c < '⺀' && !char.IsControl(c)) ? words.Trim() : "";
    }

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("ClickMenuSkin.OnWindow");
        if (!windows.TryGetValue(args.AddonName, out var boxes))
            return;
        try
        {
            boxes.HideGamePieces((AtkUnitBase*)args.Addon.Address);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ClickMenuSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (windows.TryGetValue(args.AddonName, out var boxes))
            PutBack(boxes, null);
    }

    private void PutBack(SkinBoxes boxes, AtkUnitBase* addon)
    {
        try
        {
            boxes.PutBack(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ClickMenuSkin: putting the game's pieces back failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
