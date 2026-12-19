using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using AddonText = Lumina.Excel.Sheets.Addon;
using DutySettings = FFXIVClientStructs.FFXIV.Client.Game.UI.ContentsFinder;

namespace NYarPit;

// Our own row with the Duty Finder's settings, inside the window, between your job and the tabs: a click changes one. The window
// gets that much taller, everything below goes down. Both tabs: ContentsFinder and RaidFinder, the same layout (recorded 2026-12-18
// and 19). The details page beside it follows by itself (DutyDetailFit). The game's golden bar above the window goes away, its cog
// moves into the title, left of the cross (owner, 2026-12-19). Another plugin that uses that bar (SimpleTweaks) keeps it as it is.
//
// What it writes to the game (the owner's OK, 2026-12-19):
// - X, Y and Height of the pieces found by Find. What the game gave is remembered; a value that is not the one we wrote is a new one
//   of the game. Put back when off and in Dispose.
// - The settings themselves, only on a click, with the game's own function: the one its settings window uses for Confirm.
public sealed unsafe class DutyFinderBar : IDisposable
{
    private static readonly string[] Names = ["ContentsFinder", "RaidFinder"];

    private const uint Job = 30, Bar = 4, Cog = 5, Signs = 6, Language = 15, Gold = 21; // the last four are in the bar
    private const uint MostNodeId = 100_000; // higher ones are other plugins' pieces, and ours

    // The job ends at 124, the tabs begin at 128.
    private const float Below = 124f;
    private const int Room = 34;
    private const float Left = 14f, Right = 468f, RowTop = 130f, Side = 26f, Gap = 4f;

    // The bar is at 2,2, the cross' middle at 463,54: the cog (28 x 28) has its own 24 to the left. Away: far above the screen. Their
    // place and not Alpha_2: what ButtonSkin puts beside them goes along, and nothing unseen is left under the mouse.
    private const float CogX = 423f, CogY = 38f, Away = -5000f;

    // In the order of the list the game's function takes. Loot: 0 normal, 1 greed only, 2 lootmaster. The others: 0 or 1.
    private enum Setting { Japanese, English, German, French, Loot, InProgress, Unrestricted, LevelSync, MinimumLevel, SilenceEcho, Explorer, LimitedLeveling }
    private const int Count = 12;

    // Icon: the game's sign. Text: its row in the game's sheet Addon (the log names them all once).
    private static readonly (Setting Setting, uint Icon, string Letter, uint Text)[] Buttons =
    [
        (Setting.InProgress, 60644, "", 2519), (Setting.Unrestricted, 60641, "", 10008), (Setting.LevelSync, 60649, "", 12696),
        (Setting.MinimumLevel, 60642, "", 10010), (Setting.SilenceEcho, 60647, "", 12691), (Setting.Explorer, 60648, "", 13038),
        (Setting.LimitedLeveling, 60640, "", 13030), (Setting.Loot, 60645, "", 10022),
        (Setting.Japanese, 0, "J", 10), (Setting.English, 0, "E", 11), (Setting.German, 0, "D", 12), (Setting.French, 0, "F", 13),
    ];
    private const int Languages = 4; // the last ones, on the right
    private const uint LootmasterIcon = 60646;
    private const float LootLeft = 288f; // the settings end at 250, the languages begin at 352

    private struct Saved
    {
        public float X, Y, WroteX, WroteY;
        public ushort Height, WroteHeight;
    }

    private sealed class Zone
    {
        public CollisionNode Node = null!;
        public string Tooltip = "";
    }

    private sealed class State(OwnTexts texts)
    {
        public nint Window;
        public readonly Dictionary<nint, Saved> Pieces = [];
        public readonly SkinBoxes Boxes = new(texts);
        public readonly Zone?[] Zones = new Zone?[Buttons.Length];
        public Zone? Loot; // the button of LootWindow
        public bool LootClicked;
        public Setting? Clicked; // done in our next update
        public bool Moved;
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly Dictionary<string, State> states = [];
    private readonly HashSet<string> logged = [];
    private readonly List<nint> found = [];
    private readonly delegate* unmanaged<byte*, UIModule*, void> change;

    public DutyFinderBar(Plugin plugin)
    {
        this.plugin = plugin;
        try
        {
            // Not in ClientStructs. Read in the game's own code (2026-12-19): it takes a list of 27 bytes, the 12 new settings, the 12 old
            // ones (for the lines in the chat) and whether anything changed (the 80 79 1A 00 in this pattern looks at that one).
            change = (delegate* unmanaged<byte*, UIModule*, void>)Plugin.SigScanner.ScanText(
                "4C 8B DC 55 57 41 56 49 8D 6B A1 48 81 EC D0 00 00 00 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 45 27 80 79 1A 00 4C 8B F2 48 8B F9");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "DutyFinderBar: the game's function was not found, no settings inside the Duty Finder.");
        }
        // To see after a patch whether the numbers still mean the same.
        Plugin.Log.Information("DutyFinderBar: " + string.Join(", ", Array.ConvertAll(Buttons, b => $"{b.Setting} = \"{NameOf(b.Text)}\""
            + (b.Icon == 0 || Plugin.DataManager.FileExists($"ui/icon/{b.Icon / 1000 * 1000:D6}/{b.Icon:D6}_hr1.tex") ? "" : " NO ICON")))
            + $"; loot also \"{NameOf(10023)}\", \"{NameOf(10024)}\"");
        foreach (var name in Names)
        {
            states[name] = new State(texts);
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
        foreach (var (name, state) in states)
            PutBack(Addon(name), state);
        texts.Dispose();
    }

    private static AtkUnitBase* Addon(string name) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;

    private bool IsOn(string name)
    {
        var look = plugin.Configuration.ReskinWindows;
        return change != null && Plugin.KamiReady && plugin.Configuration.ReskinEnabled && look is { Enabled: true, Frame: true, DutyBarInside: true } && !look.Skip.Contains(name);
    }

    // ---------- Room for the row ----------

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("DutyFinderBar.OnWindow");
        if (!states.TryGetValue(args.AddonName, out var state))
            return;
        var addon = (AtkUnitBase*)args.Addon.Address;
        try
        {
            if (!IsOn(args.AddonName) || !Move(addon, state))
                PutLayoutBack(addon, state); // our row goes in OnUpdate: not while the window is being drawn
        }
        catch (Exception ex)
        {
            LogOnce(ex, "DutyFinderBar: failed, the game's layout stays.");
            PutLayoutBack(addon, state);
        }
    }

    // The game is about to take the window apart: the next one is made from its layout file again.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (!states.TryGetValue(args.AddonName, out var state))
            return;
        RemoveRow(state);
        Forget(state);
    }

    private static void Forget(State state)
    {
        state.Pieces.Clear();
        state.Window = 0;
        state.Moved = false;
        state.Clicked = null;
    }

    // False: pieces we do not know.
    private bool Move(AtkUnitBase* addon, State state)
    {
        if (addon == null || !addon->IsReady)
            return false;
        if (state.Window != (nint)addon)
        {
            Forget(state);
            state.Window = (nint)addon;
        }
        Find(addon);
        foreach (var piece in found)
        {
            var node = (AtkResNode*)piece;
            var ours = state.Pieces.TryGetValue(piece, out var saved);
            if (!ours || node->X != saved.WroteX)
                saved.X = saved.WroteX = node->X;
            if (!ours || node->Y != saved.WroteY)
                saved.Y = saved.WroteY = node->Y;
            if (!ours || node->Height != saved.WroteHeight)
                saved.Height = saved.WroteHeight = node->Height;
            state.Pieces[piece] = saved;
        }

        var root = addon->RootNode;
        var part = (AtkResNode*)addon->WindowNode;
        var job = NodeLab.FindNode(&addon->UldManager, Job);
        if (root == null || part == null || job == null || job->ParentNode != root
            || state.Pieces[(nint)job] is not { Y: 72f, Height: 52 } || !state.Pieces.TryGetValue((nint)part, out var window) || window is not { Y: 34f, Height: 636 })
        {
            if (logged.Add("pieces " + addon->NameString))
                Plugin.Log.Information($"DutyFinderBar: other pieces than we know in {addon->NameString}, the game's layout stays: {SkinBoxes.PiecesOf(&addon->UldManager)}");
            return false;
        }

        // SimpleTweaks hides the game's signs and puts its own there: then the bar stays as it is.
        var bar = NodeLab.FindNode(&addon->UldManager, Bar);
        var signs = NodeLab.FindNode(&addon->UldManager, Signs);
        var hideBar = bar != null && bar->ParentNode == root && state.Pieces[(nint)bar] is { X: 2f, Y: 2f } && signs != null && signs->IsVisible();
        if (logged.Add($"bar {addon->NameString} {hideBar}"))
            Plugin.Log.Information($"DutyFinderBar: the bar above {addon->NameString} {(hideBar ? "is hidden, its cog in the title" : "stays (used by another plugin, or not as we know it)")}.");

        foreach (var piece in found)
        {
            var node = (AtkResNode*)piece;
            var saved = state.Pieces[piece];
            var (x, down, taller) = (saved.X, 0f, 0);
            if (bar != null && node->ParentNode == bar)
            {
                if (hideBar && node->NodeId == Cog)
                    (x, down) = (CogX, CogY - saved.Y);
                else if (hideBar)
                    down = Away;
            }
            else if (hideBar && node->Type == NodeType.Collision && node->ParentNode == root && saved is { Y: 0f, Height: 40 })
                (down, taller) = (34f, -34); // what catches the mouse around the bar: only the part that is over the window
            else if (node == root || node == part || node->ParentNode != root) // the last: in the window part
                taller = Room;
            else if (saved.Y >= Below)
                down = Room;
            (saved.WroteX, saved.WroteY, saved.WroteHeight) = (x, saved.Y + down, (ushort)(saved.Height + taller));
            state.Pieces[piece] = saved; // first, so it is put back if something goes wrong
            Write(node, saved.WroteX, saved.WroteY, saved.WroteHeight);
        }
        state.Moved = true;
        return true;
    }

    // The root, what is directly in it, what is in the bar, and the four large pieces of the window part.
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
        foreach (var id in (ReadOnlySpan<uint>)[Cog, Signs, Language, Gold])
        {
            var node = NodeLab.FindNode(&addon->UldManager, id);
            if (node != null && node->ParentNode != null && node->ParentNode->NodeId == Bar && node->ParentNode->ParentNode == root)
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

    private static void Write(AtkResNode* node, float x, float y, ushort height)
    {
        if (node->X != x || node->Y != y)
            node->SetPositionFloat(x, y);
        if (node->Height != height)
            node->SetHeight(height);
    }

    // Only what is still there, and still as we wrote it: anything else is the game's.
    private void PutBack(AtkUnitBase* addon, State state)
    {
        RemoveRow(state);
        PutLayoutBack(addon, state);
    }

    private void PutLayoutBack(AtkUnitBase* addon, State state)
    {
        try
        {
            if (addon == null || state.Window != (nint)addon)
                return;
            Find(addon);
            foreach (var piece in found)
            {
                if (!state.Pieces.TryGetValue(piece, out var saved))
                    continue;
                var node = (AtkResNode*)piece;
                Write(node, node->X == saved.WroteX ? saved.X : node->X, node->Y == saved.WroteY ? saved.Y : node->Y, node->Height == saved.WroteHeight ? saved.Height : node->Height);
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "DutyFinderBar: putting the game's layout back failed.");
        }
        finally
        {
            Forget(state);
        }
    }

    // ---------- The row ----------

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("DutyFinderBar.OnUpdate");
        texts.NewFrame(4);
        foreach (var (name, state) in states)
        {
            if (!state.Moved)
            {
                RemoveRow(state);
                continue;
            }
            var addon = Addon(name);
            if (addon == null || (nint)addon != state.Window || !addon->IsReady || !addon->IsVisible)
                continue; // closed: ours are in the window itself and hide with it
            try
            {
                if (!IsOn(name) || CopiedLines.Unsafe(addon))
                {
                    PutBack(addon, state);
                    continue;
                }
                if (state.Clicked is { } clicked)
                {
                    state.Clicked = null;
                    Click(clicked);
                }
                if (state.LootClicked)
                {
                    state.LootClicked = false;
                    plugin.LootWindow.Toggle();
                }
                Draw(addon, state, plugin.Configuration.ReskinWindows.Inside);
            }
            catch (Exception ex)
            {
                LogOnce(ex, "DutyFinderBar: the row failed.");
                PutBack(addon, state);
            }
        }
    }

    private void Draw(AtkUnitBase* addon, State state, WindowButtonLook look)
    {
        var job = NodeLab.FindNode(&addon->UldManager, Job);
        if (job == null || PixelSpace.Of(addon->RootNode) is not { } at || Read() is not { } values)
            return;
        var queued = Plugin.Condition[ConditionFlag.InDutyQueue];
        var side = Math.Max(8, (int)MathF.Round(Side * at.Scale.Y));
        var border = Math.Clamp(look.Border, 0, 6);
        var top = at.Y(RowTop);
        var boxes = state.Boxes;
        boxes.Begin(job, false);
        for (var i = 0; i < Buttons.Length; i++)
        {
            var (setting, icon, letter, text) = Buttons[i];
            var fromRight = Buttons.Length - i;
            var left = fromRight <= Languages ? Right - fromRight * Side - (fromRight - 1) * Gap : Left + i * (Side + Gap);
            var value = values[(int)setting];
            if (setting == Setting.Loot)
            {
                icon = value == 2 ? LootmasterIcon : icon;
                text += value; // 10022, 10023, 10024
            }

            var zone = ZoneOf(state, i, job);
            if (zone.Node.Position != new Vector2(left, RowTop))
                zone.Node.Position = new Vector2(left, RowTop);
            var over = SkinBoxes.IsOver((AtkResNode*)zone.Node.Node);
            var words = NameOf(text);
            if (zone.Tooltip != words)
            {
                zone.Tooltip = words;
                zone.Node.TextTooltip = new Lumina.Text.SeStringBuilder().Append(words).ToReadOnlySeString();
                if (over)
                    zone.Node.ShowTextTooltip();
            }

            // On: in full color, with a line below it. Off: dark. Not now: darker still.
            var free = !queued && MayChange(setting, values);
            var on = value != 0;
            var tint = new PixelTint(Vector3.One * (on ? free ? 1f : 0.7f : free ? over ? 0.7f : 0.45f : 0.25f), 1f);
            var back = over && free ? look.LineColor : look.Color;
            var x = at.X(left);
            var box = new PixelBox(x, top, x + side, top + side);
            boxes.Box(at, "back " + i, box, border, back, look.BorderColor);
            var inside = new PixelBox(box.Left + border, box.Top + border, box.Right - border, box.Bottom - border);
            if (letter != "")
                boxes.Label(at, "letter " + i, letter, inside, 14, look.Font, look.Bold, look.SignColor, tint, 0f, AlignmentType.Center);
            else if (IconOf(icon, inside.W, inside.H) is { } pixels)
                boxes.Picture(at, "icon " + i, inside, (icon, inside.W, inside.H), () => pixels, tint);
            if (on)
                boxes.Picture(at, "on " + i, inside with { Top = inside.Bottom - Math.Max(1, side / 13) }, (inside.W, side, look.CheckColor),
                    () => HotbarReskin.DrawSlot(inside.W, Math.Max(1, side / 13), 0, look.CheckColor, look.CheckColor), PixelTint.None);
        }
        DrawLoot(state, at, job, look, top, side, border);
        boxes.End();
        if (logged.Add("row " + addon->NameString))
            Plugin.Log.Information($"DutyFinderBar: row in {addon->NameString}, settings {string.Join(" ", values)}.");
    }

    // Between the settings and the languages: opens and closes the window with the duty's loot.
    private void DrawLoot(State state, PixelSpace at, AtkResNode* place, WindowButtonLook look, int top, int side, int border)
    {
        if (!plugin.LootWindow.IsOn)
        {
            RemoveLoot(state);
            return;
        }
        if (state.Loot is not { } zone)
        {
            zone = state.Loot = new Zone { Node = new CollisionNode { Size = new Vector2(Side), Position = new Vector2(LootLeft, RowTop), IsVisible = true, ShowClickableCursor = true } };
            zone.Node.TextTooltip = new Lumina.Text.SeStringBuilder().Append("Duty Loot").ToReadOnlySeString();
            zone.Node.AddEvent(AtkEventType.MouseClick, (_, _, _, _, data) => state.LootClicked |= data != null && data->MouseData.ButtonId == 0);
            zone.Node.AttachNode(place, NodePosition.AfterTarget);
        }
        var x = at.X(LootLeft);
        var sign = Math.Max(4, (int)MathF.Round((side - 2 * border) * 0.8f));
        var (sx, sy) = (x + (side - sign) / 2, top + (side - sign) / 2);
        var color = plugin.LootWindow.IsOpen ? look.CheckColor : look.SignColor;
        var over = SkinBoxes.IsOver((AtkResNode*)zone.Node.Node);
        state.Boxes.Box(at, "back loot", new PixelBox(x, top, x + side, top + side), border, over ? look.LineColor : look.Color, look.BorderColor);
        state.Boxes.Picture(at, "loot", new PixelBox(sx, sy, sx + sign, sy + sign), (sign, color), () => MenuSigns.Draw(MenuSigns.Coffer, sign, color), PixelTint.None);
    }

    private static void RemoveLoot(State state)
    {
        state.LootClicked = false;
        if (state.Loot is not { } old)
            return;
        state.Loot = null;
        if (SkinBoxes.IsOver((AtkResNode*)old.Node.Node))
            old.Node.HideTextTooltip();
        old.Node.Dispose();
    }

    private static Zone ZoneOf(State state, int index, AtkResNode* place)
    {
        if (state.Zones[index] is { } known)
            return known;
        var setting = Buttons[index].Setting;
        var zone = state.Zones[index] = new Zone { Node = new CollisionNode { Size = new Vector2(Side), IsVisible = true, ShowClickableCursor = true } };
        // The tooltip and the zone have to be there before the window gets our node.
        zone.Node.TextTooltip = new Lumina.Text.SeStringBuilder().Append(" ").ToReadOnlySeString();
        zone.Node.AddEvent(AtkEventType.MouseClick, (_, _, _, _, data) =>
        {
            if (data != null && data->MouseData.ButtonId == 0)
                state.Clicked = setting;
        });
        zone.Node.AttachNode(place, NodePosition.AfterTarget);
        return zone;
    }

    private void RemoveRow(State state)
    {
        try
        {
            for (var i = 0; i < state.Zones.Length; i++)
            {
                if (state.Zones[i] is not { } old)
                    continue;
                state.Zones[i] = null;
                if (SkinBoxes.IsOver((AtkResNode*)old.Node.Node))
                    old.Node.HideTextTooltip();
                old.Node.Dispose();
            }
            RemoveLoot(state);
            state.Boxes.PutBack(null); // hides no game pieces
        }
        catch (Exception ex)
        {
            LogOnce(ex, "DutyFinderBar: removing the row failed.");
        }
    }

    private static string NameOf(uint text) => Plugin.DataManager.GetExcelSheet<AddonText>().GetRowOrDefault(text)?.Text.ExtractText() ?? "";

    // Null: still being read, or not there.
    private byte[]? IconOf(uint icon, int w, int h)
    {
        try
        {
            return PictureTabs.DrawWhole($"ui/icon/{icon / 1000 * 1000:D6}/{icon:D6}_hr1.tex", w, h);
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"DutyFinderBar: the icon {icon} could not be read.");
            return null;
        }
    }

    // ---------- The settings ----------

    // In the order of Setting. Null: something is not as we know it, then nothing is shown and nothing can be changed.
    private byte[]? Read()
    {
        var duty = DutySettings.Instance();
        var options = Plugin.GameConfig.UiConfig;
        if (duty == null || !options.TryGet("ContentsFinderUseLangTypeJA", out uint japanese) || !options.TryGet("ContentsFinderUseLangTypeEN", out uint english)
            || !options.TryGet("ContentsFinderUseLangTypeDE", out uint german) || !options.TryGet("ContentsFinderUseLangTypeFR", out uint french)
            || !options.TryGet("ContentsFinderSupplyEnable", out uint inProgress))
            return Unknown("missing");
        uint[] read =
        [
            japanese, english, german, french, (uint)duty->LootRules, inProgress, *(byte*)&duty->IsUnrestrictedParty, *(byte*)&duty->IsLevelSync,
            *(byte*)&duty->IsMinimalIL, *(byte*)&duty->IsSilenceEcho, *(byte*)&duty->IsExplorerMode, *(byte*)&duty->IsLimitedLevelingRoulette,
        ];
        for (var i = 0; i < Count; i++)
            if (read[i] > (i == (int)Setting.Loot ? 2u : 1u))
                return Unknown(string.Join(" ", read));
        return Array.ConvertAll(read, v => (byte)v);
    }

    private byte[]? Unknown(string what)
    {
        if (logged.Add("values"))
            Plugin.Log.Error($"DutyFinderBar: settings we do not know ({what}), the row stays empty.");
        return null;
    }

    // Level sync only counts with an unrestricted party. The last language cannot go: the game needs one.
    private static bool MayChange(Setting setting, byte[] values) => setting switch
    {
        Setting.LevelSync => values[(int)Setting.Unrestricted] != 0 || values[(int)Setting.LevelSync] != 0,
        <= Setting.French => values[(int)setting] == 0 || values[0] + values[1] + values[2] + values[3] > 1,
        _ => true,
    };

    private void Click(Setting setting)
    {
        if (Plugin.Condition[ConditionFlag.InDutyQueue])
        {
            Plugin.ChatGui.PrintError("These settings cannot be changed while you are registered for a duty.", "N'yar'pit");
            return;
        }
        var ui = UIModule.Instance();
        if (change == null || ui == null || Read() is not { } values || !MayChange(setting, values))
            return;
        var list = stackalloc byte[64]; // all zero; the game looks at the first 27
        for (var i = 0; i < Count; i++)
            list[i] = list[Count + i] = values[i];
        list[(int)setting] = (byte)((values[(int)setting] + 1) % (setting == Setting.Loot ? 3 : 2));
        list[26] = 1;
        change(list, ui);
    }

    private void LogOnce(Exception ex, string what)
    {
        if (logged.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
