using System;
using System.Collections.Generic;
using System.Linq;
using Lumina.Excel;
using LuminaQuest = Lumina.Excel.Sheets.Quest;
using LuminaScenario = Lumina.Excel.Sheets.ScenarioTree;

namespace SamplePlugin;

// Done and Total: quests.
public sealed record ScenarioPart(string Name, int Done, int Total);
public sealed record ScenarioExpansion(string Name, int Done, int Total, ScenarioPart[] Parts);

// The main quest to do now, and where it is in the list.
public sealed record ScenarioNext(uint Quest, string Name, int Level, int Expansion, int Part);

public sealed record ScenarioState(ScenarioExpansion[] Expansions, ScenarioNext? Next)
{
    public int Done => Expansions.Sum(e => e.Done);
    public int Total => Expansions.Sum(e => e.Total);
    public int Percent => PercentOf(Done, Total);

    // Never 100 before the very last quest.
    public static int PercentOf(int done, int total) => total <= 0 ? 0 : (int)(100L * done / total);
}

// How far the main scenario is. Only calculations, nothing of the game's memory.
//
// The quests are those of the ScenarioTree sheet, what the game's own guide goes by. Nobody can do all of them: the beginning is
// different in each starting city, for some starting classes and for each Grand Company. Every quest of the sheet leads to the last
// one, so we count back from there; where a quest only asks for one of several, we follow the one that was done.
public sealed class ScenarioCount
{
    private sealed record Entry(uint Id, string Name, int Level, int Order, uint[] Before, bool OneIsEnough, int Expansion, int Part);

    private readonly Dictionary<uint, Entry> quests = [];
    private readonly List<uint> last; // quests that no other one asks for
    private readonly string[] expansions;
    private readonly List<string>[] parts; // per expansion

    public ScenarioCount(ExcelSheet<LuminaScenario> tree, ExcelSheet<LuminaQuest> sheet)
    {
        var rows = tree.Where(t => sheet.HasRow(t.RowId)).Select(t => (Quest: sheet.GetRow(t.RowId), Order: (int)t.Unknown0)).ToList();
        var known = rows.Select(r => r.Quest.RowId).ToHashSet();
        var ids = rows.Select(r => r.Quest.Expansion.RowId).Distinct().Order().ToList();
        expansions = ids.Select(id => rows.First(r => r.Quest.Expansion.RowId == id).Quest.Expansion.ValueNullable?.Name.ToString() ?? $"{id}").ToArray();

        // The parts are the journal's. A few of the first quests are filed under something else there: they go with the first part.
        var genres = ids.Select(id => rows.Where(r => r.Quest.Expansion.RowId == id).GroupBy(r => r.Quest.JournalGenre.RowId)
            .Where(g => g.Count() >= 5).OrderBy(g => g.Min(r => r.Order)).Select(g => g.Key).ToList()).ToList();
        parts = ids.Select((_, i) => genres[i].Select(g => rows.First(r => r.Quest.JournalGenre.RowId == g).Quest.JournalGenre.ValueNullable?.Name.ToString() ?? "").ToList()).ToArray();

        foreach (var (quest, order) in rows)
        {
            var before = quest.PreviousQuest.Select(p => p.RowId).Where(known.Contains).ToArray();
            var expansion = ids.IndexOf(quest.Expansion.RowId);
            quests[quest.RowId] = new Entry(quest.RowId, quest.Name.ToString(), quest.ClassJobLevel[0], order, before,
                quest.PreviousQuestJoin == 2, expansion, Math.Max(0, genres[expansion].IndexOf(quest.JournalGenre.RowId)));
        }
        var asked = quests.Values.SelectMany(q => q.Before).ToHashSet();
        last = quests.Keys.Where(id => !asked.Contains(id)).ToList();
    }

    public ScenarioState Now(Func<uint, bool> isComplete)
    {
        var done = quests.Keys.Where(isComplete).ToHashSet();

        // The way back from the end, and what each quest on it asks for.
        var way = new Dictionary<uint, uint[]>();
        var todo = new Stack<uint>(last);
        while (todo.TryPop(out var id))
        {
            if (way.ContainsKey(id))
                continue;
            var before = quests[id].Before;
            if (quests[id].OneIsEnough && before.Length > 1)
                before = [before.OrderByDescending(b => done.Contains(b) ? int.MaxValue : DoneBefore(b, done)).First()];
            way[id] = before;
            foreach (var one in before)
                todo.Push(one);
        }

        // What comes before a finished quest is finished too (also when it was skipped).
        var finished = new HashSet<uint>();
        todo = new Stack<uint>(way.Keys.Where(done.Contains));
        while (todo.TryPop(out var id))
            if (finished.Add(id))
                foreach (var one in way[id])
                    todo.Push(one);

        var counted = way.Keys.Select(id => quests[id]).ToList();
        var result = expansions.Select((name, e) =>
        {
            var inside = parts[e].Select((part, p) =>
            {
                var here = counted.Where(q => q.Expansion == e && q.Part == p).ToList();
                return new ScenarioPart(part, here.Count(q => finished.Contains(q.Id)), here.Count);
            }).ToArray();
            return new ScenarioExpansion(name, inside.Sum(p => p.Done), inside.Sum(p => p.Total), inside);
        }).ToArray();
        var next = counted.Where(q => !finished.Contains(q.Id) && way[q.Id].All(finished.Contains)).MinBy(q => q.Order);
        return new ScenarioState(result, next == null ? null : new ScenarioNext(next.Id, next.Name, next.Level, next.Expansion, next.Part));
    }

    private int DoneBefore(uint id, HashSet<uint> done)
    {
        var seen = new HashSet<uint>();
        var todo = new Stack<uint>([id]);
        while (todo.TryPop(out var one))
            if (seen.Add(one))
                foreach (var before in quests[one].Before)
                    todo.Push(before);
        return seen.Count(done.Contains);
    }

    // Made-up progress, to look at the window: the first quests of the list are done.
    public Func<uint, bool> MadeUp(int percent)
    {
        var order = quests.Values.Select(q => q.Order).Order().ToList();
        var count = (int)(order.Count * Math.Clamp(percent, 0, 100) / 100f);
        var until = count == 0 ? int.MinValue : order[count - 1];
        return id => quests[id].Order <= until;
    }
}
