using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;

namespace NYarPit;

// One job icon of a game window: the part it is in, its picture, the square behind it (0: none) and the game's icon number.
// Look: one of its own, for this job, instead of the one of the icon number's set.
// Addresses are looked up every time, never kept between frames.
public readonly record struct JobIconRow(nint Part, nint Icon, nint Square, uint IconId, JobIconLook? Look = null, uint Job = 0);

// Reskin > Icons: our job icons inside the game's windows. To add a window: a function here that lists its icons.
public sealed unsafe class JobIconWindows : IDisposable
{
    private readonly JobIcons icons;
    private readonly WindowJobIcons[] windows;

    // Which set the Character window uses, once it has been open. 0: not known yet.
    public uint CharacterSet { get; private set; }

    public JobIconWindows(Plugin plugin)
    {
        icons = plugin.JobIcons;
        windows =
        [
            new WindowJobIcons(plugin, "CharacterClass", FindCharacterRows),
            new WindowJobIcons(plugin, "SocialDetailA", (addon, rows) => FindSearchInfoRows(addon, rows, OwnInfo)),
            new WindowJobIcons(plugin, "SocialDetailB", (addon, rows) => FindSearchInfoRows(addon, rows, OthersInfo)),
            new WindowJobIcons(plugin, "SalvageItemSelector", (addon, rows) => FindListRows(addon, rows, 12, 16, 8, 5)),
            // Supply and provisioning missions: one class per line (recorded 2026-12-18: 62008 and on).
            new WindowJobIcons(plugin, "GrandCompanySupplyList", (addon, rows) => FindListRows(addon, rows, 23, 65, 1, 4)),
            // Recent party members: six values per line, 24x24 (recorded 2026-12-18 for all 50).
            new WindowJobIcons(plugin, "ContactList", (addon, rows) => FindListRows(addon, rows, 9, 4, 6, 2)),
            new WindowJobIcons(plugin, "BannerList", FindGearSets),
            // The pages of the social window, and linkshells: list, icon and level of a line.
            new WindowJobIcons(plugin, "FriendList", (addon, rows) => FindPeople(addon, rows, NumberArrayType.FriendList, 14, 13, 14)),
            new WindowJobIcons(plugin, "SocialList", (addon, rows) => FindPeople(addon, rows, NumberArrayType.SocialList, 14, 13, 14)),
            new WindowJobIcons(plugin, "PartyMemberList", (addon, rows) => FindPeople(addon, rows, NumberArrayType.PartyMemberList, 12, 14, 15)),
            new WindowJobIcons(plugin, "LinkShell", (addon, rows) => FindPeople(addon, rows, NumberArrayType.LinkShell, 22, 15, 16)),
            // The class tabs, and your own class. Icon numbers = the windows' own values (recorded 2026-12-17).
            new WindowJobIcons(plugin, "CollectablesShop", (addon, rows) => FindTabs(addon, rows, 3, 11, 3, 0)),
            new WindowJobIcons(plugin, "RecipeNote", (addon, rows) =>
            {
                FindTabs(addon, rows, 13, 8, 5, 1);
                FindOwn(addon, rows, 9, 9);
            }),
            new WindowJobIcons(plugin, "MonsterNote", (addon, rows) =>
            {
                FindTabs(addon, rows, 4, 9, 3, 16);
                FindOwn(addon, rows, 20, 51);
            }),
            // Always your own class, with a look of its own.
            new WindowJobIcons(plugin, "Character", (addon, rows) =>
            {
                FindOwnIcon(addon, rows, 67, 0);
                // #68: the gray square behind it.
                rows[^1] = rows[^1] with { Square = (nint)NodeLab.FindNode(&addon->UldManager, 68), Look = plugin.Configuration.ReskinIcons.Character, Job = Plugin.ObjectTable.LocalPlayer?.ClassJob.RowId ?? 0 };
            }),
            new WindowJobIcons(plugin, "ContentsFinder", (addon, rows) => FindOwn(addon, rows, 34, 14)),
            new WindowJobIcons(plugin, "RaidFinder", (addon, rows) => FindOwn(addon, rows, 34, 6)), // recorded 2026-12-18
            new WindowJobIcons(plugin, DutyReadySkin.Name, (addon, rows) => FindOwn(addon, rows, 57, 24)), // recorded 2026-12-18
            new WindowJobIcons(plugin, "ActionMenu", (addon, rows) => FindOwn(addon, rows, 5, 9)), // recorded 2026-12-18
            new WindowJobIcons(plugin, "PvpProfile", (addon, rows) => FindOwn(addon, rows, 5, 1)), // recorded 2026-12-18
            new WindowJobIcons(plugin, "ActionDetail", (addon, rows) => FindTooltipJobs(addon, rows, plugin.Configuration.ReskinIcons.Tooltip)),
            // The action tooltip, only for our own hotbar button (PitAction). Not part of the Reskin tab.
            new WindowJobIcons(plugin, "ActionDetail", FindOurTooltip, always: true),
        ];
    }

    public void Dispose()
    {
        foreach (var window in windows)
            window.Dispose();
    }

    // The class/job panel of the Character window: 34 rows, each a part of its own with the icon (28x28) and a dark square
    // behind it. The icon numbers are in the game's number list 65, from place 25 on: read in the window's own code (12E9EB0,
    // 2026-12-16), so a class whose job you do not have yet is right too.
    private void FindCharacterRows(AtkUnitBase* addon, List<JobIconRow> rows)
    {
        const int first = 25, count = 34, firstCrafter = 23, lastCrafter = 30;
        var stage = AtkStage.Instance();
        var numbers = stage == null ? null : stage->GetNumberArrayData((NumberArrayType)65);
        var known = numbers != null && numbers->IntArray != null && numbers->AtkArrayData.Size >= first + count;
        for (var row = 0; row < count; row++)
        {
            var part = ((AddonCharacterClass*)addon)->ClassComponents[row].Value;
            // The crafters' rows are another kind of part, with other numbers inside.
            var crafter = row is >= firstCrafter and <= lastCrafter;
            var icon = known ? (uint)Math.Max(0, numbers->IntArray[first + row]) : 0;
            rows.Add(new JobIconRow((nint)part, ImageOf(part, crafter ? 6u : 4u), ImageOf(part, crafter ? 7u : 5u), icon));
            if (icons.JobOf(icon).Set is var set and not 0)
                CharacterSet = set;
        }
    }

    // Search Info, your own (SocialDetailA) and other players' (SocialDetailB): 43 boxes with an icon (20x20), in groups. A group
    // has more boxes than it uses: the game takes the first visible ones. The icon numbers are in the window's own values,
    // from place 165 on. Read in both windows' code (1635E30, 1637DF0, 2026-12-16).
    private static readonly (uint First, uint Last, int Used)[]
        OwnInfo = [(31, 38, 6), (40, 47, 5), (49, 58, 10), (60, 67, 4), (69, 76, 7), (78, 85, 8), (87, 89, 3)],
        OthersInfo = [(39, 46, 6), (48, 55, 5), (57, 66, 10), (68, 75, 4), (77, 84, 7), (86, 93, 8), (95, 97, 3)];

    private static void FindSearchInfoRows(AtkUnitBase* addon, List<JobIconRow> rows, (uint First, uint Last, int Used)[] groups)
    {
        const int first = 165;
        foreach (var group in groups)
        {
            var used = 0;
            for (var id = group.First; id <= group.Last && used < group.Used; id++)
            {
                var node = NodeLab.FindNode(&addon->UldManager, id);
                if (node == null || (ushort)node->Type < 1000 || !node->IsVisible())
                    continue;
                used++;
                var place = first + rows.Count;
                var icon = 0u;
                if (addon->AtkValues != null && place < addon->AtkValuesCount && addon->AtkValues[place].Type is AtkValueType.Int or AtkValueType.UInt)
                    icon = (uint)Math.Max(0, addon->AtkValues[place].Int);
                var part = ((AtkComponentNode*)node)->Component;
                rows.Add(new JobIconRow((nint)part, ImageOf(part, 4), 0, icon));
            }
        }
    }

    // A list with one class icon (20x20) per line. The icon numbers are in the window's own values: the first at place "first", the
    // next "step" further. Desynthesis: list #12, icon #5, eight per item, from 16 (recorded 2026-12-17: the numbers fit the class names of all lines).
    private static void FindListRows(AtkUnitBase* addon, List<JobIconRow> rows, uint listId, int first, int step, uint image)
    {
        var list = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, listId));
        if (list == null)
            return;
        for (var i = 0; i < list->UldManager.NodeListCount; i++)
        {
            var node = list->UldManager.NodeList[i];
            var part = node == null ? null : NodeLab.ComponentOf(node);
            if (part == null || part->GetComponentType() != ComponentType.ListItemRenderer) // hidden ones too, so a row stays the same line
                continue;
            var item = ((AtkComponentListItemRenderer*)part)->ListItemIndex;
            var place = first + item * step;
            var icon = 0u;
            if (item >= 0 && addon->AtkValues != null && place < addon->AtkValuesCount && addon->AtkValues[place].Type is AtkValueType.Int or AtkValueType.UInt)
                icon = (uint)Math.Max(0, addon->AtkValues[place].Int);
            rows.Add(new JobIconRow((nint)part, ImageOf(part, image), 0, icon));
        }
    }

    // Lists of people: twelve numbers per line in a number list of the game, the second is the level and the third the class icon
    // (logged 2026-12-18 for the player search, all lines, and the first line of the party page). The other lists, and several
    // people in a party, are assumed to be the same: so only where that level is also the one in the line.
    private static void FindPeople(AtkUnitBase* addon, List<JobIconRow> rows, NumberArrayType type, uint listId, uint image, uint levelText)
    {
        const int perLine = 12, level = 1, icon = 2;
        var stage = AtkStage.Instance();
        var numbers = stage == null ? null : stage->GetNumberArrayData(type);
        var list = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, listId));
        if (list == null || numbers == null || numbers->IntArray == null)
            return;
        var last = -1;
        for (var i = 0; i < list->UldManager.NodeListCount; i++)
        {
            var node = list->UldManager.NodeList[i];
            var part = node == null ? null : NodeLab.ComponentOf(node);
            if (part == null || part->GetComponentType() != ComponentType.ListItemRenderer) // hidden ones too, so a row stays the same line
                continue;
            var item = ((AtkComponentListItemRenderer*)part)->ListItemIndex;
            var place = item * perLine;
            var text = NodeLab.FindNode(&part->UldManager, levelText);
            // Lines that are not used say 0 too, and come after the real ones.
            var known = item >= 0 && (item != 0 || last < 0) && place + icon < numbers->AtkArrayData.Size && text != null && text->Type == NodeType.Text
                && int.TryParse(((AtkTextNode*)text)->NodeText.ToString(), out var shown) && shown == numbers->IntArray[place + level];
            last = Math.Max(last, item);
            rows.Add(new JobIconRow((nint)part, ImageOf(part, image), 0, known ? (uint)Math.Max(0, numbers->IntArray[place + icon]) : 0));
        }
    }

    // Portraits: one gear set per line, seven values each: the icon at 22, the number of the set at 23 (recorded 2026-12-18 for 18 sets).
    // The list has headings too, so it goes by the number written in the line (#5).
    private static void FindGearSets(AtkUnitBase* addon, List<JobIconRow> rows)
    {
        const int first = 22, step = 7, most = 100;
        var list = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, 6));
        if (list == null)
            return;
        for (var i = 0; i < list->UldManager.NodeListCount; i++)
        {
            var node = list->UldManager.NodeList[i];
            var part = node == null ? null : NodeLab.ComponentOf(node);
            if (part == null || part->GetComponentType() != ComponentType.ListItemRenderer) // hidden ones too, so a row stays the same line
                continue;
            var text = NodeLab.FindNode(&part->UldManager, 5);
            var icon = 0u;
            if (text != null && text->Type == NodeType.Text && uint.TryParse(((AtkTextNode*)text)->NodeText.ToString(), out var number) && number > 0)
                for (var set = 0; set < most && icon == 0; set++)
                    if (ValueOf(addon, first + set * step + 1) == number)
                        icon = ValueOf(addon, first + set * step);
            rows.Add(new JobIconRow((nint)part, ImageOf(part, 4), 0, icon));
        }
    }

    // The icon part #4 of the tooltip, its picture is #20 (ActionDetail.uld).
    private static void FindOurTooltip(AtkUnitBase* addon, List<JobIconRow> rows)
    {
        var part = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, 4));
        var ours = part != null && addon->IsVisible && ((AtkComponentIcon*)part)->IconId == PitAction.IconId;
        rows.Add(ours ? new JobIconRow((nint)part, ImageOf(part, 20), 0, PitAction.IconId) : default);
    }

    // The jobs of an action (#23 to #25, 20x20). The icon numbers are in the game's number list of this tooltip, from place 4 on:
    // seen 2026-12-17 for the first (62139, Reaper), the other two are assumed to follow.
    private void FindTooltipJobs(AtkUnitBase* addon, List<JobIconRow> rows, JobIconLook look)
    {
        var stage = AtkStage.Instance();
        var numbers = stage == null ? null : stage->GetNumberArrayData(NumberArrayType.ActionDetail);
        for (var i = 0; i < 3; i++)
        {
            var icon = numbers != null && numbers->IntArray != null && numbers->AtkArrayData.Size > 4 + i ? (uint)Math.Max(0, numbers->IntArray[4 + i]) : 0;
            FindOwnIcon(addon, rows, 23 + (uint)i, icon);
            rows[^1] = rows[^1] with { Look = look, Job = icons.JobOf(icon).Job };
        }
    }

    // count tabs from node number first on, each with its icon; the first icon number is at place value.
    private static void FindTabs(AtkUnitBase* addon, List<JobIconRow> rows, uint first, int count, uint icon, int value)
    {
        for (var i = 0; i < count; i++)
        {
            var part = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, first + (uint)i));
            rows.Add(new JobIconRow((nint)part, ImageOf(part, icon), 0, ValueOf(addon, value + i)));
        }
    }

    // An icon that is in no part.
    private static void FindOwn(AtkUnitBase* addon, List<JobIconRow> rows, uint id, int value) => FindOwnIcon(addon, rows, id, ValueOf(addon, value));

    private static void FindOwnIcon(AtkUnitBase* addon, List<JobIconRow> rows, uint id, uint icon)
    {
        var node = NodeLab.FindNode(&addon->UldManager, id);
        rows.Add(new JobIconRow((nint)addon, node == null || node->Type != NodeType.Image ? 0 : (nint)node, 0, icon));
    }

    private static uint ValueOf(AtkUnitBase* addon, int place)
        => addon->AtkValues != null && place < addon->AtkValuesCount && addon->AtkValues[place].Type is AtkValueType.Int or AtkValueType.UInt
            ? (uint)Math.Max(0, addon->AtkValues[place].Int) : 0;

    private static nint ImageOf(AtkComponentBase* part, uint id)
    {
        var node = part == null ? null : NodeLab.FindNode(&part->UldManager, id);
        return node == null || node->Type != NodeType.Image ? 0 : (nint)node;
    }
}

// One window. What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of the icon and the square behind it, like
// HotbarReskin.
public sealed unsafe class WindowJobIcons : IDisposable
{
    public delegate void RowFinder(AtkUnitBase* addon, List<JobIconRow> rows);

    private sealed class Entry
    {
        public nint Component;
        public required OwnPiece Piece;
        public JobPicture? Shown;
    }

    private readonly Plugin plugin;
    private readonly string name;
    private readonly RowFinder find;
    private readonly List<JobIconRow> rows = []; // filled anew at every use
    private readonly Dictionary<int, Entry> entries = [];
    private readonly HashSet<int> replaced = [];
    private readonly HashSet<nint> hidden = [];
    private readonly bool always; // also while the Reskin module is off
    private bool logged;

    public WindowJobIcons(Plugin plugin, string name, RowFinder find, bool always = false)
    {
        this.always = always;
        this.plugin = plugin;
        this.name = name;
        this.find = find;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        replaced.Clear();
        try
        {
            HideGamePieces(Addon());
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
        RemoveAll();
    }

    private AtkUnitBase* Addon() => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;

    private void FindRows(AtkUnitBase* addon)
    {
        rows.Clear();
        find(addon, rows);
    }

    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        replaced.Clear();
        hidden.Clear();
        RemoveAll();
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("JobIconWindows.OnUpdate");
        replaced.Clear();
        var addon = Plugin.KamiReady && (always || plugin.Configuration.ReskinEnabled) ? Addon() : null;
        if (addon == null || !addon->IsReady)
        {
            RemoveAll();
            return;
        }
        try
        {
            FindRows(addon);
            for (var row = 0; row < rows.Count; row++)
            {
                if (UpdateRow(row, rows[row]))
                    replaced.Add(row);
                else
                    Remove(row);
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex);
            replaced.Clear();
            RemoveAll();
        }
    }

    // False: the game's own stays.
    private bool UpdateRow(int row, JobIconRow found)
    {
        var icon = (AtkImageNode*)found.Icon;
        (uint Job, JobIconLook Look)? replacing = found.Look == null ? plugin.JobIcons.Replacing(plugin.Configuration, found.IconId)
            : found.Look.Enabled && found.Job != 0 ? (found.Job, found.Look) : null;
        if (icon == null || replacing is not { } job
            || JobIcons.PixelsOf(&icon->AtkResNode, new Vector2(icon->AtkResNode.Width, icon->AtkResNode.Height)) is not { } place)
            return false;
        var wanted = job.Look.PictureOf(job.Job, place.Width, place.Height);
        if (entries.TryGetValue(row, out var entry) && (entry.Piece.Gone || entry.Component != found.Part))
        {
            Remove(row);
            entry = null;
        }
        if (entry == null)
        {
            if (plugin.JobIcons.Get(wanted) == null)
                return false; // still being drawn
            entries[row] = entry = new Entry { Component = found.Part, Piece = OwnPieces.NewPiece() };
            entry.Piece.IsVisible = false;
            entry.Piece.AttachNode(&icon->AtkResNode, NodePosition.AfterTarget);
        }
        if (!plugin.JobIcons.Put(entry.Piece, ref entry.Shown, wanted))
            return false;
        OwnPieces.Fit(entry.Piece, new Vector2(icon->AtkResNode.X, icon->AtkResNode.Y) + place.Corner, place.Size, place.Width, place.Height);
        HotbarReskin.CopyColors(&icon->AtkResNode, entry.Piece);
        entry.Piece.IsVisible = icon->AtkResNode.IsVisible();
        return true;
    }

    // After the game's update (which works out Alpha_2 again) and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("JobIconWindows.OnWindow");
        if (replaced.Count == 0 && hidden.Count == 0)
            return;
        try
        {
            HideGamePieces((AtkUnitBase*)args.Addon.Address);
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    private void HideGamePieces(AtkUnitBase* addon)
    {
        if (addon == null || !addon->IsReady)
        {
            hidden.Clear();
            return;
        }
        FindRows(addon);
        for (var row = 0; row < rows.Count; row++)
        {
            HideOrRestore((AtkImageNode*)rows[row].Icon, replaced.Contains(row));
            HideOrRestore((AtkImageNode*)rows[row].Square, replaced.Contains(row));
        }
    }

    private void HideOrRestore(AtkImageNode* image, bool hide)
    {
        if (image == null)
            return;
        var node = &image->AtkResNode;
        if (hide)
        {
            hidden.Add((nint)node);
            node->Alpha_2 = 0;
        }
        else if (hidden.Remove((nint)node) && node->Alpha_2 == 0)
        {
            var around = node->ParentNode == null ? 255 : node->ParentNode->Alpha_2;
            node->Alpha_2 = (byte)(node->Color.A * around / 255);
        }
    }

    private void RemoveAll()
    {
        foreach (var row in new List<int>(entries.Keys))
            Remove(row);
    }

    private void Remove(int row)
    {
        if (!entries.Remove(row, out var entry))
            return;
        try
        {
            if (!entry.Piece.Gone)
                entry.Piece.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    private void LogOnce(Exception ex)
    {
        if (!logged)
            Plugin.Log.Error(ex, $"Job icons in the window {name} failed.");
        logged = true;
    }
}
