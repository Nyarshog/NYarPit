using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using NYarPit.Windows;
using World = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.World;

namespace NYarPit;

// READ-ONLY, only in the development copy. Inspector > "AoE markers": the effects the game draws on the ground where an attack will hit
// (vfx/omen/..., sheet Omen). Step 1 of a reskin of them: can we find them, and what do size, color and time do while a cast runs?
// Goes through the game's scene (World and what hangs in it) once per frame, only while it is switched on. No hook.
// Memory is read by way of Windows, which answers "no" for freed memory instead of crashing the game.
public sealed unsafe class AoeInspector : IDisposable
{
    private const int MostObjects = 20000, MostDepth = 8, MostHistory = 200;

    // One marker, from the first frame it was seen to the last.
    private sealed class Marker
    {
        public string Path = "", Cast = "";
        public DateTime First, Last;
        public Vector3 Position, StartScale, Scale;
        public Vector4 StartColor, Color, InnerColor;
        public float Speed, Turn, MostAlpha, CastAtStart = -1, CastAtEnd = -1, CastTotal;
        public int Changes; // how often the color changed while it was there
        public bool Visible;
    }

    private readonly Dictionary<nint, Marker> now = [];
    private readonly List<string> history = [];
    private readonly Dictionary<nint, bool> effectKinds = []; // by the address of an object's function table: is it an effect?
    private readonly HashSet<nint> seen = [];
    private readonly List<nint> gone = [];
    private bool running, everything;
    private int objects, effects;
    private string problem = "";

    public AoeInspector() => Plugin.Framework.Update += OnUpdate;

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        running = false;
    }

    private void OnUpdate(IFramework framework)
    {
        if (!running)
            return;
        using var measured = SpeedTest.Of("AoeInspector.OnUpdate");
        try
        {
            objects = effects = 0;
            seen.Clear();
            var world = World.Instance();
            if (world != null && Read((nint)world, out World top))
                Walk((nint)top.ChildObject, 0);

            gone.Clear();
            foreach (var address in now.Keys)
                if (!seen.Contains(address))
                    gone.Add(address);
            foreach (var address in gone)
                End(address);
            problem = "";
        }
        catch (Exception ex)
        {
            running = false;
            problem = $"Stopped: {ex.GetType().Name}: {ex.Message}";
            Plugin.Log.Error(ex, "AoeInspector: stopped.");
        }
    }

    // The objects beside each other form a ring.
    private void Walk(nint first, int depth)
    {
        var at = first;
        while (at != 0 && objects < MostObjects)
        {
            objects++;
            if (!Read(at, out DrawObject found))
                return;
            if (IsEffect(at))
                Look(at);
            if (found.ChildObject != null && depth < MostDepth)
                Walk((nint)found.ChildObject, depth + 1);
            at = (nint)found.NextSiblingObject;
            if (at == first)
                return;
        }
    }

    // Asked from the game once per kind of object.
    private bool IsEffect(nint address)
    {
        if (!Read(address, out nint table) || table == 0)
            return false;
        if (!effectKinds.TryGetValue(table, out var effect))
            effectKinds[table] = effect = ((DrawObject*)address)->GetObjectType() == ObjectType.VfxObject;
        return effect;
    }

    private void Look(nint address)
    {
        effects++;
        if (!Read(address, out VfxObject effect))
            return;
        var path = PathOf(effect, out var innerColor);
        if (path == "" || !everything && !path.Contains("vfx/omen/", StringComparison.Ordinal))
            return;

        if (now.TryGetValue(address, out var marker) && marker.Path != path)
        {
            End(address); // the same memory, used again for another one
            marker = null;
        }
        seen.Add(address);
        var isNew = marker == null;
        if (marker == null)
            now[address] = marker = new Marker { Path = path, First = DateTime.Now, StartScale = effect.Scale, StartColor = effect.Color, Color = effect.Color };

        if (marker.Color != (Vector4)effect.Color)
            marker.Changes++;
        marker.Last = DateTime.Now;
        marker.Position = effect.Position;
        marker.Scale = effect.Scale;
        marker.Color = effect.Color;
        marker.InnerColor = innerColor;
        marker.Speed = effect.Speed;
        marker.MostAlpha = Math.Max(marker.MostAlpha, effect.Color.W);
        marker.Visible = ((DrawObject*)&effect)->IsVisible;
        var turn = effect.Rotation;
        marker.Turn = MathF.Atan2(2 * (turn.W * turn.Y + turn.X * turn.Z), 1 - 2 * (turn.Y * turn.Y + turn.X * turn.X)) * 180 / MathF.PI;
        FindCast(marker, isNew);
    }

    private static string PathOf(in VfxObject effect, out Vector4 color)
    {
        color = default;
        var instance = (nint)effect.VfxResourceInstance;
        if (instance == 0)
            return "";
        Read(instance + 0xA0, out color); // not in ClientStructs, the place is from the library Pictomancy
        if (!Read(instance + 8, out nint resource) || resource == 0 || !Read(resource + 24, out nint handle) || handle == 0)
            return "";

        // The file name: up to 15 letters right here, longer ones elsewhere.
        var name = handle + 72;
        if (!Read(name + 16, out long length) || !Read(name + 24, out long room) || length is <= 0 or > 300 || room < length)
            return "";
        var letters = name;
        if (room > 15 && !Read(name, out letters))
            return "";
        var bytes = stackalloc byte[(int)length];
        return Read(letters, bytes, (int)length) ? Encoding.UTF8.GetString(bytes, (int)length) : "";
    }

    // Who casts something with this marker, the nearest one if there are more.
    private static void FindCast(Marker marker, bool isNew)
    {
        IBattleChara? nearest = null;
        var distance = float.MaxValue;
        foreach (var one in Plugin.ObjectTable)
        {
            if (one is not IBattleChara { IsCasting: true } caster || !OmensOf(caster.CastActionId).Any(o => o != "" && marker.Path.Contains($"/{o}.", StringComparison.Ordinal)))
                continue;
            var away = Vector3.Distance(caster.Position, marker.Position);
            if (away >= distance)
                continue;
            distance = away;
            nearest = caster;
        }
        if (nearest == null)
            return;

        if (isNew || marker.CastAtStart < 0)
        {
            marker.CastAtStart = nearest.CurrentCastTime;
            var action = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(nearest.CastActionId);
            marker.Cast = action == null ? "?" : Text($"{action.Value.Name.ExtractText()} [{nearest.CastActionId}] by {(nearest is IPlayerCharacter ? "a player" : nearest.Name.TextValue)}, shape {action.Value.CastType}, range {action.Value.EffectRange}, width {action.Value.XAxisModifier}");
        }
        marker.CastAtEnd = nearest.CurrentCastTime;
        marker.CastTotal = nearest.TotalCastTime;
    }

    private static IEnumerable<string> OmensOf(uint action)
    {
        if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(action) is not { } row)
            yield break;
        if (row.Omen.ValueNullable is { } omen)
        {
            yield return omen.Path.ExtractText();
            yield return omen.PathAlly.ExtractText();
        }
        if (row.OmenAlt.ValueNullable is { } other)
        {
            yield return other.Path.ExtractText();
            yield return other.PathAlly.ExtractText();
        }
    }

    private void End(nint address)
    {
        if (!now.Remove(address, out var marker))
            return;
        var line = $"{marker.First:HH:mm:ss} {Describe(marker)}";
        history.Add(line);
        if (history.Count > MostHistory)
            history.RemoveAt(0);
        if (!everything) // all effects would flood the log
            Plugin.Log.Information("AoeInspector: " + line);
    }

    private static string Describe(Marker m)
    {
        var text = new StringBuilder();
        text.Append(Text($"{m.Path.Split('/')[^1]} | there {(m.Last - m.First).TotalSeconds:0.00} s | size {Of(m.StartScale)}"));
        if (m.Scale != m.StartScale)
            text.Append($" > {Of(m.Scale)}");
        text.Append(Text($" | at {Of(m.Position)} turned {m.Turn:0} | color {Of(m.StartColor)} > {Of(m.Color)}, changed {m.Changes}x, most alpha {m.MostAlpha:0.00}, inner {Of(m.InnerColor)} | speed {m.Speed:0.00}{(m.Visible ? "" : " | hidden")}"));
        text.Append(m.Cast == "" ? " | no cast found" : Text($" | {m.Cast}, cast {m.CastAtStart:0.00} > {m.CastAtEnd:0.00} of {m.CastTotal:0.00} s"));
        return text.ToString();
    }

    private static string Of(Vector3 v) => Text($"{v.X:0.0} {v.Y:0.0} {v.Z:0.0}");
    private static string Of(Vector4 v) => Text($"{v.X:0.00} {v.Y:0.00} {v.Z:0.00} {v.W:0.00}");
    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static bool Read<T>(nint address, out T value) where T : unmanaged
    {
        T read = default;
        var fine = Read(address, (byte*)&read, sizeof(T));
        value = fine ? read : default;
        return fine;
    }

    private static bool Read(nint address, byte* to, int length)
        => ReadProcessMemory(-1, address, to, length, out var count) && count == length; // -1: this program itself

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(nint process, nint address, byte* buffer, nint size, out nint read);

    public void Draw()
    {
        ImGui.TextWrapped("Read-only. Start it, close this window if you like, and stand near enemies that show AoE markers. " +
                          "Every marker that disappears is added to the list below and to the log.");
        if (ImGui.Button(running ? "Stop##aoe" : "Start##aoe"))
        {
            running = !running;
            now.Clear();
        }
        ImGui.SameLine();
        if (ImGui.Button("Copy the list##aoe"))
            ImGui.SetClipboardText(string.Join("\n", history));
        ImGui.SameLine();
        if (ImGui.Button("Clear##aoe"))
            history.Clear();
        ImGui.SameLine();
        if (Theme.Check("All effects, not only AoE markers (not in the log)", ref everything))
            now.Clear();

        if (problem != "")
            ImGui.TextWrapped(problem);
        if (running)
            ImGui.TextDisabled($"{objects} objects in the scene, {effects} effects, {now.Count} shown here.");

        foreach (var marker in now.Values.Take(60))
            ImGui.TextWrapped("NOW " + Describe(marker));
        ImGui.Separator();
        for (var i = history.Count - 1; i >= 0 && i >= history.Count - 60; i--)
            ImGui.TextWrapped(history[i]);
    }
}
