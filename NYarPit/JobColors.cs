using System.Collections.Generic;
using System.Numerics;
using LuminaClassJob = Lumina.Excel.Sheets.ClassJob;

namespace NYarPit;

// Saved in the settings file: never reorder, only add at the end.
public enum JobColorMode
{
    Role = 0,
    Job = 1,
}

// Colors for player nameplates by role or by job. Roles come from the game's ClassJob sheet, not from a list of IDs.
public static class JobColors
{
    private enum Role { None, Tank, Healer, Melee, Ranged, Caster, Limited, Gatherer, Crafter }

    private static readonly Dictionary<Role, Vector4> RoleColors = new()
    {
        // Hue of the game's job icon backgrounds (#364598, #3B6629, #663535), made brighter for an HP bar.
        [Role.Tank] = Rgb(0x475BC8),
        [Role.Healer] = Rgb(0x62AA44),
        [Role.Melee] = Rgb(0xC83C3C),
        // Measured on the owner's custom job icons (screenshots, 2026-12-15).
        [Role.Ranged] = Rgb(0xC8AA2C),
        [Role.Caster] = Rgb(0x9D2CC8),
        [Role.Limited] = Rgb(0x26B9C8),
        [Role.Gatherer] = Rgb(0xC8B695),
        [Role.Crafter] = Rgb(0x8C8EC5),
    };

    // For the places of a group in the Party Finder (RoleSquares).
    public static Vector4 Tank => RoleColors[Role.Tank];
    public static Vector4 Healer => RoleColors[Role.Healer];
    public static Vector4 Damage => RoleColors[Role.Melee];
    public static Vector4 Ranged => RoleColors[Role.Ranged];
    public static Vector4 Caster => RoleColors[Role.Caster];

    // FF Logs' own style sheet (global-ff.css, archived 2026-06-29). Classes share the color of their job;
    // Arcanist = Summoner. Jobs not listed (Beastmaster, crafters, gatherers: FF Logs has none) use their role color.
    private static readonly Dictionary<string, Vector4> ByJob = new()
    {
        ["PLD"] = Rgb(0xA8D2E6), ["GLA"] = Rgb(0xA8D2E6),
        ["WAR"] = Rgb(0xCF2621), ["MRD"] = Rgb(0xCF2621),
        ["DRK"] = Rgb(0xD126CC),
        ["GNB"] = Rgb(0x998D50),
        ["WHM"] = Rgb(0xFFF0DC), ["CNJ"] = Rgb(0xFFF0DC),
        ["SCH"] = Rgb(0x8657FF),
        ["AST"] = Rgb(0xFFE74A),
        ["SGE"] = Rgb(0x80A0F0),
        ["MNK"] = Rgb(0xD69C00), ["PGL"] = Rgb(0xD69C00),
        ["DRG"] = Rgb(0x4164CD), ["LNC"] = Rgb(0x4164CD),
        ["NIN"] = Rgb(0xAF1964), ["ROG"] = Rgb(0xAF1964),
        ["SAM"] = Rgb(0xE46D04),
        ["RPR"] = Rgb(0x965A90),
        ["VPR"] = Rgb(0x108210),
        ["BRD"] = Rgb(0x91BA5E), ["ARC"] = Rgb(0x91BA5E),
        ["MCH"] = Rgb(0x6EE1D6),
        ["DNC"] = Rgb(0xE2B0AF),
        ["BLM"] = Rgb(0xA579D6), ["THM"] = Rgb(0xA579D6),
        ["SMN"] = Rgb(0x2D9B78), ["ACN"] = Rgb(0x2D9B78),
        ["RDM"] = Rgb(0xE87B7B),
        ["PCT"] = Rgb(0xFC92E1),
        ["BLU"] = Rgb(0x2459FF),
    };

    // Job row -> colors, filled as jobs are seen (the sheet never changes while the game runs).
    private static readonly Dictionary<uint, (Vector4? Role, Vector4? Job)> Known = new();

    // Null = unknown job: the caller keeps its own color.
    public static Vector4? Of(uint classJobId, JobColorMode mode)
    {
        if (!Known.TryGetValue(classJobId, out var colors))
        {
            colors = Find(classJobId);
            Known[classJobId] = colors;
        }
        return mode == JobColorMode.Job ? colors.Job : colors.Role;
    }

    private static readonly Dictionary<string, Vector4?> ByAbbreviation = new();

    // The job's color, a little lighter to read well as text. Null: every job, or unknown.
    public static Vector4? TextOf(string job)
    {
        if (job == "")
            return null;
        if (!ByAbbreviation.TryGetValue(job, out var color))
        {
            foreach (var row in Plugin.DataManager.GetExcelSheet<LuminaClassJob>())
                if (row.Abbreviation.ExtractText() == job && Of(row.RowId, JobColorMode.Job) is { } found)
                    color = Vector4.Lerp(found, Vector4.One, 0.25f);
            ByAbbreviation[job] = color;
        }
        return color;
    }

    private static readonly Dictionary<uint, bool> Healers = new();

    public static bool IsHealer(uint classJobId)
    {
        if (!Healers.TryGetValue(classJobId, out var healer))
            Healers[classJobId] = healer = Plugin.DataManager.GetExcelSheet<LuminaClassJob>().TryGetRow(classJobId, out var row) && RoleOf(row) == Role.Healer;
        return healer;
    }

    private static (Vector4? Role, Vector4? Job) Find(uint classJobId)
    {
        if (!Plugin.DataManager.GetExcelSheet<LuminaClassJob>().TryGetRow(classJobId, out var row))
            return (null, null);

        Vector4? role = RoleColors.TryGetValue(RoleOf(row), out var r) ? r : null;
        Vector4? job = ByJob.TryGetValue(row.Abbreviation.ExtractText(), out var j) ? j : role;
        return (role, job);
    }

    // ClassJob sheet (checked in the game files 2026-12-15): Role 1 tank, 2 melee, 3 ranged or caster, 4 healer, 0 crafter or
    // gatherer. ClassJobCategory: 30 Disciple of War, 31 of Magic, 32 of the Land, 33 of the Hand.
    private static Role RoleOf(LuminaClassJob row)
    {
        if (row.IsLimitedJob)
            return Role.Limited;

        return (row.Role, row.ClassJobCategory.RowId) switch
        {
            (1, _) => Role.Tank,
            (4, _) => Role.Healer,
            (2, _) => Role.Melee,
            (3, 30) => Role.Ranged,
            (3, 31) => Role.Caster,
            (0, 32) => Role.Gatherer,
            (0, 33) => Role.Crafter,
            _ => Role.None,
        };
    }

    private static Vector4 Rgb(uint hex)
        => new(((hex >> 16) & 0xFF) / 255f, ((hex >> 8) & 0xFF) / 255f, (hex & 0xFF) / 255f, 1f);
}
