using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Reskin: our own look for parts of the game's interface, instead of texture mods.
public partial class MainWindow
{
    private void DrawReskin()
    {
        // Each main tab is a module: its first option switches the whole module on or off.
        var config = plugin.Configuration;
        if (Checkbox("Enable the Reskin module", () => config.ReskinEnabled, v => config.ReskinEnabled = v))
            config.Save();
        ImGui.Separator();

        using var off = ImRaii.Disabled(!config.ReskinEnabled);
        if (!ImGui.BeginTabBar("ReskinTabs"))
            return;
        if (ImGui.BeginTabItem("Hotbar"))
        {
            ImGui.Spacing();
            var changed = ElementFold("Hotbars", () => config.ReskinHotbars.Enabled, v => config.ReskinHotbars.Enabled = v, () => DrawSlotChoice(config.ReskinHotbars));
            changed |= ElementFold("Cross hotbars", () => config.ReskinCrossHotbars.Enabled, v => config.ReskinCrossHotbars.Enabled = v, () => DrawSlotChoice(config.ReskinCrossHotbars));
            changed |= ElementFold("QoL Bar", () => config.ReskinQolBar.Enabled, v => config.ReskinQolBar.Enabled = v, DrawQolBar);
            changed |= DrawHotbarPlaces(config.ReskinHotbarPlaces);
            if (changed)
                config.Save();
            ImGui.EndTabItem();
        }
        foreach (var name in new[] { "Minimap", "Limit Break", "Currency", "Bags" })
        {
            if (!ImGui.BeginTabItem(name))
                continue;
            ImGui.TextDisabled("Nothing here yet.");
            ImGui.EndTabItem();
        }
        if (BeginPresetsTab("Reskin"))
        {
            // One category for each kind of thing that can have a look.
            if (ImGui.BeginTabBar("ReskinPresetKinds"))
            {
                if (ImGui.BeginTabItem("Slots"))
                {
                    DrawSlotPresets();
                    ImGui.EndTabItem();
                }
                ImGui.EndTabBar();
            }
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private bool DrawQolBar()
    {
        var qolBar = plugin.QolBarSkin;
        ImGui.TextDisabled("The buttons of the plugin QoL Bar: border and brackets. Zoom is set per button in QoL Bar itself.");
        var changed = DrawSlotChoice(plugin.Configuration.ReskinQolBar);
        if (qolBar.Busy)
            ImGui.TextDisabled("Restarting QoL Bar...");
        else if (!qolBar.Found)
            ImGui.TextDisabled("QoL Bar is not running.");
        else
        {
            using (ImRaii.Disabled(!qolBar.Outdated))
                if (ImGui.Button("Update QoL Bar"))
                    qolBar.Refresh();
            Tip("QoL Bar takes a new look only when it starts: this restarts it. Waits until your character is free (not in combat).");
            ImGui.SameLine();
            ImGui.TextDisabled(qolBar.Outdated ? "QoL Bar still has another look." : "QoL Bar has this look.");
        }
        return changed;
    }

    private bool DrawHotbarPlaces(HotbarPlace[] places)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        ImGui.Text("Position and size");
        ImGui.TextDisabled("Ticked: the hotbar follows these settings, and Edit HUD no longer moves it. Unticked: the game's own place.");
        var changed = false;
        for (var i = 0; i < places.Length; i++)
        {
            var hotbar = i + 1;
            var place = places[i];
            changed |= ElementFold($"Hotbar {hotbar}", () => place.Enabled, v =>
            {
                place.Enabled = v;
                if (v && !place.Filled)
                    plugin.HotbarLayout.CopyFromGame(hotbar, place);
            }, () =>
            {
                var edited = false;
                if (!place.Filled)
                {
                    ImGui.TextDisabled("Starts from the hotbar's place in the game: it has to be on screen once.");
                    return false;
                }
                edited |= PixelField("X", () => place.X, v => place.X = v);
                edited |= PixelField("Y", () => place.Y, v => place.Y = v);
                Tip("The middle of the hotbar, counted from the middle of the screen.");
                edited |= SliderInt("Scale (%)", () => place.Scale, v => place.Scale = Math.Clamp(v, 20, 400), 50, 200, scale);
                edited |= SliderInt("Icons per row", () => place.PerRow, v => place.PerRow = Math.Clamp(v, 1, 12), 1, 12, scale);
                edited |= SliderInt("Icon width", () => place.IconWidth, v => place.IconWidth = Math.Clamp(v, 10, 200), 20, 80, scale);
                edited |= SliderInt("Icon height", () => place.IconHeight, v => place.IconHeight = Math.Clamp(v, 10, 200), 20, 80, scale);
                edited |= SliderInt("Space between columns", () => place.SpacingX, v => place.SpacingX = Math.Clamp(v, -20, 400), 0, 40, scale);
                edited |= SliderInt("Space between rows", () => place.SpacingY, v => place.SpacingY = Math.Clamp(v, -20, 400), 0, 40, scale);
                if (ImGui.Button("Copy from the game"))
                    edited |= plugin.HotbarLayout.CopyFromGame(hotbar, place);
                Tip("Replaces these values with the hotbar's place and size in the game (Edit HUD).");
                return edited;
            });
        }
        return changed;
    }

    private static bool PixelField(string label, Func<int> get, Action<int> set)
    {
        var value = get();
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (!ImGui.InputInt(label, ref value))
            return false;
        set(Math.Clamp(value, -8000, 8000));
        return true;
    }

    private bool DrawSlotChoice(SlotSkinChoice choice)
    {
        var presets = plugin.Configuration.ReskinSlotPresets;
        var current = presets.Find(p => p.Id == choice.PresetId) ?? presets.FirstOrDefault();
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        using var combo = ImRaii.Combo("Look (Presets tab)", current?.Name ?? "");
        if (!combo.Success)
            return false;
        foreach (var preset in presets)
        {
            if (!ImGui.Selectable($"{preset.Name}###{preset.Id}", preset == current))
                continue;
            choice.PresetId = preset.Id;
            return true;
        }
        return false;
    }

    private void DrawSlotPresets()
    {
        var config = plugin.Configuration;
        var presets = config.ReskinSlotPresets;
        ImGui.Spacing();
        ImGui.TextDisabled("How slots look. Hotbars, cross hotbars and QoL Bar each pick one of these.");
        ImGui.Separator();

        HotbarSkin? remove = null, copy = null;
        for (var i = 0; i < presets.Count; i++)
        {
            var skin = presets[i];
            using var id = ImRaii.PushId(i);
            using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl || presets.Count == 1))
                if (RemoveButton("Delete###deleteLook"))
                    remove = skin;
            Tip(presets.Count == 1 ? "The last look cannot be deleted." : "Hold Ctrl and click to delete this look.");
            ImGui.SameLine();
            if (AddButton("Copy"))
                copy = skin;
            ImGui.SameLine();
            if (!ImGui.CollapsingHeader($"{skin.Name}###lookHeader"))
                continue;

            using var indent = ImRaii.PushIndent();
            var changed = NameField(() => skin.Name, v => skin.Name = v);
            changed |= DrawHotbarSkin(skin);
            if (changed)
                config.Save();
        }

        if (copy != null)
            presets.Add(copy.CopyAs(Guid.NewGuid().ToString("N"), $"{copy.Name} (copy)"));
        if (remove != null)
            presets.Remove(remove); // whatever used it falls back to the first look
        ImGui.Spacing();
        var add = AddButton("Add look");
        if (add)
            presets.Add(new HotbarSkin());
        if (add || copy != null || remove != null)
            config.Save();
    }

    private static bool DrawHotbarSkin(HotbarSkin skin)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = false;
        ImGui.Spacing();
        // Whole steps of the picture, shown as how much larger the icon gets.
        var zoom = skin.Zoom;
        ImGui.SetNextItemWidth(220 * scale);
        if (ImGui.SliderInt("Icon zoom", ref zoom, 0, 8, $"{40f / (40 - 2 * Math.Clamp(zoom, 0, 12)) * 100 - 100:0}%%", ImGuiSliderFlags.AlwaysClamp))
        {
            skin.Zoom = zoom;
            changed = true;
        }
        Tip("Cuts off the edge of the icons, so rounded corners disappear.");
        changed |= ElementFold("Slots", () => skin.Slots, v => skin.Slots = v, () =>
        {
            ImGui.TextDisabled("The same border and background on every slot, empty or not.");
            var edited = SliderInt("Border width (pixels)", () => skin.BorderWidth, v => skin.BorderWidth = v, 1, 4, scale);
            edited |= Color("Border color", () => skin.BorderColor, v => skin.BorderColor = v);
            edited |= Color("Background color", () => skin.BackColor, v => skin.BackColor = v);
            return edited;
        });
        changed |= ElementFold("Brackets", () => skin.Brackets, v => skin.Brackets = v, () =>
        {
            ImGui.TextDisabled("The corners around a slot when you hover it or press its key.");
            return Color("Color", () => skin.BracketsColor, v => skin.BracketsColor = v);
        });
        changed |= ElementFold("Glow", () => skin.Glow, v => skin.Glow = v, () =>
        {
            ImGui.TextDisabled("Flat dashes for the game's own glow. Colors from your glow rules still apply.");
            return false;
        });
        return changed;
    }
}
