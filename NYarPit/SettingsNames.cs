using System.IO;
using System.Text.RegularExpressions;

namespace NYarPit;

// Dalamud writes the full name of each of our classes into the settings file, with the namespace, and cannot read the file when that
// changes. The namespace was renamed on 2026-12-18: files from before get the current one, whatever the earlier one was.
// Before the settings are read. The file as it was stays beside the profiles.
public static partial class SettingsNames
{
    [GeneratedRegex("\"\\$type\":\\s*\"[^\"]*\"")]
    private static partial Regex TypeLine();

    // The namespace of a class in our own DLL: "Something.GlowRule, NYarPit".
    [GeneratedRegex(@"\b(?:\w+\.)+(?=[\w+]+(?:\[\])?, NYarPit\b)")]
    private static partial Regex OwnNamespace();

    public static void Update(string file, string copy)
    {
        if (!File.Exists(file))
            return;
        var old = File.ReadAllText(file);
        var current = Updated(old);
        if (current == old)
            return;
        if (!File.Exists(copy))
            File.Copy(file, copy);
        // Beside it first: a crash halfway must not leave half a file.
        var next = file + ".new";
        File.WriteAllText(next, current);
        File.Move(next, file, true);
        Plugin.Log.Information($"The settings file now has the current class names. The file as it was: {copy}.");
    }

    public static string Updated(string json)
        => TypeLine().Replace(json, line => OwnNamespace().Replace(line.Value, typeof(SettingsNames).Namespace + "."));
}
