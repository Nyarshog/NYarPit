using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using LuminaClassJob = Lumina.Excel.Sheets.ClassJob;

namespace NYarPit;

// Reskin > Icons > "Text": job icons that are part of a text, as in the job menu of shops ("[icon][icon]Paladin / Gladiator",
// seen with the window recorder, 2026-12-17). Each is five bytes in the text: 02 12 02, the icon's number + 1, 03.
//
// What it writes: the text of those lines, with the game's own empty icon (which it uses itself to line up jobs without a
// class) instead of the job icons. Ours are pieces on top. The game writes its text again whenever a line gets another job;
// the original goes back when this is switched off and in Dispose.
public sealed unsafe class TextJobIcons : IDisposable
{
    // The windows and the node number of their drop down menu.
    private static readonly (string Window, uint Menu)[] Menus = [("ShopExchangeCurrency", 3), ("ShopExchangeItem", 3)];

    private const byte Empty = 69;
    public const int IconBytes = 5;
    private const int MostIcons = 2;
    private const string GameIcons = "common/font/fonticon_xinput.tex", GamePlaces = "common/font/gfdata.gfd";

    private sealed class Line
    {
        public nint Part;                                 // the component the text is in
        public readonly OwnPiece?[] Pieces = new OwnPiece?[MostIcons];
        public readonly JobPicture?[] Shown = new JobPicture?[MostIcons];
        public byte[] Original = [], Ours = [];           // the text as the game wrote it, and as we did
        public readonly uint[] Jobs = new uint[MostIcons];
        public float Step;                                // width of one icon in this text
    }

    private readonly Plugin plugin;
    private readonly Dictionary<byte, uint> jobOf = [];   // number of the text icon -> job
    private readonly Dictionary<uint, byte> iconOf = [];
    private readonly Dictionary<string, Dictionary<nint, Line>> windows = [];
    private readonly List<(nint Text, nint Part)> found = []; // filled anew at every use
    private byte[]? places;
    private bool logged;

    public TextJobIcons(Plugin plugin)
    {
        this.plugin = plugin;
        // By name, so no numbers from memory: "dark knight" -> DarkKnight.
        foreach (var row in Plugin.DataManager.GetExcelSheet<LuminaClassJob>(ClientLanguage.English))
            if (Enum.TryParse<BitmapFontIcon>(row.Name.ExtractText().Replace(" ", ""), true, out var icon) && (uint)icon is > 0 and < 0xCF)
            {
                jobOf[(byte)icon] = row.RowId;
                iconOf[row.RowId] = (byte)icon;
            }
        foreach (var (window, _) in Menus)
        {
            windows[window] = [];
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, window, OnPreDraw);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, window, OnClosing);
        }
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        foreach (var (window, menu) in Menus)
            GiveBack(window, menu);
    }

    private JobIconLook? Look => plugin.Configuration is { ReskinIcons.Enabled: true } settings && settings.ReskinIcons.Text.Enabled ? settings.ReskinIcons.Text : null;

    private static AtkUnitBase* Window(string name)
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
        return addon != null && addon->IsReady ? addon : null;
    }

    // The pieces are made here, a moment before the window updates; what they show is decided right before drawing.
    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("TextJobIcons.OnUpdate");
        foreach (var (window, menu) in Menus)
        {
            var lines = windows[window];
            try
            {
                var addon = Window(window);
                if (addon == null)
                {
                    lines.Clear(); // its pieces went in OnClosing
                    continue;
                }
                if (!Plugin.KamiReady || Look == null || CopiedLines.Unsafe(addon))
                {
                    if (lines.Count > 0)
                        GiveBack(window, menu);
                    continue;
                }
                Find(addon, menu);
                foreach (var (text, part) in found)
                {
                    if (lines.TryGetValue(text, out var line) && (line.Part != part || Array.Exists(line.Pieces, p => p is { Gone: true })))
                    {
                        RemovePieces(line);
                        lines.Remove(text);
                        line = null;
                    }
                    if (line != null || !HasJob(((AtkTextNode*)text)->NodeText.AsSpan()))
                        continue;
                    lines[text] = line = new Line { Part = part };
                    for (var i = 0; i < MostIcons; i++)
                    {
                        var piece = line.Pieces[i] = OwnPieces.NewPiece(); // first, so it is cleaned up if attaching fails
                        piece.IsVisible = false;
                        piece.AttachNode((AtkResNode*)text, NodePosition.AfterTarget);
                    }
                }
            }
            catch (Exception ex)
            {
                LogOnce(ex);
            }
        }
    }

    // After the game's update, so a line that scrolls into view never shows the game's icons first.
    private void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("TextJobIcons.OnPreDraw");
        try
        {
            if (!windows.TryGetValue(args.AddonName, out var lines) || lines.Count == 0 || Look is not { } look)
                return;
            foreach (var (window, menu) in Menus)
                if (window == args.AddonName)
                    Find((AtkUnitBase*)args.Addon.Address, menu);
            foreach (var (text, part) in found)
                if (lines.TryGetValue(text, out var line) && line.Part == part && !Array.Exists(line.Pieces, p => p is null or { Gone: true }))
                    Show((AtkTextNode*)text, line, look);
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
    }

    private void Show(AtkTextNode* text, Line line, JobIconLook look)
    {
        var now = text->NodeText.AsSpan();
        if (line.Ours.Length == 0 || !now.SequenceEqual(line.Ours))
        {
            // The game wrote a new text.
            line.Ours = [];
            Array.Clear(line.Jobs);
            if (HasJob(now))
            {
                line.Original = now.ToArray();
                for (var i = 0; i < MostIcons; i++)
                    line.Jobs[i] = JobAt(now, i);
                line.Step = StepOf(text);
            }
        }

        var node = &text->AtkResNode;
        var ready = line.Jobs[0] != 0 || line.Jobs[1] != 0;
        for (var i = 0; i < MostIcons && ready; i++)
        {
            if (line.Jobs[i] == 0)
                continue;
            var side = new Vector2(line.Step - 1f);
            var corner = new Vector2(i * line.Step + 0.5f, (node->Height - side.Y) / 2f);
            var scale = new Vector2(node->Transform.M11, node->Transform.M22);
            if (!(scale.X > 0.1f && scale.X < 20f && scale.Y > 0.1f && scale.Y < 20f))
            {
                ready = false;
                break;
            }
            var (position, size, w, h) = BagSkin.Pixels(new Vector2(node->ScreenX, node->ScreenY), scale, corner, side);
            var piece = line.Pieces[i]!;
            ready = plugin.JobIcons.Put(piece, ref line.Shown[i], look.PictureOf(line.Jobs[i], w, h));
            OwnPieces.Fit(piece, new Vector2(node->X, node->Y) + position, size, w, h);
        }

        // Until ours are drawn the game's icons stay.
        if (ready && line.Ours.Length == 0)
        {
            var ours = (byte[])line.Original.Clone();
            for (var i = 0; i < MostIcons; i++)
                if (line.Jobs[i] != 0)
                    ours[i * IconBytes + 3] = Empty + 1;
            text->SetText(ours);
            line.Ours = ours;
        }
        for (var i = 0; i < MostIcons; i++)
            line.Pieces[i]!.IsVisible = ready && line.Jobs[i] != 0 && node->IsVisible();
    }

    // ---------- Reading the text ----------

    // The job of the icon at the start of the text (place 0 or 1), 0: none.
    private uint JobAt(ReadOnlySpan<byte> text, int place)
    {
        for (var i = 0; i <= place; i++)
        {
            var at = i * IconBytes;
            if (text.Length < at + IconBytes || text[at] != 2 || text[at + 1] != 0x12 || text[at + 2] != 2 || text[at + 4] != 3)
                return 0;
        }
        return jobOf.GetValueOrDefault((byte)(text[place * IconBytes + 3] - 1));
    }

    private bool HasJob(ReadOnlySpan<byte> text) => JobAt(text, 0) != 0 || JobAt(text, 1) != 0;

    public static ReadOnlySpan<byte> EmptyIcon => [2, 0x12, 2, Empty + 1, 3];

    // The text starts with the game's empty icon: one of ours may be there.
    public static bool IsEmptyIcon(ReadOnlySpan<byte> text)
        => text.Length >= IconBytes && text[0] == 2 && text[1] == 0x12 && text[2] == 2 && text[3] == Empty + 1 && text[4] == 3;

    // How much room the game gives an icon in this text: two empty ones minus one.
    public static float StepOf(AtkTextNode* text)
    {
        const byte e = Empty + 1;
        ReadOnlySpan<byte> two = [2, 0x12, 2, e, 3, 2, 0x12, 2, e, 3, 0], one = [2, 0x12, 2, e, 3, 0];
        var step = Width(text, two) - Width(text, one);
        return step is >= 8 and <= 60 ? step : 20f; // 20 = the icon's own size in the game's file

        static float Width(AtkTextNode* text, ReadOnlySpan<byte> words)
        {
            ushort w = 0, h = 0;
            fixed (byte* start = words)
                text->GetTextDrawSize(&w, &h, start, 0, -1, false);
            return w;
        }
    }

    // ---------- The menu ----------

    // All texts of the menu: the closed one, and its lines. Only looks; pieces are added afterwards (a piece added during a
    // walk through a node list goes into that same list).
    private void Find(AtkUnitBase* addon, uint menu)
    {
        found.Clear();
        var drop = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, menu));
        if (drop == null)
            return;
        Add(NodeLab.ComponentOf(NodeLab.FindNode(&drop->UldManager, 2)), 3);
        var list = NodeLab.ComponentOf(NodeLab.FindNode(&drop->UldManager, 3));
        if (list == null)
            return;
        for (var i = 0; i < list->UldManager.NodeListCount; i++)
        {
            var node = list->UldManager.NodeList[i];
            if (node != null && (node->NodeId == 3 || node->NodeId > 1000))
                Add(NodeLab.ComponentOf(node), 2);
        }

        void Add(AtkComponentBase* part, uint id)
        {
            var text = part == null ? null : NodeLab.FindNode(&part->UldManager, id);
            if (text != null && text->Type == NodeType.Text)
                found.Add(((nint)text, (nint)part));
        }
    }

    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (!windows.TryGetValue(args.AddonName, out var lines))
            return;
        foreach (var line in lines.Values)
            RemovePieces(line);
        lines.Clear();
    }

    private void GiveBack(string window, uint menu)
    {
        var lines = windows[window];
        try
        {
            var addon = Window(window);
            if (addon != null && lines.Count > 0)
            {
                Find(addon, menu);
                foreach (var (text, part) in found)
                    if (lines.TryGetValue(text, out var line) && line.Part == part && line.Ours.Length > 0 && ((AtkTextNode*)text)->NodeText.AsSpan().SequenceEqual(line.Ours))
                        ((AtkTextNode*)text)->SetText(line.Original);
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex);
        }
        foreach (var line in lines.Values)
            RemovePieces(line);
        lines.Clear();
    }

    private void RemovePieces(Line line)
    {
        foreach (var piece in line.Pieces)
        {
            try
            {
                if (piece is { Gone: false })
                    piece.Dispose();
            }
            catch (Exception ex)
            {
                LogOnce(ex);
            }
        }
    }

    // ---------- For the settings ----------

    // The game's own text icon of a job: where it is in GameIcons (the large version), as parts of the whole picture.
    public (string File, Vector2 From, Vector2 To)? GameIconOf(uint job)
    {
        if (!iconOf.TryGetValue(job, out var icon))
            return null;
        places ??= Plugin.DataManager.GetFile(GamePlaces)?.Data ?? [];
        for (var at = 16; at + 16 <= places.Length; at += 16)
        {
            if (BitConverter.ToUInt16(places, at) != icon)
                continue;
            var corner = new Vector2(BitConverter.ToUInt16(places, at + 2), BitConverter.ToUInt16(places, at + 4));
            var size = new Vector2(BitConverter.ToUInt16(places, at + 6), BitConverter.ToUInt16(places, at + 8));
            var whole = new Vector2(512f, 1024f);
            var from = corner * 2f + new Vector2(0f, 341f);
            return (GameIcons, from / whole, (from + size * 2f) / whole);
        }
        return null;
    }

    private void LogOnce(Exception ex)
    {
        if (!logged)
            Plugin.Log.Error(ex, "Job icons in texts failed.");
        logged = true;
    }
}
