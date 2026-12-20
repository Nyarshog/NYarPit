using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Primitives;
using KamiToolKit.UI.Nodes;
using LuminaQuest = Lumina.Excel.Sheets.Quest;
using LuminaScenario = Lumina.Excel.Sheets.ScenarioTree;

namespace NYarPit;

// A real game window of our own, made with KamiToolKit: the game moves it, closes it with Escape and puts it in front or behind
// others. Its frame is the game's normal one, so WindowSkin gives it our look by itself.
public sealed unsafe class ScenarioAddon : NativeAddon
{
    public readonly List<CollisionNode> Zones = []; // one per expansion, the last one for the quest
    public OwnHolder? Holder { get; private set; }
    public int Expansions { get; init; }
    public Action<int>? Clicked { get; init; }
    public Action? Closing { get; init; }

    // Also false while the game is still putting it away.
    public bool Gone => InternalAddon == null;
    public bool Ready => InternalAddon != null && InternalAddon->IsReady && InternalAddon->IsVisible && Holder is { Gone: false };

    protected override void OnSetup(AtkUnitBase* addon, Span<AtkValue> values)
    {
        Holder = new OwnHolder { IsVisible = true };
        for (var i = 0; i <= Expansions; i++)
        {
            var index = i;
            var zone = new CollisionNode { Size = new Vector2(1f), IsVisible = false, ShowClickableCursor = true };
            Zones.Add(zone);
            zone.AddEvent(AtkEventType.MouseClick, () => Clicked?.Invoke(index));
            zone.AttachNode(Holder);
        }
        AddNode(Holder); // last: the window learns about the zones when it gets them
    }

    protected override void OnFinalize(AtkUnitBase* addon)
    {
        Closing?.Invoke();
        Zones.Clear();
        Holder = null;
    }
}

// Reskin > Misc. > Main Scenario > "Merge with the Main Menu": the window that the meteor on the main menu opens (MenuSkin).
// Reads which quests are done and changes nothing in the game.
public sealed unsafe class ScenarioWindow : IDisposable
{
    private const string Name = "NYarPitScenario";
    private const int ReadEveryMs = 2000;
    private const int NewTextsPerFrame = 6;

    // In the window's own units. The visible part of a window starts 6 inside its size, and ends 14 above its bottom.
    private const float Wide = 410f, Side = 14f, Top = 44f, Below = 22f;
    private const float HeadHeight = 26f, RowHeight = 22f, Space = 4f, Indent = 18f;
    private const float PercentWide = 48f, CountWide = 86f, TextGap = 7f, NumberGap = 3f;

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes;
    private readonly HashSet<string> loggedErrors = [];
    private readonly HashSet<int> open = []; // unfolded expansions
    private Task<ScenarioCount>? counting;
    private ScenarioState? state;
    private long readAt;
    private ScenarioAddon? window;
    private float height;
    private string subtitle = "";

    // Not settings: made-up progress, to see what it looks like in the middle of the story.
    public bool ShowTest;
    public int TestPercent = 50;
    private (bool, int) testShown;

    public ScenarioWindow(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down. CloseAndWait comes first, if it can.
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        try
        {
            if (window is { Gone: false })
                Plugin.Log.Warning("ScenarioWindow: still open while unloading.");
            boxes.PutBack(null);
            window?.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ScenarioWindow: closing failed.");
        }
        texts.Dispose();
    }

    // NOT on the main thread: the game takes a few frames to put a window away, and our code must still be there for that.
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

    // The button is on the main menu and the game's guide is out of sight.
    public bool Merged
    {
        get
        {
            var config = plugin.Configuration;
            return config.ReskinEnabled && config.ReskinMainMenu.Enabled && config.ReskinScenario is { Enabled: true, InMenu: true };
        }
    }

    // What the main menu shows under the mouse.
    public string Tooltip => Current() is { } now ? $"{Lang.Of("Main Scenario")} ({now.Percent}%)" : Lang.Of("Main Scenario");

    public void Toggle()
    {
        if (!Plugin.KamiReady || Current() is not { } now)
            return;
        try
        {
            if (window is { Gone: false })
            {
                if (window.IsOpen) // else the game is still putting it away
                    window.Close();
                return;
            }
            // What you are doing now is unfolded; with the story finished, its last part.
            if (open.Count == 0)
                open.Add(now.Next?.Expansion ?? now.Expansions.Length - 1);
            height = HeightOf(now);
            subtitle = $"{now.Percent}%";
            // A new one each time: a closed one still holds on to its old title, which the game has freed.
            window?.Dispose();
            window = new ScenarioAddon
            {
                InternalName = Name,
                Title = Lang.Of("Main Scenario"),
                Subtitle = subtitle,
                Size = new Vector2(Wide, height),
                Expansions = now.Expansions.Length,
                Clicked = OnClick,
                Closing = () => boxes.PutBack(null),
            };
            window.Open();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ScenarioWindow: opening failed.");
        }
    }

    // Null: not known yet, or not logged in.
    private ScenarioState? Current()
    {
        if (Plugin.ObjectTable.LocalPlayer == null)
            return state = null;
        counting ??= Task.Run(() => new ScenarioCount(Plugin.DataManager.GetExcelSheet<LuminaScenario>(), Plugin.DataManager.GetExcelSheet<LuminaQuest>()));
        if (counting.IsFaulted)
            LogOnce(counting.Exception!, "ScenarioWindow: the list of main quests could not be read.");
        if (!counting.IsCompletedSuccessfully)
            return null;
        var now = Environment.TickCount64;
        var test = (ShowTest, TestPercent);
        if (state == null || now - readAt >= ReadEveryMs || test != testShown)
        {
            (readAt, testShown) = (now, test);
            state = counting.Result.Now(ShowTest ? counting.Result.MadeUp(TestPercent) : id => QuestManager.IsQuestComplete(id));
        }
        return state;
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("ScenarioWindow.OnUpdate");
        if (window is null or { Gone: true })
            return;
        try
        {
            if (!Merged || !Plugin.ClientState.IsLoggedIn)
            {
                if (window.IsOpen)
                    window.Close();
                return;
            }
            if (!window.Ready || Current() is not { } now) // nothing known while changing zones: it stays as it is
                return;
            var wanted = HeightOf(now);
            if (wanted != height)
            {
                height = wanted;
                window.SetWindowSize(Wide, height);
            }
            if (subtitle != $"{now.Percent}%")
                window.Subtitle = subtitle = $"{now.Percent}%";
            texts.NewFrame(NewTextsPerFrame);
            Draw(now, plugin.Configuration.ReskinScenario);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ScenarioWindow failed.");
        }
    }

    private float HeightOf(ScenarioState now)
    {
        var rows = now.Expansions.Length * (HeadHeight + Space) - Space;
        for (var e = 0; e < now.Expansions.Length; e++)
            if (open.Contains(e))
                rows += RowHeight * (now.Expansions[e].Parts.Length + (now.Next?.Expansion == e ? 1 : 0));
        return Top + rows + Below;
    }

    private void Draw(ScenarioState now, ScenarioLook look)
    {
        var holder = (AtkResNode*)window!.Holder!.Node;
        if (PixelSpace.Of(holder) is not { } at)
            return;
        boxes.Begin(holder, true);
        var line = Math.Clamp(look.Border, 0, 4);
        int right = at.X(Wide - Side);
        var y = Top;
        var questZone = window.Zones[^1];
        var questShown = false;
        for (var e = 0; e < now.Expansions.Length; e++)
        {
            var expansion = now.Expansions[e];
            var zone = window.Zones[e];
            Put(zone, Side, y, Wide - 2f * Side, HeadHeight);
            var head = Row($"head {e}", Side, HeadHeight, IsOver(zone) ? look.HoverColor : look.TitleColor);
            // How far it is, along the bottom of the bar.
            var thick = Math.Max(2, (int)MathF.Round(3f * at.Scale.Y));
            var far = expansion.Total == 0 ? 0 : (int)((long)(head.W - 2 * line) * expansion.Done / expansion.Total);
            boxes.Fill(at, $"z far {e}", new PixelBox(head.Left + line, head.Bottom - line - thick, head.Left + line + far, head.Bottom - line), look.BarColor);

            var unfolded = open.Contains(e);
            var side = Math.Max(6, (int)MathF.Round(10f * at.Scale.Y));
            var arrow = new PixelBox(head.Left + line + side / 2 + 2, (head.Top + head.Bottom - side) / 2, 0, 0);
            arrow = arrow with { Right = arrow.Left + side, Bottom = arrow.Top + side };
            boxes.Picture(at, $"arrow {e}", arrow, (side, unfolded, look.SignColor), () => DrawArrow(side, unfolded, look.SignColor), PixelTint.None);
            Words($"head {e}", head with { Left = arrow.Right }, expansion.Name, expansion.Done, expansion.Total, look.TextSize);
            y += HeadHeight;

            for (var p = 0; unfolded && p < expansion.Parts.Length; p++)
            {
                var part = expansion.Parts[p];
                Words($"part {e} {p}", Row($"part {e} {p}", Side + Indent, RowHeight, look.BackColor), part.Name, part.Done, part.Total, look.TextSize - 1);
                y += RowHeight;
                if (now.Next is not { } next || next.Expansion != e || next.Part != p)
                    continue;
                // The quest to do now.
                Put(questZone, Side + 2f * Indent, y, Wide - 2f * Side - 2f * Indent, RowHeight);
                questShown = true;
                var quest = Row("quest", Side + 2f * Indent, RowHeight, IsOver(questZone) ? look.HoverColor : look.BackColor);
                var small = Math.Max(8, (int)MathF.Round(16f * at.Scale.Y));
                var mark = new PixelBox(quest.Left + line + 3, (quest.Top + quest.Bottom - small) / 2, quest.Left + line + 3 + small, (quest.Top + quest.Bottom - small) / 2 + small);
                boxes.Picture(at, "mark", mark, (small, look.MarkColor), () => MenuSigns.Draw(2, small, look.MarkColor), PixelTint.None);
                boxes.Label(at, "quest", $"Lv. {next.Level}  {next.Name}", quest with { Left = mark.Right }, look.TextSize - 1, look.Font, look.Bold, look.TextColor, PixelTint.None, TextGap);
                y += RowHeight;
            }
            y += Space;
        }
        if (!questShown)
            questZone.IsVisible = false;
        boxes.End();

        // The line below is shared with the next row.
        PixelBox Row(string id, float from, float high, Vector4 back)
        {
            var box = new PixelBox(at.X(from), at.Y(y), right, at.Y(y + high) + line);
            boxes.Box(at, id, box, line, back, look.LineColor);
            return box;
        }

        void Words(string id, PixelBox box, string name, int done, int total, int size)
        {
            // 100% (242/242), the numbers of all rows below each other.
            int count = right - (int)MathF.Round(CountWide * at.Scale.X), percent = count - (int)MathF.Round(PercentWide * at.Scale.X);
            boxes.Label(at, id, name, box with { Right = percent }, size, look.Font, look.Bold, look.TextColor, PixelTint.None, TextGap);
            boxes.Label(at, id + " count", $"({done}/{total})", box with { Left = count }, size, look.Font, look.Bold, look.TextColor with { W = look.TextColor.W * 0.65f }, PixelTint.None, NumberGap);
            boxes.Label(at, id + " percent", $"{ScenarioState.PercentOf(done, total)}%", box with { Left = percent, Right = count }, size, look.Font, look.Bold, look.TextColor, PixelTint.None, NumberGap, AlignmentType.Right);
        }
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

    private void OnClick(int index)
    {
        if (state is not { } now)
            return;
        if (index < now.Expansions.Length)
        {
            if (!open.Remove(index))
                open.Add(index);
        }
        else if (now.Next is { } next)
        {
            ShowQuest(next.Quest);
        }
    }

    // Accepted: the journal. Otherwise the map, with a flag where the quest starts.
    private void ShowQuest(uint id)
    {
        try
        {
            if (QuestManager.Instance()->IsQuestAccepted(id))
            {
                AgentQuestJournal.Instance()->Show();
                return;
            }
            if (Plugin.DataManager.GetExcelSheet<LuminaQuest>().GetRowOrDefault(id)?.IssuerLocation.ValueNullable is { } place && place.Map.RowId != 0)
                Plugin.GameGui.OpenMapWithMapLink(new MapLinkPayload(place.Territory.RowId, place.Map.RowId, (int)(place.X * 1000f), (int)(place.Z * 1000f)));
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ScenarioWindow: showing the quest failed.");
        }
    }

    // A triangle: to the right, or down when unfolded. 4 bytes per pixel (red, green, blue, alpha).
    public static byte[] DrawArrow(int side, bool down, Vector4 color)
    {
        const int fine = 4;
        var pixels = new byte[side * side * 4];
        for (var y = 0; y < side; y++)
        {
            for (var x = 0; x < side; x++)
            {
                var inside = 0;
                for (var i = 0; i < fine * fine; i++)
                {
                    var u = (x + (i % fine + 0.5f) / fine) / side;
                    var v = (y + (i / fine + 0.5f) / fine) / side;
                    var (along, across) = down ? (v, u) : (u, v);
                    if (along is >= 0.2f and <= 0.8f && MathF.Abs(across - 0.5f) <= (0.8f - along) / 0.6f * 0.5f)
                        inside++;
                }
                var at = (y * side + x) * 4;
                pixels[at] = (byte)MathF.Round(Math.Clamp(color.X, 0f, 1f) * 255f);
                pixels[at + 1] = (byte)MathF.Round(Math.Clamp(color.Y, 0f, 1f) * 255f);
                pixels[at + 2] = (byte)MathF.Round(Math.Clamp(color.Z, 0f, 1f) * 255f);
                pixels[at + 3] = (byte)MathF.Round(Math.Clamp(color.W, 0f, 1f) * 255f * inside / (fine * fine));
            }
        }
        return pixels;
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
