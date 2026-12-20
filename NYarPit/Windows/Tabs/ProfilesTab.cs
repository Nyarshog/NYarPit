using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Newtonsoft.Json.Linq;

namespace NYarPit.Windows;

// Profiles: saved copies of all settings, to switch between and to send to someone.
public partial class MainWindow
{
    internal static readonly Vector4 Cyan = Theme.Bright; // was cyan until our own look

    private Profiles? profiles;
    private string newProfileName = "";
    private string profileMessage = "";
    // What Load brings back. All on at first (owner, 2026-12-16).
    private ProfileParts loadParts = ProfileParts.All;
    private static readonly (ProfileParts Part, string Name)[] ProfilePartNames =
    [
        (ProfileParts.HotbarRules, "Hotbar Rules"), (ProfileParts.Trackers, "Trackers"), (ProfileParts.Combat, "Damage Meter, Boss Castbars, Mouseover Cast"),
        (ProfileParts.UnitFrames, "Unit Frames"), (ProfileParts.Auras, "Buffs & Debuffs"), (ProfileParts.Nameplates, "Nameplates"),
        (ProfileParts.Hud, "HUD"), (ProfileParts.Windows, "Windows"), (ProfileParts.System, "System"),
    ];

    // Made when first asked for: it reads the profiles folder. The setup window uses the same one.
    internal Profiles ProfileList => profiles ??= new Profiles(System.IO.Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "profiles"));

    private void DrawProfiles()
    {
        var config = plugin.Configuration;
        try
        {
            profiles = ProfileList;
        }
        catch (Exception e)
        {
            ImGui.TextWrapped(Lang.With($"The profiles folder cannot be opened: {e.Message}"));
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        ImGui.TextDisabled(Lang.Of("A profile is a saved copy of all your settings. If you change settings later, press Update to save them in the profile too."));

        ImGui.SetNextItemWidth(220 * scale);
        ImGui.InputTextWithHint("##newProfile", Lang.Of("Name"), ref newProfileName, 60);
        ImGui.SameLine();
        if (AddButton("Save current settings"))
            Try(() =>
            {
                var added = profiles.Add(newProfileName, Profiles.Copy(config));
                newProfileName = "";
                return Lang.With($"Saved \"{added.Name}\".");
            });
        ImGui.SameLine();
        if (AddButton("Paste a profile"))
            Try(() => Profiles.FromShare(ImGui.GetClipboardText()) is { } pasted
                ? Lang.With($"Added \"{profiles.Add(pasted.Name, pasted.Settings).Name}\". Press Load to use it.")
                : Lang.Of("There is no N'yar'pit profile in the clipboard."));

        if (ImGui.Button(Lang.Label("Copy my changes as text")))
            CopyChanges(Lang.Of("Current settings"), Profiles.Copy(config));
        Tip("Copies a readable list of what is different from the default settings, for example to show someone.");

        ImGui.Spacing();
        ImGui.Text(Lang.Of("What Load changes:"));
        foreach (var (part, name) in ProfilePartNames)
        {
            var load = loadParts.HasFlag(part);
            if (WrappedCheckbox(name, ref load))
                loadParts = load ? loadParts | part : loadParts & ~part;
        }

        ImGui.TextColored(Cyan, profileMessage);
        ImGui.Separator();

        DrawProfile(profiles.Default, true);
        foreach (var profile in profiles.Saved.ToList())
            DrawProfile(profile, false);

        ImGui.Spacing();
        if (Theme.Fold("Backups"))
        {
            ImGui.TextDisabled(Lang.Of("Before each Load, your settings are saved here. The last 5 are kept."));
            foreach (var backup in profiles.Backups.ToList())
                DrawProfile(backup, false);
        }
    }

    // Beside the last thing if there is room, otherwise on a new line.
    private static bool WrappedCheckbox(string label, ref bool value)
    {
        var style = ImGui.GetStyle();
        var width = ImGui.GetFrameHeight() + style.ItemInnerSpacing.X + ImGui.CalcTextSize(label).X;
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        if (ImGui.GetItemRectMax().X + style.ItemSpacing.X + width <= right)
            ImGui.SameLine();
        return Theme.Check(label, ref value);
    }

    private void DrawProfile(Profile profile, bool isDefault)
    {
        using var id = ImRaii.PushId(isDefault ? "default" : profile.File);

        using (ImRaii.Disabled(loadParts == 0))
            if (ImGui.Button(Lang.Label("Load")))
                Try(() =>
                {
                    profiles!.Load(profile, plugin.Configuration, loadParts);
                    return Lang.With($"Loaded \"{profile.Name}\". Your settings from before are in Backups.");
                });

        if (!isDefault)
        {
            ImGui.SameLine();
            if (ImGui.Button(Lang.Label("Copy changes")))
                CopyChanges(profile.Name, profile.Settings);
            Tip("Copies a readable list of what is different from the default settings, for example to show someone.");
            ImGui.SameLine();
            if (ImGui.Button(Lang.Label("Share")))
                Try(() =>
                {
                    ImGui.SetClipboardText(Profiles.ToShare(profile));
                    return Lang.With($"Copied all of \"{profile.Name}\". \"Paste a profile\" reads it.");
                });
            Tip("Copies the whole profile as one long code. Others add it with \"Paste a profile\".");

            var ctrl = ImGui.GetIO().KeyCtrl;
            if (!profile.IsBackup)
            {
                ImGui.SameLine();
                using (ImRaii.Disabled(!ctrl))
                    if (ImGui.Button(Lang.Label("Update")))
                        Try(() =>
                        {
                            profiles!.Overwrite(profile, Profiles.Copy(plugin.Configuration));
                            return Lang.With($"\"{profile.Name}\" now holds your current settings.");
                        });
                Tip("Hold Ctrl and click to replace this profile with your current settings.");
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(!ctrl))
                if (RemoveButton("Delete"))
                    Try(() =>
                    {
                        profiles!.Delete(profile);
                        return Lang.With($"Deleted \"{profile.Name}\".");
                    });
            Tip("Hold Ctrl and click to delete this profile.");
        }

        ImGui.SameLine();
        ImGui.Text(isDefault ? Lang.Of("Default") : profile.Name);
        ImGui.SameLine();
        ImGui.TextDisabled(isDefault ? Lang.Of("(the default settings, with every feature on)") : $"{profile.SavedAt:yyyy-MM-dd HH:mm}");
    }

    private void CopyChanges(string name, JObject settings) => Try(() =>
    {
        ImGui.SetClipboardText(profiles!.Changes(name, settings));
        return Lang.With($"Copied what \"{name}\" changes from the defaults.");
    });

    private void Try(Func<string> action)
    {
        try
        {
            profileMessage = action();
        }
        catch (Exception e)
        {
            profileMessage = Lang.With($"That did not work: {e.Message}");
            Plugin.Log.Error(e, "Profiles: action failed.");
        }
    }

    private static void Tip(string text)
    {
        if (!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            return;
        ImGui.BeginTooltip();
        using (ImRaii.TextWrapPos(380 * Dalamud.Interface.Utility.ImGuiHelpers.GlobalScale))
            ImGui.TextUnformatted(Lang.Of(text));
        ImGui.EndTooltip();
    }
}
