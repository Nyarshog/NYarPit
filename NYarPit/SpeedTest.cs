using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;

namespace SamplePlugin;

// Inspector > "Speed test", or /nyp speed: how long each part of our code takes per frame, and how much memory it uses up.
// Only measures: it writes nothing to the game and switches nothing off.
//
// A part is measured by this as the first line of a method:  using var measured = SpeedTest.Of("Class.Method");
// A part inside another part counts for itself only, not for the one around it.
// NOT in it: what the game needs to draw our pieces, and what Dalamud and KamiToolKit do around our code.
public sealed class SpeedTest : IDisposable
{
    private const double WaitSeconds = 3.0, MeasureSeconds = 10.0;

    private sealed class Total
    {
        public long Ticks, FrameTicks, SlowestTicks, Bytes;
        public int Calls;
    }

    public readonly ref struct Measured
    {
        private readonly string? name;
        private readonly long started, bytes, outerTicks, outerBytes;

        public Measured(string name)
        {
            this.name = name;
            outerTicks = insideTicks;
            outerBytes = insideBytes;
            insideTicks = insideBytes = 0;
            bytes = GC.GetAllocatedBytesForCurrentThread();
            started = Stopwatch.GetTimestamp();
        }

        public void Dispose()
        {
            if (name == null)
                return;
            var ticks = Stopwatch.GetTimestamp() - started;
            var used = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (measuring)
            {
                if (!Totals.TryGetValue(name, out var total))
                    Totals[name] = total = new Total();
                total.FrameTicks += ticks - insideTicks;
                total.Bytes += used - insideBytes;
                total.Calls++;
            }
            insideTicks = outerTicks + ticks;
            insideBytes = outerBytes + used;
        }
    }

    private static readonly Dictionary<string, Total> Totals = [];
    private static bool measuring;
    private static int mainThread;
    private static long insideTicks, insideBytes; // of the parts inside the one that runs now

    private readonly List<double> frames = [];
    private bool waiting;
    private long stepStarted, lastFrame, slowestOurs;
    private int cleanups, bigCleanups;
    private string report = "";

    public SpeedTest() => Plugin.Framework.Update += OnUpdate;

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        measuring = waiting = false;
    }

    // Costs next to nothing while no test runs.
    public static Measured Of(string name)
        => measuring && Environment.CurrentManagedThreadId == mainThread ? new Measured(name) : default;

    public void Start()
    {
        if (measuring)
            return;
        waiting = true;
        stepStarted = Stopwatch.GetTimestamp();
    }

    private void Stop() => measuring = waiting = false;

    // Once per frame, never inside a measured part: from here to here is one frame.
    private void OnUpdate(IFramework framework)
    {
        if (!waiting && !measuring)
            return;
        var now = Stopwatch.GetTimestamp();
        if (waiting)
        {
            if (Stopwatch.GetElapsedTime(stepStarted, now).TotalSeconds < WaitSeconds)
                return;
            waiting = false;
            Totals.Clear();
            frames.Clear();
            insideTicks = insideBytes = slowestOurs = 0;
            mainThread = Environment.CurrentManagedThreadId;
            cleanups = GC.CollectionCount(0);
            bigCleanups = GC.CollectionCount(2);
            stepStarted = lastFrame = now;
            measuring = true;
            return;
        }

        frames.Add(Milliseconds(now - lastFrame));
        lastFrame = now;
        var ours = 0L;
        foreach (var total in Totals.Values)
        {
            ours += total.FrameTicks;
            total.Ticks += total.FrameTicks;
            total.SlowestTicks = Math.Max(total.SlowestTicks, total.FrameTicks);
            total.FrameTicks = 0;
        }
        slowestOurs = Math.Max(slowestOurs, ours);

        if (Stopwatch.GetElapsedTime(stepStarted, now).TotalSeconds < MeasureSeconds)
            return;
        measuring = false;
        report = Report();
        Plugin.Log.Information(report);
        Plugin.ChatGui.Print("N'yar'pit speed test done: /nyp > Inspector > Speed test.");
    }

    private static double Milliseconds(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    private string Report()
    {
        var count = Math.Max(1, frames.Count);
        var average = frames.Sum() / count;
        var sorted = frames.Order().ToList();
        var slow = sorted[(int)(sorted.Count * 0.99)]; // 1 frame in 100 is slower than this
        var ours = Totals.Values.Sum(t => t.Ticks);
        var bytes = Totals.Values.Sum(t => t.Bytes);

        var text = new StringBuilder("Speed test\n");
        Line($"{1000.0 / Math.Max(0.001, average):0.0} FPS, {average:0.00} ms per frame, 1 in 100 slower than {slow:0.0} ms, slowest {sorted[^1]:0.0} ms, {count} frames");
        Line($"Our code: {Milliseconds(ours) / count:0.000} ms per frame, slowest frame {Milliseconds(slowestOurs):0.00} ms, memory {bytes / 1024.0 / count:0.0} KB per frame");
        Line($"Memory cleanups (game and all plugins): {GC.CollectionCount(0) - cleanups}, big ones {GC.CollectionCount(2) - bigCleanups}");
        text.AppendLine("ms per frame | slowest | KB per frame | calls per frame | part");
        foreach (var (name, total) in Totals.OrderByDescending(t => t.Value.Ticks))
            Line($"{Milliseconds(total.Ticks) / count:0.0000} | {Milliseconds(total.SlowestTicks):0.00} | {total.Bytes / 1024.0 / count:0.00} | {(double)total.Calls / count:0.0} | {name}");
        return text.ToString();

        void Line(FormattableString line) => text.AppendLine(line.ToString(CultureInfo.InvariantCulture));
    }

    public void Draw()
    {
        ImGui.TextWrapped("Measures all of N'yar'pit's code for 10 seconds, after a 3 second wait. It changes nothing. Keep doing the same thing while it runs. " +
                          "/nyp speed starts it too, for a test with this window closed.");
        if (!waiting && !measuring)
        {
            if (ImGui.Button("Start the speed test"))
                Start();
        }
        else
        {
            ImGui.Text(waiting ? "Starting in a moment..." : "Measuring...");
            if (ImGui.Button("Stop##speedtest"))
                Stop();
        }

        if (report == "")
            return;
        if (ImGui.Button("Copy the result##speedtest"))
            ImGui.SetClipboardText(report);
        ImGui.TextUnformatted(report);
    }
}
