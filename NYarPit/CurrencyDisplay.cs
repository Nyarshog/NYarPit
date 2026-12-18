using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using LuminaItem = Lumina.Excel.Sheets.Item;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// Saved by number: never reorder.
public enum CurrencySide { Right = 0, Left = 1 }
public enum CurrencyRows { Down = 0, Up = 1 }
public enum CurrencySeparator { Apostrophes = 0, Commas = 1 } // 10'573'549 or 10,573,549

[Serializable]
public class CurrencyEntry
{
    public uint Item { get; set; } // row in the game's Item sheet
    public bool Show { get; set; } = true;
}

// Reskin > Currency.
[Serializable]
public class CurrencyLook
{
    public const uint Gil = 1;

    public bool Enabled { get; set; } = true;
    public bool HideGame { get; set; } = true;
    public bool Clickable { get; set; } = true; // amount and maximum under the mouse, and a click opens the Currency window
    // An array: saved entries would be added to a list.
    public CurrencyEntry[] Entries { get; set; } = [new() { Item = Gil }];
    // The middle of the first currency's icon, from the middle of the screen, in pixels.
    public bool PlaceFilled { get; set; } = false; // false: starts from the game's
    public int X { get; set; } = 0;
    public int Y { get; set; } = 0;
    public int Scale { get; set; } = 100;
    public int IconSize { get; set; } = 28;
    public CurrencySide IconSide { get; set; } = CurrencySide.Right;
    public int Gap { get; set; } = 4; // between icon and text
    public NameplateText Text { get; set; } = new() { Font = NameplateFont.Overpass, Size = 14 };
    public CurrencySide TextAlign { get; set; } = CurrencySide.Right;
    public CurrencySeparator Separator { get; set; } = CurrencySeparator.Apostrophes;
    public Vector4 FullColor { get; set; } = new(1f, 0.3f, 0.25f, 1f); // the amount, when you cannot have more
    public bool ShowWeek { get; set; } = true; // "425 (750/900)", only for currencies with a weekly cap
    public Vector4 WeekColor { get; set; } = new(1f, 0.3f, 0.25f, 1f);
    public Vector4 WeekDoneColor { get; set; } = new(0.35f, 0.9f, 0.35f, 1f);
    public int PerColumn { get; set; } = 5;
    public CurrencyRows Rows { get; set; } = CurrencyRows.Down;
    public CurrencySide Columns { get; set; } = CurrencySide.Right;
    public int RowSpacing { get; set; } = 2;
    public int ColumnSpacing { get; set; } = 12;
    public int TextWidth { get; set; } = 0; // the least room for the text in each column

    private float Factor => Math.Clamp(Scale, 20, 400) / 100f;
    private int Scaled(int value) => (int)MathF.Round(value * Factor);
    public int ScaledIcon => Math.Max(4, Scaled(Math.Clamp(IconSize, 4, 200)));
    public int ScaledText => Math.Clamp(Scaled(Text.Size), 6, 64);
    public int ScaledTextWidth => Scaled(Math.Clamp(TextWidth, 0, 1000));

    // Where everything goes, from the top left corner of the first icon. widths: room for the text, per column.
    public CurrencyPlace[] Places(int count, IReadOnlyList<int> widths)
    {
        var icon = ScaledIcon;
        var perColumn = Math.Clamp(PerColumn, 1, 100);
        var line = Math.Max(icon, (int)MathF.Ceiling(Text.Show ? ScaledText * 4f / 3f : 0f)) + Scaled(RowSpacing);
        var result = new CurrencyPlace[count];
        var (x, gap, spacing) = (0, Text.Show ? Scaled(Gap) : 0, Scaled(ColumnSpacing));
        for (var i = 0; i < count; i++)
        {
            var column = i / perColumn;
            var width = Text.Show ? widths[column] : 0;
            if (i > 0 && i % perColumn == 0)
            {
                // What the last column takes right of its icon's left edge, and this one left of it; or the other way around.
                var last = Text.Show ? widths[column - 1] : 0;
                x += Columns == CurrencySide.Right
                    ? (IconSide == CurrencySide.Right ? icon + spacing + width + gap : icon + gap + last + spacing)
                    : -(IconSide == CurrencySide.Right ? last + gap + spacing + icon : spacing + width + gap + icon);
            }
            var y = i % perColumn * line * (Rows == CurrencyRows.Up ? -1 : 1);
            result[i] = new CurrencyPlace(new Vector2(x, y), new Vector2(IconSide == CurrencySide.Right ? x - gap - width : x + icon + gap, y), width);
        }
        return result;
    }

    public (Vector2 From, Vector2 To) Box(CurrencyPlace[] places)
    {
        var icon = new Vector2(ScaledIcon);
        var from = places.Select(p => Vector2.Min(p.Icon, p.Text)).Aggregate(Vector2.Min);
        var to = places.Select(p => Vector2.Max(p.Icon + icon, p.Text + new Vector2(p.Width, icon.Y))).Aggregate(Vector2.Max);
        return (from, to);
    }
}

public readonly record struct CurrencyPlace(Vector2 Icon, Vector2 Text, int Width);

// Reskin > Currency: our own list of currencies (any item) in KamiToolKit's overlay window, like the limit break bars, so
// Edit HUD has no hold on it. GameFramesHider hides the game's own window (_Money) while ours works.
// The amounts come from the game's InventoryManager (reading only). Everything runs on the game's main thread.
// The game's own button (#3 in _Money) also answers the mouse while its alpha is 0, so its visible flag is switched off as
// long as ours are clickable, and back on when ours goes, before the window closes and in Dispose.
public sealed unsafe class CurrencyDisplay : IDisposable
{
    private const string GameWindow = "_Money";
    private static readonly string[] WindowNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private static readonly Vector2 GameIconMiddle = new(138f, 18f); // in the game's window (Money.uld)
    private const int ReadEveryMs = 250, NewPicturesPerFrame = 3;

    private const uint GameButtonId = 3;

    private sealed class Zone
    {
        public required CollisionNode Node;
        public bool Hovered;
        public string Shown = "";
    }

    private sealed class Entry
    {
        public required OwnIcon Icon;
        public required OwnText Text;
        public required OwnText Week; // right after Text, in a color of its own
        public uint Item;
        public uint Picture;
        public int Amount = -1;
        public string Shown = "";
        public string Tooltip = " ";
        public bool HasWeek;
        public int Most; // 0: no maximum
        public (int Now, int Cap)? ThisWeek;
        public float Width;
        public bool AnyGone => Icon.Gone || Text.AnyGone || Week.AnyGone;
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly List<Entry> entries = [];
    private readonly List<Zone> zones = [];
    private readonly CurrencyInfo info = new();
    private nint hiddenButton; // the game's, while we switched it off
    private uint clicked;
    private TrackerNode? node;
    private int[] widths = [];
    private CurrencyPlace[] places = [];
    private (int Text, NameplateFont Font, bool Bold, int PerColumn) widthsFor;
    private long readAt;
    private bool running, logged;

    // Not a setting: off again after a reload. TrackerMover draws the handle.
    public bool Unlocked;

    public CurrencyDisplay(Plugin plugin)
    {
        this.plugin = plugin;
        // Registered before KamiToolKit's own listeners (made later), so our pieces are gone before the windows are.
        foreach (var name in WindowNames)
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnWindowsClosing);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, GameWindow, OnGameWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, GameWindow, OnGameWindow);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindowsClosing);
        Plugin.AddonLifecycle.UnregisterListener(OnGameWindow);
        Remove();
        SwitchGameButton((AtkUnitBase*)Plugin.GameGui.GetAddonByName(GameWindow).Address, true);
        texts.Dispose();
    }

    // Never while ours has a problem, or shows nothing.
    public bool ReplacesGame => running && places.Length > 0 && plugin.Configuration.ReskinCurrency.HideGame;

    // From the top left corner of the first icon. Null: nothing shows.
    public (Vector2 From, Vector2 To)? ShownBox => node is { IsVisible: true } && places.Length > 0 ? plugin.Configuration.ReskinCurrency.Box(places) : null;

    public static Vector2 FirstCorner(CurrencyLook look) => Trackers.ScreenMiddle + new Vector2(look.X - look.ScaledIcon / 2, look.Y - look.ScaledIcon / 2);

    // Gil has a place of its own in the game. Normal and high quality together.
    public static int AmountOf(uint item)
    {
        var inventory = InventoryManager.Instance();
        if (inventory == null)
            return 0;
        if (item == CurrencyLook.Gil)
            return (int)Math.Min(inventory->GetGil(), int.MaxValue);
        var amount = inventory->GetInventoryItemCount(item, false, false, false, 0);
        if (Plugin.DataManager.GetExcelSheet<LuminaItem>().GetRowOrDefault(item) is { CanBeHq: true })
            amount += inventory->GetInventoryItemCount(item, true, false, false, 0);
        return amount;
    }

    // What lies in the game's own currency bag now, for the settings.
    public static List<uint> Held()
    {
        var result = new List<uint>();
        var inventory = InventoryManager.Instance();
        var bag = inventory == null ? null : inventory->GetInventoryContainer(InventoryType.Currency);
        for (var i = 0; bag != null && i < bag->Size; i++)
        {
            var slot = bag->GetInventorySlot(i);
            if (slot != null && slot->ItemId != 0 && !result.Contains(slot->ItemId))
                result.Add(slot->ItemId);
        }
        return result;
    }

    private void OnWindowsClosing(AddonEvent type, AddonArgs args) => Remove();

    private void OnGameWindow(AddonEvent type, AddonArgs args)
        => SwitchGameButton((AtkUnitBase*)args.Addon.Address, type == AddonEvent.PreFinalize || !ReplacesGame || zones.Count == 0);

    // Only switches back on what we switched off ourselves.
    private void SwitchGameButton(AtkUnitBase* addon, bool on)
    {
        try
        {
            if (on && hiddenButton == 0)
                return;
            var button = addon == null ? null : NodeLab.FindNode(&addon->UldManager, GameButtonId);
            if (on)
            {
                // Another address: the window was made again, with a button that is on.
                if (button != null && (nint)button == hiddenButton && !button->IsVisible())
                    button->ToggleVisibility(true);
                hiddenButton = 0;
            }
            else if (button != null && button->IsVisible())
            {
                hiddenButton = (nint)button;
                button->ToggleVisibility(false);
            }
        }
        catch (Exception ex)
        {
            if (!logged)
                Plugin.Log.Error(ex, "Currency display: the game's button failed.");
            logged = true;
        }
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("CurrencyDisplay.OnUpdate");
        var config = plugin.Configuration;
        if (!config.ReskinEnabled || !config.ReskinCurrency.Enabled || plugin.OverlayWindows.Failed || !Plugin.KamiReady || Plugin.ObjectTable.LocalPlayer == null)
        {
            Remove();
            return;
        }
        try
        {
            if (entries.Exists(e => e.AnyGone))
                Remove();
            texts.NewFrame(NewPicturesPerFrame);
            StartFromGame(config.ReskinCurrency);
            Show(config.ReskinCurrency);
            running = true;
            // Not in the click itself: the game is still busy with the mouse then.
            if (clicked != 0)
                info.Open(clicked);
            clicked = 0;
            info.Update();
        }
        catch (Exception ex)
        {
            if (!logged)
                Plugin.Log.Error(ex, "Currency display failed.");
            logged = true;
            Remove(); // the game's own comes back
        }
    }

    // As soon as the game's window shows. Until then ours is in the middle of the screen.
    private void StartFromGame(CurrencyLook look)
    {
        if (look.PlaceFilled)
            return;
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(GameWindow).Address;
        if (addon == null || !addon->IsVisible || addon->RootNode == null || !(addon->RootNode->Transform.M11 > 0.1f))
            return;
        var root = addon->RootNode;
        var place = new Vector2(root->ScreenX, root->ScreenY) + GameIconMiddle * root->Transform.M11 - Trackers.ScreenMiddle;
        look.X = (int)MathF.Round(place.X);
        look.Y = (int)MathF.Round(place.Y);
        look.PlaceFilled = true;
        plugin.Configuration.Save();
    }

    private void Show(CurrencyLook look)
    {
        var wanted = look.Entries.Where(e => e.Show && e.Item != 0).Select(e => e.Item).ToArray();
        if (wanted.Length == 0)
        {
            places = [];
            if (node != null)
                node.IsVisible = false;
            return;
        }
        // The window only learns about click zones when it gets our node: another number of them starts all over.
        if (node != null && zones.Count != (look.Clickable ? wanted.Length : 0))
            Remove();
        if (node == null)
        {
            node = new TrackerNode(OverlayLayer.BehindUserInterface) { Size = new Vector2(1f) };
            for (var i = 0; look.Clickable && i < wanted.Length; i++)
                MakeZone(node, i);
            plugin.OverlayWindows.Add(node);
        }
        // The node's own corner is the first icon's; the others may be left of it or above.
        var corner = FirstCorner(look);
        if (node.Position != corner)
            node.Position = corner;
        node.IsVisible = true;

        // Attached as soon as KamiToolKit's window is ready.
        var native = (AtkResNode*)node.Node;
        if (native == null || native->ParentNode == null)
            return;
        while (entries.Count < wanted.Length)
        {
            var made = new Entry { Icon = new OwnIcon { IsVisible = false, WrapMode = WrapMode.Stretch }, Text = NewText(), Week = NewText() };
            entries.Add(made); // first, so it is cleaned up if attaching fails
            made.Text.KeepsOld = made.Week.KeepsOld = true;
            made.Icon.AttachNode(node);
            made.Text.AttachNode(node);
            made.Week.AttachNode(node);
        }

        Read(look, wanted);
        MeasureColumns(look, wanted.Length);
        places = look.Places(wanted.Length, widths);
        var icon = look.ScaledIcon;
        var alignment = look.TextAlign == CurrencySide.Right ? AlignmentType.Right : AlignmentType.Left;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (i >= wanted.Length)
            {
                entry.Icon.IsVisible = false;
                entry.Text.Hide();
                entry.Week.Hide();
                entry.Item = 0;
                continue;
            }
            NameplateBars.UpdateIcon(entry.Icon, (int)entry.Picture, places[i].Icon, icon, 1f);
            if (look.Text.Show)
                entry.Width = ShowText(entry, look, places[i], icon, alignment);
            else
            {
                entry.Text.Hide();
                entry.Week.Hide();
            }
            if (i < zones.Count)
                PlaceZone(zones[i], entry, places[i], icon);
        }
    }

    // The amount, and behind it what you got this week. Returns the width of both.
    private float ShowText(Entry entry, CurrencyLook look, CurrencyPlace place, int icon, AlignmentType alignment)
    {
        var week = look.ShowWeek ? entry.ThisWeek : null;
        var color = entry.Most > 0 && entry.Amount >= entry.Most ? look.FullColor : look.Text.Color;
        if (week is not { } w)
        {
            entry.Week.Hide();
            return Part(entry.Text, entry.Shown, color, 0f, place.Width);
        }
        var weekWords = $"({TextOf(w.Now, look.Separator)}/{TextOf(w.Cap, look.Separator)})";
        var weekColor = w.Now >= w.Cap ? look.WeekDoneColor : look.WeekColor;
        var gap = MathF.Round(look.ScaledText * 0.3f);
        if (alignment == AlignmentType.Right)
        {
            var last = Part(entry.Week, weekWords, weekColor, 0f, place.Width) + gap;
            return last + Part(entry.Text, entry.Shown, color, 0f, place.Width - last);
        }
        var first = Part(entry.Text, entry.Shown, color, 0f, place.Width) + gap;
        return first + Part(entry.Week, weekWords, weekColor, first, place.Width - first);

        float Part(OwnText text, string shown, Vector4 ink, float from, float width)
            => texts.Update(text, place.Text + new Vector2(from, 0f), new Vector2(MathF.Max(0f, width), icon), 1f, alignment, shown, look.ScaledText, look.Text.Font, look.Text.Bold, ink, look.Text.OutlineColor);
    }

    private void MakeZone(TrackerNode holder, int index)
    {
        var zone = new Zone { Node = new CollisionNode { Size = new Vector2(1f), IsVisible = true, ShowClickableCursor = true } };
        zones.Add(zone); // first, so it is cleaned up if attaching fails
        // A tooltip has to be there before the window gets our node.
        zone.Node.TextTooltip = new Lumina.Text.SeStringBuilder().Append(" ").ToReadOnlySeString();
        zone.Node.AddEvent(AtkEventType.MouseOver, () => zone.Hovered = true);
        zone.Node.AddEvent(AtkEventType.MouseOut, () => zone.Hovered = false);
        zone.Node.AddEvent(AtkEventType.MouseClick, () => clicked = index < entries.Count ? entries[index].Item : 0);
        zone.Node.AttachNode(holder);
    }

    private static void PlaceZone(Zone zone, Entry entry, CurrencyPlace place, int icon)
    {
        var from = Vector2.Min(place.Icon, place.Text);
        var size = Vector2.Max(place.Icon + new Vector2(icon), place.Text + new Vector2(place.Width, icon)) - from;
        if (zone.Node.Position != from)
            zone.Node.Position = from;
        if (zone.Node.Size != size)
            zone.Node.Size = size;
        if (zone.Shown == entry.Tooltip)
            return;
        zone.Shown = entry.Tooltip;
        zone.Node.TextTooltip = new Lumina.Text.SeStringBuilder().Append(entry.Tooltip).ToReadOnlySeString();
        if (zone.Hovered)
            zone.Node.ShowTextTooltip();
    }

    private void Read(CurrencyLook look, uint[] wanted)
    {
        var now = Environment.TickCount64;
        var due = now - readAt >= ReadEveryMs;
        if (due)
            readAt = now;
        for (var i = 0; i < wanted.Length; i++)
        {
            var entry = entries[i];
            if (entry.Item != wanted[i])
            {
                entry.Item = wanted[i];
                entry.Picture = Plugin.DataManager.GetExcelSheet<LuminaItem>().GetRowOrDefault(wanted[i])?.Icon ?? 0;
                entry.Icon.TextureSize = new Vector2(IconFileSide(entry.Picture));
                entry.Amount = AmountOf(entry.Item);
                entry.Text.Hide(); // never the amount of another one
                entry.Week.Hide();
                entry.Most = CurrencyInfo.MostOf(entry.Item);
                entry.ThisWeek = CurrencyInfo.WeekOf(entry.Item);
                entry.HasWeek = CurrencyInfo.WeekOf(entry.Item) != null;
                entry.Tooltip = TooltipOf(entry, look.Separator);
            }
            else if (due)
            {
                var amount = AmountOf(entry.Item);
                var changed = amount != entry.Amount;
                entry.Amount = amount;
                entry.Most = CurrencyInfo.MostOf(entry.Item); // seals: goes up with your rank
                entry.ThisWeek = entry.HasWeek ? CurrencyInfo.WeekOf(entry.Item) : null;
                if (changed || (zones.Count > i && zones[i].Hovered))
                    entry.Tooltip = TooltipOf(entry, look.Separator);
            }
            entry.Shown = TextOf(entry.Amount, look.Separator);
        }
    }

    private static string TooltipOf(Entry entry, CurrencySeparator separator)
        => CurrencyInfo.TextOf(entry.Amount, CurrencyInfo.MostOf(entry.Item), entry.HasWeek ? CurrencyInfo.WeekOf(entry.Item) : null, separator);

    private static readonly NumberFormatInfo WithApostrophes = new() { NumberGroupSeparator = "'" };

    public static string TextOf(int amount, CurrencySeparator separator)
        => amount.ToString("N0", separator == CurrencySeparator.Commas ? NumberFormatInfo.InvariantInfo : WithApostrophes);

    // Currencies are 36 large, other items 40.
    private static float IconFileSide(uint icon)
        => Plugin.DataManager.GetFile<Lumina.Data.Files.TexFile>($"ui/icon/{icon / 1000 * 1000:D6}/{icon:D6}.tex")?.Header.Width ?? 40f;

    // As wide as the widest text. Gets wider at once, but narrower only by a whole step: otherwise the columns would move a
    // little with every change of a number.
    private void MeasureColumns(CurrencyLook look, int count)
    {
        var perColumn = Math.Clamp(look.PerColumn, 1, 100);
        var setting = (look.ScaledText, look.Text.Font, look.Text.Bold, perColumn);
        var columns = (count + perColumn - 1) / perColumn;
        if (widths.Length != columns || widthsFor != setting)
            widths = new int[columns];
        widthsFor = setting;
        for (var c = 0; c < columns; c++)
        {
            var widest = 0f;
            for (var i = c * perColumn; i < Math.Min(count, (c + 1) * perColumn); i++)
                widest = MathF.Max(widest, entries[i].Width);
            widths[c] = ColumnWidth(widths[c], widest, look.ScaledText, look.ScaledTextWidth);
        }
    }

    public static int ColumnWidth(int now, float widest, int step, int least)
    {
        var needed = (int)MathF.Ceiling(widest);
        return Math.Max(least, needed > now || needed < now - step ? needed : now);
    }

    private void Remove()
    {
        running = false;
        places = [];
        if (node == null)
            return;
        var holder = node;
        node = null;
        try
        {
            // Our pieces first, then what holds them.
            foreach (var entry in entries)
            {
                entry.Text.DisposeAll();
                entry.Week.DisposeAll();
                if (!entry.Icon.Gone)
                    entry.Icon.Dispose();
            }
            foreach (var zone in zones.Where(z => z.Hovered))
                zone.Node.HideTextTooltip();
            plugin.OverlayWindows.Remove(holder);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Currency display: removing it failed.");
        }
        entries.Clear();
        zones.Clear();
        clicked = 0;
        widths = [];
    }
}
