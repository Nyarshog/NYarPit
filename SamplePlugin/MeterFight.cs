using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SamplePlugin;

// Saved by number: never reorder.
public enum MeterKind { Damage = 0, Healing = 1 }

// Letter: the icon of their alliance, 0 outside an alliance raid.
public readonly record struct MeterPerson(string Name, uint Job, uint Letter);

public readonly record struct MeterRow(uint Id, MeterPerson Person, long Total, long PerSecond);

// Adds up one fight, only calculations. The numbers stay until the next fight starts.
// Times are Environment.TickCount64.
public sealed class MeterFight
{
    // The first hit arrives a moment before the game says you are in combat.
    private const int PullMs = 3000;

    private sealed class Sums
    {
        public MeterPerson Person;
        public long Damage, Healing;
    }

    private readonly Dictionary<uint, Sums> people = [];
    private readonly List<(long At, uint Id, MeterPerson Person, MeterKind Kind, long Amount)> early = [];
    private long start, last;
    private bool fell;

    public bool Active { get; private set; }

    public void Add(long now, uint id, MeterPerson person, MeterKind kind, long amount)
    {
        if (amount <= 0)
            return;
        if (Active)
            Count(now, id, person, kind, amount);
        else
            early.Add((now, id, person, kind, amount));
    }

    // Every frame. othersFight only counts after you fell: your own combat ends then, but the fight goes on.
    public void Update(long now, bool iFight, bool iAmDead, bool othersFight)
    {
        if (iFight)
            fell = false;
        else if (iAmDead && Active)
            fell = true;

        if (!Active && iFight)
            Begin(now);
        else if (Active && !iFight && !(fell && othersFight))
        {
            Active = fell = false;
            early.Clear();
        }
        if (!Active)
            early.RemoveAll(e => now - e.At > PullMs);
    }

    private void Begin(long now)
    {
        people.Clear();
        Active = true;
        // From the first damage of the pull, so healing left from before does not count.
        var hits = early.Where(e => e.Kind == MeterKind.Damage && now - e.At <= PullMs).ToList();
        start = last = hits.Count > 0 ? hits.Min(e => e.At) : now;
        foreach (var e in early.Where(e => e.At >= start))
            Count(e.At, e.Id, e.Person, e.Kind, e.Amount);
        early.Clear();
    }

    private void Count(long now, uint id, MeterPerson person, MeterKind kind, long amount)
    {
        if (!people.TryGetValue(id, out var sums))
            people[id] = sums = new Sums();
        sums.Person = person;
        if (kind == MeterKind.Damage)
            sums.Damage += amount;
        else
            sums.Healing += amount;
        last = Math.Max(last, now);
    }

    // After the fight the time stops at the last hit or heal. At least a second, so the first hit shows no nonsense.
    public long LengthMs(long now) => Math.Max(1000, (Active ? now : last) - start);

    // For the timer: 0 before the first fight.
    public long TimeMs(long now) => start == 0 ? 0 : Math.Max(0, (Active ? now : last) - start);

    public static string TimeText(long ms)
    {
        var time = TimeSpan.FromMilliseconds(ms);
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : $"{time.Minutes}:{time.Seconds:00}";
    }

    // Most first. People who did nothing of this kind are not in it.
    public List<MeterRow> Rows(MeterKind kind, long now)
    {
        var length = LengthMs(now);
        return people.Select(p => (p.Key, p.Value.Person, Total: kind == MeterKind.Damage ? p.Value.Damage : p.Value.Healing))
            .Where(p => p.Total > 0)
            .OrderByDescending(p => p.Total).ThenBy(p => p.Key)
            .Select(p => new MeterRow(p.Key, p.Person, p.Total, p.Total * 1000 / length)).ToList();
    }

    private static readonly NumberFormatInfo WithApostrophes = new() { NumberGroupSeparator = "'" };

    public static string TextOf(MeterRow row) => $"{row.Total.ToString("N0", WithApostrophes)} | {row.PerSecond.ToString("N0", WithApostrophes)}";

    // Divides one amount over several people by weight. Nothing gets lost by rounding.
    public static long[] Split(long amount, IReadOnlyList<int> weights)
    {
        var result = new long[weights.Count];
        long left = amount, weightLeft = weights.Sum(w => (long)w);
        for (var i = 0; i < result.Length && weightLeft > 0; i++)
        {
            result[i] = left * weights[i] / weightLeft;
            left -= result[i];
            weightLeft -= weights[i];
        }
        return result;
    }
}
