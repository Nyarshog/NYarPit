using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;

namespace NYarPit;

// Experimental > AoE Markers.
[Serializable]
public class AoeMarkerLook
{
    public bool Enabled { get; set; } = false;
    public bool Fill { get; set; } = true;
    public Vector4 FillColor { get; set; } = new(1f, 0.19f, 0.06f, 1f);
    public int FillBrightness { get; set; } = 100; // percent
    public bool Recolor { get; set; } = false;
    public Vector4 Color { get; set; } = new(0.2f, 0.75f, 0.1f, 1f);
    public int Brightness { get; set; } = 100;
}

// The effects the game draws on the ground where an attack will hit (vfx/omen/..., notes/aoe-markers.md), in another color, and filled in time with
// the cast. Only the plain shapes: others can mean something (stack, knockback). Never another shape, place or size, and never a marker that the
// game does not show.
// - Color: written right after the game made a marker, before it starts. Nothing to put back: a marker goes away with its attack.
// - Filling: a second marker of OURS on top, the same file and start data, that grows during the cast. Ended with the game's own function; the game
//   then frees the memory itself (it deletes every effect that is not alive any more, each frame). So ours can be gone at any time: StillOurs first.
// One hook, only on while this feature is on or the inspector (Labs/AoeInspector.cs) watches.
public sealed unsafe partial class AoeMarkers : IDisposable
{
    // From the library Pictomancy (Splatoon, BossMod), checked in the game's code.
    private const string MakeSignature = "E8 ?? ?? ?? ?? 48 8B D8 48 8D 95", EndSignature = "E8 ?? ?? ?? ?? 4D 89 A4 DE ?? ?? ?? ??", MoveSignature = "E8 ?? ?? ?? ?? EB 19 48 8B 0B";
    private const int InstanceAt = 0x1B8, OwnerOf = 0x1B0; // in what the function gives back
    // In the instance. Owner: points back to OwnerOf. Matrix: three sides (turn and size) and the place. Running: the number of the effect while it is
    // there, 0 after the game took it away. State, lowest bit: still has to start.
    private const int OwnerAt = 0x10, MatrixAt = 0x20, RunningAt = 0x60, TimesAt = 0x70, ColorAt = 0xA0, StateAt = 0xC4;
    private const int MostFills = 40;
    private const float Smallest = 0.02f;

    // About the color of the game's own pictures: ours is multiplied with it, so it is taken out first.
    private static readonly Vector3 PictureColor = new(1f, 0.75f, 0.4f);

    [GeneratedRegex(@"^(er_)?(general_1(bx?)?f|gl_fan\d+_1bx?f)$")]
    private static partial Regex RoundNames(); // circles and cones: grow to all sides
    [GeneratedRegex(@"^(er_)?general02x?f$")]
    private static partial Regex LongNames(); // rectangles: only get longer
    [GeneratedRegex(@"^((er_)?general_x02[ft]|gl_fan\d+_\d+af|gl_sircle_\d+(bf|at\d+)|er_sicle_\d+t|gl_circle\d+_o\dg)$")]
    private static partial Regex OtherNames(); // crosses and rings: only the color

    internal enum Shape { Unknown, Round, Long, Other }

    private delegate nint MakeEffect(byte* path, nint start, byte a3, byte a4, float x, float y, float z, float wide, float high, float deep, float angle, float duration, int a13);

    internal sealed record Made(nint Address, string Path, DateTime When, Vector3 Position, Vector3 Size, float Angle, float Duration, int Kinds, Shape Shape, bool Colored, Fill? Fill);

    internal sealed class Fill
    {
        public nint Address, Instance, Table;
        public long Number; // of the running effect, 0 until it has started
    }

    // One marker, from the moment it was made to the last frame it was there.
    internal sealed class Marker
    {
        public required Made Made;
        public nint Instance;
        public string Cast = ""; // only for the inspector
        public ulong Caster;
        public Fill? Fill;
        public bool CastOver; // finished or broken off, the marker itself can be there a little longer
        public float Filled;
        public DateTime Last;
        public Vector4 StartColor, Color;
        public Vector2 Times;
        public float CastAtStart = -1, CastAtEnd = -1, CastTotal;
        public int Changes; // how often the color changed while it was there
    }

    private readonly Plugin plugin;
    private readonly Hook<MakeEffect>? hook;
    private readonly delegate* unmanaged<nint, void> endEffect;
    private readonly delegate* unmanaged<nint, nint, void> moveEffect;
    private readonly ConcurrentQueue<Made> made = [];
    private readonly Dictionary<nint, Marker> now = [];
    private readonly List<nint> gone = [];
    private bool listening;
    private int calls;

    public bool Failed { get; private set; }

    // For the inspector: everything is followed, also without a filling.
    internal bool Watched;
    internal Action<Marker>? Ended;
    internal Action<string>? Problem; // Dalamud's log only goes back a few hours
    internal int Calls => calls;
    internal ConcurrentDictionary<string, int> Others { get; } = []; // effects made by the same function that are no AoE markers
    internal IReadOnlyDictionary<nint, Marker> Now => now;

    public AoeMarkers(Plugin plugin)
    {
        this.plugin = plugin;
        try
        {
            endEffect = (delegate* unmanaged<nint, void>)Dependencies.Find(EndSignature, "end an effect");
            moveEffect = (delegate* unmanaged<nint, nint, void>)Dependencies.Find(MoveSignature, "move an effect");
            hook = Hooks.Find<MakeEffect>(MakeSignature, OnMake); // switched on in OnUpdate
        }
        catch (Exception ex)
        {
            Failed = true;
            Plugin.Log.Error(ex, "AoeMarkers: a function of the game was not found. AoE markers keep the game's look.");
        }
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Stop();
        hook?.Dispose();
    }

    private AoeMarkerLook Look => plugin.Configuration.AoeMarkers;
    private bool IsOn => Look.Enabled && !Plugin.ClientState.IsPvP;

    private void Stop()
    {
        try
        {
            listening = false;
            hook?.Disable();
            while (made.TryDequeue(out var one))
                EndFill(one.Fill);
            foreach (var marker in now.Values)
            {
                EndFill(marker.Fill);
                marker.Fill = null;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "AoeMarkers: our own markers could not be taken away.");
            Problem?.Invoke(ex.ToString());
        }
        now.Clear();
    }

    private nint OnMake(byte* path, nint start, byte a3, byte a4, float x, float y, float z, float wide, float high, float deep, float angle, float duration, int a13)
    {
        var address = hook!.Original(path, start, a3, a4, x, y, z, wide, high, deep, angle, duration, a13);
        try
        {
            // Nearly all of them are footsteps.
            var omen = path != null && MemoryMarshal.CreateReadOnlySpanFromNullTerminated(path).StartsWith("vfx/omen/"u8);
            if (Watched)
            {
                Interlocked.Increment(ref calls);
                if (!omen && Marshal.PtrToStringUTF8((nint)path) is { } other)
                    Others.AddOrUpdate(other, 1, (_, n) => n + 1);
            }
            if (!omen || address == 0 || *(nint*)(address + InstanceAt) is var instance && instance == 0)
                return address;

            var name = Marshal.PtrToStringUTF8((nint)path)!;
            var (shape, look) = (ShapeOf(name), Look);
            var ours = IsOn && shape != Shape.Unknown;
            var colored = ours && look.Recolor;
            if (colored)
                *(Vector4*)(instance + ColorAt) = Tint(look.Color, look.Brightness);
            var fill = ours && look.Fill && shape is Shape.Round or Shape.Long ? MakeFill(path, start, a3, a4, x, y, z, wide, high, deep, angle, duration, a13) : null;
            if (fill != null || Watched)
                made.Enqueue(new Made(address, name, DateTime.Now, new Vector3(x, y, z), new Vector3(wide, high, deep), angle, duration, a13, shape, colored, fill));
        }
        catch
        {
            // The game goes on with its own marker.
        }
        return address;
    }

    private static Shape ShapeOf(string path)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        return RoundNames().IsMatch(name) ? Shape.Round : LongNames().IsMatch(name) ? Shape.Long : OtherNames().IsMatch(name) ? Shape.Other : Shape.Unknown;
    }

    private static Vector4 Tint(Vector4 color, int percent)
    {
        var strength = percent / 50f; // the game's own pictures are weak: twice as strong looks like the color that was picked
        return new Vector4(color.X / PictureColor.X * strength, color.Y / PictureColor.Y * strength, color.Z / PictureColor.Z * strength, color.W);
    }

    private void OnUpdate(IFramework framework)
    {
        if (hook == null)
            return;
        var wanted = !Failed && (Watched || IsOn);
        if (!wanted && !listening)
            return;
        using var measured = SpeedTest.Of("AoeMarkers.OnUpdate");
        try
        {
            if (!wanted)
            {
                Stop();
                return;
            }
            if (!listening)
            {
                hook.Enable();
                listening = true;
            }

            while (made.TryDequeue(out var one))
            {
                End(one.Address); // the same memory, used again
                if (Read(one.Address + InstanceAt, out nint instance) && instance != 0 && Read(instance + ColorAt, out Vector4 start))
                    now[one.Address] = new Marker { Made = one, Instance = instance, Last = DateTime.Now, StartColor = start, Color = start, Fill = one.Fill };
                else
                    EndFill(one.Fill);
            }

            gone.Clear();
            foreach (var (address, marker) in now)
                if (Follow(address, marker))
                    Grow(marker);
                else
                    gone.Add(address);
            foreach (var address in gone)
                End(address);
        }
        catch (Exception ex)
        {
            Failed = true;
            Plugin.Log.Error(ex, "AoeMarkers: stopped by an error. AoE markers keep the game's look.");
            Problem?.Invoke(ex.ToString());
            Stop();
        }
    }

    private void End(nint address)
    {
        if (!now.Remove(address, out var marker))
            return;
        EndFill(marker.Fill);
        Ended?.Invoke(marker);
    }

    // False: it is gone.
    private bool Follow(nint address, Marker marker)
    {
        if (!Read(address + InstanceAt, out nint instance) || instance != marker.Instance || !Read(instance + StateAt, out byte state) || !Read(instance + RunningAt, out long number) || (state & 1) == 0 && number == 0
            || !Read(instance + ColorAt, out Vector4 color) || !Read(instance + TimesAt, out Vector2 times))
            return false;
        if (color != marker.Color)
            marker.Changes++;
        marker.Color = color;
        marker.Times = times;
        marker.Last = DateTime.Now;
        if (marker.Fill != null || Watched)
            FindCast(marker);
        return true;
    }

    // Who casts something with this marker, the nearest one if there are more. The same one from then on.
    private void FindCast(Marker marker)
    {
        var caster = marker.Caster != 0 ? Plugin.ObjectTable.SearchById(marker.Caster) as IBattleChara : NearestCaster(marker);
        if (caster is not { IsCasting: true })
        {
            marker.CastOver = marker.Caster != 0;
            return;
        }
        if (marker.Caster == 0)
        {
            marker.Caster = caster.GameObjectId;
            marker.CastAtStart = caster.CurrentCastTime;
            if (Watched && Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(caster.CastActionId) is { } action)
                marker.Cast = string.Create(CultureInfo.InvariantCulture, $"{action.Name.ExtractText()} [{caster.CastActionId}] by {(caster is IPlayerCharacter ? "a player" : caster.Name.TextValue)}, shape {action.CastType}, range {action.EffectRange}, width {action.XAxisModifier}");
        }
        marker.CastAtEnd = caster.CurrentCastTime;
        marker.CastTotal = caster.TotalCastTime;
        marker.CastOver = marker.CastTotal > 0 && marker.CastAtEnd >= marker.CastTotal;
    }

    private static IBattleChara? NearestCaster(Marker marker)
    {
        IBattleChara? nearest = null;
        var distance = float.MaxValue;
        foreach (var one in Plugin.ObjectTable)
        {
            if (one is not IBattleChara { IsCasting: true } caster || !OmensOf(caster.CastActionId).Any(o => o != "" && marker.Made.Path.Contains($"/{o}.", StringComparison.Ordinal)))
                continue;
            var away = Vector3.Distance(caster.Position, marker.Made.Position);
            if (away < distance)
                (nearest, distance) = (caster, away);
        }
        return nearest;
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

    // ---------- The filling ----------

    // Right after the game made its marker, on the main thread only.
    private Fill? MakeFill(byte* path, nint start, byte a3, byte a4, float x, float y, float z, float wide, float high, float deep, float angle, float duration, int a13)
    {
        if (now.Count >= MostFills || !Plugin.Framework.IsInFrameworkUpdateThread)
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
        *(Vector4*)(instance + ColorAt) = Tint(Look.FillColor, Look.FillBrightness);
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
        if (fill != null && StillOurs(fill))
            endEffect(fill.Address);
    }

    private void Grow(Marker marker)
    {
        if (marker.Fill is not { } fill)
            return;
        // Switched off, or nobody casts it. At the end of the cast the game's marker fades at once, but stays alive 0.1 s more: ours would be left alone.
        var known = marker.CastTotal > 0;
        if (!IsOn || !Look.Fill || marker.CastOver || !known && (DateTime.Now - marker.Made.When).TotalSeconds > 0.3)
        {
            if (marker.CastOver && marker.CastAtEnd >= marker.CastTotal)
                marker.Filled = 1;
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
        if (marker.Made.Shape == Shape.Round)
            matrix[0] *= part;
        matrix[2] *= part;
        marker.Filled = part;
        moveEffect(fill.Instance, (nint)matrix);
    }

    // ---------- Reading by way of Windows, which answers "no" for freed memory instead of crashing the game ----------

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
}
