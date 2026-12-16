using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Group;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Arrays;
using FFXIVClientStructs.FFXIV.Component.GUI;
using LuminaFieldMarker = Lumina.Excel.Sheets.FieldMarker;
using LuminaClassJob = Lumina.Excel.Sheets.ClassJob;

namespace SamplePlugin;

// One member on a party or alliance frame. Line: which row or column. Block: which of the other alliances (party: 0).
// Enmity (enemy list): the game's sign, 0 green, 1 yellow, 2 orange, 3 red, -1 unknown.
// Near = the game has this character loaded, so it can be targeted.
public readonly record struct GroupMember(int Line, int Index, uint EntityId, UnitValues Values, bool Near, int Block = 0, int Enmity = -1);

// Who is in the party, the alliance and the enemy list, and their health. Only reads.
public static unsafe class GroupReader
{
    private const uint Nobody = 0xE0000000;
    private static readonly string[] TestJobs = ["PLD", "WAR", "WHM", "SGE", "DRG", "RPR", "BRD", "BLM"];
    private static uint[]? testJobIds;

    // In the order of the game's own party list.
    public static List<GroupMember> Party(GroupFrame frame, IPlayerCharacter me)
    {
        var found = new List<(uint EntityId, UnitValues Values, bool Near)>();
        var manager = GroupManager.Instance();
        var group = manager == null ? null : &manager->MainGroup;
        var size = group == null ? 0 : Math.Min((int)group->MemberCount, group->PartyMembers.Length);

        var hud = AgentHUD.Instance();
        var listed = hud == null ? 0 : Math.Clamp((int)hud->PartyMemberCount, 0, hud->PartyMembers.Length);
        if (listed > 0 && listed >= size)
        {
            // Also has duty support characters, which the group itself does not know.
            for (var i = 0; i < listed; i++)
            {
                ref var entry = ref hud->PartyMembers[i];
                if (IsSomeone(entry.EntityId) && Near(entry.EntityId, me) is { } near)
                    found.Add((entry.EntityId, near, true));
                else if (group != null && entry.ContentId != 0 && InGroup(group, size, entry.ContentId) is var slot && slot >= 0)
                    found.Add((entry.EntityId, FarAway(ref group->PartyMembers[slot]), false));
                else if (entry.ContentId != 0 || IsSomeone(entry.EntityId))
                    found.Add((entry.EntityId, new UnitValues(entry.Name.ToString(), 0, 0, 0, 1, 0, 0), false)); // in another world or zone: only the name is known
            }
        }
        else
        {
            for (var i = 0; i < size; i++)
            {
                ref var member = ref group->PartyMembers[i];
                if (Near(member.EntityId, me) is { } near)
                    found.Add((member.EntityId, near, true));
                else
                    found.Add((member.EntityId, FarAway(ref member), false));
            }
        }

        if (found.Count == 0)
            found.Add((me.EntityId, UnitFrames.ValuesOf(me, me), true));
        AddChocobo(found, frame, me);
        if (found.Count == 1 && !frame.ShowAlone)
            return [];
        if (!frame.ShowMe)
            found.RemoveAll(f => f.EntityId == me.EntityId);
        return Lines(found, frame.PerLine);
    }

    // Your own chocobo, last. Whatever the game's list does with it, it shows once or not at all.
    private static void AddChocobo(List<(uint EntityId, UnitValues Values, bool Near)> found, GroupFrame frame, IPlayerCharacter me)
    {
        if (Plugin.BuddyList.CompanionBuddy is not { } chocobo || !IsSomeone(chocobo.EntityId))
            return;
        found.RemoveAll(f => f.EntityId == chocobo.EntityId);
        if (frame.ShowChocobo && Near(chocobo.EntityId, me) is { } values)
            found.Add((chocobo.EntityId, values, true));
    }

    // The other alliances, each a block of its own.
    public static List<GroupMember> Alliance(GroupFrame frame, IPlayerCharacter me)
    {
        var result = new List<GroupMember>();
        var manager = GroupManager.Instance();
        if (manager == null || !manager->MainGroup.IsAlliance)
            return result;

        var group = &manager->MainGroup;
        var perBlock = group->IsSmallGroupAlliance ? 4 : 8;
        var blocks = new Dictionary<int, List<(uint EntityId, UnitValues Values, bool Near)>>();
        for (var i = 0; i < group->AllianceMembers.Length; i++)
        {
            ref var member = ref group->AllianceMembers[i];
            if (!IsSomeone(member.EntityId))
                continue;
            var near = Near(member.EntityId, me);
            if (!blocks.TryGetValue(i / perBlock, out var block))
                block = blocks[i / perBlock] = [];
            block.Add((member.EntityId, near ?? FarAway(ref member), near != null));
        }
        foreach (var (number, block) in blocks)
            result.AddRange(Lines(block, frame.PerLine, number));
        return result;
    }

    // The same enemies in the same order as the game's own enemy list: what the game gives that window to show.
    public static List<GroupMember> Enemies(GroupFrame frame, IPlayerCharacter me)
    {
        var found = new List<(uint EntityId, UnitValues Values, bool Near)>();
        var enmity = new List<int>();
        var numbers = EnemyListNumberArray.Instance();
        var names = EnemyListStringArray.Instance();
        if (numbers == null)
            return [];
        for (var i = 0; i < Math.Min(numbers->EnemyCount, numbers->Enemies.Length); i++)
        {
            ref var enemy = ref numbers->Enemies[i];
            var id = (uint)enemy.EntityId;
            if (!IsSomeone(id))
                continue;
            enmity.Add(EnmityOf(i));
            if (Near(id, me) is { } near)
                found.Add((id, near with { IsPlayer = false, Hostile = true }, true));
            else
                // Not loaded: the list only knows a name and a percentage.
                found.Add((id, new UnitValues(names != null && i < names->Members.Length ? names->Members[i].EnemyName.ToString() : "", 0, 0, (uint)Math.Clamp(enemy.RemainingHPPercent, 0, 100), 100, 0, 0, false, true), false));
        }
        return Lines(found, frame.PerLine).Select((m, i) => m with { Enmity = enmity[i] }).ToList();
    }

    // Which picture the game shows on this line of its own list. Only reads a number, also works while that list is hidden by us.
    private static int EnmityOf(int line)
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("_EnemyList").Address;
        if (addon == null)
            return -1;
        // The lines: node 2, then copies of it numbered 20001 and up. Their sign is image 13 (EnemyList.uld).
        var node = addon->GetNodeById(line == 0 ? 2u : 20000u + (uint)line);
        if (node == null || (ushort)node->Type < 1000)
            return -1;
        var component = ((AtkComponentNode*)node)->Component;
        if (component == null)
            return -1;
        var sign = component->UldManager.SearchNodeById(13);
        if (sign == null || sign->Type != NodeType.Image)
            return -1;
        var picture = ((AtkImageNode*)sign)->PartId;
        return picture <= 3 ? (int)picture : -1;
    }

    public static List<GroupMember> TestEnemies(GroupFrame frame)
        => Lines(Enumerable.Range(0, 8).Select(i => (0u, new UnitValues($"Test Enemy {i + 1}", 100, 0, (uint)(100 - i * 23 % 70) * 1000, 100_000, 0, 0, false, true), true)).ToList(), frame.PerLine).Select((m, i) => m with { Enmity = 3 - i % 4 }).ToList();

    // The icon with the letter of one of the other alliances, 0 if there is none. The game itself only writes these letters as
    // text, so these are its waymarks A, B, C and D.
    public static uint LetterIcon(int block, bool test)
    {
        var letter = block + 1; // test: as if you were in A
        if (!test)
        {
            var manager = GroupManager.Instance();
            if (manager == null)
                return 0;
            letter = manager->MainGroup.GetAllianceGroupIndexBySlot(block);
        }
        return IconOfLetter(letter);
    }

    // Our own alliance: the first letter that none of the others has.
    public static uint OwnLetterIcon(int others)
    {
        var manager = GroupManager.Instance();
        if (manager == null)
            return 0;
        var taken = Enumerable.Range(0, others).Select(i => (int)manager->MainGroup.GetAllianceGroupIndexBySlot(i)).ToList();
        return IconOfLetter(Enumerable.Range(0, others + 1).First(letter => !taken.Contains(letter)));
    }

    // 0 = A.
    public static uint IconOfLetter(int letter)
    {
        // FieldMarker rows: 1 to 4 = A to D, then the numbers.
        return letter is >= 0 and < 4 && Plugin.DataManager.GetExcelSheet<LuminaFieldMarker>().TryGetRow((uint)letter + 1, out var row) ? (uint)row.UiIcon : 0;
    }

    // Made-up members, to set up the look without a group: 8 for the party, 2 x 8 for the alliance.
    public static List<GroupMember> Test(GroupFrame frame, bool alliance)
    {
        testJobIds ??= TestJobs.Select(job => Plugin.DataManager.GetExcelSheet<LuminaClassJob>().FirstOrDefault(r => r.Abbreviation.ExtractText() == job).RowId).ToArray();
        var made = Enumerable.Range(0, alliance ? 16 : 8)
            .Select(i => (0u, new UnitValues($"Member {i + 1}", 100, testJobIds[i % 8], (uint)(100 - i * 23 % 70) * 1000, 100_000, (uint)(100 - i * 31 % 80) * 100, 10_000), true)).ToList();
        return alliance ? [.. Lines(made[..8], frame.PerLine), .. Lines(made[8..], frame.PerLine, 1)] : Lines(made, frame.PerLine);
    }

    public static List<GroupMember> Lines(List<(uint EntityId, UnitValues Values, bool Near)> members, int perLine, int block = 0)
    {
        perLine = Math.Max(1, perLine);
        return members.Select((m, i) => new GroupMember(i / perLine, i % perLine, m.EntityId, m.Values, m.Near, block)).ToList();
    }

    private static bool IsSomeone(uint entityId) => entityId is not (0 or Nobody);

    private static UnitValues? Near(uint entityId, IPlayerCharacter me)
        => IsSomeone(entityId) && Plugin.ObjectTable.SearchByEntityId(entityId) is ICharacter character ? UnitFrames.ValuesOf(character, me) : null;

    private static int InGroup(GroupManager.Group* group, int size, ulong contentId)
    {
        for (var i = 0; i < size; i++)
            if (group->PartyMembers[i].ContentId == contentId)
                return i;
        return -1;
    }

    // Too far to be loaded: what the server tells about the group.
    private static UnitValues FarAway(ref PartyMember member)
        => new(member.NameString, member.Level, member.ClassJob, member.CurrentHP, Math.Max(1, member.MaxHP), member.CurrentMP, member.MaxMP);
}
