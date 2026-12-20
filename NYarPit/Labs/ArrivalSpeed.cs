using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace NYarPit;

// Only in the development copy: one line in the log after each arrival somewhere, with how smooth the first seconds were and how much of that was the
// Popoto Scaler. Made because a Lalafell village was slow for a few seconds (owner, 2026-12-20). Only measures.
public sealed class ArrivalSpeed : IDisposable
{
    private const double Seconds = 15;

    private readonly Plugin plugin;
    private readonly List<double> frames = [];
    private bool wasLoading, measuring;
    private long started, last;

    public ArrivalSpeed(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose() => Plugin.Framework.Update -= OnUpdate;

    private void OnUpdate(IFramework framework)
    {
        var loading = Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51];
        var now = Stopwatch.GetTimestamp();
        if (loading)
            measuring = false;
        else if (wasLoading)
        {
            measuring = true;
            started = now;
            frames.Clear();
            plugin.PopotoScaler.ResetSpeed();
        }
        else if (measuring)
        {
            frames.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
            if (Stopwatch.GetElapsedTime(started, now).TotalSeconds >= Seconds)
            {
                measuring = false;
                Write();
            }
        }
        wasLoading = loading;
        last = now;
    }

    private void Write()
    {
        var popoto = plugin.PopotoScaler;
        var perSecond = new List<string>();
        var (time, count) = (0.0, 0);
        foreach (var frame in frames)
        {
            time += frame;
            count++;
            if (time < 1000)
                continue;
            perSecond.Add((count * 1000 / time).ToString("0", CultureInfo.InvariantCulture));
            (time, count) = (0, 0);
        }
        Plugin.Log.Information(string.Create(CultureInfo.InvariantCulture,
            $"ArrivalSpeed: zone {Plugin.ClientState.TerritoryType}, Popoto Scaler {(plugin.Configuration.PopotoScaler.Enabled ? $"ON {plugin.Configuration.PopotoScaler.Percent}%" : "off")}. FPS per second: {string.Join(" ", perSecond)}. Slowest frame {frames.Max():0} ms. ")
            + string.Create(CultureInfo.InvariantCulture, $"Scaler: {popoto.Count} models, {popoto.Writes} sizes written, {popoto.TotalMs:0.0} ms in all, slowest frame {popoto.SlowestMs:0.00} ms."));
    }
}
