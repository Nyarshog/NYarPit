using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// The page with the details of a duty or quest (JournalDetail), beside the Duty Finder or the Journal: parchment in a gold frame,
// made of loose pieces, that starts higher and ends elsewhere than the window beside it. Here: the same top and bottom as that window.
// Everything goes down by "shift", and the sides, parchment and text area get "grow" taller (or less tall). Not the scroll bar's length.
//
// What it writes to game pieces: ONLY Y and Height of those in Pieces (agreed with the owner, 2026-12-19). What the game gave is
// remembered; a value that is not the one we wrote is a new one of the game. Put back when off, when the page is beside no such
// window, and in Dispose. Never adds a piece.
public sealed unsafe class DutyDetailFit : IDisposable
{
    public const string Name = "JournalDetail";

    private static readonly string[] Besides = ["ContentsFinder", "RaidFinder", "Journal"];

    private const uint Paper = 54, Dark = 36;

    // How many times shift and grow are added to Y, and grow to the height. Numbers recorded 2026-12-19.
    private static readonly (uint Id, int Shift, int GrowY, int GrowHeight)[] Pieces =
    [
        // Directly in the window: at the top, the parchment, the text area, at the bottom.
        (55, 1, 0, 0), (39, 1, 0, 0), (37, 1, 0, 0), (8, 1, 0, 0), (3, 1, 0, 0), (2, 1, 0, 0),
        (Paper, 1, 0, 1), (11, 1, 0, 1), (40, 1, 0, 1),
        (53, 1, 1, 0), (49, 1, 1, 0), (48, 1, 1, 0), (29, 1, 1, 0),
        // In the frame (#11): the sides, the bottom row. In the text area (#40): where the mouse scrolls, the fade at its end.
        (13, 0, 0, 1), (14, 0, 0, 1),
        (20, 0, 1, 0), (21, 0, 1, 0), (22, 0, 1, 0), (23, 0, 1, 0), (24, 0, 1, 0),
        (47, 0, 0, 1), (42, 0, 1, 0),
        // What lies over a duty you cannot enter yet, and its dark picture.
        (32, 1, 0, 1), (Dark, 0, 0, 1),
    ];

    // What is seen of the frame, from the parchment's ends, and of a window, from its window part's (as in WindowSkin). Measured
    // on the owner's screenshots.
    private const float PageTop = 6f, PageBottom = 16f, WindowTop = 6f, WindowBottom = 14f;
    private const float MostGap = 60f;  // this close beside the window
    private const int MostShift = 40, MostGrow = 80; // more than that: not where we think it is

    private struct Saved
    {
        public float Y, WroteY;
        public ushort Height, WroteHeight;
    }

    private readonly Plugin plugin;
    private readonly Dictionary<uint, Saved> pieces = [];
    private readonly HashSet<string> loggedErrors = [];
    private nint known;
    // The last size, kept a moment when there is nothing to match any more: the window beside it closes first, and the page would
    // be seen jumping back while it fades out.
    private const int KeepMs = 1000;
    private (int Shift, int Grow) fit;
    private long fitAt;

    // For the list "Windows that keep the game's look".
    public bool Active { get; private set; }

    public DutyDetailFit(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, Name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, Name, OnWindow);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Name, OnClosing);
    }

    // Must run on the game's main thread (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        PutBack((AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address);
    }

    private bool IsOn()
    {
        var look = plugin.Configuration.ReskinWindows;
        return plugin.Configuration.ReskinEnabled && look is { Enabled: true, Frame: true } && !look.Skip.Contains(Name);
    }

    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("DutyDetailFit.OnWindow");
        var addon = (AtkUnitBase*)args.Addon.Address;
        try
        {
            if (!IsOn() || !Fit(addon))
                PutBack(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "DutyDetailFit: failed, the game's size stays.");
            PutBack(addon);
        }
    }

    // The game is about to take the window apart: the next one is made from its layout file again.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        pieces.Clear();
        known = 0;
        Active = false;
    }

    // False: nothing to match, or pieces we do not know.
    private bool Fit(AtkUnitBase* addon)
    {
        if (addon == null || !addon->IsReady || !(addon->Scale > 0.1f))
            return false;
        var manager = &addon->UldManager;
        if (known != (nint)addon)
        {
            pieces.Clear();
            known = (nint)addon;
        }
        // All or nothing: half of the frame moved would look broken.
        foreach (var piece in Pieces)
        {
            var node = NodeLab.FindNode(manager, piece.Id);
            if (node == null)
            {
                if (loggedErrors.Add("pieces"))
                    Plugin.Log.Information($"DutyDetailFit: piece {piece.Id} is missing, the game's size stays.");
                return false;
            }
            var isOurs = pieces.TryGetValue(piece.Id, out var saved);
            if (!isOurs || node->Y != saved.WroteY)
                saved.Y = saved.WroteY = node->Y;
            if (!isOurs || node->Height != saved.WroteHeight)
                saved.Height = saved.WroteHeight = node->Height;
            pieces[piece.Id] = saved;
        }

        // The windows' own places, not the pieces' places on screen: those are one picture late while a window is dragged.
        if (addon->IsVisible && Wanted(addon, pieces[Paper]) is { } wanted)
        {
            fit = wanted;
            fitAt = Environment.TickCount64;
        }
        else if (!Active || Environment.TickCount64 - fitAt > KeepMs)
        {
            return false;
        }
        var (shift, grow) = fit;

        foreach (var piece in Pieces)
        {
            var node = NodeLab.FindNode(manager, piece.Id);
            var saved = pieces[piece.Id];
            saved.WroteY = saved.Y + piece.Shift * shift + piece.GrowY * grow;
            saved.WroteHeight = (ushort)Math.Max(1, saved.Height + piece.GrowHeight * grow);
            pieces[piece.Id] = saved; // first, so it is put back if something goes wrong
            Write(node, saved.WroteY, saved.WroteHeight);
        }
        Active = true;
        return true;
    }

    // Null: nothing to match.
    private static (int Shift, int Grow)? Wanted(AtkUnitBase* addon, Saved paper)
    {
        if (Beside(addon) is not { } window)
            return null;
        var shift = (int)MathF.Round((window.Top - addon->Y) / addon->Scale - (paper.Y + PageTop));
        var grow = (int)MathF.Round((window.Bottom - addon->Y) / addon->Scale - (paper.Y + paper.Height - PageBottom)) - shift;
        return Math.Abs(shift) > MostShift || Math.Abs(grow) > MostGrow ? null : (shift, grow);
    }

    // The visible top and bottom of the window this page is beside, the closest one if several are open.
    private static (float Top, float Bottom)? Beside(AtkUnitBase* addon)
    {
        (float, float)? found = null;
        var closest = MostGap * addon->Scale;
        foreach (var name in Besides)
        {
            var other = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
            if (other == null || !other->IsReady || !other->IsVisible || other->WindowNode == null)
                continue;
            var part = (AtkResNode*)other->WindowNode;
            var left = other->X + part->X * other->Scale;
            var right = left + part->Width * other->Scale;
            var gap = Math.Min(Math.Abs(addon->X - right), Math.Abs(addon->X + addon->RootNode->Width * addon->Scale - left));
            if (gap >= closest)
                continue;
            closest = gap;
            found = (other->Y + (part->Y + WindowTop) * other->Scale, other->Y + (part->Y + part->Height - WindowBottom) * other->Scale);
        }
        return found;
    }

    private static void Write(AtkResNode* node, float y, ushort height)
    {
        if (node->Y != y)
            node->SetPositionFloat(node->X, y);
        if (node->Height != height)
            node->SetHeight(height);
    }

    // Only what is still as we wrote it: anything else is the game's.
    private void PutBack(AtkUnitBase* addon)
    {
        Active = false;
        try
        {
            if (addon == null || known != (nint)addon)
                return;
            foreach (var (id, saved) in pieces)
            {
                var node = NodeLab.FindNode(&addon->UldManager, id);
                if (node != null)
                    Write(node, node->Y == saved.WroteY ? saved.Y : node->Y, node->Height == saved.WroteHeight ? saved.Height : node->Height);
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "DutyDetailFit: putting the game's size back failed.");
        }
        finally
        {
            pieces.Clear();
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
