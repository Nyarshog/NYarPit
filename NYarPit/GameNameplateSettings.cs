using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Dalamud.Game.Config;
using Dalamud.Plugin.Services;
using Newtonsoft.Json;

namespace SamplePlugin;

// Nameplates: the game makes no nameplate at all for a character its own settings hide (Character Configuration >
// Nameplates > Display Name), so ours would have nothing to be on. While the module is on, those settings are "Always".
// What it writes to the game: ONLY the "NamePlateDispType..." options, through Dalamud's GameConfig (owner's OK, 2026-12-16).
// The player's own choices are written to a file first, per character (the game keeps these options per character), and put
// back when the module is switched off and in Dispose. After a crash the file is still there, so nothing is lost. The file
// is apart from our settings, so it never ends up in a profile.
public sealed class GameNameplateSettings : IDisposable
{
    // 0 = Always for every one of them (the owner's settings file with the game's "Show All" preset).
    private const uint Always = 0;
    private const int CheckEveryMs = 1000;

    private static readonly string[] Options = Enum.GetNames<UiConfigOption>().Where(n => n.StartsWith("NamePlateDispType", StringComparison.Ordinal)).ToArray();

    private readonly Plugin plugin;
    private readonly string file = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "game-nameplate-settings.json");
    // Character -> option -> the player's own choice (only the ones we changed).
    private Dictionary<ulong, Dictionary<string, uint>> originals = [];
    private readonly bool readable;
    private long checkedAt;
    private bool loggedError;

    public GameNameplateSettings(Plugin plugin)
    {
        this.plugin = plugin;
        try
        {
            if (File.Exists(file))
                originals = JsonConvert.DeserializeObject<Dictionary<ulong, Dictionary<string, uint>>>(File.ReadAllText(file)) ?? [];
            readable = true;
        }
        catch (Exception ex)
        {
            // Never write over choices we could not read.
            Plugin.Log.Error(ex, "GameNameplateSettings: could not read the saved choices; the game's nameplate settings are left alone.");
        }
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        try
        {
            Run(false);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "GameNameplateSettings: putting the game's settings back failed (they are tried again at the next start).");
        }
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("GameNameplateSettings.OnUpdate");
        var now = Environment.TickCount64;
        if (now - checkedAt < CheckEveryMs)
            return;
        checkedAt = now;
        try
        {
            Run(plugin.Configuration.NameplateSimple);
        }
        catch (Exception ex)
        {
            if (!loggedError)
                Plugin.Log.Error(ex, "GameNameplateSettings: changing the game's settings failed.");
            loggedError = true;
        }
    }

    private void Run(bool on)
    {
        // Only with a character in the world: the options are that character's.
        var character = Plugin.PlayerState.ContentId;
        if (!readable || character == 0 || !Plugin.ClientState.IsLoggedIn || Plugin.ObjectTable.LocalPlayer == null)
            return;

        var known = originals.GetValueOrDefault(character) ?? [];
        var options = Plugin.GameConfig.UiConfig;
        var writes = Plan(on, known, Options, name => options.TryGetUInt(name, out var value) ? value : null, out var next);
        if (!on && known.Count == 0)
            return;

        // Going on: the file first, then the game. Going off: the game first, then the file.
        if (on && writes.Count > 0)
            Save(character, next);
        foreach (var (name, value) in writes)
            options.Set(name, value);
        if (!on)
            Save(character, next);
        if (writes.Count > 0)
            Plugin.Log.Information($"GameNameplateSettings: {(on ? "set to Always" : "put back")}: {string.Join(", ", writes.Select(w => w.Name))}.");
    }

    // What to write to the game now, and what to remember after it. No game needed, so it can be checked outside it.
    public static List<(string Name, uint Value)> Plan(bool on, IReadOnlyDictionary<string, uint> known, IEnumerable<string> names, Func<string, uint?> read, out Dictionary<string, uint> next)
    {
        var writes = new List<(string, uint)>();
        next = new Dictionary<string, uint>(known);
        if (on)
        {
            // Not Always: the first time, or the player just changed it in the game. That is their choice: remember it.
            foreach (var name in names)
            {
                if (read(name) is not { } value || value == Always)
                    continue;
                next[name] = value;
                writes.Add((name, Always));
            }
            return writes;
        }

        // Not Always anymore: the player chose something else since, which stays.
        foreach (var (name, value) in known)
            if (read(name) == Always)
                writes.Add((name, value));
        next.Clear();
        return writes;
    }

    private void Save(ulong character, Dictionary<string, uint> choices)
    {
        var all = new Dictionary<ulong, Dictionary<string, uint>>(originals);
        if (choices.Count == 0)
            all.Remove(character);
        else
            all[character] = choices;

        // Through a second file, so a crash halfway never leaves a broken one.
        var temporary = file + ".new";
        File.WriteAllText(temporary, JsonConvert.SerializeObject(all, Formatting.Indented));
        File.Move(temporary, file, true);
        originals = all;
    }
}
