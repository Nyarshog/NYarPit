using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using Lumina.Excel.Sheets;

namespace NYarPit;

// Our own row in the Teleport window, between the pictures of the expansions and the list: Return, your houses, and the aetheryte
// tickets in your bags. Only what you have. The window gets that much taller, everything below goes down (recorded 2026-12-18).
//
// What it writes to the game (the owner's OK, 2026-12-19):
// - Y and Height of the pieces found by Find. What the game gave is remembered; a value that is not the one we wrote is a new one
//   of the game. Put back when off and in Dispose.
// - Only on a click: Return and tickets with the game's own "use action", houses with its own teleport. Then the window is closed.
public sealed unsafe class TeleportShortcuts : IDisposable
{
    private const string Name = "Teleport";
    private const uint Tabs = 5, MostNodeId = 100_000; // higher ones are other plugins' pieces, and ours

    // The tabs end at 76, the names of the columns begin at 77.
    private const float Below = 77f;
    private const int Room = 34;
    private const float Left = 16f, RowTop = 79f, Side = 28f, Gap = 4f;

    // Read in the game's own sheets (2026-12-19). The places of the two kinds of estate, the same in every district; apartments are
    // marked by the game. Tickets to one place all have this kind of item action (the general aetheryte ticket has none).
    private const uint CompanyEstate = 1145, PrivateEstate = 1160, TicketKind = 9994;
    internal const uint ReturnAction = 8;
    internal const uint ApartmentText = 8518; // sheet Addon
    private const uint ItemFromBags = 65535;

    private const int ReadEveryMs = 1000;

    private enum Kind { Return, Estate, Ticket }

    // Icon 0: our own Sign.
    private sealed record Shortcut(string Id, Kind Kind, uint Target, byte Sub, uint Icon, int Sign, int Amount, string Tooltip);

    private struct Saved
    {
        public float Y, WroteY;
        public ushort Height, WroteHeight;
    }

    private sealed class Zone
    {
        public CollisionNode Node = null!;
        public string Tooltip = "";
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private readonly Dictionary<nint, Saved> pieces = [];
    private readonly Dictionary<string, Zone> zones = [];
    private readonly HashSet<string> logged = [];
    private readonly List<nint> found = [];
    private readonly Lazy<(uint Item, uint Icon, string Name)[]> tickets;
    private List<Shortcut> shortcuts = [];
    private long readAt;
    private nint window;
    private bool moved;
    private string? clicked; // done in our next update

    public TeleportShortcuts(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        tickets = new(FindTickets);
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

    private bool IsOn()
    {
        var look = plugin.Configuration.ReskinWindows;
        return Plugin.KamiReady && plugin.Configuration.ReskinEnabled && look is { Enabled: true, Frame: true, TeleportShortcuts: true } && !look.Skip.Contains(Name);
    }

    // ---------- Room for the row ----------

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("TeleportShortcuts.OnWindow");
        var addon = (AtkUnitBase*)args.Addon.Address;
        try
        {
            if (!IsOn() || !Move(addon))
                PutLayoutBack(addon); // our row goes in OnUpdate: not while the window is being drawn
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TeleportShortcuts: failed, the game's layout stays.");
            PutLayoutBack(addon);
        }
    }

    // The game is about to take the window apart: the next one is made from its layout file again.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        RemoveRow();
        Forget();
    }

    private void Forget()
    {
        pieces.Clear();
        window = 0;
        moved = false;
        clicked = null;
        readAt = 0;
    }

    // False: pieces we do not know.
    private bool Move(AtkUnitBase* addon)
    {
        if (addon == null || !addon->IsReady)
            return false;
        if (window != (nint)addon)
        {
            Forget();
            window = (nint)addon;
        }
        Find(addon);
        foreach (var piece in found)
        {
            var node = (AtkResNode*)piece;
            var ours = pieces.TryGetValue(piece, out var saved);
            if (!ours || node->Y != saved.WroteY)
                saved.Y = saved.WroteY = node->Y;
            if (!ours || node->Height != saved.WroteHeight)
                saved.Height = saved.WroteHeight = node->Height;
            pieces[piece] = saved;
        }

        var root = addon->RootNode;
        var part = (AtkResNode*)addon->WindowNode;
        var tabs = NodeLab.FindNode(&addon->UldManager, Tabs);
        if (root == null || part == null || tabs == null || tabs->ParentNode != root || pieces[(nint)tabs] is not { Y: 40f, Height: 36 }
            || !pieces.TryGetValue((nint)part, out var frame) || frame is not { Y: 0f, Height: 622 })
        {
            if (logged.Add("pieces"))
                Plugin.Log.Information($"TeleportShortcuts: other pieces than we know, the game's layout stays: {SkinBoxes.PiecesOf(&addon->UldManager)}");
            return false;
        }
        foreach (var piece in found)
        {
            var node = (AtkResNode*)piece;
            var saved = pieces[piece];
            var (down, taller) = node == root || node == part || node->ParentNode != root ? (0, Room) : saved.Y >= Below ? (Room, 0) : (0, 0);
            (saved.WroteY, saved.WroteHeight) = (saved.Y + down, (ushort)(saved.Height + taller));
            pieces[piece] = saved; // first, so it is put back if something goes wrong
            Write(node, saved.WroteY, saved.WroteHeight);
        }
        moved = true;
        return true;
    }

    // The root, what is directly in it, and the four large pieces of the window part.
    private void Find(AtkUnitBase* addon)
    {
        found.Clear();
        var root = addon->RootNode;
        if (root == null)
            return;
        found.Add((nint)root);
        for (var i = 0; i < addon->UldManager.NodeListCount; i++)
        {
            var node = addon->UldManager.NodeList[i];
            if (node != null && node != root && node->ParentNode == root && node->NodeId < MostNodeId)
                found.Add((nint)node);
        }
        var part = NodeLab.ComponentOf((AtkResNode*)addon->WindowNode);
        if (part == null)
            return;
        for (var id = 8u; id <= 12; id++)
        {
            var node = id == 11 ? null : NodeLab.FindNode(&part->UldManager, id); // #11: the title, to drag the window by
            if (node != null && node->Height > 600)
                found.Add((nint)node);
        }
    }

    private static void Write(AtkResNode* node, float y, ushort height)
    {
        if (node->Y != y)
            node->SetPositionFloat(node->X, y);
        if (node->Height != height)
            node->SetHeight(height);
    }

    private void PutBack(AtkUnitBase* addon)
    {
        RemoveRow();
        PutLayoutBack(addon);
    }

    // Only what is still there, and still as we wrote it: anything else is the game's.
    private void PutLayoutBack(AtkUnitBase* addon)
    {
        try
        {
            if (addon == null || window != (nint)addon)
                return;
            Find(addon);
            foreach (var piece in found)
            {
                if (!pieces.TryGetValue(piece, out var saved))
                    continue;
                var node = (AtkResNode*)piece;
                Write(node, node->Y == saved.WroteY ? saved.Y : node->Y, node->Height == saved.WroteHeight ? saved.Height : node->Height);
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TeleportShortcuts: putting the game's layout back failed.");
        }
        finally
        {
            Forget();
        }
    }

    // ---------- What you have ----------

    private static (uint, uint, string)[] FindTickets()
    {
        var found = Plugin.DataManager.GetExcelSheet<Item>().Where(i => i.ItemAction.RowId != 0 && i.ItemAction.ValueNullable?.Action.RowId == TicketKind)
            .Select(i => (i.RowId, (uint)i.Icon, i.Name.ExtractText())).ToArray();
        Plugin.Log.Information($"TeleportShortcuts: tickets: {string.Join(", ", found.Select(t => $"{t.Item3} ({t.RowId})"))}.");
        return found;
    }

    private List<Shortcut> Read()
    {
        var action = Plugin.DataManager.GetExcelSheet<GeneralAction>().GetRowOrDefault(ReturnAction);
        var list = new List<Shortcut> { new("return", Kind.Return, ReturnAction, 0, (uint)(action?.Icon ?? 0), 0, 0, action?.Name.ExtractText() ?? "Return") };

        // The company's first, then your own, then apartments.
        var homes = new List<(int Order, Shortcut Shortcut)>();
        foreach (var entry in Plugin.AetheryteList)
        {
            var place = entry.AetheryteData.ValueNullable?.PlaceName.RowId ?? 0;
            if (entry.IsSharedHouse || (!entry.IsApartment && place is not (CompanyEstate or PrivateEstate)))
                continue;
            var (order, sign) = entry.IsApartment ? (2, MenuSigns.Apartment) : place == CompanyEstate ? (0, MenuSigns.CompanyHouse) : (1, MenuSigns.House);
            var title = entry.IsApartment
                ? Plugin.DataManager.GetExcelSheet<Addon>().GetRowOrDefault(ApartmentText)?.Text.ExtractText() ?? "Apartment"
                : entry.AetheryteData.Value.PlaceName.Value.Name.ExtractText();
            var area = Plugin.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(entry.TerritoryId)?.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
            homes.Add((order, new Shortcut($"home {entry.AetheryteId} {entry.SubIndex}", Kind.Estate, entry.AetheryteId, entry.SubIndex, 0, sign, 0, $"{title}\n{area}, {entry.GilCost:N0} gil")));
        }
        list.AddRange(homes.OrderBy(h => h.Order).Select(h => h.Shortcut));

        foreach (var (item, icon, name) in tickets.Value)
            if (CurrencyDisplay.AmountOf(item) is > 0 and var amount)
                list.Add(new Shortcut($"ticket {item}", Kind.Ticket, item, 0, icon, 0, amount, name));
        return list;
    }

    // ---------- The row ----------

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("TeleportShortcuts.OnUpdate");
        if (!moved)
        {
            RemoveRow();
            return;
        }
        var addon = Addon();
        if (addon == null || (nint)addon != window || !addon->IsReady || !addon->IsVisible)
            return; // closed: ours are in the window itself and hide with it
        try
        {
            if (!IsOn() || CopiedLines.Unsafe(addon))
            {
                PutBack(addon);
                return;
            }
            if (clicked is { } id)
            {
                clicked = null;
                if (shortcuts.Find(s => s.Id == id) is { } shortcut && Go(shortcut))
                {
                    var agent = AgentModule.Instance()->GetAgentByInternalId(AgentId.Teleport);
                    if (agent != null)
                        agent->Hide();
                    return;
                }
            }
            if (Environment.TickCount64 - readAt >= ReadEveryMs)
            {
                readAt = Environment.TickCount64;
                shortcuts = Read();
                if (logged.Add("row " + string.Join(", ", shortcuts.Select(s => s.Id))))
                    Plugin.Log.Information($"TeleportShortcuts: row with {string.Join(", ", shortcuts.Select(s => s.Id))}.");
            }
            texts.NewFrame(4);
            Draw(addon, plugin.Configuration.ReskinWindows.Inside);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TeleportShortcuts: the row failed.");
            PutBack(addon);
        }
    }

    private void Draw(AtkUnitBase* addon, WindowButtonLook look)
    {
        var tabs = NodeLab.FindNode(&addon->UldManager, Tabs);
        var actions = ActionManager.Instance();
        if (tabs == null || actions == null || PixelSpace.Of(addon->RootNode) is not { } at)
            return;
        foreach (var id in zones.Keys.Where(id => shortcuts.All(s => s.Id != id)).ToList())
            RemoveZone(id);

        var side = Math.Max(8, (int)MathF.Round(Side * at.Scale.Y));
        var border = Math.Clamp(look.Border, 0, 6);
        var top = at.Y(RowTop);
        // At the end of the window: other plugins count the game's pieces.
        boxes.Begin(tabs, NodePosition.AfterAllSiblings);
        for (var i = 0; i < shortcuts.Count; i++)
        {
            var shortcut = shortcuts[i];
            var left = Left + i * (Side + Gap);
            var (wait, free) = StateOf(actions, shortcut);

            var zone = ZoneOf(shortcut.Id, tabs);
            if (zone.Node.Position != new Vector2(left, RowTop))
                zone.Node.Position = new Vector2(left, RowTop);
            var over = SkinBoxes.IsOver((AtkResNode*)zone.Node.Node);
            if (zone.Tooltip != shortcut.Tooltip)
            {
                zone.Tooltip = shortcut.Tooltip;
                zone.Node.TextTooltip = new Lumina.Text.SeStringBuilder().Append(shortcut.Tooltip).ToReadOnlySeString();
                if (over)
                    zone.Node.ShowTextTooltip();
            }

            var x = at.X(left);
            var box = new PixelBox(x, top, x + side, top + side);
            var inside = new PixelBox(box.Left + border, box.Top + border, box.Right - border, box.Bottom - border);
            var tint = new PixelTint(Vector3.One * (free ? over ? 1.2f : 1f : 0.4f), 1f);
            boxes.Box(at, "back " + shortcut.Id, box, border, over && free ? look.LineColor : look.Color, look.BorderColor);
            if (shortcut.Icon == 0)
            {
                var small = Math.Max(4, (int)MathF.Round(inside.W * 0.8f));
                var (sx, sy) = (inside.Left + (inside.W - small) / 2, inside.Top + (inside.H - small) / 2);
                boxes.Picture(at, "sign " + shortcut.Id, new PixelBox(sx, sy, sx + small, sy + small), (shortcut.Sign, small, look.SignColor), () => MenuSigns.Draw(shortcut.Sign, small, look.SignColor), tint, false);
            }
            // Behind the texts, however late the game has read it: the first time after logging in, the number is there before the icon.
            else if (IconOf(shortcut.Icon, inside.W, inside.H) is { } pixels)
                boxes.Picture(at, "icon " + shortcut.Id, inside, (shortcut.Icon, inside.W, inside.H), () => pixels, tint, false);

            if (wait > 0f)
                boxes.Label(at, "wait " + shortcut.Id, wait >= 60f ? $"{MathF.Ceiling(wait / 60f):0}m" : $"{MathF.Ceiling(wait):0}", inside, 12, look.Font, true, Vector4.One, PixelTint.None, 0f, AlignmentType.Center);
            else if (shortcut.Amount > 0)
                PutAmount(at, shortcut, inside, look);
        }
        boxes.End();
    }

    private void PutAmount(PixelSpace at, Shortcut shortcut, PixelBox icon, WindowButtonLook look)
    {
        var window = plugin.Configuration.ReskinWindows;
        var size = Math.Clamp(window.TicketTextSize, 6, 24);
        var tall = (int)MathF.Round(AuraIcons.TextHeight(size) * at.Scale.Y);
        // The letters have some space above and below them in their own line: that part may stick out.
        var space = (int)MathF.Round(size * 0.2f * at.Scale.Y);
        var top = window.TicketTextAnchor switch
        {
            DebuffTextAnchor.Above => icon.Top - tall,
            DebuffTextAnchor.Below => icon.Bottom,
            DebuffTextAnchor.TopLeft or DebuffTextAnchor.Top or DebuffTextAnchor.TopRight => icon.Top - space,
            DebuffTextAnchor.BottomLeft or DebuffTextAnchor.Bottom or DebuffTextAnchor.BottomRight => icon.Bottom - tall + space,
            _ => icon.Top + (icon.H - tall) / 2,
        };
        var alignment = window.TicketTextAnchor switch
        {
            DebuffTextAnchor.TopLeft or DebuffTextAnchor.Left or DebuffTextAnchor.BottomLeft => AlignmentType.Left,
            DebuffTextAnchor.TopRight or DebuffTextAnchor.Right or DebuffTextAnchor.BottomRight => AlignmentType.Right,
            _ => AlignmentType.Center,
        };
        var (x, y) = ((int)MathF.Round(window.TicketTextX * at.Scale.X), (int)MathF.Round(window.TicketTextY * at.Scale.Y));
        boxes.Label(at, "amount " + shortcut.Id, $"{shortcut.Amount}", new PixelBox(icon.Left + x, top + y, icon.Right + x, top + y + tall), size, look.Font, true,
            Vector4.One, PixelTint.None, 1f, alignment);
    }

    // Wait: seconds left of Return's cooldown.
    private static (float Wait, bool Free) StateOf(ActionManager* actions, Shortcut shortcut)
    {
        if (shortcut.Kind != Kind.Return)
            return (0f, shortcut.Kind == Kind.Ticket ? actions->GetActionStatus(ActionType.Item, shortcut.Target) == 0 : actions->GetActionStatus(ActionType.Action, 5) == 0); // 5: Teleport
        var total = actions->GetRecastTime(ActionType.GeneralAction, shortcut.Target);
        var elapsed = actions->GetRecastTimeElapsed(ActionType.GeneralAction, shortcut.Target);
        var wait = total > 0f && elapsed < total ? total - elapsed : 0f;
        return (wait, wait <= 0f && actions->GetActionStatus(ActionType.GeneralAction, shortcut.Target) == 0);
    }

    // The game itself says in the chat or on the screen why something cannot be used now.
    private static bool Go(Shortcut shortcut)
    {
        var actions = ActionManager.Instance();
        var travel = Telepo.Instance();
        if (actions == null || travel == null)
            return false;
        var done = shortcut.Kind switch
        {
            Kind.Return => actions->UseAction(ActionType.GeneralAction, shortcut.Target),
            Kind.Ticket => actions->UseAction(ActionType.Item, shortcut.Target, extraParam: ItemFromBags),
            _ => travel->Teleport(shortcut.Target, shortcut.Sub),
        };
        Plugin.Log.Information($"TeleportShortcuts: {shortcut.Id}: {(done ? "started" : "refused by the game")}.");
        return done;
    }

    private Zone ZoneOf(string id, AtkResNode* place)
    {
        if (zones.TryGetValue(id, out var known))
            return known;
        var zone = zones[id] = new Zone { Node = new CollisionNode { Size = new Vector2(Side), IsVisible = true, ShowClickableCursor = true } };
        // The tooltip and the zone have to be there before the window gets our node.
        zone.Node.TextTooltip = new Lumina.Text.SeStringBuilder().Append(" ").ToReadOnlySeString();
        zone.Node.AddEvent(AtkEventType.MouseClick, (_, _, _, _, data) =>
        {
            if (data != null && data->MouseData.ButtonId == 0)
                clicked = id;
        });
        zone.Node.AttachNode(place, NodePosition.AfterAllSiblings);
        return zone;
    }

    private void RemoveZone(string id)
    {
        if (!zones.Remove(id, out var old))
            return;
        if (SkinBoxes.IsOver((AtkResNode*)old.Node.Node))
            old.Node.HideTextTooltip();
        old.Node.Dispose();
    }

    private void RemoveRow()
    {
        try
        {
            foreach (var id in zones.Keys.ToList())
                RemoveZone(id);
            boxes.PutBack(null); // hides no game pieces
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TeleportShortcuts: removing the row failed.");
        }
    }

    // Null: still being read, or not there.
    private byte[]? IconOf(uint icon, int w, int h)
    {
        try
        {
            return PictureTabs.DrawWhole($"ui/icon/{icon / 1000 * 1000:D6}/{icon:D6}_hr1.tex", w, h);
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"TeleportShortcuts: the icon {icon} could not be read.");
            return null;
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (logged.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
