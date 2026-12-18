using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Types;

namespace SamplePlugin;

// One debuff to show: its picture (already the one for its number of stacks), the picture of one stack,
// the stacks (0 = does not stack), the seconds left (0 = no timer) and how long it lasts in all.
public readonly record struct ShownDebuff(uint IconId, uint FirstIcon, int Stacks, int MaxStacks, float SecondsLeft, float FullSeconds, bool CanDispel = false, uint Status = 0, uint Source = 0);

// Reads the debuffs on a character. Only reads.
public static class DebuffReader
{
    private const byte Beneficial = 1, Detrimental = 2; // StatusCategory in the game's Status sheet (the only two with an icon)

    // The game only gives the time left. The full time is the time left when we saw a debuff appear or get refreshed.
    // First seen on a character that just came into view: at least the longest seen for that debuff so far.
    private readonly record struct Timer(float Full, float Left, long SeenAt);
    private static readonly Dictionary<(ulong Owner, uint Status, uint Source), Timer> Timers = [];
    private static readonly Dictionary<ulong, long> OwnersReadAt = [];
    private static readonly Dictionary<uint, float> Longest = [];
    private static long cleanedAt;
    private const int WatchedMs = 500, ForgetMs = 60_000;

    // Mine first, then those that can be removed (Esuna), then the game's own order.
    public static void Read(IBattleChara owner, bool onlyMine, int max, List<ShownDebuff> result, bool buffs = false, bool hideNoTimer = false, AuraSort sort = AuraSort.MineFirst)
    {
        result.Clear();
        var me = Plugin.ObjectTable.LocalPlayer;
        if (me == null || owner.IsDead)
            return;

        var now = Environment.TickCount64;
        CleanUp(now);
        var watched = OwnersReadAt.TryGetValue(owner.GameObjectId, out var readAt) && now - readAt <= WatchedMs;
        OwnersReadAt[owner.GameObjectId] = now;

        var found = new List<(int Rank, ShownDebuff Debuff)>();
        foreach (var status in owner.StatusList)
        {
            if (status.StatusId == 0 || status.GameData.ValueNullable is not { } data || data.Icon == 0)
                continue;

            // For all of them, also those not shown: another list may show them later, and then the full time must be known.
            var left = data.IsPermanent ? 0f : MathF.Max(0f, status.RemainingTime);
            var full = FullTime((owner.GameObjectId, status.StatusId, status.SourceId), left, watched, now);
            if (data.StatusCategory != (buffs ? Beneficial : Detrimental) || (hideNoTimer && left <= 0f))
                continue;

            // Also what my pet put there.
            var mine = status.SourceId == me.EntityId || status.SourceObject?.OwnerId == me.EntityId;
            if (onlyMine && !mine)
                continue;

            // Debuffs with stacks have one picture per stack, one after the other.
            var stacks = data.MaxStacks > 1 ? Math.Clamp((int)status.Param, 1, data.MaxStacks) : 1;
            var canDispel = !buffs && data.CanDispel;
            found.Add((mine ? 0 : canDispel ? 1 : 2, new ShownDebuff(data.Icon + (uint)(stacks - 1), data.Icon, data.MaxStacks > 1 ? stacks : 0, data.MaxStacks, left, full, canDispel, status.StatusId, status.SourceId)));
        }

        // Without a timer = as if it lasts the longest.
        static float Lasts(ShownDebuff aura) => aura.SecondsLeft > 0f ? aura.SecondsLeft : float.MaxValue;
        var sorted = sort switch
        {
            AuraSort.ShortestFirst => found.OrderBy(f => Lasts(f.Debuff)),
            AuraSort.LongestFirst => found.OrderByDescending(f => Lasts(f.Debuff)),
            _ => found.OrderBy(f => f.Rank),
        };
        result.AddRange(sorted.Take(max).Select(f => f.Debuff));
    }

    private static readonly Dictionary<(ulong Owner, string Aura), long> WatchedForBars = [];

    // For HotbarBars, called every frame also while the aura is missing. True = we were already looking, so a new aura was just applied.
    public static bool Watch(ulong owner, string aura)
    {
        var now = Environment.TickCount64;
        CleanUp(now);
        var watched = WatchedForBars.TryGetValue((owner, aura), out var at) && now - at <= WatchedMs;
        WatchedForBars[(owner, aura)] = now;
        return watched;
    }

    public static float FullTimeOf(ulong owner, uint status, uint source, float left, bool watched)
        => FullTime((owner, status, source), left, watched, Environment.TickCount64);

    private static float FullTime((ulong Owner, uint Status, uint Source) key, float left, bool watched, long now)
    {
        if (left <= 0f)
            return 0f;

        // Time that adds up has a fixed maximum: a first Death's Design (30s of 60s) starts half way.
        var most = LongestDurations.Of(key.Status);
        if (most > 0f)
            return MathF.Max(most, left);

        float full;
        if (Timers.TryGetValue(key, out var timer) && left <= timer.Left + 0.5f)
            full = timer.Full; // still running down
        else if (watched || Timers.ContainsKey(key))
            full = left; // just applied or refreshed
        else
            full = MathF.Max(left, Longest.GetValueOrDefault(key.Status));

        Timers[key] = new Timer(full, left, now);
        Longest[key.Status] = MathF.Max(full, Longest.GetValueOrDefault(key.Status));
        return full;
    }

    private static void CleanUp(long now)
    {
        if (now - cleanedAt < 10_000)
            return;
        cleanedAt = now;
        foreach (var key in Timers.Where(t => now - t.Value.SeenAt > ForgetMs).Select(t => t.Key).ToList())
            Timers.Remove(key);
        foreach (var key in OwnersReadAt.Where(o => now - o.Value > ForgetMs).Select(o => o.Key).ToList())
            OwnersReadAt.Remove(key);
        foreach (var key in WatchedForBars.Where(o => now - o.Value > ForgetMs).Select(o => o.Key).ToList())
            WatchedForBars.Remove(key);
    }

    // Made-up debuffs for setting up the look: real pictures, timers that start over, some with stacks.
    private static readonly (string Name, float Seconds)[] TestNames =
        [("Death's Design", 60f), ("Vulnerability Up", 45f), ("Bind", 10f), ("Feint", 15f), ("Weakness", 100f), ("Reprisal", 15f), ("Doom", 12f), ("Slow", 20f)];
    private static readonly (string Name, float Seconds)[] TestBuffNames =
        [("Regen", 18f), ("Well Fed", 1800f), ("Arcane Circle", 20f), ("Immortal Sacrifice", 30f), ("Battle Litany", 20f), ("Surging Tempest", 60f), ("Aurora", 18f), ("Battle Voice", 20f), ("Divine Veil", 30f), ("Medicated", 30f)];
    private static readonly Dictionary<bool, List<(uint Icon, int MaxStacks, float Seconds, bool CanDispel)>> TestAuras = [];

    public static void ReadTest(int max, List<ShownDebuff> result, bool buffs = false)
    {
        result.Clear();
        if (!TestAuras.TryGetValue(buffs, out var tests))
        {
            TestAuras[buffs] = tests = [];
            var statuses = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Status>(Dalamud.Game.ClientLanguage.English);
            foreach (var (name, seconds) in buffs ? TestBuffNames : TestNames)
            {
                // Several statuses share a name: the one with the most stacks.
                var rows = statuses.Where(s => s.StatusCategory == (buffs ? Beneficial : Detrimental) && s.Icon != 0 && s.Name.ExtractText() == name).OrderByDescending(s => s.MaxStacks).ThenByDescending(s => s.CanDispel).ToList();
                if (rows.Count > 0)
                    tests.Add((rows[0].Icon, rows[0].MaxStacks, seconds, rows[0].CanDispel));
            }
        }

        for (var i = 0; i < max && tests.Count > 0; i++)
        {
            var (icon, maxStacks, full, canDispel) = tests[i % tests.Count];
            var left = full - (Environment.TickCount64 / 1000f + i * 3.7f) % full;
            var stacks = maxStacks > 1 ? 1 + (i + 2) % maxStacks : 0;
            result.Add(new ShownDebuff(icon + (uint)Math.Max(0, stacks - 1), icon, stacks, maxStacks, left, full, canDispel));
        }
    }

    // 12, 1:30, 12m (10 minutes and more), 1h. Rounded up, like the game.
    public static string TimeText(float seconds)
    {
        if (seconds <= 0f)
            return "";
        var whole = (int)MathF.Ceiling(seconds);
        return whole switch
        {
            < 60 => $"{whole}",
            < 600 => $"{whole / 60}:{whole % 60:00}",
            < 3600 => $"{whole / 60}m",
            _ => $"{whole / 3600}h",
        };
    }
}
