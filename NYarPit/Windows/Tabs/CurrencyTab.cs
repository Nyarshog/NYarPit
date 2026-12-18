using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using LuminaItem = Lumina.Excel.Sheets.Item;

namespace SamplePlugin.Windows;

// Reskin > Currency (CurrencyDisplay.cs).
public partial class MainWindow
{
    private const int MostFoundItems = 40;
    private static readonly string[] SideNames = ["Right", "Left"];
    private static readonly string[] CurrencyRowNames = ["Downward", "Upward"];
    private static readonly string[] CurrencyColumnNames = ["To the right", "To the left"];

    private List<(uint Id, string Name)>? itemNames;
    private List<(uint Id, string Name)> foundItems = [];
    private string itemSearch = "";

    private static readonly string[] SeparatorNames = ["Apostrophes (10'573'549)", "Commas (10,573,549)"];

    private bool DrawCurrency(CurrencyLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var display = plugin.CurrencyDisplay;
        ImGui.Spacing();
        if (plugin.OverlayWindows.Failed)
            ImGui.TextColored(Orange, "The currency display could not start, see /xllog.");
        var changed = Checkbox("Enable", () => look.Enabled, v => look.Enabled = v);
        ImGui.TextDisabled("Switch off \"Expanded Currency Display\" in Simple Tweaks, or its currencies show too.");
        using var off = ImRaii.Disabled(!look.Enabled);
        changed |= Checkbox("Hide the game's currency", () => look.HideGame, v => look.HideGame = v);
        changed |= Checkbox("Mouse over and click", () => look.Clickable, v => look.Clickable = v);
        Tip("Mouse over a currency: amount/maximum, and (this week/weekly cap) if it has one.\nClick: the game's Currency window, on the right tab.");
        Checkbox("Unlock position", () => display.Unlocked, v => display.Unlocked = v);
        Tip("Drag it with the mouse. Locked again when this window closes.");
        ImGui.Spacing();

        changed |= ElementFold("Currencies", null, null, () => DrawCurrencyList(look));
        changed |= ElementFold("Position and size", null, null, () =>
        {
            var c = SliderInt("X", () => look.X, v => (look.X, look.PlaceFilled) = (v, true), -2000, 2000, scale);
            c |= SliderInt("Y", () => look.Y, v => (look.Y, look.PlaceFilled) = (v, true), -1200, 1200, scale);
            Tip("The middle of the first currency's icon, from the middle of the screen. It stays there, everything else grows from it.");
            c |= SliderInt("Scale (%)", () => look.Scale, v => look.Scale = Math.Clamp(v, 20, 400), 50, 300, scale);
            if (ImGui.Button("Use the game's place"))
            {
                look.PlaceFilled = false;
                c = true;
            }
            return c;
        });
        changed |= ElementFold("Columns", null, null, () =>
        {
            var c = SliderInt("Most currencies in a column", () => look.PerColumn, v => look.PerColumn = Math.Clamp(v, 1, 100), 1, 20, scale);
            Tip("With more than this, the next column starts. 1 = all side by side.");
            c |= Dropdown("Currencies grow", CurrencyRowNames, () => look.Rows, v => look.Rows = v, scale);
            c |= Dropdown("New columns", CurrencyColumnNames, () => look.Columns, v => look.Columns = v, scale);
            c |= SliderInt("Space between columns", () => look.ColumnSpacing, v => look.ColumnSpacing = Math.Clamp(v, -200, 1000), 0, 100, scale);
            c |= SliderInt("Space between currencies", () => look.RowSpacing, v => look.RowSpacing = Math.Clamp(v, -100, 1000), -10, 40, scale);
            c |= SliderInt("Least text width", () => look.TextWidth, v => look.TextWidth = Math.Clamp(v, 0, 1000), 0, 200, scale);
            Tip("0 = each column is as wide as its longest number. Higher = columns of the same width.");
            return c;
        });
        changed |= ElementFold("Icon", null, null, () =>
        {
            var c = Dropdown("Icon side", SideNames, () => look.IconSide, v => look.IconSide = v, scale);
            c |= SliderInt("Icon size", () => look.IconSize, v => look.IconSize = Math.Clamp(v, 4, 200), 10, 64, scale);
            return c | SliderInt("Gap to the text", () => look.Gap, v => look.Gap = Math.Clamp(v, -100, 200), -10, 40, scale);
        });
        return changed | ElementFold("Text", () => look.Text.Show, v => look.Text.Show = v, () =>
        {
            var text = look.Text;
            var c = Dropdown("Alignment", SideNames, () => look.TextAlign, v => look.TextAlign = v, scale);
            c |= SliderInt("Text size", () => text.Size, v => text.Size = Math.Clamp(v, 6, 64), 6, 40, scale);
            c |= DrawFont(() => text.Font, v => text.Font = v, () => text.Bold, v => text.Bold = v);
            c |= Color("Text", () => text.Color, v => text.Color = v);
            ImGui.SameLine();
            c |= Color("Text outline", () => text.OutlineColor, v => text.OutlineColor = v);
            c |= Color("Text, maximum reached", () => look.FullColor, v => look.FullColor = v);
            c |= Checkbox("Show weekly cap", () => look.ShowWeek, v => look.ShowWeek = v);
            Tip("Only for currencies that have one: amount (this week/weekly cap). The maximum shows under the mouse.");
            using (ImRaii.Disabled(!look.ShowWeek))
            {
                c |= Color("Week, cap not reached", () => look.WeekColor, v => look.WeekColor = v);
                ImGui.SameLine();
                c |= Color("Week, cap reached", () => look.WeekDoneColor, v => look.WeekDoneColor = v);
            }
            return c | Dropdown("Separator", SeparatorNames, () => look.Separator, v => look.Separator = v, scale);
        });
    }

    private bool DrawCurrencyList(CurrencyLook look)
    {
        var entries = look.Entries;
        var changed = false;
        for (var i = 0; i < entries.Length; i++)
        {
            using var id = ImRaii.PushId(i);
            var entry = entries[i];
            changed |= Checkbox("##show", () => entry.Show, v => entry.Show = v);
            ImGui.SameLine();
            if (MoveButton(FontAwesomeIcon.ArrowUp, i > 0))
            {
                // A new array each time, never changed while it is being drawn.
                var moved = entries.ToArray();
                (moved[i - 1], moved[i]) = (moved[i], moved[i - 1]);
                look.Entries = moved;
                changed = true;
            }
            ImGui.SameLine();
            if (MoveButton(FontAwesomeIcon.ArrowDown, i < entries.Length - 1))
            {
                var moved = entries.ToArray();
                (moved[i + 1], moved[i]) = (moved[i], moved[i + 1]);
                look.Entries = moved;
                changed = true;
            }
            ImGui.SameLine();
            if (RemoveButton("Remove"))
            {
                look.Entries = entries.Where(e => e != entry).ToArray();
                changed = true;
            }
            ImGui.SameLine();
            DrawItem(entry.Item, ItemName(entry.Item));
        }

        ImGui.Spacing();
        ImGui.SetNextItemWidth(260 * ImGuiHelpers.GlobalScale);
        if (ImGui.InputTextWithHint("##itemSearch", "Search any item to add", ref itemSearch, 60))
            foundItems = FindItems(itemSearch);
        var searching = itemSearch.Trim().Length >= 2;
        ImGui.TextDisabled(searching ? (foundItems.Count >= MostFoundItems ? $"The first {MostFoundItems}, type more to find others:" : "Found:") : "Currencies you have now:");

        var list = searching ? foundItems : CurrencyDisplay.Held().Select(i => (i, ItemName(i))).ToList();
        using var child = ImRaii.Child("foundItems", new Vector2(0f, 220 * ImGuiHelpers.GlobalScale), true);
        foreach (var (item, name) in list)
        {
            using var id = ImRaii.PushId((int)item);
            var there = look.Entries.Any(e => e.Item == item);
            using (ImRaii.Disabled(there))
            {
                if (AddButton("Add"))
                {
                    look.Entries = [.. look.Entries, new CurrencyEntry { Item = item }];
                    changed = true;
                }
            }
            ImGui.SameLine();
            DrawItem(item, name);
        }
        return changed;
    }

    private static bool MoveButton(FontAwesomeIcon icon, bool enabled)
    {
        using var off = ImRaii.Disabled(!enabled);
        using var font = ImRaii.PushFont(UiBuilder.IconFont);
        return ImGui.Button(icon.ToIconString());
    }

    private void DrawItem(uint item, string name)
    {
        var side = new Vector2(ImGui.GetFrameHeight());
        var icon = Plugin.DataManager.GetExcelSheet<LuminaItem>().GetRowOrDefault(item)?.Icon ?? 0;
        if (icon != 0 && Plugin.TextureProvider.TryGetFromGameIcon(new GameIconLookup(icon), out var picture))
            ImGui.Image(picture.GetWrapOrEmpty().Handle, side);
        else
            ImGui.Dummy(side);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(name);
        ImGui.SameLine();
        ImGui.TextDisabled(CurrencyDisplay.TextOf(CurrencyDisplay.AmountOf(item), plugin.Configuration.ReskinCurrency.Separator));
    }

    private static string ItemName(uint item) => Plugin.DataManager.GetExcelSheet<LuminaItem>().GetRowOrDefault(item)?.Name.ExtractText() ?? $"Item {item}";

    // Names that start with it first.
    private List<(uint Id, string Name)> FindItems(string search)
    {
        search = search.Trim();
        if (search.Length < 2)
            return [];
        itemNames ??= Plugin.DataManager.GetExcelSheet<LuminaItem>().Select(i => (i.RowId, i.Name.ExtractText())).Where(i => i.Item2 != "").ToList();
        return itemNames.Where(i => i.Name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(i => !i.Name.StartsWith(search, StringComparison.OrdinalIgnoreCase)).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MostFoundItems).ToList();
    }
}
