using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using AddonText = Lumina.Excel.Sheets.Addon;

namespace NYarPit;

// The two buttons that open and close the loot window (LootWindow), only where loot is known:
// - on the page beside the Duty Finder and Raid Finder (JournalDetail), right of the duty's level
// - in a duty, beside the heading "Duty Information" of the duty list. NEVER inside that window (ToDoSkin says why): this one is in
//   KamiToolKit's overlay window, and hides when a window of the game is over it.
// Writes nothing to the game's own pieces.
public sealed unsafe class LootButtons : IDisposable
{
    private const string Page = "JournalDetail", List = "_ToDoList";
    private static readonly string[] OverlayNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];

    // The page: the group with the level, a round sign of 40 x 40 that ends at 50.
    private const uint Level = 8;
    private const float PageX = 58f, PageY = 6f, PageSide = 28f;

    internal const uint HeadingText = 10057; // sheet Addon: "Duty Information"
    private const float ListGap = 6f;

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes onPage, onList;
    private readonly HashSet<string> logged = [];
    private readonly Lazy<string> heading = new(() => Plugin.DataManager.GetExcelSheet<AddonText>().GetRowOrDefault(HeadingText)?.Text.ExtractText() ?? "");
    private CollisionNode? pageZone, listZone;
    private TrackerNode? holder;
    private bool clicked;

    public LootButtons(Plugin plugin)
    {
        this.plugin = plugin;
        onPage = new SkinBoxes(texts);
        onList = new SkinBoxes(texts);
        // Registered before KamiToolKit's own listeners (made later), so our pieces are gone before its windows are.
        foreach (var name in OverlayNames)
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnOverlayClosing);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Page, OnPageClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnOverlayClosing);
        Plugin.AddonLifecycle.UnregisterListener(OnPageClosing);
        RemovePage();
        RemoveList();
        texts.Dispose();
    }

    private void OnOverlayClosing(AddonEvent type, AddonArgs args) => RemoveList();

    private void OnPageClosing(AddonEvent type, AddonArgs args) => RemovePage();

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("LootButtons.OnUpdate");
        if (clicked)
        {
            clicked = false;
            plugin.LootWindow.Toggle();
        }
        var look = plugin.Configuration.ReskinWindows.Inside;
        try
        {
            if (!plugin.LootWindow.KnownOnPage || !ShowOnPage(look))
                RemovePage();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "LootButtons: the one on the duty's page failed.");
            RemovePage();
        }
        try
        {
            if (!plugin.LootWindow.KnownInside || plugin.OverlayWindows.Failed)
                RemoveList();
            else
                ShowOnList(look);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "LootButtons: the one at the duty list failed.");
            RemoveList();
        }
    }

    private bool ShowOnPage(WindowButtonLook look)
    {
        var page = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Page).Address;
        if (page == null || !page->IsReady || CopiedLines.Unsafe(page))
            return false;
        var level = NodeLab.FindNode(&page->UldManager, Level);
        if (level == null || level->ParentNode != page->RootNode || !SkinBoxes.IsShown(level) || PixelSpace.Of(page->RootNode) is not { } at)
            return false;
        onPage.Begin(level, NodePosition.AfterAllSiblings);
        if (pageZone == null)
        {
            pageZone = NewZone();
            pageZone.AttachNode(level, NodePosition.AfterAllSiblings);
        }
        var place = new Vector2(level->X + PageX, level->Y + PageY);
        var side = (int)MathF.Round(PageSide * at.Scale.Y);
        var box = new PixelBox(at.X(place.X), at.Y(place.Y), at.X(place.X) + side, at.Y(place.Y) + side);
        Put(onPage, at, pageZone, box, look);
        onPage.End();
        return true;
    }

    private void ShowOnList(WindowButtonLook look)
    {
        var list = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(List).Address;
        if (list == null || !list->IsReady || !list->IsVisible || Heading(&list->UldManager, 0) is not { } box || PitButton.IsCovered(new Vector2(box.Left, box.Top), box.W))
        {
            HideList();
            return;
        }
        if (holder == null)
        {
            holder = new TrackerNode(OverlayLayer.AboveUserInterface) { Size = new Vector2(1f) }; // first, so it is cleaned up if attaching fails
            listZone = NewZone(); // before the window gets our node: it then knows about it
            listZone.AttachNode(holder);
            plugin.OverlayWindows.Add(holder);
        }
        holder.IsVisible = true;
        // As soon as KamiToolKit's window is ready.
        var ours = (AtkResNode*)holder.Node;
        if (ours == null || ours->ParentNode == null || PixelSpace.Of(ours) is not { } at)
            return;
        onList.Begin(ours, NodePosition.AsLastChild);
        Put(onList, at, listZone!, box, look);
        onList.End();
    }

    // Where the button goes: beside the heading, on the side its words run to. Null: it is not shown.
    private PixelBox? Heading(AtkUldManager* manager, int depth)
    {
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || !node->IsVisible())
                continue;
            if (node->Type != NodeType.Text)
            {
                var part = depth < 2 ? NodeLab.ComponentOf(node) : null;
                if (part != null && Heading(&part->UldManager, depth + 1) is { } inside)
                    return inside;
                continue;
            }
            var text = (AtkTextNode*)node;
            if (heading.Value == "" || text->NodeText.ToString().Trim() != heading.Value || !SkinBoxes.IsShown(node))
                continue;
            var scale = new Vector2(node->Transform.M11, node->Transform.M22);
            if (!(scale.X > 0.1f) || !(scale.Y > 0.1f))
                return null; // its place on screen is not known yet
            ushort width = 0, height = 0;
            text->GetTextDrawSize(&width, &height, null, 0, -1, false);
            var wide = plugin.ToDoSkin.WidthOf(heading.Value) ?? width * scale.X; // in our font
            var gap = ListGap * scale.X;
            var side = (int)MathF.Round(Math.Clamp(text->FontSize * 1.35f, 16f, 40f) * scale.Y);
            var left = ((int)text->AlignmentType % 3) switch // left, middle, right
            {
                2 => node->ScreenX + node->Width * scale.X - wide - gap - side,
                1 => node->ScreenX + (node->Width * scale.X - wide) / 2f - gap - side,
                _ => node->ScreenX + wide + gap, // the icons are on the left
            };
            var top = node->ScreenY + (node->Height * scale.Y - side) / 2f;
            var (x, y) = ((int)MathF.Round(left), (int)MathF.Round(top));
            return new PixelBox(x, y, x + side, y + side);
        }
        return null;
    }

    private CollisionNode NewZone()
    {
        // The tooltip and the zone have to be there before the window gets our node.
        var zone = new CollisionNode { Size = new Vector2(PageSide), IsVisible = true, ShowClickableCursor = true };
        zone.TextTooltip = new Lumina.Text.SeStringBuilder().Append(Lang.Of("Duty Loot")).ToReadOnlySeString();
        zone.AddEvent(AtkEventType.MouseClick, (_, _, _, _, data) => clicked |= data != null && data->MouseData.ButtonId == 0);
        return zone;
    }

    private void Put(SkinBoxes boxes, PixelSpace at, CollisionNode zone, PixelBox box, WindowButtonLook look)
    {
        var (position, size) = (at.In(box.Left, box.Top), new Vector2(box.W, box.H) / at.Scale);
        if (zone.Position != position)
            zone.Position = position;
        if (zone.Size != size)
            zone.Size = size;
        if (!zone.IsVisible)
            zone.IsVisible = true;
        var border = Math.Clamp(look.Border, 0, 4);
        var sign = Math.Max(4, (int)MathF.Round((box.W - 2 * border) * 0.8f));
        var (x, y) = (box.Left + (box.W - sign) / 2, box.Top + (box.H - sign) / 2);
        var color = plugin.LootWindow.IsOpen ? look.CheckColor : look.SignColor;
        boxes.Box(at, "back", box, border, SkinBoxes.IsOver((AtkResNode*)zone.Node) ? look.LineColor : look.Color, look.BorderColor);
        boxes.Picture(at, "sign", new PixelBox(x, y, x + sign, y + sign), (sign, color), () => MenuSigns.Draw(MenuSigns.Coffer, sign, color), PixelTint.None);
    }

    // ---------- Removing ----------

    private static void HideTooltip(CollisionNode? zone)
    {
        if (zone != null && SkinBoxes.IsOver((AtkResNode*)zone.Node))
            zone.HideTextTooltip();
    }

    private void HideList()
    {
        if (holder is not { IsVisible: true })
            return;
        HideTooltip(listZone);
        holder.IsVisible = false;
    }

    private void RemovePage()
    {
        try
        {
            if (pageZone is { } old)
            {
                pageZone = null;
                HideTooltip(old);
                old.Dispose();
            }
            onPage.PutBack(null); // hides no game pieces
        }
        catch (Exception ex)
        {
            LogOnce(ex, "LootButtons: removing the one on the duty's page failed.");
        }
    }

    private void RemoveList()
    {
        if (holder is not { } old)
            return;
        try
        {
            HideTooltip(listZone);
            onList.PutBack(null);
            (holder, listZone) = (null, null);
            plugin.OverlayWindows.Remove(old); // with the zone in it
        }
        catch (Exception ex)
        {
            LogOnce(ex, "LootButtons: removing the one at the duty list failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (logged.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
