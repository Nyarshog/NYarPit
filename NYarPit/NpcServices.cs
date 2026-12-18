using System;
using System.Collections.Generic;
using Dalamud.Game;
using Lumina.Excel.Sheets;

namespace SamplePlugin;

// What a friendly NPC does (shop, repairs, materia...), as the icon the game's map uses for it. Reads the game's data files
// only. Checked outside the game against the NPCs standing on map icons (2026-12-15).
public static class NpcServices
{
    // Services whose data gives no icon: recognized by the start of their script's name -> name of the map symbol.
    private static readonly (string Script, string Symbol)[] Scripts =
    [
        ("CmnDefMateria", "Materia Master"),
        ("RegWilMaterialize", "Materia Master"),
        ("CmnDefWeatherForeCast", "Skywatcher"),
        ("CtsMkdWeatherForeCast", "Skywatcher"),
        ("CmnDefRetainerDesk", "Retainer Vocate"),
        ("CmnDefLinkShell", "Linkshell Distributor"),
        ("CmnDefHousingKick", "Resident Caretaker"),
        ("HouFixMansionOfficer", "Resident Caretaker"),
        ("CtsSfsCharacter", "Custom Deliveries"),
        ("CmnFatShop", "Trader"),
        ("CtsHwdInspection", "Trader"),
    ];

    // An NPC can do several things: the lowest rank is shown.
    private const int Materia = 0, Repairs = 1, Special = 2, Porter = 3, Trader = 4, Shop = 5, None = 99;

    private static readonly Dictionary<uint, int> Kept = [];
    private static Dictionary<string, int>? symbols;

    // 0 = nothing special. Worked out once per NPC.
    public static int IconOf(uint npcId)
    {
        if (Kept.TryGetValue(npcId, out var kept))
            return kept;

        var best = (Rank: None, Icon: 0);
        try
        {
            if (Plugin.DataManager.GetExcelSheet<ENpcBase>().GetRowOrDefault(npcId) is { } npc)
                foreach (var data in npc.ENpcData)
                    best = Better(best, Service(data.RowId, 0));
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, $"Could not read what NPC {npcId} does.");
        }

        return Kept[npcId] = best.Icon;
    }

    private static readonly Dictionary<uint, string> Titles = [];

    // What the game calls the NPC besides its name ("Tomestone Exchange"), "" = nothing. About 1100 NPCs have one.
    public static string TitleOf(uint npcId)
    {
        if (!Titles.TryGetValue(npcId, out var title))
            Titles[npcId] = title = Plugin.DataManager.GetExcelSheet<ENpcResident>().GetRowOrDefault(npcId)?.Title.ExtractText().Trim() ?? "";
        return title;
    }

    private static (int Rank, int Icon) Better((int Rank, int Icon) a, (int Rank, int Icon) b)
        => b.Icon > 0 && b.Rank < a.Rank ? b : a;

    // The upper half of the number says which kind of data it is.
    private static (int Rank, int Icon) Service(uint id, int depth)
    {
        var best = (Rank: None, Icon: 0);
        if (id == 0 || depth > 3)
            return best;

        var data = Plugin.DataManager;
        switch (id >> 16)
        {
            case 0x04 when data.GetExcelSheet<GilShop>().HasRow(id):
                return (Shop, Symbol("Shop"));

            case 0x1B when data.GetExcelSheet<SpecialShop>().HasRow(id):
            case 0x16 when data.GetExcelSheet<GCShop>().HasRow(id):
            case 0x2A when data.GetExcelSheet<FccShop>().HasRow(id):
            case 0x3A when data.GetExcelSheet<InclusionShop>().HasRow(id):
            case 0x3B when data.GetExcelSheet<CollectablesShop>().HasRow(id):
            case 0x34 when data.GetExcelSheet<LotteryExchangeShop>().HasRow(id):
            case 0x35 when data.GetExcelSheet<DisposalShop>().HasRow(id):
                return (Trader, Symbol("Trader"));

            case 0x12 when data.GetExcelSheet<ChocoboTaxiStand>().HasRow(id):
                return (Porter, Symbol("Porter"));

            case 0x32: // a menu with several shops
                if (data.GetExcelSheet<TopicSelect>().GetRowOrDefault(id) is { } topic)
                    foreach (var shop in topic.Shop)
                        best = Better(best, Service(shop.RowId, depth + 1));
                return best;

            case 0x36: // something behind a condition
                return data.GetExcelSheet<PreHandler>().GetRowOrDefault(id) is { } pre ? Service(pre.Target.RowId, depth + 1) : best;

            case 0x0B: // a scripted talk
                if (data.GetExcelSheet<CustomTalk>().GetRowOrDefault(id) is not { } talk)
                    return best;
                var name = talk.Name.ExtractText();
                foreach (var (script, symbol) in Scripts)
                    if (name.StartsWith(script, StringComparison.Ordinal))
                        return (RankOf(Symbol(symbol)), Symbol(symbol));
                // Only map symbols: a few talks list a quest icon there.
                if (talk.IconMap != 0 && Symbols().ContainsValue((int)talk.IconMap))
                    return (RankOf((int)talk.IconMap), (int)talk.IconMap);
                best = Better(best, Service(talk.SpecialLinks.RowId, depth + 1));
                foreach (var line in talk.Script)
                    best = Better(best, Service(line.ScriptArg, depth + 1));
                return best;
        }

        return best;
    }

    private static int RankOf(int icon)
        => icon == Symbol("Materia Master") ? Materia
            : icon == Symbol("Repairs") ? Repairs
            : icon == Symbol("Trader") ? Trader
            : icon == Symbol("Shop") ? Shop
            : Special;

    private static int Symbol(string name) => Symbols().GetValueOrDefault(name);

    // The map's legend: English name -> icon.
    private static Dictionary<string, int> Symbols()
    {
        if (symbols != null)
            return symbols;

        var found = new Dictionary<string, int>();
        var names = Plugin.DataManager.GetExcelSheet<PlaceName>(ClientLanguage.English);
        foreach (var row in Plugin.DataManager.GetExcelSheet<MapSymbol>())
            if (row.Icon > 0 && names.GetRowOrDefault(row.PlaceName.RowId) is { } place)
                found.TryAdd(place.Name.ExtractText(), row.Icon);
        return symbols = found;
    }
}
