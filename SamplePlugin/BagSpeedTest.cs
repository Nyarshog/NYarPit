using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;

namespace SamplePlugin;

// Inspector > "Bags speed test": what the open bags cost, and which part of it is ours. Writes nothing to the game: it only
// switches our own bag reskin off for a few seconds (not the settings).
//
// Paused: our pieces stay on screen but are no longer updated, so the difference to Full is our code and the difference to
// Game look is the drawing of our pieces.
public sealed unsafe class BagSpeedTest : IDisposable
{
    private enum Step { Idle, Full, Paused, SlotsOnly, GameLook, WaitForClose, Closed }

    private const double SettleSeconds = 1.0, MeasureSeconds = 4.0;

    private sealed class Result
    {
        public int Frames;
        public double Milliseconds;
        public readonly SortedDictionary<string, double> Parts = [];
        public readonly SortedDictionary<string, int> Counts = [];
    }

    private static Step step = Step.Idle;
    private static bool measuring;
    private static readonly Dictionary<Step, Result> Results = [];

    // Asked by BagSkin and HotbarReskin.
    public static bool Measuring => measuring;
    public static bool Paused => step == Step.Paused;
    public static bool SlotsOff => step is Step.GameLook or Step.WaitForClose;
    public static bool RestOff => step is Step.SlotsOnly or Step.GameLook or Step.WaitForClose;

    private long stepStarted, lastFrame;
    private string report = "";

    public BagSpeedTest() => Plugin.Framework.Update += OnUpdate;

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        step = Step.Idle;
        measuring = false;
    }

    // Around a part of our code. Costs next to nothing while no test runs.
    public static long Start() => measuring ? Stopwatch.GetTimestamp() : 0;

    public static void Stop(string part, long started)
    {
        if (started == 0 || !measuring || !Results.TryGetValue(step, out var result))
            return;
        result.Parts[part] = result.Parts.GetValueOrDefault(part) + Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    // How often something happens, shown per frame.
    public static void Count(string what)
    {
        if (measuring && Results.TryGetValue(step, out var result))
            result.Counts[what] = result.Counts.GetValueOrDefault(what) + 1;
    }

    private static bool BagsOpen()
    {
        foreach (var name in BagWindows.Frames)
        {
            var addon = BagWindows.Window(name);
            if (addon != null && addon->IsVisible)
                return true;
        }
        return false;
    }

    private void OnUpdate(IFramework framework)
    {
        if (step == Step.Idle)
            return;
        var now = Stopwatch.GetTimestamp();
        var open = BagsOpen();
        if (step == Step.WaitForClose)
        {
            if (!open)
                Go(Step.Closed);
            return;
        }
        if (open == (step == Step.Closed))
        {
            report = open ? "Stopped: the bags were opened again before the end." : "Stopped: the bags were closed too early.";
            Go(Step.Idle);
            return;
        }

        var seconds = Stopwatch.GetElapsedTime(stepStarted, now).TotalSeconds;
        if (measuring)
        {
            var result = Results[step];
            result.Frames++;
            result.Milliseconds += Stopwatch.GetElapsedTime(lastFrame, now).TotalMilliseconds;
            lastFrame = now;
            if (seconds < SettleSeconds + MeasureSeconds)
                return;
            if (step == Step.Closed)
            {
                report = Report();
                Plugin.Log.Information(report);
                Go(Step.Idle);
            }
            else
            {
                Go(step + 1);
            }
        }
        else if (seconds >= SettleSeconds)
        {
            Results[step] = new Result();
            lastFrame = now;
            measuring = true;
        }
    }

    private void Go(Step next)
    {
        measuring = false;
        step = next;
        stepStarted = Stopwatch.GetTimestamp();
    }

    private static string Report()
    {
        var text = new StringBuilder("Bags speed test\n");
        foreach (var (kind, name) in new[]
                 {
                     (Step.Full, "Open, everything on"), (Step.Paused, "Open, our code paused"), (Step.SlotsOnly, "Open, only our slots"),
                     (Step.GameLook, "Open, the game's look"), (Step.Closed, "Closed"),
                 })
        {
            var result = Results[kind];
            var frame = result.Milliseconds / Math.Max(1, result.Frames);
            text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{name}: {1000.0 / Math.Max(0.001, frame):0.0} FPS, {frame:0.000} ms per frame"));
            foreach (var (part, total) in result.Parts.OrderByDescending(p => p.Value))
                text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"    {part}: {total / Math.Max(1, result.Frames):0.000} ms"));
            foreach (var (what, total) in result.Counts)
                text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"    {what}: {(double)total / Math.Max(1, result.Frames):0.0} per frame"));
        }
        return text.ToString();
    }

    public void Draw()
    {
        ImGui.TextWrapped("Open your bags, stand still somewhere quiet, then start. It takes about 25 seconds: leave the mouse and the game alone, and close the bags when it asks.");
        if (step == Step.Idle)
        {
            if (BagsOpen())
            {
                if (ImGui.Button("Start the bags speed test"))
                {
                    Results.Clear();
                    report = "";
                    Go(Step.Full);
                }
            }
            else
            {
                ImGui.TextDisabled("Open your bags first.");
            }
        }
        else
        {
            ImGui.Text(step switch
            {
                Step.WaitForClose => "Now close your bags, and wait 5 more seconds.",
                Step.Closed => "Last part: bags closed...",
                _ => $"Measuring, part {(int)step} of 5...",
            });
            if (ImGui.Button("Stop"))
                Go(Step.Idle);
        }

        if (report == "")
            return;
        ImGui.TextUnformatted(report);
        if (ImGui.Button("Copy the result"))
            ImGui.SetClipboardText(report);
    }
}
