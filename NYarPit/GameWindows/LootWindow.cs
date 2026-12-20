using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Primitives;
using KamiToolKit.UI.Nodes;
using Lumina.Excel.Sheets;
using Action = System.Action;

namespace NYarPit;

// Misc. > Duty loot.
[Serializable]
public class LootLook
{
    public bool Enabled { get; set; } = true;
    public bool OpenInDuty { get; set; } = false;
    public bool Update { get; set; } = true; // LootData.LookForNewer
    public bool MyJob { get; set; } = false; // the two buttons in the window
    public bool HideOwned { get; set; } = false;
    public int ButtonTextSize { get; set; } = 10; // those two (all sizes: the owner's, 2026-12-19)
    public int HeadTextSize { get; set; } = 12;   // bosses and coffers
    public int ItemTextSize { get; set; } = 10;
    public int NumberTextSize { get; set; } = 10; // item level, percentage, how many
}

public sealed unsafe class LootAddon : NativeAddon
{
    public readonly List<CollisionNode> Zones = [];
    public OwnHolder? Holder { get; private set; }
    public OwnHolder? Tip { get; private set; } // lies on the line under the mouse, the game puts the item tooltip beside it
    public int Count { get; init; }
    public Action<int, bool>? Clicked { get; init; } // true: with the right button
    public Action<int>? Pressed { get; init; }
    public Action? Closing { get; init; }

    // Also false while the game is still putting it away.
    public bool Gone => InternalAddon == null;
    public bool Ready => InternalAddon != null && InternalAddon->IsReady && InternalAddon->IsVisible && Holder is { Gone: false };

    protected override void OnSetup(AtkUnitBase* addon, Span<AtkValue> values)
    {
        Holder = new OwnHolder { IsVisible = true };
        Tip = new OwnHolder { IsVisible = true };
        Tip.AttachNode(Holder);
        for (var i = 0; i < Count; i++)
        {
            var index = i;
            var zone = new CollisionNode { Size = new Vector2(1f), IsVisible = false, ShowClickableCursor = true };
            Zones.Add(zone);
            zone.AddEvent(AtkEventType.MouseClick, (_, _, _, _, data) =>
            {
                if (data != null && data->MouseData.ButtonId is 0 or 1)
                    Clicked?.Invoke(index, data->MouseData.ButtonId == 1);
            });
            zone.AddEvent(AtkEventType.MouseDown, (_, _, _, _, data) =>
            {
                if (data != null && data->MouseData.ButtonId == 0)
                    Pressed?.Invoke(index);
            });
            zone.AttachNode(Holder);
        }
        AddNode(Holder); // last: the window learns about the zones when it gets them
    }

    protected override void OnFinalize(AtkUnitBase* addon)
    {
        Closing?.Invoke();
        Zones.Clear();
        Holder = Tip = null;
    }
}

// What drops in a duty: the one picked in the Duty Finder or Raid Finder, otherwise the one you are in. A real game window like
// ScenarioWindow. Opened by its buttons (LootButtons), by /nyp loot, or on entering a duty.
// Reads the game and changes nothing in it. A click on an item puts its link in the chat's text field, a right click opens a menu
// with the lines of the one the chat has: the same texts and the game's own functions, made by us, since the chat's is the chat's.
public sealed unsafe class LootWindow : IDisposable
{
    private const string Name = "NYarPitLoot", Details = "JournalDetail";
    private static readonly string[] Finders = ["ContentsFinder", "RaidFinder"];
    private const int ReadEveryMs = 250, OwnedEveryMs = 2000;
    private const int NewTextsPerFrame = 8;

    // In the window's own units, like ScenarioWindow.
    private const float Wide = 440f, Side = 14f, Top = 44f, Below = 22f;
    private const float High = 564f, FilterGap = 4f, Space = 6f, BarWide = 10f, BarGap = 4f;
    private const float LevelWide = 44f, ChanceWide = 46f, MarkWide = 20f, AmountWide = 40f, TextGap = 6f; // the first two at size 12
    private const int MostRows = 24, WheelRows = 3;
    private const int MyJobZone = MostRows, OwnedZone = MostRows + 1, BarZone = MostRows + 2, ZoneCount = MostRows + 3; // the first ones: the lines
    private const int LeastText = 8, MostText = 24;

    // Texts of the game (sheet Addon), as the chat's menu has them.
    private const uint CompareText = 2150, TryOnText = 2426, SearchText = 4379, LinkText = 4697, RecipesText = 13439, CopyText = 159;
    internal static uint[] MenuTexts => [CompareText, TryOnText, SearchText, LinkText, RecipesText, CopyText]; // for the patch check

    // As large as the texts need; the window stays as it is.
    private int ButtonText => Math.Clamp(Look.ButtonTextSize, LeastText, MostText);
    private int HeadText => Math.Clamp(Look.HeadTextSize, LeastText, MostText);
    private int ItemText => Math.Clamp(Look.ItemTextSize, LeastText, MostText);
    private int NumberText => Math.Clamp(Look.NumberTextSize, LeastText, MostText);
    private float FilterHeight => Math.Max(20f, MathF.Round(ButtonText * 1.85f));
    private float RowHeight => Math.Max(20f, MathF.Round(Math.Max(HeadText, Math.Max(ItemText, NumberText)) * 1.85f));
    private float ListTop => Top + FilterHeight + Space;
    private int Rows => Math.Clamp((int)((High - Below - ListTop) / RowHeight), 1, MostRows);

    // Head: the name of a boss or coffer, Amount: how many things it has. Otherwise "" and an item.
    private sealed record Line(int Part, string Head, int Amount, LootItem Item, string Name, uint Icon, int Level, bool Gear, bool Owned, Vector4 Color);

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private readonly LootData data = new();
    private readonly HashSet<string> logged = [];
    private readonly HashSet<int> folded = [];
    private readonly Lazy<ILookup<string, uint>> dutyNames = new(() => Plugin.DataManager.GetExcelSheet<ContentFinderCondition>()
        .Where(c => !c.Name.IsEmpty).ToLookup(c => GameLanguage.Plain(c.Name.ExtractText()), c => c.RowId, StringComparer.OrdinalIgnoreCase));
    private readonly Dictionary<(uint Job, uint Category), bool> wears = [];
    private LootAddon? window;
    private List<Line> lines = [];
    private string message = "", subtitle = "";
    private uint duty, lastInside;
    private (uint Duty, int Version, uint Job, bool MyJob, bool HideOwned) shownFor;
    private int first; // the uppermost line
    private bool dragging, rebuild;
    private long readAt, ownedAt, pageAt;
    private uint? picked; // on the details page
    private uint tooltip; // the item whose tooltip we opened
    private int tooltipLine;
    private Line? menuWanted; // opened in our next update
    private int menuLine;
    private KamiToolKit.UI.ContextMenu.ContextMenu? menu;
    private uint knownOnPage;

    public LootWindow(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        Plugin.Framework.Update += OnUpdate;
    }

    private LootLook Look => plugin.Configuration.MiscLoot;

    public bool IsOn => Plugin.KamiReady && plugin.Configuration.MiscEnabled && Look.Enabled;

    public bool IsOpen => window is { Gone: false, IsOpen: true };

    // For LootButtons: loot is known of the duty on the details page, and of the one you are in.
    public bool KnownOnPage => IsOn && knownOnPage != 0;
    public bool KnownInside => IsOn && lastInside != 0 && data.Of(lastInside) is { Length: > 0 };

    // Must run on the game's main thread, before KamiToolKit shuts down. CloseAndWait comes first, if it can.
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        try
        {
            if (window is { Gone: false })
                Plugin.Log.Warning("LootWindow: still open while unloading.");
            boxes.PutBack(null);
            menu?.Dispose();
            window?.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "LootWindow: closing failed.");
        }
        texts.Dispose();
        data.Dispose();
    }

    // NOT on the main thread, see ScenarioWindow.
    public void CloseAndWait()
    {
        if (window is null or { Gone: true })
            return;
        var until = Environment.TickCount64 + 3000;
        Plugin.Framework.RunOnFrameworkThread(() => window.Close()).Wait(1000);
        while (!window.Gone && Environment.TickCount64 < until)
            Thread.Sleep(20);
        Thread.Sleep(50);
    }

    public void Toggle()
    {
        if (!IsOn || Plugin.ObjectTable.LocalPlayer == null)
            return;
        try
        {
            if (window is { Gone: false })
            {
                if (window.IsOpen) // else the game is still putting it away
                    window.Close();
                return;
            }
            if (Look.Update)
                data.LookForNewer();
            (duty, shownFor, first, dragging, readAt) = (0, default, 0, false, 0);
            (lines, message, subtitle) = ([], "", "");
            folded.Clear();
            // A new one each time: a closed one still holds on to its old title, which the game has freed.
            window?.Dispose();
            window = new LootAddon
            {
                InternalName = Name,
                Title = Lang.Of("Duty Loot"),
                Subtitle = subtitle,
                Size = new Vector2(Wide, High),
                Count = ZoneCount,
                Clicked = OnClick,
                Pressed = index => dragging |= index == BarZone,
                Closing = OnClosing,
            };
            window.Open();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "LootWindow: opening failed.");
        }
    }

    private void OnClosing()
    {
        HideTooltip();
        menuWanted = null;
        boxes.PutBack(null);
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("LootWindow.OnUpdate");
        try
        {
            var main = GameMain.Instance();
            var inside = main == null ? 0u : main->CurrentContentFinderConditionId;
            if (inside != lastInside && Plugin.ObjectTable.LocalPlayer != null) // after the loading screen
            {
                lastInside = inside;
                if (inside != 0 && IsOn && Look.OpenInDuty && window is null or { Gone: true } && data.Of(inside) is null or { Length: > 0 })
                    Toggle();
            }
            var now = Environment.TickCount64;
            if (IsOn && now - pageAt >= ReadEveryMs)
            {
                pageAt = now;
                picked = Picked();
                knownOnPage = picked is { } page && data.Of(page) is { Length: > 0 } ? page : 0;
            }
            if (window is null or { Gone: true })
                return;
            if (!IsOn || !Plugin.ClientState.IsLoggedIn)
            {
                if (window.IsOpen)
                    window.Close();
                return;
            }
            if (!window.Ready)
                return;
            Read(inside);
            Scroll();
            texts.NewFrame(NewTextsPerFrame);
            Draw(plugin.Configuration.ReskinWindows.Inside);
            if (menuWanted is { } line)
            {
                menuWanted = null;
                OpenMenu(line);
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "LootWindow failed.");
        }
    }

    // ---------- What it shows ----------

    private void Read(uint inside)
    {
        var now = Environment.TickCount64;
        if (now - readAt >= ReadEveryMs)
        {
            readAt = now;
            var wanted = picked ?? (inside != 0 ? inside : duty);
            if (wanted != duty)
            {
                duty = wanted;
                first = 0;
                folded.Clear();
            }
            var state = (duty, data.Version, Plugin.ObjectTable.LocalPlayer?.ClassJob.RowId ?? 0, Look.MyJob, Look.HideOwned);
            if (state != shownFor || now - ownedAt >= OwnedEveryMs)
            {
                shownFor = state;
                rebuild = true;
            }
        }
        if (!rebuild)
            return;
        rebuild = false;
        ownedAt = now;
        var parts = data.Of(duty);
        lines = parts == null ? [] : LinesOf(parts, shownFor.Job);
        message = duty == 0 ? Lang.Of("Pick a duty in the Duty Finder.") : parts == null ? Lang.Of("Reading...") : parts.Length == 0 ? Lang.Of("No loot known for this duty.")
            : lines.Count == 0 ? Lang.Of("Nothing left with these filters.") : "";
        var title = Plugin.DataManager.GetExcelSheet<ContentFinderCondition>().GetRowOrDefault(duty)?.Name.ExtractText() ?? "";
        title = title == "" ? "" : char.ToUpperInvariant(title[0]) + title[1..];
        if (title != subtitle)
            window!.Subtitle = subtitle = title;
    }

    // By the name on the page with the details: the Raid Finder does not tell which duty is picked.
    private uint? Picked()
    {
        if (!Finders.Any(IsShown) || !IsShown(Details))
            return null;
        var page = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Details).Address;
        var seen = new List<string>();
        for (var i = 0; i < page->UldManager.NodeListCount; i++)
        {
            var node = page->UldManager.NodeList[i];
            if (node == null || node->Type != NodeType.Text)
                continue;
            var text = GameLanguage.Plain(new Lumina.Text.ReadOnly.ReadOnlySeStringSpan(((AtkTextNode*)node)->NodeText.AsSpan()).ExtractText()).Trim();
            if (text.Length is 0 or > 100)
                continue;
            seen.Add(text);
            // Some duties are in the game twice: the one something is known of.
            if (dutyNames.Value[text].OrderByDescending(d => data.Of(d)?.Length ?? 0).FirstOrDefault() is > 0 and var found)
                return found;
        }
        if (seen.Count > 0 && logged.Count < 20 && logged.Add("page " + string.Join("|", seen)))
            Plugin.Log.Information($"LootWindow: no duty with a name on the details page: {string.Join(" | ", seen)}");
        return null; // a roulette
    }

    private static bool IsShown(string name)
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
        return addon != null && addon->IsReady && addon->IsVisible;
    }

    private List<Line> LinesOf(LootPart[] parts, uint job)
    {
        var items = Plugin.DataManager.GetExcelSheet<Item>();
        var inventory = InventoryManager.Instance();
        var result = new List<Line>();
        for (var p = 0; p < parts.Length; p++)
        {
            var found = new List<(int Order, Line Line)>();
            foreach (var one in parts[p].Items)
            {
                if (items.GetRowOrDefault(one.Id) is not { } item || item.Name.IsEmpty)
                    continue;
                var gear = item.EquipSlotCategory.RowId != 0;
                if (Look.MyJob && gear && !Wears(job, item.ClassJobCategory.RowId))
                    continue;
                // Learned (minions, mounts, music...), or a thing you carry, wear or have in the Armoury Chest.
                var unlockable = Plugin.UnlockState.IsItemUnlockable(item);
                var owned = (unlockable && Plugin.UnlockState.IsItemUnlocked(item))
                    || ((gear || unlockable) && inventory != null && inventory->GetInventoryItemCount(one.Id, false, true, true) > 0);
                if (Look.HideOwned && owned)
                    continue;
                var name = item.Name.ExtractText() + (one.Most > 1 ? $" x{one.Most}" : "");
                found.Add((unlockable ? 0 : gear ? 1 + (int)item.EquipSlotCategory.RowId : 1000,
                    new Line(p, "", 0, one, name, item.Icon, gear ? (int)item.LevelItem.RowId : 0, gear, owned, ColorOf(item.Rarity))));
            }
            if (found.Count == 0)
                continue;
            result.Add(new Line(p, parts[p].Name, found.Count, default, "", 0, 0, false, false, default));
            if (!folded.Contains(p))
                result.AddRange(found.OrderBy(f => f.Order).ThenBy(f => f.Line.Name, StringComparer.CurrentCulture).Select(f => f.Line));
        }
        return result;
    }

    // Like the game's names of items: white, green, blue, purple, pink.
    private static Vector4 ColorOf(byte rarity) => rarity switch
    {
        2 => new Vector4(0.75f, 1f, 0.75f, 1f),
        3 => new Vector4(0.35f, 0.56f, 1f, 1f),
        4 => new Vector4(0.7f, 0.55f, 1f, 1f),
        7 => new Vector4(0.84f, 0.5f, 0.84f, 1f),
        _ => new Vector4(0.95f, 0.95f, 0.95f, 1f),
    };

    // The sheet has a column per job, named after its short English name.
    private bool Wears(uint job, uint category)
    {
        if (wears.TryGetValue((job, category), out var known))
            return known;
        var letters = JobLetters.Of(job);
        var column = letters == "" ? null : typeof(ClassJobCategory).GetProperty(letters, BindingFlags.Public | BindingFlags.Instance);
        var can = true;
        if (column?.PropertyType != typeof(bool))
        {
            if (logged.Add("job " + letters))
                Plugin.Log.Warning($"LootWindow: no column for the job \"{letters}\", its gear is not filtered.");
        }
        else if (Plugin.DataManager.GetExcelSheet<ClassJobCategory>().GetRowOrDefault(category) is { } row)
            can = (bool)column.GetValue(row)!;
        return wears[(job, category)] = can;
    }

    // ---------- The window ----------

    private int MostFirst => Math.Max(0, lines.Count - Rows);

    private float KnobHeight => Math.Max(24f, Rows * RowHeight * Rows / Math.Max(Rows, lines.Count));

    private void Scroll()
    {
        ref var cursor = ref UIInputData.Instance()->CursorInputs;
        if (cursor.MouseWheel != 0 && Enumerable.Range(0, Rows).Append(BarZone).Any(i => window!.Zones[i].IsVisible && IsOver(window.Zones[i])))
            first += cursor.MouseWheel > 0 ? -WheelRows : WheelRows;
        dragging &= (cursor.MouseButtonHeldFlags & MouseButtonFlags.LBUTTON) != 0;
        if (dragging && PixelSpace.Of((AtkResNode*)window!.Holder!.Node) is { } at)
        {
            var part = (at.In(0f, cursor.PositionY).Y - ListTop - KnobHeight / 2f) / Math.Max(1f, Rows * RowHeight - KnobHeight);
            first = (int)MathF.Round(Math.Clamp(part, 0f, 1f) * MostFirst);
        }
        first = Math.Clamp(first, 0, MostFirst);
    }

    private void Draw(WindowButtonLook look)
    {
        var holder = (AtkResNode*)window!.Holder!.Node;
        if (PixelSpace.Of(holder) is not { } at)
            return;
        boxes.Begin(holder, true);
        var border = Math.Clamp(look.Border, 0, 4);
        Filter(MyJobZone, 0, Lang.Of("For my job"), Look.MyJob);
        Filter(OwnedZone, 1, Lang.Of("Hide what I have"), Look.HideOwned);

        var scrolls = MostFirst > 0;
        var right = Wide - Side - (scrolls ? BarWide + BarGap : 0f);
        var hovered = 0u;
        var hoveredLine = -1;
        for (var i = 0; i < MostRows; i++)
        {
            var zone = window.Zones[i];
            if (i >= Rows || first + i >= lines.Count)
            {
                zone.IsVisible = false;
                continue;
            }
            var line = lines[first + i];
            var y = ListTop + i * RowHeight;
            Put(zone, Side, y, right - Side, RowHeight);
            var over = IsOver(zone);
            // The border below it is shared with the next line.
            var box = new PixelBox(at.X(Side), at.Y(y), at.X(right), at.Y(y + RowHeight) + border);
            var inside = new PixelBox(box.Left + border, box.Top + border, box.Right - border, box.Bottom - border);
            boxes.Box(at, "line " + i, box, border, over ? look.LineColor : line.Head != "" ? look.Color : look.Color with { W = look.Color.W * 0.5f }, look.BorderColor);
            if (line.Head != "")
            {
                PutHead(at, i, inside, line, look);
                continue;
            }
            if (over)
                (hovered, hoveredLine) = (line.Item.Id, i);
            PutItem(at, i, inside, line, look);
        }

        if (message != "")
            boxes.Label(at, "message", message, new PixelBox(at.X(Side), at.Y(ListTop), at.X(Wide - Side), at.Y(ListTop + 3f * RowHeight)), 14, look.Font, look.Bold, look.SignColor, PixelTint.None, 0f, AlignmentType.Center);

        var bar = window.Zones[BarZone];
        if (scrolls)
        {
            var (left, tall, knob) = (Wide - Side - BarWide, Rows * RowHeight, KnobHeight);
            Put(bar, left, ListTop, BarWide, tall);
            var from = ListTop + (tall - knob) * first / MostFirst;
            boxes.Box(at, "rail", new PixelBox(at.X(left), at.Y(ListTop), at.X(left + BarWide), at.Y(ListTop + tall) + border), border, look.Color, look.BorderColor);
            boxes.Box(at, "z knob", new PixelBox(at.X(left), at.Y(from), at.X(left + BarWide), at.Y(from + knob) + border), border,
                dragging || IsOver(bar) ? look.SignColor : look.LineColor, look.BorderColor);
        }
        else
            bar.IsVisible = false;
        boxes.End();
        ShowTooltip(hovered, hoveredLine);

        void Filter(int index, int place, string words, bool on)
        {
            var zone = window!.Zones[index];
            var wide = (Wide - 2f * Side - FilterGap) / 2f;
            var left = Side + place * (wide + FilterGap);
            Put(zone, left, Top, wide, FilterHeight);
            var box = new PixelBox(at.X(left), at.Y(Top), at.X(left + wide), at.Y(Top + FilterHeight));
            boxes.Box(at, "filter " + place, box, border, IsOver(zone) ? look.LineColor : look.Color, look.BorderColor);
            boxes.Label(at, "filter " + place, words, box, ButtonText, look.Font, look.Bold, on ? look.CheckColor : look.SignColor, PixelTint.None, 2f, AlignmentType.Center);
        }
    }

    private void PutHead(PixelSpace at, int i, PixelBox inside, Line line, WindowButtonLook look)
    {
        var unfolded = !folded.Contains(line.Part);
        var side = Math.Max(6, (int)MathF.Round(10f * at.Scale.Y));
        var (x, y) = (inside.Left + side / 2, (inside.Top + inside.Bottom - side) / 2);
        boxes.Picture(at, "arrow " + i, new PixelBox(x, y, x + side, y + side), (side, unfolded, look.SignColor), () => ScenarioWindow.DrawArrow(side, unfolded, look.SignColor), PixelTint.None);
        var from = inside.Right - (int)MathF.Round(AmountWide * NumberText / 12f * at.Scale.X);
        boxes.Label(at, "name " + i, line.Head, inside with { Left = x + side, Right = from }, HeadText, look.Font, true, look.CheckColor, PixelTint.None, TextGap);
        boxes.Label(at, "chance " + i, $"{line.Amount}", inside with { Left = from }, NumberText, look.Font, look.Bold, look.SignColor with { W = 0.65f }, PixelTint.None, TextGap, AlignmentType.Right);
    }

    private void PutItem(PixelSpace at, int i, PixelBox inside, Line line, WindowButtonLook look)
    {
        var tint = line.Owned ? new PixelTint(Vector3.One * 0.6f, 1f) : PixelTint.None;
        var picture = inside with { Right = inside.Left + inside.H };
        if (IconOf(line.Icon, picture.W, picture.H) is { } pixels)
            boxes.Picture(at, "icon " + i, picture, (line.Icon, picture.W, picture.H), () => pixels, tint);
        var chanceFrom = inside.Right - (int)MathF.Round(ChanceWide * NumberText / 12f * at.Scale.X);
        var levelFrom = chanceFrom - (int)MathF.Round(LevelWide * NumberText / 12f * at.Scale.X);
        var markFrom = levelFrom - (int)MathF.Round(MarkWide * at.Scale.X);
        boxes.Label(at, "name " + i, line.Name, inside with { Left = picture.Right, Right = markFrom }, ItemText, look.Font, look.Bold, line.Color, tint, TextGap);
        if (line.Owned)
        {
            var side = Math.Max(6, (int)MathF.Round(14f * at.Scale.Y));
            var top = (inside.Top + inside.Bottom - side) / 2;
            boxes.Picture(at, "mark " + i, new PixelBox(markFrom, top, markFrom + side, top + side), (side, look.CheckColor), () => MenuSigns.Draw(MenuSigns.Check, side, look.CheckColor), PixelTint.None);
        }
        if (line.Level > 0)
            boxes.Label(at, "level " + i, $"i{line.Level}", inside with { Left = levelFrom, Right = chanceFrom }, NumberText, look.Font, look.Bold, look.SignColor, tint, 2f, AlignmentType.Right);
        if (line.Item.Chance > 0f)
            boxes.Label(at, "chance " + i, line.Item.Chance < 1f ? "<1%" : $"{line.Item.Chance:0}%", inside with { Left = chanceFrom }, NumberText, look.Font, look.Bold, look.SignColor with { W = 0.75f }, tint, TextGap, AlignmentType.Right);
    }

    // By ourselves and not by the zones: a line shows another item, or the name of a boss, after scrolling.
    private void ShowTooltip(uint item, int line)
    {
        if (item == tooltip && (item == 0 || line == tooltipLine))
            return;
        HideTooltip();
        if (item == 0 || window?.Tip is not { Gone: false } tip)
            return;
        tip.Position = window.Zones[line].Position;
        tip.Size = window.Zones[line].Size;
        (tooltip, tooltipLine) = (item, line);
        tip.ItemTooltip = item;
        tip.ShowItemTooltip();
    }

    private void HideTooltip()
    {
        if (tooltip != 0 && window?.Tip is { Gone: false } tip)
            tip.HideItemTooltip();
        tooltip = 0;
    }

    private static void Put(CollisionNode zone, float x, float y, float w, float h)
    {
        var (position, size) = (new Vector2(x, y), new Vector2(w, h));
        if (zone.Position != position)
            zone.Position = position;
        if (zone.Size != size)
            zone.Size = size;
        if (!zone.IsVisible)
            zone.IsVisible = true;
    }

    private static bool IsOver(CollisionNode zone) => SkinBoxes.IsOver((AtkResNode*)zone.Node);

    private void OnClick(int index, bool right)
    {
        if (right)
        {
            if (index < Rows && first + index < lines.Count && lines[first + index].Head == "")
                (menuWanted, menuLine) = (lines[first + index], index);
            return;
        }
        if (index is MyJobZone or OwnedZone)
        {
            if (index == MyJobZone)
                Look.MyJob = !Look.MyJob;
            else
                Look.HideOwned = !Look.HideOwned;
            plugin.Configuration.Save();
            readAt = 0;
        }
        else if (index < Rows && first + index < lines.Count)
        {
            var line = lines[first + index];
            if (line.Head != "")
            {
                if (!folded.Remove(line.Part))
                    folded.Add(line.Part);
                rebuild = true;
            }
            else
                AgentChatLog.Instance()->LinkItem(line.Item.Id);
        }
    }

    private void OpenMenu(Line line)
    {
        var id = line.Item.Id;
        var name = Plugin.DataManager.GetExcelSheet<Item>().GetRowOrDefault(id)?.Name.ExtractText() ?? "";
        HideTooltip();
        menu ??= new KamiToolKit.UI.ContextMenu.ContextMenu();
        menu.Clear();
        if (line.Gear)
        {
            Add(CompareText, () =>
            {
                var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address;
                if (addon != null)
                    AgentItemComp.Instance()->CompareItem(addon->Id, id, 0, 0);
            });
            Add(TryOnText, () => AgentTryon.TryOn(0xFF, id));
        }
        Add(SearchText, () => ItemFinderModule.Instance()->SearchForItem(id));
        Add(LinkText, () => AgentChatLog.Instance()->LinkItem(id));
        Add(RecipesText, () => AgentRecipeProductList.Instance()->SearchForRecipesUsingItem(id));
        Add(CopyText, () => ImGui.SetClipboardText(name));
        menu.Open(window!.Zones[menuLine]);

        void Add(uint text, Action action) => menu.AddItem(Plugin.DataManager.GetExcelSheet<Addon>().GetRowOrDefault(text)?.Text.ExtractText() ?? "?", () =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                LogOnce(ex, $"LootWindow: the line {text} of the menu failed.");
            }
        });
    }

    // Null: still being read, or not there.
    private byte[]? IconOf(uint icon, int w, int h)
    {
        try
        {
            return icon == 0 ? null : PictureTabs.DrawWhole($"ui/icon/{icon / 1000 * 1000:D6}/{icon:D6}_hr1.tex", w, h);
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"LootWindow: the icon {icon} could not be read.");
            return null;
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (logged.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
