using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NYarPit;

// What a code for hotbar rules or trackers holds: one rule, one tracker, or a group with all that is in it, and the presets they use.
public sealed class SharedRules
{
    public int Version { get; set; } = RuleShare.Version;
    public HotbarRuleGroup? Group { get; set; }
    public List<GlowRule> Glows { get; set; } = [];
    public List<BarRule> Bars { get; set; } = [];
    public List<BarRule> Texts { get; set; } = [];
    public TrackerGroup? TrackerGroup { get; set; }
    public List<Tracker> Trackers { get; set; } = [];
    public List<AppearancePreset> Presets { get; set; } = [];
    public List<BarPreset> BarPresets { get; set; } = [];
    public List<TextPreset> TextPresets { get; set; } = [];

    // Rules look actions and statuses up by name, and names and job letters differ per game language: with these they can be translated.
    public string Language { get; set; } = "";
    public Dictionary<string, uint[]> Actions { get; set; } = [];
    public Dictionary<string, uint[]> Statuses { get; set; } = [];
    public Dictionary<string, uint> Jobs { get; set; } = [];

    // A preset had a picture from the maker's own disk: it is replaced by the plugin's ants.
    public bool LostPicture { get; set; }

    [JsonIgnore] public bool IsTrackers => TrackerGroup != null || Trackers.Count > 0;
    [JsonIgnore] public int Count => Glows.Count + Bars.Count + Texts.Count + Trackers.Count;
}

// Codes for sharing hotbar rules and trackers: right click > Copy code, and Paste. A code comes from anyone: everything in it is checked
// (Clean), pasting only adds, and nothing with a file path gets in or out.
public sealed class RuleShare(Configuration config, RuleEngine engine)
{
    public const int Version = 1;
    private const string Prefix = "NYPRULES:";
    private const int Largest = 4 * 1024 * 1024, MostRules = 300, MostIds = 8;

    // ---------- Copy ----------

    public SharedRules Of(HotbarRuleGroup group)
    {
        var shared = new SharedRules { Group = Clone(group) };
        foreach (var rule in HotbarRules.All(config).Where(r => r.GroupId == group.Id))
            Put(shared, rule, rule.Job);
        return Finish(shared);
    }

    public SharedRules Of(IHotbarRule rule)
    {
        var shared = new SharedRules();
        Put(shared, rule, HotbarRules.JobOf(rule, HotbarRules.GroupOf(rule, config)));
        return Finish(shared);
    }

    public SharedRules Of(TrackerGroup group)
        => Finish(new SharedRules { TrackerGroup = Clone(group), Trackers = config.Trackers.Where(t => t.GroupId == group.Id).Select(Clone).ToList() });

    public SharedRules Of(Tracker tracker)
    {
        var copy = Clone(tracker);
        if (config.TrackerGroups.Find(g => g.Id == tracker.GroupId) is { } group)
        {
            // Alone it has its own job and place.
            copy.Job = Trackers.JobOf(tracker, group);
            var free = group.Layout == TrackerLayout.Free;
            copy.X = group.X + (free ? tracker.X : 0);
            copy.Y = group.Y + (free ? tracker.Y : 0);
        }
        return Finish(new SharedRules { Trackers = [copy] });
    }

    private void Put(SharedRules shared, IHotbarRule rule, string job)
    {
        IHotbarRule copy = rule is GlowRule glow ? Clone(glow) : Clone((BarRule)rule);
        copy.Job = job;
        switch (HotbarRules.KindOf(rule, config))
        {
            case HotbarRuleKind.Glow:
                shared.Glows.Add((GlowRule)copy);
                break;
            case HotbarRuleKind.Bar:
                shared.Bars.Add((BarRule)copy);
                break;
            default:
                shared.Texts.Add((BarRule)copy);
                break;
        }
    }

    // The presets, and the numbers of all names.
    private SharedRules Finish(SharedRules shared)
    {
        foreach (var rule in shared.Glows)
            rule.PresetId = Take(shared.Presets, config.Presets.Find(p => p.Id == rule.PresetId));
        foreach (var bar in shared.Bars)
            bar.PresetId = Take(shared.BarPresets, config.BarPresets.Find(p => p.Id == bar.PresetId) ?? config.BarPresets.FirstOrDefault());
        foreach (var text in shared.Texts)
            text.PresetId = Take(shared.TextPresets, config.TextPresets.Find(p => p.Id == text.PresetId) ?? config.TextPresets.FirstOrDefault());
        foreach (var tracker in shared.Trackers)
            tracker.GlowPresetId = tracker.Glow ? Take(shared.Presets, config.Presets.Find(p => p.Id == tracker.GlowPresetId && Trackers.CanGlow(p)) ?? config.Presets.Find(Trackers.CanGlow)) : "";
        foreach (var preset in shared.Presets)
            shared.LostPicture |= WithoutFile(preset);

        shared.Language = Plugin.DataManager.Language.ToString();
        EachName(shared, (name, kind) =>
        {
            if (name == "")
                return name;
            if (kind == NameKind.Job)
            {
                if (JobLetters.RowOf(name) is var row and not 0)
                    shared.Jobs[name] = row;
                return name;
            }
            if (kind != NameKind.Status && engine.GetActionIds(name) is { Count: > 0 } actions)
                shared.Actions[name] = [.. actions.OrderByDescending(RuleEngine.IsLearned).Take(MostIds)];
            else if (kind != NameKind.Action && engine.GetStatusIds(name) is { Count: > 0 } statuses)
                shared.Statuses[name] = [.. statuses.Take(MostIds)];
            return name;
        });
        return shared;
    }

    private static string Take<T>(List<T> taken, T? preset) where T : class
    {
        if (preset == null)
            return "";
        var copy = Clone(preset);
        if (!taken.Exists(p => IdOf(p) == IdOf(copy)))
            taken.Add(copy);
        return IdOf(copy);
    }

    public static string ToCode(SharedRules shared)
    {
        using var packed = new MemoryStream();
        using (var zip = new BrotliStream(packed, CompressionLevel.SmallestSize, true))
            zip.Write(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(shared, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore })));
        return Prefix + Convert.ToBase64String(packed.ToArray());
    }

    // ---------- Paste ----------

    // Null: nothing usable, "why" says it.
    public SharedRules? Read(string? text, out string why)
    {
        text = text?.Trim().Trim('`').Trim() ?? "";
        why = Profiles.IsShared(text) ? Lang.Of("This is a whole profile. Paste it under System > Profiles.") : Lang.Of("There is no code for rules or trackers in the clipboard.");
        if (!text.StartsWith(Prefix, StringComparison.Ordinal))
            return null;

        why = Lang.Of("This code is damaged or not complete. Copy all of it and try again.");
        try
        {
            using var zip = new BrotliStream(new MemoryStream(Convert.FromBase64String(text[Prefix.Length..])), CompressionMode.Decompress);
            using var json = new MemoryStream();
            var part = new byte[81920];
            int count;
            while ((count = zip.Read(part)) > 0)
            {
                json.Write(part, 0, count);
                if (json.Length > Largest)
                    return null;
            }
            var shared = JsonConvert.DeserializeObject<SharedRules>(Encoding.UTF8.GetString(json.ToArray()), new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore, TypeNameHandling = TypeNameHandling.None });
            if (shared == null)
                return null;
            if (shared.Version > Version)
            {
                why = Lang.Of("This code was made by a newer N'yar'pit. Update yours first.");
                return null;
            }
            if (shared.Count > MostRules || (shared.Count == 0 && shared.Group == null && shared.TrackerGroup == null))
                return null;
            Clean(shared);
            Translate(shared);
            return shared;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "RuleShare: a pasted code could not be read.");
            return null;
        }
    }

    private static void Clean(SharedRules shared)
    {
        CleanObject(shared);
        foreach (var condition in Conditions(shared))
            condition.Upgraded = true;
        foreach (var preset in shared.Presets)
        {
            shared.LostPicture |= WithoutFile(preset);
            preset.PieceWidth = Math.Clamp(preset.PieceWidth, 8, 200);
            preset.PieceHeight = Math.Clamp(preset.PieceHeight, 8, 200);
            preset.AntSegments = Math.Clamp(preset.AntSegments, 1, AntSheet.MostSegments);
            preset.AntThickness = Math.Clamp(preset.AntThickness, 0.5f, 10f);
        }
        foreach (var look in shared.BarPresets)
        {
            look.Width = Math.Clamp(look.Width, 2, 200);
            look.Height = Math.Clamp(look.Height, 2, 100);
            look.Text.Size = Math.Clamp(look.Text.Size, 4, 64);
        }
        foreach (var look in shared.TextPresets)
            look.Size = Math.Clamp(look.Size, 4, 64);
        foreach (var rule in shared.Glows)
        {
            rule.OldConditionMoved = true;
            rule.Hotbar = Math.Clamp(rule.Hotbar, 1, 10);
            // The exact button is from the maker's own hotbars.
            if (rule.Mode == GlowMode.GameHighlight)
                rule.AutoFindSlot = true;
        }
        foreach (var tracker in shared.Trackers)
        {
            tracker.Look.Size = Math.Clamp(tracker.Look.Size, 8, 256);
            tracker.Look.TimeSize = Math.Clamp(tracker.Look.TimeSize, 4, 64);
            tracker.Look.StackSize = Math.Clamp(tracker.Look.StackSize, 4, 64);
            tracker.Look.Border = Math.Clamp(tracker.Look.Border, 0, 20);
            tracker.Bar.NameText.Size = Math.Clamp(tracker.Bar.NameText.Size, 4, 64);
            tracker.Bar.TimeText.Size = Math.Clamp(tracker.Bar.TimeText.Size, 4, 64);
            tracker.Opacity = Math.Clamp(tracker.Opacity, 0f, 1f);
            tracker.InactiveOpacity = Math.Clamp(tracker.InactiveOpacity, 0f, 1f);
        }
    }

    // Whatever somebody wrote into a code: no choices that do not exist, no endless names or numbers, no holes in lists.
    private static void CleanObject(object thing)
    {
        foreach (var property in thing.GetType().GetProperties())
        {
            if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length > 0)
                continue;
            switch (property.GetValue(thing))
            {
                case string text when text.Length > 256:
                    property.SetValue(thing, text[..256]);
                    break;
                case Enum choice when !Enum.IsDefined(choice.GetType(), choice):
                    property.SetValue(thing, Enum.ToObject(choice.GetType(), 0));
                    break;
                case int number when Math.Abs((long)number) > 100_000:
                    property.SetValue(thing, 0);
                    break;
                case float number when !float.IsFinite(number) || Math.Abs(number) > 1_000_000f:
                    property.SetValue(thing, 0f);
                    break;
                case Vector4 color:
                    property.SetValue(thing, new Vector4(Part(color.X), Part(color.Y), Part(color.Z), Part(color.W)));
                    break;
                case IDictionary or Enum or string or int or float:
                    break;
                case IList list:
                    if (!list.IsFixedSize)
                        for (var i = list.Count - 1; i >= 0; i--)
                            if (list[i] == null)
                                list.RemoveAt(i);
                    foreach (var entry in list)
                        if (entry?.GetType() is { IsClass: true } type && type != typeof(string))
                            CleanObject(entry);
                    break;
                case { } inside when inside.GetType() is { IsClass: true, Namespace: "NYarPit" }:
                    CleanObject(inside);
                    break;
            }
        }
        static float Part(float value) => float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;
    }

    private static void Translate(SharedRules shared)
    {
        // Always: codes made before 0.69.0.6 have the letters of their language.
        EachName(shared, (name, kind) => kind == NameKind.Job && shared.Jobs.TryGetValue(name, out var job) && JobLetters.Of(job) is { Length: > 0 } letters ? letters : name);
        if (shared.Language == "" || shared.Language == Plugin.DataManager.Language.ToString())
            return;
        EachName(shared, (name, kind) =>
        {
            if (kind == NameKind.Job)
                return name;
            var found = "";
            if (kind != NameKind.Status && shared.Actions.TryGetValue(name, out var actions))
                found = actions.Select(RuleEngine.ActionNameOf).FirstOrDefault(n => n != "") ?? "";
            if (found == "" && kind != NameKind.Action && shared.Statuses.TryGetValue(name, out var statuses))
                found = statuses.Select(RuleEngine.StatusNameOf).FirstOrDefault(n => n != "") ?? "";
            return found != "" ? found : name;
        });
        NamesFromIds(shared);
    }

    internal static void NamesFromIds(SharedRules shared)
    {
        // With a chosen ID there is nothing to guess: the rule follows the ID, so the name is the one of that ID.
        foreach (var condition in Conditions(shared))
        {
            if (condition.ActionId > 0 && RuleEngine.ActionNameOf(condition.ActionId) is { Length: > 0 } action)
                condition.ActionName = action;
            if (condition.StatusId > 0 && RuleEngine.StatusNameOf(condition.StatusId) is { Length: > 0 } status)
                condition.StatusName = status;
        }
    }

    // What pasting it will do, in lines for the player.
    public List<string> Describe(SharedRules shared)
    {
        var lines = new List<string>();
        if (shared.Group is { } group)
            lines.Add(Lang.With($"Group \"{group.Name}\"{JobNote(group.Job)}"));
        if (shared.TrackerGroup is { } place)
            lines.Add(Lang.With($"Tracker group \"{place.Name}\"{JobNote(place.Job)}"));
        var rules = shared.Glows.Select(r => (r.Order, Line: Lang.With($"Glow: {r.Name}{JobNote(r.Job)}")))
            .Concat(shared.Bars.Select(r => (r.Order, Line: Lang.With($"Bar: {r.Name}{JobNote(r.Job)}"))))
            .Concat(shared.Texts.Select(r => (r.Order, Line: Lang.With($"Text: {r.Name}{JobNote(r.Job)}"))))
            .OrderBy(r => r.Order).Select(r => r.Line)
            .Concat(shared.Trackers.Select(t => Lang.With($"Tracker: {t.Name}{JobNote(t.Job)}"))).ToList();
        const int most = 12;
        lines.AddRange(rules.Take(most).Select(r => $"   {r}"));
        if (rules.Count > most)
            lines.Add(Lang.With($"   and {rules.Count - most} more"));

        var looks = shared.Presets.Select(p => (p.Name, Own: Same(p, config.Presets)?.Name))
            .Concat(shared.BarPresets.Select(p => (p.Name, Own: Same(p, config.BarPresets)?.Name)))
            .Concat(shared.TextPresets.Select(p => (p.Name, Own: Same(p, config.TextPresets)?.Name))).ToList();
        foreach (var (name, own) in looks)
            lines.Add(own != null ? Lang.With($"Style \"{name}\": you already have the same one, yours is used (\"{own}\")") : Lang.With($"Style \"{name}\": new, will be added"));

        if (shared.LostPicture)
            lines.Add(Lang.Of("One style used its maker's own picture, which cannot be shared: you get our glow instead."));
        if (shared.Glows.Exists(r => r.Mode == GlowMode.Overlay))
            lines.Add(Lang.Of("A glow is for one exact button on its maker's hotbars: pick yours under \"Look and button\"."));
        return lines;

        static string JobNote(string job) => job == "" ? "" : $" ({job})";
    }

    // Adds it all, replaces nothing. The ID of the new group, or of the rule or tracker if it came alone.
    public string Add(SharedRules shared, Vector2 screen)
    {
        var presets = AddPresets(shared.Presets, config.Presets);
        var bars = AddPresets(shared.BarPresets, config.BarPresets);
        var texts = AddPresets(shared.TextPresets, config.TextPresets);
        var first = "";

        if (shared.Group is { } group)
        {
            first = group.Id = Guid.NewGuid().ToString();
            group.Folded = false;
            config.HotbarGroups.Add(group);
        }
        var rules = shared.Glows.Select(r => (Rule: (IHotbarRule)r, Kind: HotbarRuleKind.Glow))
            .Concat(shared.Bars.Select(r => (Rule: (IHotbarRule)r, Kind: HotbarRuleKind.Bar)))
            .Concat(shared.Texts.Select(r => (Rule: (IHotbarRule)r, Kind: HotbarRuleKind.Text))).OrderBy(r => r.Rule.Order).ToList();
        foreach (var (rule, kind) in rules)
        {
            rule.Id = Guid.NewGuid().ToString();
            rule.GroupId = shared.Group?.Id ?? "";
            if (rule is GlowRule glow)
                glow.PresetId = presets.GetValueOrDefault(glow.PresetId, "");
            else if (rule is BarRule bar)
                bar.PresetId = (kind == HotbarRuleKind.Text ? texts : bars).GetValueOrDefault(bar.PresetId, "");
            HotbarRules.Add(rule, kind, config);
            if (first == "")
                first = rule.Id;
        }

        // Their screen may be larger.
        var (halfX, halfY) = ((int)(screen.X / 2f), (int)(screen.Y / 2f));
        if (shared.TrackerGroup is { } place)
        {
            var id = place.Id = Guid.NewGuid().ToString();
            if (first == "")
                first = id;
            place.Folded = false;
            place.X = Math.Clamp(place.X, -halfX, halfX);
            place.Y = Math.Clamp(place.Y, -halfY, halfY);
            config.TrackerGroups.Add(place);
        }
        foreach (var tracker in shared.Trackers)
        {
            tracker.Id = Guid.NewGuid().ToString();
            tracker.GroupId = shared.TrackerGroup?.Id ?? "";
            tracker.GlowPresetId = presets.GetValueOrDefault(tracker.GlowPresetId, "");
            if (shared.TrackerGroup == null)
            {
                tracker.X = Math.Clamp(tracker.X, -halfX, halfX);
                tracker.Y = Math.Clamp(tracker.Y, -halfY, halfY);
            }
            config.Trackers.Add(tracker);
            if (first == "")
                first = tracker.Id;
        }
        return first;
    }

    // ---------- Presets: one that looks the same is never added twice ----------

    // The ID in the code -> the ID here.
    private static Dictionary<string, string> AddPresets<T>(List<T> shared, List<T> own) where T : class
    {
        var ids = new Dictionary<string, string>();
        foreach (var preset in shared)
        {
            var was = IdOf(preset);
            if (Same(preset, own) is not { } here)
            {
                here = preset;
                Set(here, "Id", Guid.NewGuid().ToString());
                var name = NameOf(here);
                for (var i = 2; own.Exists(p => NameOf(p).Equals(NameOf(here), StringComparison.OrdinalIgnoreCase)); i++)
                    Set(here, "Name", $"{name} ({i})");
                own.Add(here);
            }
            ids[was] = IdOf(here);
        }
        return ids;
    }

    private static T? Same<T>(T preset, List<T> own) where T : class
    {
        var look = LookOf(preset);
        return own.Find(p => !HasFile(p) && LookOf(p) == look)
            // Your own code, with a preset that has your own picture.
            ?? own.Find(p => HasFile(p) && IdOf(p) == IdOf(preset) && LookOf(p) == look);
    }

    // Everything that can be seen: not its name, and not the settings that do nothing in its mode.
    private static string LookOf(object preset)
    {
        if (preset is AppearancePreset original)
        {
            var copy = Clone(original);
            WithoutFile(copy);
            preset = copy;
        }
        var look = JObject.Parse(JsonConvert.SerializeObject(preset));
        look.Remove("Id");
        look.Remove("Name");
        if (preset is AppearancePreset appearance)
        {
            if (appearance.ImageMode == GlowImageMode.GameAnts)
                look = new JObject { ["ImageMode"] = look["ImageMode"], ["Color"] = look["Color"], ["Intensity"] = look["Intensity"] };
            if (appearance.ImageMode != GlowImageMode.MyImage)
                foreach (var name in new[] { "ImagePath", "U", "V", "TexWidth", "TexHeight" })
                    look.Remove(name);
        }
        return look.ToString(Formatting.None);
    }

    private static bool HasFile(object preset) => preset is AppearancePreset { ImageMode: GlowImageMode.MyImage } own && !IsGamePath(own.ImagePath);

    private static bool IsGamePath(string path) => path.StartsWith("ui/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".tex", StringComparison.OrdinalIgnoreCase) && !path.Contains("..") && !path.Contains(':') && !path.Contains('\\');

    // A path on somebody's disk says their Windows name, and means nothing to others. True: it was in use, ants instead.
    private static bool WithoutFile(AppearancePreset preset)
    {
        if (IsGamePath(preset.ImagePath))
            return false;
        preset.ImagePath = new AppearancePreset().ImagePath;
        if (preset.ImageMode != GlowImageMode.MyImage)
            return false;
        preset.ImageMode = GlowImageMode.BuiltInAnts;
        preset.ApplyStyleDefaults(preset.AntStyle);
        return true;
    }

    // Presets no rule or tracker uses.
    public List<AppearancePreset> UnusedPresets()
    {
        var used = config.Rules.Select(r => r.PresetId).Concat(config.Trackers.Select(t => t.GlowPresetId)).ToHashSet();
        // Without one of its own a tracker takes the first.
        if (config.Trackers.Exists(t => t.Glow && !config.Presets.Exists(p => p.Id == t.GlowPresetId && Trackers.CanGlow(p))) && config.Presets.Find(Trackers.CanGlow) is { } first)
            used.Add(first.Id);
        return config.Presets.FindAll(p => !used.Contains(p.Id));
    }

    public List<BarPreset> UnusedBarPresets() => Unused(config.BarPresets, config.Bars);
    public List<TextPreset> UnusedTextPresets() => Unused(config.TextPresets, config.Texts);

    private static List<T> Unused<T>(List<T> looks, List<BarRule> rules) where T : class
    {
        var used = rules.Select(r => r.PresetId).ToHashSet();
        // Rules without one take the first, and one always stays.
        if (looks.Count > 0 && (rules.Exists(r => !looks.Exists(l => IdOf(l) == r.PresetId)) || !looks.Exists(l => used.Contains(IdOf(l)))))
            used.Add(IdOf(looks[0]));
        return looks.FindAll(l => !used.Contains(IdOf(l)));
    }

    // ---------- Small parts ----------

    internal enum NameKind { Action, Status, Either, Job }

    // Every name and job in it, replaced by what "change" gives back.
    internal static void EachName(SharedRules shared, Func<string, NameKind, string> change)
    {
        string List(string names) => string.Join(", ", RuleEngine.SplitNames(names).Select(n => change(n, NameKind.Action)));

        if (shared.Group is { } group)
            group.Job = change(group.Job, NameKind.Job);
        if (shared.TrackerGroup is { } place)
            place.Job = change(place.Job, NameKind.Job);
        foreach (var rule in shared.Glows)
        {
            rule.Job = change(rule.Job, NameKind.Job);
            rule.HighlightActionName = List(rule.HighlightActionName);
        }
        foreach (var bar in shared.Bars.Concat(shared.Texts))
        {
            bar.Job = change(bar.Job, NameKind.Job);
            bar.Actions = List(bar.Actions);
        }
        foreach (var tracker in shared.Trackers)
        {
            tracker.Job = change(tracker.Job, NameKind.Job);
            tracker.Picture = change(tracker.Picture.Trim(), NameKind.Either);
        }
        foreach (var condition in Conditions(shared))
        {
            condition.StatusName = change(condition.StatusName.Trim(), NameKind.Status);
            condition.ActionName = change(condition.ActionName.Trim(), NameKind.Action);
        }
    }

    private static List<RuleCondition> Conditions(SharedRules shared)
    {
        var all = new List<RuleCondition>();
        void Walk(IEnumerable<RuleCondition> conditions)
        {
            foreach (var condition in conditions)
            {
                all.Add(condition);
                Walk(condition.Conditions);
            }
        }
        Walk(shared.Glows.SelectMany(r => r.Conditions));
        foreach (var bar in shared.Bars.Concat(shared.Texts))
            Walk(bar.Conditions.Append(bar.Source));
        foreach (var tracker in shared.Trackers)
            Walk(tracker.Conditions.Concat(tracker.GlowConditions).Append(tracker.Source));
        return all;
    }

    internal static T Clone<T>(T thing) => JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(thing))!;

    // The three kinds of presets share no base class, and saved classes stay as they are.
    private static string IdOf(object preset) => preset switch { AppearancePreset a => a.Id, BarPreset b => b.Id, TextPreset t => t.Id, _ => "" };
    private static string NameOf(object preset) => preset switch { AppearancePreset a => a.Name, BarPreset b => b.Name, TextPreset t => t.Name, _ => "" };
    private static void Set(object preset, string property, string value) => preset.GetType().GetProperty(property)!.SetValue(preset, value);
}
