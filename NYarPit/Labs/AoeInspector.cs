using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using NYarPit.Windows;

namespace NYarPit;

// Only in the development copy. Inspector > "AoE markers": the effects the game draws on the ground where an attack will hit
// (vfx/omen/..., sheet Omen). Step 1 of a reskin of them: can we find them, and what do size, color and time do while a cast runs?
// One HOOK that only listens, and only while the inspector is switched on: on the function that makes such an effect. It gets everything
// unchanged. After that the marker is read once per frame, by way of Windows, which answers "no" for freed memory instead of crashing the game.
// Reads only, except for the COLOR TEST (owner agreed, 2026-12-20; off at first): the color of a marker the game has just made, before it starts.
// And except for the FILLING TEST, see below.
// The game reads the color once at the start. Nothing to put back: a marker goes away with its attack, and the next one is made new.
public sealed unsafe class AoeInspector : IDisposable
{
    private const int MostHistory = 200;

    // From the library Pictomancy (Splatoon, BossMod), checked in the game's code (notes/aoe-markers.md).
    private const string EndSignature = "E8 ?? ?? ?? ?? 4D 89 A4 DE ?? ?? ?? ??", MoveSignature = "E8 ?? ?? ?? ?? EB 19 48 8B 0B";
    private const int MostFills = 40;
    private const float Smallest = 0.02f;
    private const string MakeSignature = "E8 ?? ?? ?? ?? 48 8B D8 48 8D 95";
    private const int InstanceAt = 0x1B8; // in what the function gives back
    // In the instance. State, lowest bit: still has to start. Running: the number of the effect while it is there, 0 after the game took it away.
    // Matrix: three sides (turn and size) and the place. Owner: points back to what the function gave, at OwnerOf in there.
    private const int OwnerAt = 0x10, MatrixAt = 0x20, OwnerOf = 0x1B0;
    private const int RunningAt = 0x60, TimesAt = 0x70, ColorAt = 0xA0, StateAt = 0xC4;

    private delegate nint MakeEffect(byte* path, nint start, byte a3, byte a4, float x, float y, float z, float wide, float high, float deep, float angle, float duration, int a13);

    private sealed record Made(nint Address, string Path, DateTime When, Vector3 Position, Vector3 Size, float Angle, float Duration, int Kinds, bool Colored, Fill? Fill);

    // One marker, from the moment it was made to the last frame it was there.
    private sealed class Marker
    {
        public required Made Made;
        public nint Instance;
        public string Cast = "";
        public ulong Caster;
        public Fill? Fill;
        public bool CastOver; // finished or broken off, the marker itself can be there a little longer
        public bool Round, Long; // how it can grow: to all sides, or only its length
        public float Filled;
        public DateTime Last;
        public Vector4 StartColor, Color;
        public Vector2 Times;
        public float MostAlpha, CastAtStart = -1, CastAtEnd = -1, CastTotal;
        public int Changes; // how often the color changed while it was there
    }

    private readonly Hook<MakeEffect>? hook;
    private readonly ConcurrentQueue<Made> made = [];
    private readonly Dictionary<nint, Marker> now = [];
    private readonly List<string> history = [];
    private readonly Dictionary<string, int> others = []; // effects made by the same function that are no AoE markers
    private readonly List<nint> gone = [];
    private bool running, coloring;
    private Vector4 color = new(0.2f, 1f, 0.2f, 1f);
    private float strength = 2f;
    private bool filling;
    private Vector4 fillColor = new(1f, 0.25f, 0.15f, 1f);
    private float fillStrength = 2f;
    private readonly delegate* unmanaged<nint, void> endEffect;
    private readonly delegate* unmanaged<nint, nint, void> moveEffect;
    private int calls;
    private string problem = "";

    public AoeInspector()
    {
        try
        {
            hook = Hooks.Find<MakeEffect>(MakeSignature, OnMake); // switched on by Start
            endEffect = (delegate* unmanaged<nint, void>)Plugin.SigScanner.ScanText(EndSignature);
            moveEffect = (delegate* unmanaged<nint, nint, void>)Plugin.SigScanner.ScanText(MoveSignature);
        }
        catch (Exception ex)
        {
            problem = "The game's function was not found, see /xllog.";
            Plugin.Log.Error(ex, "AoeInspector: no hook.");
        }
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        running = false;
        Plugin.Framework.Update -= OnUpdate;
        try
        {
            hook?.Disable();
            EndAllFills();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "AoeInspector: our own markers could not be taken away.");
        }
        hook?.Dispose();
    }

    private nint OnMake(byte* path, nint start, byte a3, byte a4, float x, float y, float z, float wide, float high, float deep, float angle, float duration, int a13)
    {
        var address = hook!.Original(path, start, a3, a4, x, y, z, wide, high, deep, angle, duration, a13);
        try
        {
            Interlocked.Increment(ref calls);
            if (address != 0 && Marshal.PtrToStringUTF8((nint)path) is { } name)
            {
                var instance = *(nint*)(address + InstanceAt);
                var omen = instance != 0 && name.Contains("vfx/omen/", StringComparison.Ordinal);
                var ours = coloring && omen;
                if (ours)
                    *(Vector4*)(instance + ColorAt) = Times(color, strength);
                var fill = omen ? MakeFill(path, start, a3, a4, x, y, z, wide, high, deep, angle, duration, a13) : null;
                made.Enqueue(new Made(address, name, DateTime.Now, new Vector3(x, y, z), new Vector3(wide, high, deep), angle, duration, a13, ours, fill));
            }
        }
        catch
        {
            // The game goes on with its own marker.
        }
        return address;
    }

    private void Start()
    {
        EndAllFills();
        now.Clear();
        others.Clear();
        calls = 0;
        hook?.Enable();
        running = hook != null;
        Plugin.Log.Information($"AoeInspector: {(running ? "started" : "cannot start")}.");
    }

    private void Stop()
    {
        running = false;
        hook?.Disable();
        EndAllFills();
        foreach (var address in now.Keys.ToArray())
            End(address);
        Plugin.Log.Information($"AoeInspector: stopped. {calls} effects made, others than AoE markers: {string.Join(", ", others.OrderByDescending(o => o.Value).Take(40).Select(o => $"{o.Key} x{o.Value}"))}");
    }

    private void OnUpdate(IFramework framework)
    {
        if (!running)
            return;
        using var measured = SpeedTest.Of("AoeInspector.OnUpdate");
        try
        {
            while (made.TryDequeue(out var one))
            {
                End(one.Address); // the same memory, used again
                if (!one.Path.Contains("vfx/omen/", StringComparison.Ordinal))
                    others[one.Path] = others.GetValueOrDefault(one.Path) + 1;
                else if (Read(one.Address + InstanceAt, out nint instance) && instance != 0 && Read(instance + ColorAt, out Vector4 start))
                    now[one.Address] = new Marker { Made = one, Instance = instance, Last = DateTime.Now, StartColor = start, Color = start, Fill = one.Fill };
                else
                    EndFill(one.Fill);
            }

            gone.Clear();
            foreach (var (address, marker) in now)
                if (Look(address, marker))
                    Grow(marker);
                else
                    gone.Add(address);
            foreach (var address in gone)
                End(address);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "AoeInspector: stopped by an error.");
            problem = $"Stopped: {ex.GetType().Name}: {ex.Message}";
            running = false;
            hook?.Disable();
            EndAllFills();
        }
    }

    // ---- FILLING TEST (owner agreed, 2026-12-20; off at first). A second marker of OURS on top of the game's: same file, same start data, that grows
    // during the cast. Ended with the game's own function; the game then frees the memory itself (it deletes every effect that is not alive any more,
    // each frame). So ours can be gone at any time: StillOurs before every use.

    private sealed class Fill
    {
        public nint Address, Instance, Table;
        public long Number; // of the running effect, 0 until it has started
    }

    private static Vector4 Times(Vector4 tint, float by) => new(tint.X * by, tint.Y * by, tint.Z * by, tint.W);

    // Right after the game made its marker, on the main thread only.
    private Fill? MakeFill(byte* path, nint start, byte a3, byte a4, float x, float y, float z, float wide, float high, float deep, float angle, float duration, int a13)
    {
        if (!filling || endEffect == null || moveEffect == null || now.Count >= MostFills || !Plugin.Framework.IsInFrameworkUpdateThread)
            return null;
        var address = hook!.Original(path, start, a3, a4, x, y, z, wide, high, deep, angle, duration, a13);
        if (address == 0)
            return null;
        var instance = *(nint*)(address + InstanceAt);
        if (instance == 0)
            return null; // nothing to see, the game cleans it up
        var sides = (Vector4*)(instance + MatrixAt);
        sides[0] *= Smallest;
        sides[2] *= Smallest;
        *(Vector4*)(instance + ColorAt) = Times(fillColor, fillStrength);
        return new Fill { Address = address, Instance = instance, Table = *(nint*)address };
    }

    private static bool StillOurs(Fill fill)
    {
        if (!Read(fill.Address, out nint table) || table != fill.Table || !Read(fill.Address + InstanceAt, out nint instance) || instance != fill.Instance
            || !Read(instance + OwnerAt, out nint owner) || owner != fill.Address + OwnerOf || !Read(instance + StateAt, out byte state) || !Read(instance + RunningAt, out long number))
            return false;
        if (number == 0)
            return fill.Number == 0 && (state & 1) != 0; // still has to start
        if (fill.Number == 0)
            fill.Number = number;
        return fill.Number == number;
    }

    private void EndFill(Fill? fill)
    {
        if (fill != null && endEffect != null && StillOurs(fill))
            endEffect(fill.Address);
    }

    private void Grow(Marker marker)
    {
        if (marker.Fill is not { } fill)
            return;
        // Nobody casts it, or a shape that cannot grow from the enemy outwards (rings, crosses): no filling.
        var known = marker.CastTotal > 0;
        if (known ? !marker.Round && !marker.Long : (DateTime.Now - marker.Made.When).TotalSeconds > 0.3)
        {
            marker.Fill = null;
            EndFill(fill);
            return;
        }
        if (!known)
            return;
        if (!StillOurs(fill))
        {
            marker.Fill = null;
            return;
        }

        // Place, turn and size of the game's marker, with the sides made shorter. The game wants it at an address that can be divided by 16.
        var room = stackalloc byte[64 + 16];
        var matrix = (Vector4*)(((nint)room + 15) & ~15);
        if (!Read(marker.Instance + MatrixAt, (byte*)matrix, 64))
            return;
        var part = Math.Clamp(marker.CastAtEnd / marker.CastTotal, Smallest, 1);
        if (marker.Round)
            matrix[0] *= part;
        matrix[2] *= part;
        marker.Filled = part;
        moveEffect(fill.Instance, (nint)matrix);

        // At the end of the cast the game's marker fades at once, but stays alive 0.1 s more. Ours would be left alone on the ground.
        if (marker.CastOver)
        {
            marker.Fill = null;
            EndFill(fill);
        }
    }

    private void EndAllFills()
    {
        while (made.TryDequeue(out var one))
            EndFill(one.Fill);
        foreach (var marker in now.Values)
        {
            EndFill(marker.Fill);
            marker.Fill = null;
        }
    }

    // False: it is gone.
    private static bool Look(nint address, Marker marker)
    {
        if (!Read(address + InstanceAt, out nint instance) || instance != marker.Instance || !Read(instance + StateAt, out byte state) || !Read(instance + RunningAt, out long number) || (state & 1) == 0 && number == 0
            || !Read(instance + ColorAt, out Vector4 color) || !Read(instance + TimesAt, out Vector2 times))
            return false;
        if (color != marker.Color)
            marker.Changes++;
        marker.Color = color;
        marker.Times = times;
        marker.MostAlpha = Math.Max(marker.MostAlpha, color.W);
        marker.Last = DateTime.Now;
        FindCast(marker);
        return true;
    }

    // Who casts something with this marker, the nearest one if there are more.
    private static void FindCast(Marker marker)
    {
        IBattleChara? nearest = null;
        var distance = float.MaxValue;
        foreach (var one in Plugin.ObjectTable)
        {
            if (one is not IBattleChara { IsCasting: true } caster || marker.Caster != 0 && caster.GameObjectId != marker.Caster || !OmensOf(caster.CastActionId).Any(o => o != "" && marker.Made.Path.Contains($"/{o}.", StringComparison.Ordinal)))
                continue;
            var away = Vector3.Distance(caster.Position, marker.Made.Position);
            if (away >= distance)
                continue;
            distance = away;
            nearest = caster;
        }
        if (nearest == null)
        {
            marker.CastOver = marker.Caster != 0;
            return;
        }

        if (marker.CastAtStart < 0)
        {
            marker.CastAtStart = nearest.CurrentCastTime;
            var action = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(nearest.CastActionId);
            marker.Caster = nearest.GameObjectId; // the same one from now on
            // 2, 12 and 13 seen in a duty (circle, rectangle, cone), the others by the names of their markers. Not 10 and 11 (rings, crosses).
            marker.Round = action?.CastType is 2 or 3 or 5 or 7 or 13;
            marker.Long = action?.CastType is 4 or 12;
            marker.Cast = action == null ? "?" : Text($"{action.Value.Name.ExtractText()} [{nearest.CastActionId}] by {(nearest is IPlayerCharacter ? "a player" : nearest.Name.TextValue)}, shape {action.Value.CastType}, range {action.Value.EffectRange}, width {action.Value.XAxisModifier}");
        }
        marker.CastAtEnd = nearest.CurrentCastTime;
        marker.CastTotal = nearest.TotalCastTime;
        marker.CastOver = marker.CastTotal > 0 && marker.CastAtEnd >= marker.CastTotal;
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
        EndFill(marker.Fill);
        var line = $"{marker.Made.When:HH:mm:ss.fff} {Describe(marker)}";
        history.Add(line);
        if (history.Count > MostHistory)
            history.RemoveAt(0);
        Plugin.Log.Information("AoeInspector: " + line);
    }

    private static string Describe(Marker m)
        => Text($"{m.Made.Path.Split('/')[^1]} | there {(m.Last - m.Made.When).TotalSeconds:0.00} s, asked for {m.Made.Duration:0.00}, times {m.Times.X:0.00} {m.Times.Y:0.00}, kinds {m.Made.Kinds} | at {Of(m.Made.Position)} size {Of(m.Made.Size)} turned {m.Made.Angle * 180 / MathF.PI:0}")
           + Text($" | color{(m.Made.Colored ? " (ours)" : "")} {Of(m.StartColor)} > {Of(m.Color)}, changed {m.Changes}x, most alpha {m.MostAlpha:0.00} | ")
           + (m.Filled > 0 ? Text($"filled to {m.Filled:0.00} | ") : "")
           + (m.Cast == "" ? "no cast found" : Text($"{m.Cast}, cast {m.CastAtStart:0.00} > {m.CastAtEnd:0.00} of {m.CastTotal:0.00} s"));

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
        ImGui.TextWrapped("Start it, close or minimize this window if you like, and stand near enemies that show AoE markers. " +
                          "Every marker that disappears is added to the list below and to the log.");
        if (hook != null && ImGui.Button(running ? "Stop##aoe" : "Start##aoe"))
        {
            if (running)
                Stop();
            else
                Start();
        }
        ImGui.SameLine();
        if (ImGui.Button("Copy the list##aoe"))
            ImGui.SetClipboardText(string.Join("\n", history));
        ImGui.SameLine();
        if (ImGui.Button("Clear##aoe"))
            history.Clear();

        Theme.Check("Color test: give new AoE markers this color (only after Start)##aoe", ref coloring);
        if (coloring)
        {
            ImGui.ColorEdit4("Color##aoe", ref color);
            ImGui.SliderFloat("Strength##aoe", ref strength, 0.5f, 5f, "%.1f");
            ImGui.TextWrapped("It tints the game's own orange picture, so the result can look different from the color here. More strength: brighter.");
        }

        Theme.Check("Filling test: a marker of our own grows during the cast (only after Start)##aoe", ref filling);
        if (filling)
        {
            ImGui.ColorEdit4("Filling color##aoe", ref fillColor);
            ImGui.SliderFloat("Filling strength##aoe", ref fillStrength, 0.5f, 5f, "%.1f");
        }

        if (problem != "")
            ImGui.TextWrapped(problem);
        if (running)
            ImGui.TextDisabled($"{calls} effects made since the start, {others.Count} kinds of them no AoE markers. {now.Count} markers now, {history.Count} in the list.");

        foreach (var marker in now.Values.Take(60))
            ImGui.TextWrapped("NOW " + Describe(marker));
        ImGui.Separator();
        for (var i = history.Count - 1; i >= 0 && i >= history.Count - 60; i--)
            ImGui.TextWrapped(history[i]);
    }
}
