using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Newtonsoft.Json;

namespace NYarPit;

public enum CharacterSort { Server, Name, Gender, Race, Custom }

// Misc. > Characters: the fold in the game's System menu (CharacterMenu).
[Serializable]
public class CharacterListLook
{
    public bool Enabled { get; set; } = true;
    public CharacterSort Sort { get; set; } = CharacterSort.Server;
    public int TextSize { get; set; } = 11; // the game's own lines: 14
    public bool AskForPlate { get; set; } = true; // PlatePopup
    public bool TitleCards { get; set; } = true;
    public int CardPercent { get; set; } = 100; // size of the title cards
}

// One character as we know it. In a file of our own, never in the settings: so it never ends up in a profile that is shared.
public sealed class KnownCharacter
{
    public ulong Id { get; set; }
    public string Name { get; set; } = "";
    public uint Home { get; set; }  // sheet World
    public uint World { get; set; } // where it was last: another data center shows it only there
    public byte Race { get; set; }
    public byte Sex { get; set; }   // 0 male, 1 female
    public byte Job { get; set; }   // the last one seen, sheet ClassJob; 0: not known
    public int Account { get; set; } = -1; // which service account, -1: not known
    public bool Show { get; set; } = true;
}

// The player's characters. The game only knows them on the character selection screen (empty once logged in, checked 2026-12-17), so
// they are read there and kept, and the one that is logged in is added too. Only reads the game.
public sealed unsafe class CharacterList : IDisposable
{
    private const string Screen = "_CharaSelectListMenu";
    private const int ReadEveryMs = 1000;

    private readonly string file = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "characters.json");
    private readonly HashSet<string> logged = [];
    private KnownCharacter[] characters = []; // in the player's own order
    private DateTime fileTime;
    private bool unreadable; // never write over a file we could not read
    private long readAt;

    public CharacterList()
    {
        Load();
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose() => Plugin.Framework.Update -= OnUpdate;

    // The character that is logged in. 0: none.
    public static ulong Current => Plugin.ClientState.IsLoggedIn ? Plugin.PlayerState.ContentId : 0;

    public KnownCharacter[] InOrder(CharacterSort sort) => sort switch
    {
        CharacterSort.Name => [.. ByName(characters)],
        CharacterSort.Gender => [.. ByName(characters).OrderByDescending(c => c.Sex)],
        CharacterSort.Race => [.. ByName(characters).OrderBy(RaceOf, StringComparer.CurrentCultureIgnoreCase)],
        CharacterSort.Custom => characters,
        _ => [.. ByName(characters).OrderBy(c => WorldOf(c.Home).Name, StringComparer.CurrentCultureIgnoreCase)],
    };

    private static IEnumerable<KnownCharacter> ByName(IEnumerable<KnownCharacter> list) => list.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase);

    public static string Line(KnownCharacter character)
    {
        var (world, center, _) = WorldOf(character.Home);
        var gender = character.Race == 0 ? "" : $" - {(character.Sex == 1 ? Lang.Of("Female") : Lang.Of("Male"))} {RaceOf(character)}";
        return $"{character.Name} - {world} ({center}){gender}";
    }

    public static (string Name, string Center, uint CenterId) WorldOf(uint world)
    {
        var row = Plugin.DataManager.GetExcelSheet<World>().GetRowOrDefault(world);
        if (row == null)
            return ("?", "?", 0);
        // Not its "DataCenter": since a game patch that is the number of the region (seen 2026-12-19: Shiva 6 = Chaos, but it is on 7 = Light).
        var center = (uint)row.Value.Unknown0;
        return (row.Value.Name.ExtractText(), Plugin.DataManager.GetExcelSheet<WorldDCGroupType>().GetRowOrDefault(center)?.Name.ExtractText() ?? "?", center);
    }

    private static string RaceOf(KnownCharacter character)
    {
        var row = Plugin.DataManager.GetExcelSheet<Race>().GetRowOrDefault(character.Race);
        return row == null ? "" : (character.Sex == 1 ? row.Value.Feminine : row.Value.Masculine).ExtractText();
    }

    // The characters are on more than one service account.
    public bool ManyAccounts => characters.Where(c => c.Account >= 0).Select(c => c.Account).Distinct().Count() > 1;

    // ---------- Changes ----------

    // A new order, or fewer. The array is never changed while something goes through it.
    public void Keep(KnownCharacter[] list)
    {
        characters = list;
        Save();
    }

    public void Save()
    {
        if (unreadable)
            return;
        try
        {
            File.WriteAllText(file, JsonConvert.SerializeObject(characters, Formatting.Indented));
            fileTime = File.GetLastWriteTimeUtc(file);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterList: could not save.");
        }
    }

    // Also when another game client wrote it meanwhile.
    private void Load()
    {
        try
        {
            if (!File.Exists(file))
                return;
            var time = File.GetLastWriteTimeUtc(file);
            if (time == fileTime)
                return;
            fileTime = time;
            characters = JsonConvert.DeserializeObject<KnownCharacter[]>(File.ReadAllText(file)) ?? [];
            unreadable = false;
        }
        catch (Exception ex)
        {
            unreadable = true;
            LogOnce(ex, "CharacterList: could not read the saved characters, the file is left alone.");
        }
    }

    // ---------- Reading the game ----------

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("CharacterList.OnUpdate");
        if (Environment.TickCount64 - readAt < ReadEveryMs)
            return;
        readAt = Environment.TickCount64;
        try
        {
            Load();
            if (Plugin.ClientState.IsLoggedIn)
                ReadCurrent();
            else
                ReadSelection();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "CharacterList: reading failed.");
        }
    }

    private void ReadCurrent()
    {
        var me = Plugin.PlayerState;
        if (!me.IsLoaded || me.ContentId == 0 || me.HomeWorld.RowId == 0 || string.IsNullOrEmpty(me.CharacterName))
            return;
        Put(new KnownCharacter
        {
            Id = me.ContentId, Name = me.CharacterName, Home = me.HomeWorld.RowId, World = me.CurrentWorld.RowId,
            Race = (byte)me.Race.RowId, Sex = (byte)me.Sex, Job = (byte)me.ClassJob.RowId, // the account: only sure on the selection screen
        });
    }

    private void ReadSelection()
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Screen).Address;
        var agent = AgentLobby.Instance();
        if (addon == null || !addon->IsReady || agent == null)
            return;
        // First all of the data center, then those of the world that is picked.
        var center = agent->LobbyData.LobbyUIClient.CurrentDataCenterCharacters.AsSpan();
        for (var i = 0; i < center.Length && i < 100; i++)
        {
            ref var entry = ref center[i];
            Put(new KnownCharacter { Id = entry.ContentId, Name = entry.NameString, Home = entry.HomeWorldId, World = entry.CurrentWorldId, Race = entry.ClientSelectData.Race, Sex = entry.ClientSelectData.Sex, Job = entry.ClientSelectData.CurrentClass, Account = agent->ServiceAccountIndex });
        }
        var picked = agent->LobbyData.CharaSelectEntries.AsSpan();
        for (var i = 0; i < picked.Length && i < 100; i++)
        {
            var entry = picked[i].Value;
            if (entry != null)
                Put(new KnownCharacter { Id = entry->ContentId, Name = entry->NameString, Home = entry->HomeWorldId, World = entry->CurrentWorldId, Race = entry->ClientSelectData.Race, Sex = entry->ClientSelectData.Sex, Job = entry->ClientSelectData.CurrentClass, Account = agent->ServiceAccountIndex });
        }
        if (logged.Add($"read {center.Length} {picked.Length} {agent->ServiceAccountIndex} {agent->DataCenter}"))
            Plugin.Log.Information($"CharacterList: character selection: {center.Length} on the data center, {picked.Length} on the world, service account {agent->ServiceAccountIndex}, data center {agent->DataCenter}; {characters.Length} known.");
    }

    private void Put(KnownCharacter now)
    {
        if (now.Id == 0 || now.Name.Length is < 3 or > 32 || now.Name.Count(c => c == ' ') != 1 || now.Name.Any(c => !char.IsLetter(c) && c is not (' ' or '\'' or '-')) || WorldOf(now.Home).CenterId == 0)
            return; // an empty place in the game's list
        if (now.Race > 8)
            now.Race = 0;
        if (now.Account is < 0 or > 20)
            now.Account = -1;
        if (WorldOf(now.World).CenterId == 0)
            now.World = 0;
        var known = Array.Find(characters, c => c.Id == now.Id);
        if (known == null)
        {
            if (now.World == 0)
                now.World = now.Home;
            Keep([.. characters, now]);
            return;
        }
        // The game leaves things out, such as the race of a character that visits another data center.
        var (race, sex) = now.Race == 0 ? (known.Race, known.Sex) : (now.Race, now.Sex);
        var world = now.World == 0 ? known.World : now.World;
        var account = now.Account < 0 ? known.Account : now.Account;
        var job = now.Job == 0 || Plugin.DataManager.GetExcelSheet<ClassJob>().GetRowOrDefault(now.Job) == null ? known.Job : now.Job;
        if ((known.Name, known.Home, known.World, known.Race, known.Sex, known.Account, known.Job) == (now.Name, now.Home, world, race, sex, account, job))
            return;
        (known.Name, known.Home, known.World, known.Race, known.Sex, known.Account, known.Job) = (now.Name, now.Home, world, race, sex, account, job);
        Save();
    }

    private void LogOnce(Exception ex, string what)
    {
        if (logged.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
