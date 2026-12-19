using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// What people say to you (Talk.uld): our flat background and border instead of the ordinary speech bubble, with the name in a title
// strip. The texts are ButtonSkin's. The other bubbles (shouting, thinking and so on) are artwork: they keep the game's look.
// Follows the switches of the window frames, no settings of its own.
//
// What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those ours replace (SkinBoxes).
public sealed unsafe class TalkSkin : IDisposable
{
    public const string Name = "Talk";

    // All bubbles are pictures in one group (scaled 1.25), one of them visible. Recorded 2026-12-18: the ordinary one is #13.
    private const uint Bubble = 13, NameBar = 12, FirstBubble = 11, LastBubble = 20;

    // Our box in the window of 680x180, around the game's places of the name (60,2 36 high) and the text (62,42 556x90).
    private const float Left = 40f, Top = 2f, Right = 642f, Bottom = 148f, Strip = 38f, TopWithoutName = 26f;

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private readonly HashSet<string> logged = [];

    // Our dark background is there: ButtonSkin then shows our texts, the dark letters light.
    public bool Shown { get; private set; }

    public TalkSkin(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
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

    // Without our own letters the game's dark ones need the light bubble.
    private bool IsOn()
    {
        var look = plugin.Configuration.ReskinWindows;
        return Plugin.KamiReady && plugin.Configuration.ReskinEnabled && look is { Enabled: true, Frame: true, Inside.Labels: true }
            && look.Inside.Font != NameplateFont.Axis && !look.Skip.Contains(Name);
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("TalkSkin.OnUpdate");
        var addon = Addon();
        if (addon == null)
            return; // everything went in OnClosing
        if (!IsOn() || CopiedLines.Unsafe(addon))
        {
            PutBack(addon);
            return;
        }
        if (!addon->IsReady || !addon->IsVisible)
            return; // closed: ours are in the window itself and hide with it
        try
        {
            if (!Draw(addon, plugin.Configuration.ReskinWindows))
                PutBack(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TalkSkin: update failed.");
            PutBack(addon);
        }
    }

    // False: the game's look stays.
    private bool Draw(AtkUnitBase* addon, WindowLook look)
    {
        // Everything is looked up before anything of ours is added.
        var manager = &addon->UldManager;
        var bubble = NodeLab.FindNode(manager, Bubble);
        var nameBar = NodeLab.FindNode(manager, NameBar);
        if (bubble == null || bubble->Type != NodeType.Image || nameBar == null || nameBar->Type != NodeType.NineGrid || addon->RootNode == null)
        {
            if (logged.Add("pieces"))
                Plugin.Log.Information($"TalkSkin: other pieces than we know, the game's look stays: {SkinBoxes.PiecesOf(manager)}");
            return false;
        }
        for (var id = FirstBubble; id <= LastBubble; id++)
        {
            if (id is Bubble or NameBar || NodeLab.FindNode(manager, id) is var other && (other == null || !other->IsVisible()))
                continue;
            if (logged.Add($"bubble {id}"))
                Plugin.Log.Information($"TalkSkin: bubble #{id} keeps the game's look.");
            return false;
        }
        if (!bubble->IsVisible())
            return false;
        if (PixelSpace.Of(bubble->ParentNode) is not { } at || PixelSpace.Of(addon->RootNode) is not { } window)
            return Shown;

        var hasName = nameBar->IsVisible();
        var box = new PixelBox(window.X(Left), window.Y(hasName ? Top : TopWithoutName), window.X(Right), window.Y(Bottom));
        if (box.W < 60 || box.H < 40)
            return false;
        boxes.Begin(bubble, false);
        boxes.Replaced.Add((nint)bubble);
        boxes.Replaced.Add((nint)nameBar);
        var strip = hasName ? window.Y(Strip) : box.Top;
        MapSkin.Plain(boxes, at, "back", box with { Top = strip }, 0, look.BackColor, look.BorderColor, PixelTint.None);
        MapSkin.DrawAround(boxes, at, box, strip, look, PixelTint.None, hasName);
        boxes.End();
        Shown = true;
        return true;
    }

    // After the game's update and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("TalkSkin.OnWindow");
        try
        {
            boxes.HideGamePieces((AtkUnitBase*)args.Addon.Address);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TalkSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args) => PutBack(null);

    private void PutBack(AtkUnitBase* addon)
    {
        Shown = false;
        try
        {
            boxes.PutBack(addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "TalkSkin: putting the game's pieces back failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (logged.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
