using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using static NYarPit.OwnPieces;

namespace NYarPit;

// Meter tab.
[Serializable]
public class MeterLook
{
    public MeterKind Shown { get; set; } = MeterKind.Damage; // the tab picked in the meter
    // The bottom left corner, from the middle of the screen, in pixels: the tabs stay there, the bars are stacked above.
    public int X { get; set; } = 500;
    public int Y { get; set; } = 400;
    public int Width { get; set; } = 320;
    public int Height { get; set; } = 20; // of one bar
    public int Spacing { get; set; } = 1;
    public int Rows { get; set; } = 8;
    public int RaidRows { get; set; } = 24; // in an alliance raid
    public int ShadePercent { get; set; } = 100;
    public JobIconColor ColorMode { get; set; } = JobIconColor.Job;
    public Vector4 FillColor { get; set; } = new(0.3f, 0.5f, 0.8f, 1f);
    public Vector4 BackColor { get; set; } = DefaultColors.Back;
    public NameplateText Name { get; set; } = new() { Size = 9, Font = NameplateFont.Overpass };
    public NameplateText Numbers { get; set; } = new() { Size = 9, Font = NameplateFont.Overpass };

    public bool ShowTimer { get; set; } = true; // a bar of its own on top
    public int TimerHeight { get; set; } = 20;
    public Vector4 TimerColor { get; set; } = DefaultColors.Back;
    public NameplateText Timer { get; set; } = new() { Size = 9, Font = NameplateFont.Overpass };

    public int TabHeight { get; set; } = 20;
    public Vector4 TabColor { get; set; } = new(0.08f, 0.08f, 0.08f, 0.7f);
    public Vector4 PickedTabColor { get; set; } = new(0.25f, 0.25f, 0.25f, 0.9f);
    public NameplateText Tabs { get; set; } = new() { Size = 9, Font = NameplateFont.Overpass };

    public Vector4 ColorOf(uint job) => ColorMode switch
    {
        JobIconColor.Role => JobColors.Of(job, JobColorMode.Role) ?? FillColor,
        JobIconColor.Job => JobColors.Of(job, JobColorMode.Job) ?? FillColor,
        _ => FillColor,
    };

    // Everything counts from the bottom left corner, so up is negative. Bar 0, the most, is on top.
    public Vector4 BarPlace(int bar, int count)
        => new(0f, -TabHeight - (count - bar) * (Height + Spacing), Width, Height);

    public Vector4 TimerPlace(int count) => new(0f, -TabHeight - count * (Height + Spacing) - Spacing - TimerHeight, Width, TimerHeight);

    public Vector4 TabPlace(int tab) => tab == 0 ? new(0f, -TabHeight, Width / 2, TabHeight) : new(Width / 2, -TabHeight, Width - Width / 2, TabHeight);
}

// The meter itself: our own pieces in KamiToolKit's overlay window, like the unit frames. The numbers come from MeterReader.
// Everything runs on the game's main thread.
public sealed unsafe class MeterBars : IDisposable
{
    private static readonly string[] WindowNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private static readonly string[] TabNames = ["Damage", "Heal"];
    private const int ReadEveryMs = 500, NewBarsPerFrame = 4, NewPicturesPerFrame = 2, TextGap = 4, MadeUpSeconds = 300;

    private sealed class Bar
    {
        public required OwnPiece Back, Fill, Job;
        public required OwnIcon Letter, GameJob;
        public required OwnText Name, Numbers;
        public (int Height, int Percent) Shade;
        public JobPicture? JobShown;
        public uint Person;
        public bool AnyGone => Back.Gone || Fill.Gone || Job.Gone || Letter.Gone || GameJob.Gone || Name.AnyGone || Numbers.AnyGone;
    }

    private sealed class Tab
    {
        public required CollisionNode Zone;
        public OwnPiece? Back;
        public OwnText? Text;
        public bool AnyGone => Back is { Gone: true } || Text is { AnyGone: true };
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly List<Bar> bars = [];
    private readonly List<Tab> tabs = [];
    private List<MeterRow> rows = [];
    private OwnPiece? timerBack;
    private OwnText? timerText;
    private TrackerNode? node;
    private long readAt;
    private MeterKind? clicked;
    private bool logged;

    // Not settings: off again after a reload. Unlocked: the test meter shows, and TrackerMover lets it be dragged.
    public bool Test, TestRaid, Unlocked;

    public MeterBars(Plugin plugin)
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

    // From the bottom left corner. Null: nothing shows.
    public (Vector2 From, Vector2 To)? ShownBox
    {
        get
        {
            if (node is not { IsVisible: true })
                return null;
            var look = plugin.Configuration.Meter;
            var top = look.ShowTimer ? look.TimerPlace(rows.Count).Y : rows.Count == 0 ? -look.TabHeight : look.BarPlace(0, rows.Count).Y;
            return (new Vector2(0f, top), new Vector2(look.Width, 0f));
        }
    }

    private void OnWindowsClosing(AddonEvent type, AddonArgs args) => Remove();

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("MeterBars.OnUpdate");
        var config = plugin.Configuration;
        if (!config.MeterEnabled || plugin.OverlayWindows.Failed || !Plugin.KamiReady || Plugin.ObjectTable.LocalPlayer == null)
        {
            Remove();
            return;
        }
        try
        {
            if (bars.Exists(b => b.AnyGone) || tabs.Exists(t => t.AnyGone) || timerBack is { Gone: true } || timerText is { AnyGone: true })
                Remove();
            texts.NewFrame(NewPicturesPerFrame);
            if (clicked is { } kind && kind != config.Meter.Shown)
            {
                config.Meter.Shown = kind;
                config.Save();
                readAt = 0;
            }
            clicked = null;
            Show(config.Meter);
        }
        catch (Exception ex)
        {
            if (!logged)
                Plugin.Log.Error(ex, "Meter failed.");
            logged = true;
            Remove();
        }
    }

    private void Show(MeterLook look)
    {
        var now = Environment.TickCount64;
        if (now - readAt >= ReadEveryMs)
        {
            readAt = now;
            rows = Test || TestRaid || Unlocked ? MadeUp(look, TestRaid) : plugin.MeterReader.Fight.Rows(look.Shown, now);
            var most = Math.Clamp(rows.Exists(r => r.Person.Letter != 0) ? look.RaidRows : look.Rows, 1, 48);
            if (rows.Count > most)
                rows.RemoveRange(most, rows.Count - most);
        }

        if (node == null)
        {
            node = new TrackerNode(OverlayLayer.BehindUserInterface) { Size = new Vector2(1f) };
            // The window only learns about click zones when it gets our node, so these come first.
            for (var i = 0; i < TabNames.Length; i++)
                MakeZone(node, i);
            plugin.OverlayWindows.Add(node);
        }
        var corner = Trackers.ScreenMiddle + new Vector2(look.X, look.Y);
        if (node.Position != corner)
            node.Position = corner;
        node.IsVisible = true;

        // Attached as soon as KamiToolKit's window is ready.
        var native = (AtkResNode*)node.Node;
        if (native == null || native->ParentNode == null)
            return;
        for (var i = 0; i < tabs.Count; i++)
            LayoutTab(node, tabs[i], look, i);
        LayoutTimer(node, look, Test || TestRaid || Unlocked ? MadeUpSeconds * 1000 : plugin.MeterReader.Fight.TimeMs(now));
        for (var made = 0; bars.Count < rows.Count && made < NewBarsPerFrame; made++)
            Make(node);
        for (var i = 0; i < bars.Count; i++)
        {
            if (i < rows.Count)
                Layout(bars[i], look, rows[i], look.BarPlace(i, rows.Count), (float)rows[i].Total / rows[0].Total);
            else
                Hide(bars[i]);
        }
    }

    // To set up the look without a fight.
    private static List<MeterRow> MadeUp(MeterLook look, bool raid)
    {
        var people = GroupReader.Test(new GroupFrame(), false);
        return Enumerable.Range(0, raid ? 24 : 8).Select(i =>
        {
            var member = people[i % people.Count].Values;
            var total = (long)((look.Shown == MeterKind.Damage ? 9_876_543 : 1_234_567) * Math.Pow(0.93, i));
            return new MeterRow((uint)i + 1, new MeterPerson(Lang.With($"Member {i + 1}"), member.Job, raid ? GroupReader.IconOfLetter(i % 3) : 0), total, total / MadeUpSeconds);
        }).ToList();
    }

    private void MakeZone(TrackerNode holder, int index)
    {
        var tab = new Tab { Zone = new CollisionNode { Size = new Vector2(1f), IsVisible = true, ShowClickableCursor = true } };
        tabs.Add(tab); // first, so it is cleaned up if attaching fails
        tab.Zone.AddEvent(AtkEventType.MouseClick, () => clicked = (MeterKind)index);
        tab.Zone.AttachNode(holder);
    }

    private void LayoutTab(TrackerNode holder, Tab tab, MeterLook look, int index)
    {
        if (tab.Back == null)
        {
            tab.Back = NewPiece();
            tab.Back.AttachNode(holder);
        }
        if (tab.Text == null)
        {
            tab.Text = NewText();
            tab.Text.KeepsOld = true;
            tab.Text.AttachNode(holder);
        }
        var place = look.TabPlace(index);
        var (at, size) = (new Vector2(place.X, place.Y), new Vector2(place.Z, place.W));
        if (tab.Zone.Position != at)
            tab.Zone.Position = at;
        if (tab.Zone.Size != size)
            tab.Zone.Size = size;
        Look(tab.Back, at, size, 1f, look.Shown == (MeterKind)index ? look.PickedTabColor : look.TabColor);
        tab.Back.IsVisible = true;
        Write(tab.Text, at, size, AlignmentType.Center, Lang.Of(TabNames[index]), look.Tabs);
    }

    // Right above the bars.
    private void LayoutTimer(TrackerNode holder, MeterLook look, long ms)
    {
        if (!look.ShowTimer)
        {
            if (timerBack != null)
                timerBack.IsVisible = false;
            timerText?.Hide();
            return;
        }
        if (timerBack == null)
        {
            timerBack = NewPiece();
            timerBack.AttachNode(holder);
        }
        if (timerText == null)
        {
            timerText = NewText();
            timerText.KeepsOld = true;
            timerText.AttachNode(holder);
        }
        var place = look.TimerPlace(rows.Count);
        var (at, size) = (new Vector2(place.X, place.Y), new Vector2(place.Z, place.W));
        Look(timerBack, at, size, 1f, look.TimerColor);
        timerBack.IsVisible = true;
        Write(timerText, at, size, AlignmentType.Center, MeterFight.TimeText(ms), look.Timer);
    }

    private void Make(TrackerNode holder)
    {
        var bar = new Bar
        {
            Back = NewPiece(), Fill = NewPiece(), Job = NewPiece(),
            Letter = new OwnIcon { IsVisible = false }, GameJob = new OwnIcon { IsVisible = false },
            Name = NewText(), Numbers = NewText(),
        };
        bars.Add(bar); // first, so it is cleaned up if attaching fails
        // In our fonts only a few texts are drawn per frame: the last number stays until its turn, or they all blink.
        bar.Numbers.KeepsOld = true;
        bar.Back.IsVisible = bar.Fill.IsVisible = bar.Job.IsVisible = false;
        bar.Back.AttachNode(holder);
        bar.Fill.AttachNode(holder);
        bar.Letter.AttachNode(holder);
        bar.GameJob.AttachNode(holder);
        bar.Job.AttachNode(holder);
        bar.Name.AttachNode(holder);
        bar.Numbers.AttachNode(holder);
    }

    private void Layout(Bar bar, MeterLook look, MeterRow row, Vector4 place, float part)
    {
        var at = new Vector2(place.X, place.Y);
        Look(bar.Back, at, new Vector2(place.Z, place.W), 1f, look.BackColor);
        bar.Back.IsVisible = true;
        bar.Shade = UnitFrames.Fill(bar.Fill, place, part, look.ColorOf(row.Person.Job), look.ShadePercent, false, bar.Shade);

        if (bar.Person != row.Id)
        {
            bar.Person = row.Id;
            bar.Name.Hide(); // never the name of another one
        }
        // [alliance][job] name ............ numbers, the icons as tall as the bar.
        var icon = (int)place.W;
        var left = 0;
        NameplateBars.UpdateIcon(bar.Letter, (int)row.Person.Letter, at, icon, 1f);
        if (row.Person.Letter != 0)
            left += icon;
        ShowJob(bar, row.Person.Job, at + new Vector2(left, 0f), icon);
        left += icon + TextGap;

        var size = new Vector2(Math.Max(1f, place.Z - left - TextGap), place.W);
        Write(bar.Name, at + new Vector2(left, 0f), size, AlignmentType.Left, row.Person.Name, look.Name);
        Write(bar.Numbers, at + new Vector2(left, 0f), size, AlignmentType.Right, MeterFight.TextOf(row), look.Numbers);
    }

    // Ours (the look of Reskin > Icons > Unit Frames), or the game's while ours is off or not drawn yet.
    private void ShowJob(Bar bar, uint job, Vector2 at, int size)
    {
        var config = plugin.Configuration;
        var look = config.ReskinIcons.Units;
        var ours = job != 0 && config.ReskinIcons.Enabled && look.Enabled && plugin.JobIcons.Put(bar.Job, ref bar.JobShown, look.PictureOf(job, size, size));
        bar.Job.Position = at;
        bar.Job.Size = new Vector2(size);
        bar.Job.IsVisible = ours;
        NameplateBars.UpdateIcon(bar.GameJob, job == 0 || ours ? 0 : (int)(JobIcons.Framed + job), at, size, 1f);
    }

    private void Write(OwnText node, Vector2 at, Vector2 size, AlignmentType alignment, string text, NameplateText look)
    {
        if (look.Show)
            texts.Update(node, at, size, 1f, alignment, text, look.Size, look.Font, look.Bold, look.Color, look.OutlineColor);
        else
            node.Hide();
    }

    private static void Hide(Bar bar)
    {
        bar.Back.IsVisible = bar.Fill.IsVisible = bar.Job.IsVisible = bar.Letter.IsVisible = bar.GameJob.IsVisible = false;
        bar.Name.Hide();
        bar.Numbers.Hide();
        bar.Person = 0;
    }

    private void Remove()
    {
        if (node == null)
            return;
        var holder = node;
        node = null;
        try
        {
            // Front to back: our pieces first, then what holds them.
            foreach (var bar in bars)
            {
                bar.Numbers.DisposeAll();
                bar.Name.DisposeAll();
                if (!bar.Job.Gone)
                    bar.Job.Dispose();
                foreach (var icon in new[] { bar.GameJob, bar.Letter })
                    if (!icon.Gone)
                        icon.Dispose();
                foreach (var piece in new[] { bar.Fill, bar.Back })
                    if (!piece.Gone)
                        piece.Dispose();
            }
            timerText?.DisposeAll();
            if (timerBack is { Gone: false })
                timerBack.Dispose();
            foreach (var tab in tabs)
            {
                tab.Text?.DisposeAll();
                if (tab.Back is { Gone: false })
                    tab.Back.Dispose();
            }
            // The click zones go with it.
            plugin.OverlayWindows.Remove(holder);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Meter: removing it failed.");
        }
        timerText = null;
        timerBack = null;
        bars.Clear();
        tabs.Clear();
        rows = [];
        readAt = 0;
    }
}
