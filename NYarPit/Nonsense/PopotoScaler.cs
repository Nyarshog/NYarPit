using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace NYarPit;

// Nonsense > Popoto Scaler.
[Serializable]
public class PopotoLook
{
    public bool Enabled { get; set; } = false;
    public int Percent { get; set; } = 200;
}

// Makes every Lalafell bigger or smaller, players and NPCs (owner, 2026-12-20). Only the size of the drawn model on this PC: where somebody stands,
// the hitbox and everything the server knows stay the same.
// On a mount the game draws a rider in: the size of the rider's model x the size of the mount (read in its code: attaching at 4244C0, the sum at 43DA30).
// So everybody keeps the size of their own race there (owner): a Lalafell's mount grows with it, and a passenger of another race is made smaller by as much.
// Written: DrawObject.Scale, and the extra height of the nameplate (GameObject.NameplateOffsetScaleMultiplier), only when they are not what we want.
// The game puts a nameplate at: feet + NameplateOffset (measured at the model's OWN size, never ours) + that extra x GameObject.Scale. Put back when off and in Dispose, only on models that are still in the game's list:
// a pointer from an earlier frame is never used for anything but comparing.
public sealed unsafe class PopotoScaler : IDisposable
{
    private const byte Lalafell = 3;    // row in the sheet Race, checked in the game's files
    // The models in windows (character, try on, portraits). The end is from Dalamud's own description of its list, the start from memory of Penumbra's.
    private const int FirstPreview = 440, LastPreview = 448;
    public const int Smallest = 50, Largest = 400;

    private readonly Plugin plugin;
    private Dictionary<nint, (Vector3 Own, Vector3 Ours)> sized = []; // by model
    private Dictionary<nint, (Vector3 Own, Vector3 Ours)> next = [];
    private readonly Dictionary<nint, (float Own, float Ours)> plates = []; // by character. Kept when one leaves: the next one can get the same memory
    private readonly Dictionary<nint, float> seats = []; // by character: how high they sit, smoothed, or the nameplate would jump with every step of the mount
    private readonly HashSet<nint> listed = [], mounts = [], drivers = []; // of this frame
    private readonly HashSet<uint> passengers = [];
    private readonly Dictionary<nint, long> riderSeen = []; // for LogRider
    private int loggedRiders;
    private int fought; // how often the game wrote its own size back

    public bool Failed { get; private set; }
    public int Count => sized.Count;

    // For Labs/ArrivalSpeed.cs.
    internal int Writes { get; private set; }
    internal double TotalMs { get; private set; }
    internal double SlowestMs { get; private set; }
    internal void ResetSpeed() => (Writes, TotalMs, SlowestMs) = (0, 0, 0);

    public PopotoScaler(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        PutBack();
    }

    private void OnUpdate(IFramework framework)
    {
        var look = plugin.Configuration.PopotoScaler;
        var on = look.Enabled && !Failed && !Plugin.ClientState.IsPvP;
        if (!on && sized.Count == 0 && plates.Count == 0)
            return;
        using var measured = SpeedTest.Of("PopotoScaler.OnUpdate");
        var started = Stopwatch.GetTimestamp();
        try
        {
            Size(on ? Math.Clamp(look.Percent, Smallest, Largest) / 100f : null);
        }
        catch (Exception ex)
        {
            Failed = true;
            Plugin.Log.Error(ex, "PopotoScaler: stopped by an error.");
            PutBack();
        }
        var took = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        TotalMs += took;
        SlowestMs = Math.Max(SlowestMs, took);
    }

    private void PutBack()
    {
        try
        {
            if (sized.Count > 0 || plates.Count > 0)
                Size(null);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "PopotoScaler: could not put all sizes back.");
        }
        sized.Clear();
        plates.Clear();
        seats.Clear();
    }

    // null: back to their own size.
    private void Size(float? times)
    {
        next.Clear();
        FindMounts(times != null);
        foreach (var one in Plugin.ObjectTable)
        {
            if (one.ObjectIndex is >= FirstPreview and <= LastPreview || one.Address == 0)
                continue;
            var character = (GameObject*)one.Address;
            var model = character->DrawObject;
            var isMount = mounts.Contains(one.Address);
            var popoto = !isMount && model != null && IsLalafell(model);
            var riding = !isMount && model != null && times != null && IsRiding(character);
            // How much bigger than in the game this one has to look, and how much bigger its mount is already.
            var wish = popoto || isMount ? times ?? 1f : 1f;
            var mount = riding && times != null && (drivers.Contains(one.Address) || passengers.Contains(character->EntityId)) ? times.Value : 1f;
            var ours = times != null && (popoto || isMount || mount != 1f);
            if (!isMount)
                PlacePlate(character, ours ? wish : null, mount, riding ? model : null);
            if (model == null)
                continue;
            if (riding && ours)
                LogRider(character, model, wish, mount);

            var key = (nint)model;
            var known = sized.TryGetValue(key, out var was);
            if (!ours && !known)
                continue;
            Vector3 now = model->Object.Scale;
            // Not what we wrote: a new model in the same memory, or the game gave it its own size again.
            var own = known && now == was.Ours ? was.Own : now;
            if (known && now != was.Ours && ++fought is 1 or 1000)
                Plugin.Log.Information($"PopotoScaler: the game changed a size itself, {fought}x so far: {was.Ours.X:0.00} > {now.X:0.00}.");
            var wanted = ours ? own * (wish / mount) : own;
            if (now != wanted)
            {
                model->Object.Scale = wanted;
                model->NotifyTransformChanged();
                Writes++;
            }
            if (ours)
                next[key] = (own, wanted);
        }
        (sized, next) = (next, sized);
        if (times == null)
        {
            plates.Clear();
            seats.Clear();
        }
    }

    // Mounts with a Lalafell in the saddle, and who sits on them. On somebody else's mount a Lalafell is only big itself.
    private void FindMounts(bool on)
    {
        listed.Clear();
        mounts.Clear();
        drivers.Clear();
        passengers.Clear();
        if (!on)
            return;
        foreach (var one in Plugin.ObjectTable)
            listed.Add(one.Address);
        foreach (var one in Plugin.ObjectTable)
        {
            if (one.ObjectIndex is >= FirstPreview and <= LastPreview || one.Address == 0)
                continue;
            var rider = (GameObject*)one.Address;
            if (rider->DrawObject == null || !IsLalafell(rider->DrawObject) || !rider->IsCharacter() || ((Character*)rider)->Mode != CharacterModes.Mounted)
                continue;
            ref var mount = ref ((Character*)rider)->Mount;
            var animal = (nint)mount.MountObject;
            if (animal == 0 || !listed.Contains(animal) || ((GameObject*)animal)->DrawObject == null)
                continue;
            mounts.Add(animal);
            drivers.Add(one.Address);
            foreach (var id in mount.MountedEntityIds)
                if (id is not (0 or 0xE0000000))
                    passengers.Add(id);
        }
    }

    private static bool IsRiding(GameObject* one) => one->IsCharacter() && ((Character*)one)->Mode is CharacterModes.Mounted or CharacterModes.RidingPillion;

    // To check the sums without seeing it: the first few riders, two seconds after they came in sight. Only reads.
    private void LogRider(GameObject* rider, DrawObject* model, float wish, float mount)
    {
        if (loggedRiders >= 6)
            return;
        var now = Environment.TickCount64;
        if (!riderSeen.TryGetValue((nint)rider, out var seen))
            riderSeen[(nint)rider] = seen = now;
        if (seen < 0 || now < seen + 2000 || model->Object.GetObjectType() != ObjectType.CharacterBase)
            return;
        riderSeen[(nint)rider] = -1;
        loggedRiders++;
        var bones = ((CharacterBase*)model)->Skeleton;
        var plate = plates.GetValueOrDefault((nint)rider);
        Plugin.Log.Information($"PopotoScaler: a rider, {((Character*)rider)->Mode}, wanted x{wish:0.00} on a mount x{mount:0.00}. Model {model->Object.Scale.Y:0.00}, drawn {(bones == null ? -1f : bones->Transform.Scale.Y):0.00}, "
            + $"sits {model->Object.Position.Y - rider->Position.Y:0.00} high. Nameplate {rider->NameplateOffset.Y:0.00} + {plate.Own:0.00} (ours {plate.Ours:0.00}) x {rider->Scale:0.00}.");
    }

    // Above the head in its new size. times null: as the game has it.
    // The game's height = how high they sit (0 on foot) + the rest, up from there. The first grows with the mount, the rest with the character.
    private void PlacePlate(GameObject* character, float? times, float mount, DrawObject* rider)
    {
        var key = (nint)character;
        var known = plates.TryGetValue(key, out var was);
        if (!known && times == null)
            return;
        var now = character->NameplateOffsetScaleMultiplier;
        var own = known && now == was.Ours ? was.Own : now;
        var wanted = own;
        if (times is { } t && character->Scale > 0.01f)
        {
            var seat = 0f;
            if (rider != null)
            {
                seat = Math.Max(0f, rider->Object.Position.Y - character->Position.Y);
                if (seats.TryGetValue(key, out var before))
                    seat = before + (seat - before) * 0.05f;
                seats[key] = seat;
            }
            else
                seats.Remove(key);
            var height = character->NameplateOffset.Y + own * character->Scale;
            wanted = (seat + (height - seat / mount) * t - character->NameplateOffset.Y) / character->Scale;
        }
        // On a mount it moves a little all the time: not for less than anybody sees.
        if (times != null && known && now == was.Ours && Math.Abs(now - wanted) < 0.005f)
            wanted = now;
        if (now != wanted)
            character->NameplateOffsetScaleMultiplier = wanted;
        if (times == null)
        {
            plates.Remove(key);
            seats.Remove(key);
        }
        else
            plates[key] = (own, wanted);
    }

    // The model that is drawn, not the character: with a glamour plugin that can be another race.
    private static bool IsLalafell(DrawObject* model)
        => model->Object.GetObjectType() == ObjectType.CharacterBase && ((CharacterBase*)model)->GetModelType() == CharacterBase.ModelType.Human && ((Human*)model)->Customize.Race == Lalafell;
}
