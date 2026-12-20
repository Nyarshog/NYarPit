using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace NYarPit;

// READ-ONLY, only in the development copy. Inspector > "AoE markers": a line for each marker that disappeared, also for the kinds that the feature
// leaves alone. May stay on while playing (owner, 2026-12-20): it goes on after a reload, and writes to a file of its own, because Dalamud's log only
// goes back a few hours. No names of players in it. Finding and following them is done by Hud/AoeMarkers.cs.
public sealed class AoeInspector : IDisposable
{
    private const int MostHistory = 200;

    private const long LargestFile = 20_000_000;

    private readonly AoeMarkers markers;
    private readonly Configuration config;
    private StreamWriter? file;
    private readonly List<string> history = [];

    public static string FilePath => Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "aoe-markers.log");

    public AoeInspector(AoeMarkers markers, Configuration config)
    {
        this.markers = markers;
        this.config = config;
        markers.Ended += OnEnded;
        markers.Problem += Write;
        if (config.AoeInspectorOn)
            Watch(true);
    }

    public void Dispose()
    {
        Watch(false);
        markers.Ended -= OnEnded;
        markers.Problem -= Write;
    }

    private void Watch(bool on)
    {
        if (markers.Watched == on)
            return;
        markers.Watched = on;
        Write(on ? "started" : $"stopped. {markers.Calls} effects made, others than AoE markers: {string.Join(", ", markers.Others.OrderByDescending(o => o.Value).Take(40).Select(o => $"{o.Key} x{o.Value}"))}");
        if (on)
            return;
        file?.Dispose();
        file = null;
    }

    private void Write(string line)
    {
        try
        {
            if (file == null)
            {
                if (new FileInfo(FilePath) is { Exists: true, Length: > LargestFile })
                    File.Move(FilePath, FilePath + ".old", true);
                file = new StreamWriter(new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
            }
            file.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}");
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "AoeInspector: could not write to its file.");
        }
    }

    // The situations that are hard to make happen on purpose.
    private static string Situation(AoeMarkers.Marker marker)
    {
        var words = new List<string> { $"zone {Plugin.ClientState.TerritoryType}" };
        if (marker.Caster != 0)
        {
            var caster = Plugin.ObjectTable.SearchById(marker.Caster);
            if (caster == null || caster.IsDead)
                words.Add(caster == null ? "CASTER GONE" : "CASTER DEAD");
            if (marker.CastAtEnd < marker.CastTotal - 0.1f)
                words.Add("BROKEN OFF");
        }
        if (Plugin.ObjectTable.LocalPlayer is { IsDead: true })
            words.Add("PLAYER DEAD");
        return string.Join(", ", words);
    }

    private void OnEnded(AoeMarkers.Marker marker)
    {
        if (!markers.Watched)
            return;
        var line = $"{marker.Made.When:HH:mm:ss.fff} {Describe(marker)} | {Situation(marker)}";
        history.Add(line);
        if (history.Count > MostHistory)
            history.RemoveAt(0);
        Write(line);
    }

    private static string Describe(AoeMarkers.Marker m)
        => Text($"{m.Made.Path.Split('/')[^1]} ({m.Made.Shape}) | there {(m.Last - m.Made.When).TotalSeconds:0.00} s, asked for {m.Made.Duration:0.00}, times {m.Times.X:0.00} {m.Times.Y:0.00}, kinds {m.Made.Kinds} | at {Of(m.Made.Position)} size {Of(m.Made.Size)} turned {m.Made.Angle * 180 / MathF.PI:0}")
           + Text($" | color{(m.Made.Colored ? " (ours)" : "")} {Of(m.StartColor)} > {Of(m.Color)}, changed {m.Changes}x | ")
           + (m.Filled > 0 ? Text($"filled to {m.Filled:0.00} | ") : "")
           + (m.Cast == "" ? "no cast found" : Text($"{m.Cast}, cast {m.CastAtStart:0.00} > {m.CastAtEnd:0.00} of {m.CastTotal:0.00} s"));

    private static string Of(Vector3 v) => Text($"{v.X:0.0} {v.Y:0.0} {v.Z:0.0}");
    private static string Of(Vector4 v) => Text($"{v.X:0.00} {v.Y:0.00} {v.Z:0.00} {v.W:0.00}");
    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    public void Draw()
    {
        ImGui.TextWrapped("May stay on while you play, also after a reload or restart. Every marker that disappears is added to the list below and to the file aoe-markers.log in the plugin's folder. Color and filling: Experimental > AoE Markers.");
        if (ImGui.Button(markers.Watched ? "Stop##aoe" : "Start##aoe"))
        {
            config.AoeInspectorOn = !markers.Watched;
            config.Save();
            Watch(config.AoeInspectorOn);
        }
        ImGui.SameLine();
        if (ImGui.Button("Copy the list##aoe"))
            ImGui.SetClipboardText(string.Join("\n", history));
        ImGui.SameLine();
        if (ImGui.Button("Clear##aoe"))
            history.Clear();

        if (markers.Failed)
            ImGui.TextWrapped("AoeMarkers could not start or was stopped by an error, see /xllog.");
        if (markers.Watched)
            ImGui.TextDisabled($"{markers.Calls} effects made, {markers.Others.Count} kinds of them no AoE markers. {markers.Now.Count} markers now, {history.Count} in the list.");

        foreach (var marker in markers.Now.Values.Take(60))
            ImGui.TextWrapped("NOW " + Describe(marker));
        ImGui.Separator();
        for (var i = history.Count - 1; i >= 0 && i >= history.Count - 60; i--)
            ImGui.TextWrapped(history[i]);
    }
}
