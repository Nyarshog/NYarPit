using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NYarPit;

public sealed class Profile
{
    public string Name { get; set; } = "";
    public DateTime SavedAt { get; set; }
    // Made automatically before a profile is loaded.
    public bool IsBackup { get; set; }
    // All settings of the plugin, like in its settings file.
    public JObject Settings { get; set; } = new();

    [JsonIgnore] public string File = "";
}

// What Load can bring back on its own, each with the settings that belong to it (Profiles.PartOf).
[Flags]
public enum ProfileParts
{
    HotbarRules = 1, Trackers = 2, Combat = 4, UnitFrames = 8, Auras = 16, Nameplates = 32, Hud = 64, Windows = 128, System = 256,
    All = 511,
}

// Profiles: saved copies of all settings, one file each in the plugin's settings folder ("profiles").
public sealed class Profiles
{
    private const string SharePrefix = "NYARPIT1:";
    private const int MostBackups = 5;
    private const int LargestShared = 8 * 1024 * 1024;

    private readonly string folder;
    private readonly List<Profile> all = [];
    private Profile? defaults;

    public Profiles(string folder)
    {
        this.folder = folder;
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.GetFiles(folder, "*.json"))
        {
            try
            {
                if (JsonConvert.DeserializeObject<Profile>(File.ReadAllText(file)) is not { Settings.Count: > 0 } profile)
                    continue;
                profile.File = file;
                all.Add(profile);
            }
            catch (Exception)
            {
                // Not a profile, or damaged: left alone, not shown.
            }
        }
    }

    public string Folder => folder;
    public IEnumerable<Profile> Saved => all.Where(p => !p.IsBackup).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase);
    public IEnumerable<Profile> Backups => all.Where(p => p.IsBackup).OrderByDescending(p => p.SavedAt);

    // The built-in one: what a fresh install starts with.
    public Profile Default => defaults ??= new Profile { Name = "Default", Settings = Copy(Configuration.Defaults()) };

    public static JObject Copy(Configuration config) => JObject.Parse(JsonConvert.SerializeObject(config));

    public Profile Add(string name, JObject settings, bool isBackup = false)
    {
        name = name.Trim();
        if (name == "")
            name = "Profile";
        var free = name;
        for (var i = 2; free.Equals("Default", StringComparison.OrdinalIgnoreCase) || all.Exists(p => p.Name.Equals(free, StringComparison.OrdinalIgnoreCase)); i++)
            free = $"{name} ({i})";

        // The name in the file name is only for people; the ending keeps it unique.
        var readable = string.Concat(free.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Trim();
        var profile = new Profile { Name = free, SavedAt = DateTime.Now, IsBackup = isBackup, Settings = settings };
        profile.File = Path.Combine(folder, $"{readable[..Math.Min(40, readable.Length)]}-{Guid.NewGuid().ToString("N")[..6]}.json");
        Write(profile);
        all.Add(profile);
        return profile;
    }

    public void Overwrite(Profile profile, JObject settings)
    {
        profile.Settings = settings;
        profile.SavedAt = DateTime.Now;
        Write(profile);
    }

    public void Delete(Profile profile)
    {
        File.Delete(profile.File);
        all.Remove(profile);
    }

    // Written next to it first, so a crash halfway never damages a profile.
    private static void Write(Profile profile)
    {
        var next = profile.File + ".new";
        File.WriteAllText(next, JsonConvert.SerializeObject(profile, Formatting.Indented));
        File.Move(next, profile.File, true);
    }

    // Puts a profile's settings into the running ones, and keeps a backup of what was there.
    public void Load(Profile profile, Configuration config, ProfileParts parts)
    {
        // First read everything, so a damaged profile changes nothing. One from before every feature had its own switch gets them here:
        // the switch of a whole tab also counts when only a part of that tab is loaded.
        var saved = profile.Settings.ToObject<Configuration>()!;
        var split = saved.SplitSwitches();
        GameLanguage.Update(saved);
        var values = new List<(PropertyInfo Property, object Value)>();
        foreach (var property in typeof(Configuration).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanWrite || property.Name is nameof(Configuration.Version) or nameof(Configuration.SetupWanted) or nameof(Configuration.NamesLanguage) or nameof(Configuration.TextLanguage) || !IsIn(property.Name, parts))
                continue;
            var isThere = profile.Settings[property.Name] is { Type: not JTokenType.Null } || (split && property.Name == nameof(Configuration.HotbarLooksEnabled));
            if (isThere && property.GetValue(saved) is { } value)
                values.Add((property, value));
        }

        Add($"Backup {DateTime.Now:yyyy-MM-dd HH.mm.ss}", Copy(config), true);
        foreach (var old in Backups.Skip(MostBackups).ToList())
            Delete(old);

        foreach (var (property, value) in values)
            property.SetValue(config, value);
        // The places in the defaults are the owner's, for an unusual keypad: never for others (owner, 2026-12-18).
        if (profile == defaults && parts.HasFlag(ProfileParts.Hud) && parts.HasFlag(ProfileParts.Windows))
            ScreenFit.StartAtGamePlaces(config);
        config.FitPlacesToScreen = profile == defaults && parts == ProfileParts.All; // a saved profile has its own places
        config.EnsureDefaults(); // profiles saved by an older version
        config.Save();
    }

    private static bool IsNameplates(string setting) => setting.StartsWith("Nameplate", StringComparison.Ordinal) || setting == nameof(Configuration.CompanionsSplit);

    private static bool IsIn(string setting, ProfileParts parts) => (PartOf(setting) & parts) != 0;

    private static ProfileParts PartOf(string setting) => setting switch
    {
        _ when IsNameplates(setting) => ProfileParts.Nameplates,
        _ when setting.StartsWith("Tracker", StringComparison.Ordinal) => ProfileParts.Trackers,
        _ when setting.StartsWith("UnitFrame", StringComparison.Ordinal) => ProfileParts.UnitFrames,
        _ when setting.StartsWith("Aura", StringComparison.Ordinal) => ProfileParts.Auras,
        _ when setting.StartsWith("Meter", StringComparison.Ordinal) => ProfileParts.Combat,
        nameof(Configuration.MiscBossCasts) or nameof(Configuration.MiscMouseoverCast) or nameof(Configuration.AoeMarkers) => ProfileParts.Combat,
        nameof(Configuration.ReskinBags) or nameof(Configuration.ReskinClickMenus) or nameof(Configuration.ReskinPopups) or nameof(Configuration.ReskinIcons)
            or nameof(Configuration.ShowActionIdInTooltip) or nameof(Configuration.MiscLoot) => ProfileParts.Windows,
        _ when setting.StartsWith("ReskinWindow", StringComparison.Ordinal) => ProfileParts.Windows,
        nameof(Configuration.MiscMinimapButton) or nameof(Configuration.MiscSystemMenuLine) or nameof(Configuration.MiscCharacters) or nameof(Configuration.MiscReloadPlugins) or nameof(Configuration.WindowListWidth) => ProfileParts.System,
        nameof(Configuration.MiscHideInventoryGrid) or nameof(Configuration.MiscHideJobGauges) => ProfileParts.Hud,
        nameof(Configuration.HotbarLooksEnabled) or nameof(Configuration.CooldownSwipe) or nameof(Configuration.CooldownText) or nameof(Configuration.ChargesText)
            or nameof(Configuration.HideResourceCost) or nameof(Configuration.HideShortcutText) or nameof(Configuration.ShortcutText)
            or nameof(Configuration.OutOfRangeOverlay) or nameof(Configuration.OutOfRangeColor) => ProfileParts.Hud,
        nameof(Configuration.ReskinEnabled) or nameof(Configuration.MiscEnabled) => 0, // always on now
        nameof(Configuration.AoeInspectorOn) => 0,
        nameof(Configuration.PopotoScaler) => ProfileParts.System,
        _ when setting.StartsWith("Reskin", StringComparison.Ordinal) => ProfileParts.Hud,
        _ => ProfileParts.HotbarRules,
    };

    // ---------- Sharing: the whole profile as one line of text ----------

    public static string ToShare(Profile profile)
    {
        var json = JsonConvert.SerializeObject(new Profile { Name = profile.Name, SavedAt = profile.SavedAt, Settings = profile.Settings });
        using var packed = new MemoryStream();
        using (var zip = new GZipStream(packed, CompressionLevel.Optimal))
            zip.Write(Encoding.UTF8.GetBytes(json));
        return SharePrefix + Convert.ToBase64String(packed.ToArray());
    }

    public static bool IsShared(string text) => text.StartsWith(SharePrefix, StringComparison.Ordinal);

    // Null: not a shared profile.
    public static Profile? FromShare(string? text)
    {
        text = text?.Trim() ?? "";
        if (!text.StartsWith(SharePrefix, StringComparison.Ordinal))
            return null;

        try
        {
            using var zip = new GZipStream(new MemoryStream(Convert.FromBase64String(text[SharePrefix.Length..])), CompressionMode.Decompress);
            using var json = new MemoryStream();
            var part = new byte[81920];
            int count;
            while ((count = zip.Read(part)) > 0)
            {
                json.Write(part, 0, count);
                if (json.Length > LargestShared)
                    return null;
            }
            return JsonConvert.DeserializeObject<Profile>(Encoding.UTF8.GetString(json.ToArray())) is { Settings.Count: > 0 } profile ? profile : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // ---------- Changes: only what differs from the defaults, readable ----------

    public string Changes(string name, JObject settings)
    {
        var text = new StringBuilder();
        text.AppendLine($"N'yar'pit profile \"{name}\": what differs from the defaults (default -> profile)");
        var lines = new List<string>();
        Compare("", Readable(Default.Settings), Readable(settings), lines);
        foreach (var line in lines)
            text.AppendLine(line);
        if (lines.Count == 0)
            text.AppendLine("(nothing)");
        return text.ToString();
    }

    // Choices as names ("TopLeft") instead of their saved numbers.
    private static JObject Readable(JObject settings)
    {
        var serializer = new JsonSerializer();
        serializer.Converters.Add(new Newtonsoft.Json.Converters.StringEnumConverter());
        return JObject.FromObject(settings.ToObject<Configuration>()!, serializer);
    }

    private static void Compare(string path, JObject before, JObject after, List<string> lines)
    {
        foreach (var (name, value) in after)
        {
            if (value == null || IsOld(path, name))
                continue;
            var was = before[name];
            var here = path == "" ? name : $"{path}.{name}";
            if (value is JObject inside && was is JObject wasInside && !IsColor(inside))
                Compare(here, wasInside, inside, lines);
            else if (Text(value) is var now && Text(was) is var then && now != then)
                lines.Add(value is JArray ? $"{here}: {now}" : $"{here}: {then} -> {now}");
        }
    }

    // Settings that only exist to carry over older versions.
    private static bool IsOld(string path, string name)
    {
        if (name is "Version" or nameof(Configuration.NamesLanguage) or nameof(Configuration.TextLanguage) or "CompanionsSplit" or "BuiltInAntPresetsAdded" || name.EndsWith("Made", StringComparison.Ordinal))
            return true;
        var isStyle = typeof(Configuration).GetProperty(path == "" ? name : path)?.PropertyType == typeof(NameplateStyle);
        if (path == "")
            return name.StartsWith("Reaper", StringComparison.Ordinal) || (IsNameplates(name) && name != nameof(Configuration.NameplateSimple) && !isStyle);
        return isStyle && name is "TextSize" or "TextInset" or "IconGap" or "TextColor" or "TextOutlineColor" or "ShortenNames" or "ShortenOver" && isStyle;
    }

    private static bool IsColor(JObject value) => value.Count == 4 && value["X"] != null && value["Y"] != null && value["Z"] != null && value["W"] != null;

    private static string Text(JToken? value)
    {
        switch (value)
        {
            case null:
                return "?";
            case JObject color when IsColor(color):
                return $"({Text(color["X"])}, {Text(color["Y"])}, {Text(color["Z"])}, {Text(color["W"])})";
            case JArray list: // rules and presets; preset IDs are random
                var copy = (JArray)list.DeepClone();
                foreach (var entry in copy.OfType<JObject>())
                    entry.Remove("Id");
                return copy.ToString(Formatting.None);
            case JValue { Type: JTokenType.Float } number:
                return Math.Round(number.Value<double>(), 3).ToString(CultureInfo.InvariantCulture);
            default:
                return value.ToString(Formatting.None);
        }
    }
}
