using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Newtonsoft.Json.Linq;

namespace SamplePlugin.Windows;

// Profiles: saved copies of all settings, to switch between and to send to someone.
public partial class MainWindow
{
    internal static readonly Vector4 Cyan = new(0.3f, 0.95f, 1f, 1f);

    private Profiles? profiles;
    private string newProfileName = "";
    private string profileMessage = "";
    // What Load brings back. All on at first (owner, 2026-12-16).
    private bool loadNameplates = true;
    private bool loadHotbars = true;
    private bool loadTrackers = true;
    private bool loadAuras = true;
    private bool loadMisc = true;
    private bool loadReskin = true;
    private bool loadMeter = true;
    private bool loadUnitFrames = true;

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
            ImGui.TextWrapped($"The profiles folder cannot be opened: {e.Message}");
            return;
        }

        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        ImGui.TextDisabled("A profile is a copy of all your settings. Later changes only go into it when you press Update.");

        ImGui.SetNextItemWidth(220 * scale);
        ImGui.InputTextWithHint("##newProfile", "Name", ref newProfileName, 60);
        ImGui.SameLine();
        if (AddButton("Save current settings"))
            Try(() =>
            {
                var added = profiles.Add(newProfileName, Profiles.Copy(config));
                newProfileName = "";
                return $"Saved \"{added.Name}\".";
            });
        ImGui.SameLine();
        if (AddButton("Paste a profile"))
            Try(() => Profiles.FromShare(ImGui.GetClipboardText()) is { } pasted
                ? $"Added \"{profiles.Add(pasted.Name, pasted.Settings).Name}\". Press Load to use it."
                : "There is no N'yar'pit profile in the clipboard.");

        if (ImGui.Button("Copy changes of the current settings"))
            CopyChanges("Current settings", Profiles.Copy(config));
        Tip("Copies only what differs from the defaults, as readable text.");
        ImGui.SameLine();
        if (ImGui.Button("Run the setup again"))
            plugin.SetupWindow.Start();
        Tip("Goes through all modules one by one, as after a fresh install. Nothing changes until you change it there.");

        ImGui.Spacing();
        ImGui.Text("Load brings back:");
        WrappedCheckbox("Nameplates", ref loadNameplates);
        WrappedCheckbox("Hotbars (with all glow rules and presets)", ref loadHotbars);
        WrappedCheckbox("Trackers", ref loadTrackers);
        WrappedCheckbox("Misc.", ref loadMisc);
        WrappedCheckbox("Unit Frames", ref loadUnitFrames);
        WrappedCheckbox("Auras", ref loadAuras);
        WrappedCheckbox("Reskin", ref loadReskin);
        WrappedCheckbox("Meter", ref loadMeter);

        ImGui.TextColored(Cyan, profileMessage);
        ImGui.Separator();

        DrawProfile(profiles.Default, true);
        foreach (var profile in profiles.Saved.ToList())
            DrawProfile(profile, false);

        ImGui.Spacing();
        if (ImGui.CollapsingHeader("Backups"))
        {
            ImGui.TextDisabled("Your settings from right before each Load, the last 5.");
            foreach (var backup in profiles.Backups.ToList())
                DrawProfile(backup, false);
        }
    }

    // Beside the last thing if there is room, otherwise on a new line.
    private static void WrappedCheckbox(string label, ref bool value)
    {
        var style = ImGui.GetStyle();
        var width = ImGui.GetFrameHeight() + style.ItemInnerSpacing.X + ImGui.CalcTextSize(label).X;
        var right = ImGui.GetWindowPos().X + ImGui.GetWindowContentRegionMax().X;
        if (ImGui.GetItemRectMax().X + style.ItemSpacing.X + width <= right)
            ImGui.SameLine();
        ImGui.Checkbox(label, ref value);
    }

    private void DrawProfile(Profile profile, bool isDefault)
    {
        using var id = ImRaii.PushId(isDefault ? "default" : profile.File);

        using (ImRaii.Disabled(!loadNameplates && !loadHotbars && !loadTrackers && !loadMisc && !loadUnitFrames && !loadReskin && !loadMeter && !loadAuras))
            if (ImGui.Button("Load"))
                Try(() =>
                {
                    profiles!.Load(profile, plugin.Configuration, loadNameplates, loadHotbars, loadTrackers, loadMisc, loadUnitFrames, loadReskin, loadMeter, loadAuras);
                    return $"Loaded \"{profile.Name}\". Your settings from before are in Backups.";
                });

        if (!isDefault)
        {
            ImGui.SameLine();
            if (ImGui.Button("Copy changes"))
                CopyChanges(profile.Name, profile.Settings);
            Tip("Copies only what differs from the defaults, as readable text.");
            ImGui.SameLine();
            if (ImGui.Button("Share"))
                Try(() =>
                {
                    ImGui.SetClipboardText(Profiles.ToShare(profile));
                    return $"Copied all of \"{profile.Name}\". \"Paste a profile\" reads it.";
                });
            Tip("Copies the whole profile as one long code, for \"Paste a profile\".");

            var ctrl = ImGui.GetIO().KeyCtrl;
            if (!profile.IsBackup)
            {
                ImGui.SameLine();
                using (ImRaii.Disabled(!ctrl))
                    if (ImGui.Button("Update"))
                        Try(() =>
                        {
                            profiles!.Overwrite(profile, Profiles.Copy(plugin.Configuration));
                            return $"\"{profile.Name}\" now holds your current settings.";
                        });
                Tip("Hold Ctrl and click to replace this profile with your current settings.");
            }

            ImGui.SameLine();
            using (ImRaii.Disabled(!ctrl))
                if (RemoveButton("Delete"))
                    Try(() =>
                    {
                        profiles!.Delete(profile);
                        return $"Deleted \"{profile.Name}\".";
                    });
            Tip("Hold Ctrl and click to delete this profile.");
        }

        ImGui.SameLine();
        ImGui.Text(profile.Name);
        ImGui.SameLine();
        ImGui.TextDisabled(isDefault ? "(every module on, in the plugin's own look)" : $"{profile.SavedAt:yyyy-MM-dd HH:mm}");
    }

    private void CopyChanges(string name, JObject settings) => Try(() =>
    {
        ImGui.SetClipboardText(profiles!.Changes(name, settings));
        return $"Copied what \"{name}\" changes from the defaults.";
    });

    private void Try(Func<string> action)
    {
        try
        {
            profileMessage = action();
        }
        catch (Exception e)
        {
            profileMessage = $"That did not work: {e.Message}";
            Plugin.Log.Error(e, "Profiles: action failed.");
        }
    }

    private static void Tip(string text)
    {
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(text);
    }
}
