using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace NYarPit;

// READ-ONLY, only in the development copy. Inspector > "AoE markers": a line for each marker that disappeared, also for the kinds that the feature
// leaves alone. Finding and following them is done by Hud/AoeMarkers.cs.
public sealed class AoeInspector : IDisposable
{
    private const int MostHistory = 200;

    private readonly AoeMarkers markers;
    private readonly List<string> history = [];

    public AoeInspector(AoeMarkers markers)
    {
        this.markers = markers;
        markers.Ended += OnEnded;
    }

    public void Dispose()
    {
        markers.Watched = false;
        markers.Ended -= OnEnded;
    }

    private void OnEnded(AoeMarkers.Marker marker)
    {
        if (!markers.Watched)
            return;
        var line = $"{marker.Made.When:HH:mm:ss.fff} {Describe(marker)}";
        history.Add(line);
        if (history.Count > MostHistory)
            history.RemoveAt(0);
        Plugin.Log.Information("AoeInspector: " + line);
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
        ImGui.TextWrapped("Start it and stand near enemies that show AoE markers. Every marker that disappears is added to the list below and to the log. Color and filling: Experimental > AoE Markers.");
        if (ImGui.Button(markers.Watched ? "Stop##aoe" : "Start##aoe"))
        {
            markers.Watched = !markers.Watched;
            Plugin.Log.Information(markers.Watched ? "AoeInspector: started."
                : $"AoeInspector: stopped. {markers.Calls} effects made, others than AoE markers: {string.Join(", ", markers.Others.OrderByDescending(o => o.Value).Take(40).Select(o => $"{o.Key} x{o.Value}"))}");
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
