using System;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;

namespace NYarPit;

// The box of SwitchProgress with native pieces, in the one window of the game that stays from the title screen to the click on a character:
// _ScreenText (recorded 2026-12-19, see notes/misc.md). Between game and title screen the game throws all windows away: ours are removed as soon
// as the game changes its scene, and in the window's PreFinalize, and made again in the new one. Writes nothing to the game's own pieces.
// While this cannot be shown, SwitchProgress draws the same box with Dalamud: so also in between (0.34 seconds in the owner's log).
public sealed unsafe class NativeProgress : IDisposable
{
    private const string Name = "_ScreenText";
    private const float Between = 8f;
    private const int AfterSceneMs = 100; // the new scene's windows have to be there first
    private const int SettleMs = 60;      // back again: the other version stays in front a few frames more, so there is no blink

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private nint window; // the one ours are in
    private int scene = -1;
    private long sceneAt, shownAt, settledAt;
    private bool failed;

    public NativeProgress(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Name, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        Remove("stopped");
        texts.Dispose();
    }

    public bool Shows => window != 0 && shownAt != 0 && Environment.TickCount64 >= settledAt;

    // During this login: if it is gone now, then only for a moment.
    public bool WasThere => shownAt != 0;

    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (args.Addon.Address == window)
            Remove("the game takes the window apart");
    }

    private void OnUpdate(IFramework framework)
    {
        if (failed)
            return;
        using var measured = SpeedTest.Of("NativeProgress.OnUpdate");
        try
        {
            var now = Environment.TickCount64;
            var module = RaptureAtkModule.Instance();
            var current = module == null ? -1 : (int)module->UIScene;
            if (current != scene)
            {
                Remove("the scene changes");
                (scene, sceneAt) = (current, now);
            }
            if (plugin.CharacterSwitcher.Progress is not { } progress)
            {
                Remove("done");
                shownAt = 0;
                return;
            }
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address;
            if (window != 0 && window != (nint)addon)
                Remove("another window");
            if (!Plugin.KamiReady || module == null || !module->IsUIReady(false) || now - sceneAt < AfterSceneMs || addon == null || !addon->IsReady || !addon->IsVisible
                || addon->RootNode == null || !addon->RootNode->IsVisible() || addon->RootNode->Color.A < 255 || CopiedLines.Unsafe(addon))
            {
                Remove("not now");
                return;
            }
            if (PixelSpace.Of(addon->RootNode) is not { } at)
                return;
            if (window == 0)
                settledAt = shownAt == 0 ? 0 : now + SettleMs;
            if (window == 0)
                Plugin.Log.Information($"NativeProgress: in {Name}, step {progress.Step}{(shownAt == 0 ? "" : $", {now - shownAt} ms after the last one")}.");
            window = (nint)addon;
            texts.NewFrame(8);
            if (Draw(addon->RootNode, at, progress))
                shownAt = now;
        }
        catch (Exception ex)
        {
            failed = true;
            Plugin.Log.Error(ex, "NativeProgress failed, the box is drawn by Dalamud from now on.");
            Remove("failed");
        }
    }

    // False: its texts are not drawn yet.
    private bool Draw(AtkResNode* root, PixelSpace at, CharacterSwitcher.State progress)
    {
        var windows = plugin.Configuration.ReskinWindows;
        var look = windows.Inside;
        var screen = AtkStage.Instance()->ScreenSize;
        var k = Math.Max(0.6f, screen.Height / SwitchProgress.ScreenHigh);
        var (large, small) = ((int)MathF.Round(SwitchProgress.TitleSize * k), (int)MathF.Round(SwitchProgress.SmallSize * k));

        boxes.Begin(root, NodePosition.AsLastChild);

        // Owner's colors: the name red, the server green, all the rest white.
        ReadOnlySpan<(string Id, string Words, Vector4 Color)> parts =
        [
            ("first", progress.Failed ? "Not logged in with" : "Logging in", Vector4.One), ("who", progress.Who, LogInQuestion.NameColor),
            ("dash", progress.Server == "" ? "" : "-", Vector4.One), ("server", progress.Server, PitButtonLook.Green),
        ];
        // Their widths first: those are only known once they are drawn.
        Span<float> widths = stackalloc float[parts.Length];
        var (title, ready) = (0f, true);
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Words == "")
                continue;
            widths[i] = Text(parts[i].Id, parts[i].Words, 0, 0, 4000, 40, large, parts[i].Color, AlignmentType.Left) * at.Scale.X;
            ready &= widths[i] > 0f;
            title += widths[i] + (i == 0 ? 0f : Between * k);
        }
        var below = Text("below", progress.Words, 0, 0, 4000, 40, small, Vector4.One, AlignmentType.Left) * at.Scale.X;
        if (!ready || below <= 0f)
        {
            boxes.HideOurs();
            boxes.End();
            return false;
        }

        var side = SwitchProgress.Side * k;
        var wide = (int)MathF.Round(Math.Max(SwitchProgress.Wide * k, Math.Max(title, below) + 2f * side));
        var high = (int)MathF.Round((progress.Failed ? 96f : 128f) * k);
        var (left, top) = ((screen.Width - wide) / 2, (int)MathF.Round(screen.Height * SwitchProgress.Middle - high / 2f));
        boxes.Box(at, "box", new PixelBox(left, top, left + wide, top + high), 1, windows.BackColor with { W = 1f }, windows.BorderColor);

        var x = left + (wide - title) / 2f;
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Words == "")
                continue;
            Line(parts[i].Id, parts[i].Words, (int)MathF.Round(x), 4000, 34f, large, parts[i].Color, AlignmentType.Left);
            x += widths[i] + Between * k;
        }
        Line("below", progress.Words, (int)MathF.Round(left + (wide - below) / 2f), 4000, progress.Failed ? 66f : 102f, small, Vector4.One, AlignmentType.Left);
        if (!progress.Failed)
        {
            var bar = new PixelBox(left + (int)MathF.Round(side), top + (int)MathF.Round(58f * k), left + wide - (int)MathF.Round(side), top + (int)MathF.Round((58f + SwitchProgress.BarHigh) * k));
            boxes.Box(at, "rail", bar, 1, look.Color with { W = 1f }, look.BorderColor);
            var done = (int)MathF.Round((bar.W - 2) * Math.Clamp(progress.Step / (float)progress.Steps, 0f, 1f));
            boxes.Fill(at, "done", new PixelBox(bar.Left + 1, bar.Top + 1, bar.Left + 1 + done, bar.Bottom - 1), PitButtonLook.Green with { W = 0.55f });
            Text("number", $"{progress.Step}/{progress.Steps}", bar.Left, bar.Top, bar.Right, bar.Bottom, small, Vector4.One, AlignmentType.Center);
        }
        boxes.End();
        return true;

        // middle: of the line, in the box.
        void Line(string id, string words, int from, int room, float middle, int size, Vector4 color, AlignmentType alignment)
        {
            var (y, half) = (top + (int)MathF.Round(middle * k), (int)MathF.Round(16f * k));
            Text(id, words, from, y - half, from + room, y + half, size, color, alignment);
        }

        float Text(string id, string words, int x0, int y0, int x1, int y1, int size, Vector4 color, AlignmentType alignment)
            => boxes.Label(at, id, words, new PixelBox(x0, y0, x1, y1), size, look.Font, look.Bold, color, PixelTint.None, 0f, alignment);
    }

    private void Remove(string why)
    {
        if (window == 0)
            return;
        window = 0;
        Plugin.Log.Information($"NativeProgress: removed, {why}.");
        try
        {
            boxes.PutBack(null); // hides no game pieces
        }
        catch (Exception ex)
        {
            failed = true;
            Plugin.Log.Error(ex, "NativeProgress: removing it failed.");
        }
    }
}
