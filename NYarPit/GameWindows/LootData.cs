using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Lumina.Excel.Sheets;

namespace NYarPit;

// Chance: in percent, of players' records. 0: not known.
public readonly record struct LootItem(uint Id, int Most, float Chance);

public sealed record LootPart(string Name, LootItem[] Items);

// What drops in which duty. The game does not know (the server decides), so this is a list players keep: six small files of
// LuminaSupplemental (GPL-3.0, NYarPit/Loot). They come with the plugin; newer ones are fetched from its GitHub page, at most once
// a day and only when the loot window is opened. Nothing about the player is sent.
public sealed class LootData : IDisposable
{
    private const string Source = "https://raw.githubusercontent.com/Critical-Impact/LuminaSupplemental/main/src/LuminaSupplemental.Excel/Generated/";
    private const int MostBytes = 8_000_000; // per file; the largest is 0.5 MB
    private const uint ByTerritory = 100_000; // above: the number of a territory instead of a duty
    private const uint Dungeons = 2; // sheet ContentType

    // File and first line: anything else is not what we know how to read.
    private static readonly (string File, string Head)[] Files =
    [
        ("DungeonBoss.csv", "RowId,BNpcNameId,ContentFinderConditionId,FightNo"),
        ("DungeonBossDrop.csv", "RowId,ContentFinderConditionId,FightNo,ItemId,Quantity"),
        ("DungeonBossChest.csv", "RowId,ItemId,ContentFinderConditionId,Quantity,FightNo,CofferNo"),
        ("DungeonChest.csv", "RowId,ChestNo,ContentFinderConditionId,MapId,TerritoryTypeId,TreasureId,DungeonBossId,Position"),
        ("DungeonChestItem.csv", "RowId,ItemId,ChestId,Min,Max,Probability"),
        ("DungeonDrop.csv", "RowId,ItemId,ContentFinderConditionId"),
    ];

    private readonly CancellationTokenSource stop = new();
    private volatile Dictionary<uint, LootPart[]>? duties;
    private Task? reading;
    private Task? fetching;

    private static string Shipped => Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName!, "Loot");
    private static string Fetched => Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "loot");

    // Goes up when there are newer lists.
    public int Version { get; private set; }

    public void Dispose()
    {
        stop.Cancel();
        try
        {
            Task.WaitAll([.. new[] { reading, fetching }.OfType<Task>()], 2000);
        }
        catch (Exception)
        {
            // stopped in the middle
        }
        stop.Dispose();
    }

    // Null: still being read.
    public LootPart[]? Of(uint duty)
    {
        reading ??= Task.Run(Load);
        return duties is { } known ? known.GetValueOrDefault(duty) ?? [] : null;
    }

    public void LookForNewer()
    {
        var mark = new FileInfo(Path.Combine(Fetched, "checked.txt"));
        if (fetching is { IsCompleted: false } || (mark.Exists && DateTime.UtcNow - mark.LastWriteTimeUtc < TimeSpan.FromDays(1)))
            return;
        var before = reading ??= Task.Run(Load);
        fetching = Task.Run(() => Fetch(before));
    }

    private async Task Fetch(Task before)
    {
        try
        {
            await before;
            Directory.CreateDirectory(Fetched);
            // First, so that a page that is gone is not asked again and again.
            await File.WriteAllTextAsync(Path.Combine(Fetched, "checked.txt"), "When the loot lists were last looked for.", stop.Token);
            using var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
            {
                Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = MostBytes,
            };
            var texts = new List<string>();
            foreach (var (file, _) in Files)
                texts.Add(await client.GetStringAsync(Source + file, stop.Token));
            var newer = Build(texts); // throws when it is not what we know
            if (newer.Count < Build(ReadAll(Shipped)).Count * 9 / 10)
                throw new InvalidDataException($"only {newer.Count} duties");
            for (var i = 0; i < Files.Length; i++)
            {
                var place = Path.Combine(Fetched, Files[i].File);
                await File.WriteAllTextAsync(place + ".new", texts[i], stop.Token);
                File.Move(place + ".new", place, true);
            }
            Show(newer, "fetched");
        }
        catch (Exception ex)
        {
            if (!stop.IsCancellationRequested)
                Plugin.Log.Information($"LootData: no newer lists, the ones we have stay: {ex.Message}");
        }
    }

    private void Load()
    {
        try
        {
            var shipped = Build(ReadAll(Shipped));
            try
            {
                // Those of a new version of the plugin may be newer than what was fetched long ago.
                if (Files.All(f => File.Exists(Path.Combine(Fetched, f.File))) && Build(ReadAll(Fetched)) is var fetched && fetched.Count >= shipped.Count)
                {
                    Show(fetched, "fetched before");
                    return;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning($"LootData: the fetched lists cannot be read, using our own: {ex.Message}");
            }
            Show(shipped, "our own");
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "LootData: the loot lists could not be read.");
            duties ??= [];
        }
    }

    private void Show(Dictionary<uint, LootPart[]> lists, string from)
    {
        duties = lists;
        Version++;
        Plugin.Log.Information($"LootData: {lists.Count} duties ({from}).");
    }

    private static List<string> ReadAll(string folder) => [.. Files.Select(f => File.ReadAllText(Path.Combine(folder, f.File)))];

    private static List<string[]> Lines(List<string> texts, int file)
    {
        var lines = texts[file].TrimStart('\uFEFF').Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2 || lines[0] != Files[file].Head)
            throw new InvalidDataException($"{Files[file].File} is not as we know it");
        var columns = lines[0].Split(',').Length;
        return [.. lines.Skip(1).Select(l => l.Split(',')).Where(l => l.Length == columns)];
    }

    private static uint Number(string text) => uint.Parse(text, CultureInfo.InvariantCulture);

    private static Dictionary<uint, LootPart[]> Build(List<string> texts)
    {
        var territories = Plugin.DataManager.GetExcelSheet<TerritoryType>();
        var names = Plugin.DataManager.GetExcelSheet<BNpcName>();
        uint DutyOf(string text) => Number(text) is var id && id <= ByTerritory ? id : territories.GetRowOrDefault(id - ByTerritory)?.ContentFinderCondition.RowId ?? 0;

        var bosses = Lines(texts, 0).Select(l => (Row: Number(l[0]), Name: Number(l[1]), Duty: DutyOf(l[2]), Fight: Number(l[3]))).ToList();
        var ofBosses = new Dictionary<(uint Duty, uint Fight), List<LootItem>>();
        void ToBoss(uint duty, uint fight, LootItem item)
        {
            if (!ofBosses.TryGetValue((duty, fight), out var list))
                ofBosses[(duty, fight)] = list = [];
            Merge(list, item);
        }

        foreach (var l in Lines(texts, 1))
            ToBoss(DutyOf(l[1]), Number(l[2]), new LootItem(Number(l[3]), (int)Number(l[4]), 0f));
        foreach (var l in Lines(texts, 2))
            ToBoss(DutyOf(l[2]), Number(l[4]), new LootItem(Number(l[1]), (int)Number(l[3]), 0f));

        var inChest = Lines(texts, 4).ToLookup(l => Number(l[2]),
            l => new LootItem(Number(l[1]), (int)Number(l[4]), float.TryParse(l[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var chance) ? chance : 0f));
        var fights = bosses.GroupBy(b => b.Row).ToDictionary(g => g.Key, g => g.First());
        var withCoffer = new HashSet<(uint Duty, uint Fight)>(); // bosses the list itself gives a coffer
        var chests = new Dictionary<uint, List<(uint Number, List<LootItem> Items)>>();
        foreach (var l in Lines(texts, 3))
        {
            var duty = DutyOf(l[2]);
            var items = new List<LootItem>();
            foreach (var item in inChest[Number(l[0])])
                Merge(items, item);
            if (items.Count == 0)
                continue;
            if (fights.TryGetValue(Number(l[6]), out var boss) && boss.Duty == duty)
            {
                items.ForEach(i => ToBoss(duty, boss.Fight, i));
                withCoffer.Add((duty, boss.Fight));
                continue;
            }
            if (!chests.TryGetValue(duty, out var list))
                chests[duty] = list = [];
            list.Add((Number(l[1]), items));
        }
        var rest = Lines(texts, 5).ToLookup(l => DutyOf(l[2]), l => new LootItem(Number(l[1]), 1, 0f));

        var english = Plugin.DataManager.Language == Dalamud.Game.ClientLanguage.English;
        string NameOf(uint duty, uint fight)
        {
            // A fight with several enemies: the first two names, the line is short.
            var all = bosses.Where(b => b.Duty == duty && b.Fight == fight).Select(b => names.GetRowOrDefault(b.Name)?.Singular.ExtractText() ?? "").Where(n => n != "").Distinct().Take(2)
                .Select(n => english ? CultureInfo.InvariantCulture.TextInfo.ToTitleCase(n) : char.ToUpperInvariant(n[0]) + n[1..]).ToArray();
            return all.Length == 0 ? Lang.With($"Boss {fight + 1}") : string.Join(", ", all);
        }

        var duties = Plugin.DataManager.GetExcelSheet<ContentFinderCondition>();
        var result = new Dictionary<uint, LootPart[]>();
        foreach (var duty in ofBosses.Keys.Select(k => k.Duty).Concat(chests.Keys).Concat(rest.Select(r => r.Key)).Distinct().Where(d => d != 0))
        {
            var fightsHere = ofBosses.Where(b => b.Key.Duty == duty).OrderBy(b => b.Key.Fight).ToList();
            // Along the way of a dungeon: one part for all of them. Elsewhere one for those with the same things in them.
            var dungeon = duties.GetRowOrDefault(duty)?.ContentType.RowId == Dungeons;
            var coffers = new List<(int Count, List<LootItem> Items)>();
            foreach (var (_, items) in chests.GetValueOrDefault(duty, []).OrderBy(c => c.Number))
            {
                // Everything in it is also known of one boss, and that one has no coffer yet: it is that boss' coffer.
                var owners = fightsHere.Where(f => items.Count > 1 && !withCoffer.Contains(f.Key) && items.All(i => f.Value.Any(b => b.Id == i.Id))).ToList();
                if (owners.Count == 1)
                {
                    items.ForEach(i => Merge(owners[0].Value, i));
                    continue;
                }
                var ids = items.Select(i => i.Id).ToHashSet();
                var same = coffers.FindIndex(c => dungeon || ids.SetEquals(c.Items.Select(i => i.Id)));
                if (same < 0)
                {
                    coffers.Add((1, items));
                    continue;
                }
                coffers[same] = (coffers[same].Count + 1, coffers[same].Items);
                items.ForEach(i => Merge(coffers[same].Items, i));
            }
            var parts = new List<LootPart>();
            parts.AddRange(fightsHere.Select(f => new LootPart(NameOf(duty, f.Key.Fight), [.. f.Value])));
            parts.AddRange(coffers.Select((c, i) => new LootPart((coffers.Count > 1 ? Lang.With($"Group {i + 1}: ") : "") + (c.Count == 1 ? Lang.Of("Coffer") : Lang.With($"Coffers ({c.Count})")), [.. c.Items])));
            var shown = parts.SelectMany(p => p.Items).Select(i => i.Id).ToHashSet();
            var others = rest[duty].Where(i => !shown.Contains(i.Id)).DistinctBy(i => i.Id).ToArray();
            if (others.Length > 0)
                parts.Add(new LootPart(Lang.Of("Elsewhere in this duty"), others));
            result[duty] = [.. parts];
        }
        return result;
    }

    private static void Merge(List<LootItem> list, LootItem item)
    {
        var at = list.FindIndex(i => i.Id == item.Id);
        if (at < 0)
            list.Add(item);
        else
            list[at] = new LootItem(item.Id, Math.Max(list[at].Most, item.Most), Math.Max(list[at].Chance, item.Chance));
    }
}
