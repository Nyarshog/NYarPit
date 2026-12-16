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
using LuminaItem = Lumina.Excel.Sheets.Item;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// Saved by number: never reorder.
public enum CurrencySide { Right = 0, Left = 1 }
public enum CurrencyRows { Down = 0, Up = 1 }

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
    public bool Thousands { get; set; } = true; // 10,573,549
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
public sealed unsafe class CurrencyDisplay : IDisposable
{
    private const string GameWindow = "_Money";
    private static readonly string[] WindowNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private static readonly Vector2 GameIconMiddle = new(138f, 18f); // in the game's window (Money.uld)
    private const int ReadEveryMs = 250, NewPicturesPerFrame = 3;

    private sealed class Entry
    {
        public required OwnIcon Icon;
        public required OwnText Text;
        public uint Item;
        public uint Picture;
        public int Amount = -1;
        public string Shown = "";
        public float Width;
        public bool AnyGone => Icon.Gone || Text.AnyGone;
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly List<Entry> entries = [];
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
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindowsClosing);
        Remove();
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

    private void OnUpdate(IFramework framework)
    {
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
        if (node == null)
        {
            node = new TrackerNode(OverlayLayer.BehindUserInterface) { Size = new Vector2(1f) };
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
            var made = new Entry { Icon = new OwnIcon { IsVisible = false, WrapMode = WrapMode.Stretch }, Text = NewText() };
            entries.Add(made); // first, so it is cleaned up if attaching fails
            made.Text.KeepsOld = true;
            made.Icon.AttachNode(node);
            made.Text.AttachNode(node);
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
                entry.Item = 0;
                continue;
            }
            NameplateBars.UpdateIcon(entry.Icon, (int)entry.Picture, places[i].Icon, icon, 1f);
            if (look.Text.Show)
                entry.Width = texts.Update(entry.Text, places[i].Text, new Vector2(places[i].Width, icon), 1f, alignment, entry.Shown, look.ScaledText, look.Text.Font, look.Text.Bold, look.Text.Color, look.Text.OutlineColor);
            else
                entry.Text.Hide();
        }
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
            }
            else if (due)
            {
                entry.Amount = AmountOf(entry.Item);
            }
            entry.Shown = TextOf(entry.Amount, look.Thousands);
        }
    }

    public static string TextOf(int amount, bool thousands) => amount.ToString(thousands ? "N0" : "0", CultureInfo.InvariantCulture);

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
                if (!entry.Icon.Gone)
                    entry.Icon.Dispose();
            }
            plugin.OverlayWindows.Remove(holder);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Currency display: removing it failed.");
        }
        entries.Clear();
        widths = [];
    }
}
