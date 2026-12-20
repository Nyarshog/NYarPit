using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Dalamud.Plugin.Services;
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
    }

    // null: back to their own size.
    private void Size(float? times)
    {
        next.Clear();
        foreach (var one in Plugin.ObjectTable)
        {
            if (one.ObjectIndex is >= FirstPreview and <= LastPreview || one.Address == 0)
                continue;
            var character = (GameObject*)one.Address;
            var model = character->DrawObject;
            var popoto = model != null && IsLalafell(model);
            PlacePlate(character, popoto ? times : null);
            if (!popoto)
                continue;

            var key = (nint)model;
            Vector3 now = model->Object.Scale;
            var known = sized.TryGetValue(key, out var was);
            // Not what we wrote: a new model in the same memory, or the game gave it its own size again.
            var own = known && now == was.Ours ? was.Own : now;
            if (known && now != was.Ours && ++fought is 1 or 1000)
                Plugin.Log.Information($"PopotoScaler: the game changed a size itself, {fought}x so far: {was.Ours.X:0.00} > {now.X:0.00}.");
            var wanted = own * (times ?? 1f);
            if (now != wanted)
            {
                model->Object.Scale = wanted;
                model->NotifyTransformChanged();
                Writes++;
            }
            if (times != null)
                next[key] = (own, wanted);
        }
        (sized, next) = (next, sized);
        if (times == null)
            plates.Clear();
    }

    // Above the bigger head: everything between feet and nameplate grows along. null: as the game has it.
    private void PlacePlate(GameObject* character, float? times)
    {
        var key = (nint)character;
        var known = plates.TryGetValue(key, out var was);
        if (!known && times == null)
            return;
        var now = character->NameplateOffsetScaleMultiplier;
        var own = known && now == was.Ours ? was.Own : now;
        var wanted = own;
        if (times is { } t && character->Scale > 0.01f)
            wanted = own + (t - 1f) * (character->NameplateOffset.Y / character->Scale + own);
        if (now != wanted)
            character->NameplateOffsetScaleMultiplier = wanted;
        if (times == null)
            plates.Remove(key);
        else
            plates[key] = (own, wanted);
    }

    // The model that is drawn, not the character: with a glamour plugin that can be another race.
    private static bool IsLalafell(DrawObject* model)
        => model->Object.GetObjectType() == ObjectType.CharacterBase && ((CharacterBase*)model)->GetModelType() == CharacterBase.ModelType.Human && ((Human*)model)->Customize.Race == Lalafell;
}
