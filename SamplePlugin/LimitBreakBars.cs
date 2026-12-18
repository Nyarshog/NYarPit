using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// Saved by number: never reorder.
public enum LimitBreakGrow { CenteredRow = 0, Right = 1, Left = 2, CenteredColumn = 3, Down = 4, Up = 5 }

public enum LimitBreakTextContent { Percent = 0, Amount = 1, AmountAndFull = 2 }

// Reskin > Limit Break.
[Serializable]
public class LimitBreakLook
{
    public bool Enabled { get; set; } = true;
    public bool HideGameBars { get; set; } = true;
    // From the middle of the screen, in pixels. Centered: the middle of all bars together; otherwise the middle of the first bar.
    public int X { get; set; } = 0;
    public int Y { get; set; } = -350;
    public int Width { get; set; } = 160; // of one bar, with its border
    public int Height { get; set; } = 18;
    public int Spacing { get; set; } = 4;
    public LimitBreakGrow Grow { get; set; } = LimitBreakGrow.CenteredRow;
    public int Border { get; set; } = 1;
    public int ShadePercent { get; set; } = 100;
    public Vector4 BorderColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 BackColor { get; set; } = DefaultColors.Back;
    public Vector4 ChargingColor { get; set; } = new(0.25f, 0.6f, 0.95f, 1f);
    public Vector4 FullColor { get; set; } = new(1f, 0.75f, 0.2f, 1f);
    public LimitBreakTextContent TextContent { get; set; } = LimitBreakTextContent.Percent;
    public int Decimals { get; set; } = 1;
    public UnitTextPlace TextPlace { get; set; } = UnitTextPlace.Center;
    public int TextX { get; set; } = 0;
    public int TextY { get; set; } = 0;
    public NameplateText Text { get; set; } = new() { Size = 9, Font = NameplateFont.Overpass };

    public Vector2 BarSize() => new(Math.Clamp(Width, 10, 2000), Math.Clamp(Height, 4, 400));

    // Top left corner of each bar from the middle of the screen. Whole pixels.
    public Vector2[] Corners(int count)
    {
        var size = BarSize();
        var column = Grow is LimitBreakGrow.CenteredColumn or LimitBreakGrow.Down or LimitBreakGrow.Up;
        var step = column ? new Vector2(0f, size.Y + Spacing) : new Vector2(size.X + Spacing, 0f);
        if (Grow is LimitBreakGrow.Left or LimitBreakGrow.Up)
            step = -step;
        var first = new Vector2(X, Y) - size / 2f;
        if (Grow is LimitBreakGrow.CenteredRow or LimitBreakGrow.CenteredColumn)
            first -= step * (count - 1) / 2f;
        first = new Vector2(MathF.Floor(first.X), MathF.Floor(first.Y));
        return Enumerable.Range(0, count).Select(i => first + step * i).ToArray();
    }
}

// Reskin > Limit Break: our own bars in KamiToolKit's overlay window, like the unit frames. The game's own limit break window
// is not used for anything, so Edit HUD has no hold on them; GameFramesHider hides it while ours works.
// The numbers come from the game's LimitBreakController (reading only). Everything runs on the game's main thread.
public sealed unsafe class LimitBreakBars : IDisposable
{
    private static readonly string[] WindowNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private const int MostBars = 5; // the game has 3
    private const int TestBars = 3, TestFull = 10_000, TestStep = 150, TestStepMs = 100, TestWaitMs = 2000;

    private sealed class Bar
    {
        public required OwnPiece Border, Back, Fill;
        public required OwnText Text;
        public (int Height, int Percent) Shade;
        public bool AnyGone => Border.Gone || Back.Gone || Fill.Gone || Text.AnyGone;
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly List<Bar> bars = [];
    private TrackerNode? node;
    private bool running, logged;

    // Not settings: off again after a reload. Unlocked: the test bars show, and TrackerMover lets them be dragged.
    public bool Test;
    public bool Unlocked;

    public LimitBreakBars(Plugin plugin)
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

    // Never while ours has a problem.
    public bool ReplacesGame => running && plugin.Configuration.ReskinLimitBreak.HideGameBars;
    public bool IsShown => node is { IsVisible: true };
    // How many bars show now (TrackerMover).
    public int Count { get; private set; }

    private void OnWindowsClosing(AddonEvent type, AddonArgs args) => Remove();

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("LimitBreakBars.OnUpdate");
        var config = plugin.Configuration;
        if (!config.ReskinEnabled || !config.ReskinLimitBreak.Enabled || plugin.OverlayWindows.Failed || !Plugin.KamiReady || Plugin.ObjectTable.LocalPlayer == null)
        {
            Remove();
            return;
        }
        try
        {
            if (bars.Exists(b => b.AnyGone))
                Remove();
            texts.NewFrame(MostBars);
            Show(config.ReskinLimitBreak);
            running = true;
        }
        catch (Exception ex)
        {
            if (!logged)
                Plugin.Log.Error(ex, "Limit break bars failed.");
            logged = true;
            Remove(); // the game's own come back
        }
    }

    // How many bars, the charge of all together, and the charge of one full bar.
    private (int Count, int Charge, int Full) Read()
    {
        if (Test || Unlocked)
        {
            // Fills in steps, like the real one, and waits a moment when full.
            const int steps = TestBars * TestFull / TestStep;
            var step = Environment.TickCount64 / TestStepMs % (steps + TestWaitMs / TestStepMs);
            return (TestBars, (int)Math.Min(step * TestStep, TestBars * TestFull), TestFull);
        }
        var limitBreak = LimitBreakController.Instance();
        return limitBreak == null ? default : (Math.Min((int)limitBreak->BarCount, MostBars), limitBreak->CurrentUnits, limitBreak->BarUnits);
    }

    private void Show(LimitBreakLook look)
    {
        var (count, charge, full) = Read();
        if (count == 0 || full == 0)
        {
            Count = 0;
            if (node != null)
                node.IsVisible = false;
            return;
        }

        var size = look.BarSize();
        var corners = look.Corners(count);
        var (from, to) = Box(corners, size);
        if (node == null)
        {
            node = new TrackerNode(OverlayLayer.BehindUserInterface) { Size = to - from };
            plugin.OverlayWindows.Add(node);
        }
        var place = Trackers.ScreenMiddle + from;
        if (node.Position != place)
            node.Position = place;
        if (node.Size != to - from)
            node.Size = to - from;
        node.IsVisible = true;

        // Attached as soon as KamiToolKit's window is ready.
        var native = (AtkResNode*)node.Node;
        if (native == null || native->ParentNode == null)
            return;
        Count = count;
        while (bars.Count < count)
            Make(node);
        for (var i = 0; i < bars.Count; i++)
        {
            if (i < count)
                Layout(bars[i], look, corners[i] - from, size, ChargeOf(charge, full, i), full);
            else
                Hide(bars[i]);
        }
    }

    public static (Vector2 From, Vector2 To) Box(Vector2[] corners, Vector2 size)
        => (corners.Aggregate(Vector2.Min), corners.Aggregate(Vector2.Max) + size);

    // One bar's own share: each bar starts when the one before is full.
    public static int ChargeOf(int charge, int full, int bar) => Math.Clamp(charge - bar * full, 0, full);

    private void Make(TrackerNode node)
    {
        var bar = new Bar { Border = NewPiece(), Back = NewPiece(), Fill = NewPiece(), Text = NewText() };
        bars.Add(bar); // first, so it is cleaned up if attaching fails
        foreach (var piece in new[] { bar.Border, bar.Back, bar.Fill })
        {
            piece.IsVisible = false;
            piece.AttachNode(node);
        }
        bar.Text.KeepsOld = true;
        bar.Text.AttachNode(node);
    }

    private void Layout(Bar bar, LimitBreakLook look, Vector2 at, Vector2 size, int charge, int full)
    {
        var border = Math.Clamp(look.Border, 0, (int)(MathF.Min(size.X, size.Y) / 2f) - 1);
        var inside = new Vector4(at.X + border, at.Y + border, size.X - 2 * border, size.Y - 2 * border);
        Look(bar.Border, at, size, 1f, look.BorderColor);
        bar.Border.IsVisible = border > 0;
        Look(bar.Back, new Vector2(inside.X, inside.Y), new Vector2(inside.Z, inside.W), 1f, look.BackColor);
        bar.Back.IsVisible = true;
        bar.Shade = UnitFrames.Fill(bar.Fill, inside, (float)charge / full, charge >= full ? look.FullColor : look.ChargingColor, look.ShadePercent, true, bar.Shade);

        if (!look.Text.Show)
        {
            bar.Text.Hide();
            return;
        }
        var text = new UnitText { Place = look.TextPlace, X = look.TextX, Y = look.TextY, Look = look.Text };
        var (position, textSize, alignment) = UnitFrames.TextPlace(text, inside);
        texts.Update(bar.Text, position, textSize, 1f, alignment, TextOf(look.TextContent, charge, full, look.Decimals), look.Text.Size, look.Text.Font, look.Text.Bold, look.Text.Color, look.Text.OutlineColor);
    }

    // Never rounded up: 100% only when full.
    public static string TextOf(LimitBreakTextContent content, int charge, int full, int decimals)
    {
        var amount = charge.ToString("N0", CultureInfo.InvariantCulture);
        if (content == LimitBreakTextContent.Amount)
            return amount;
        if (content == LimitBreakTextContent.AmountAndFull)
            return $"{amount} / {full.ToString("N0", CultureInfo.InvariantCulture)}";
        decimals = Math.Clamp(decimals, 0, 2);
        var parts = decimals switch { 0 => 1, 1 => 10, _ => 100 };
        var percent = (decimal)((long)charge * 100 * parts / full) / parts;
        return percent.ToString("F" + decimals, CultureInfo.InvariantCulture) + "%";
    }

    private static void Hide(Bar bar)
    {
        bar.Border.IsVisible = bar.Back.IsVisible = bar.Fill.IsVisible = false;
        bar.Text.Hide();
    }

    private void Remove()
    {
        running = false;
        Count = 0;
        if (node == null)
            return;
        var holder = node;
        node = null;
        try
        {
            // Front to back: our pieces first, then what holds them.
            foreach (var bar in bars)
            {
                bar.Text.DisposeAll();
                foreach (var piece in new[] { bar.Fill, bar.Back, bar.Border })
                    if (!piece.Gone)
                        piece.Dispose();
            }
            plugin.OverlayWindows.Remove(holder);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Limit break bars: removing them failed.");
        }
        bars.Clear();
    }
}
