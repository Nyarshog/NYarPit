using System;
using System.Numerics;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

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
        if (ImGui.BeginTabItem("Windows"))
        {
            if (DrawWindows(config.ReskinWindows))
                config.Save();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Icons"))
        {
            if (DrawIcons(config.ReskinIcons))
                config.Save();
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Hotbar"))
        {
            ImGui.Spacing();
            var changed = ElementFold("Hotbars and pet hotbar###Hotbars", () => config.ReskinHotbars.Enabled, v => config.ReskinHotbars.Enabled = v, () => DrawSlotChoice(config.ReskinHotbars));
            changed |= ElementFold("Cross hotbars", () => config.ReskinCrossHotbars.Enabled, v => config.ReskinCrossHotbars.Enabled = v, () => DrawSlotChoice(config.ReskinCrossHotbars));
            changed |= ElementFold("QoL Bar", () => config.ReskinQolBar.Enabled, v => config.ReskinQolBar.Enabled = v, DrawQolBar);
            changed |= DrawHotbarPlaces(config.ReskinHotbarPlaces);
            if (changed)
                config.Save();
            ImGui.EndTabItem();
        }
        foreach (var name in new[] { "Minimap", "Map", "Limit Break", "Currency", "Bags", "Chat", "Misc." })
        {
            if (!ImGui.BeginTabItem(name))
                continue;
            switch (name)
            {
                case "Minimap":
                    if (DrawMinimap(config.ReskinMinimap))
                        config.Save();
                    break;
                case "Map":
                    if (DrawMap(config.ReskinWindows) | DrawTown(config.ReskinWindows)) // | and not ||: both are always drawn
                        config.Save();
                    break;
                case "Limit Break":
                    if (DrawLimitBreak(config.ReskinLimitBreak))
                        config.Save();
                    break;
                case "Currency":
                    if (DrawCurrency(config.ReskinCurrency))
                        config.Save();
                    break;

                case "Chat":
                    if (DrawChat(config.ReskinChat))
                        config.Save();
                    break;
                case "Misc.":
                    if (DrawReskinMisc(config))
                        config.Save();
                    break;
                case "Bags":
                    if (DrawBags(config.ReskinBags))
                        config.Save();
                    break;
            }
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

    private static readonly string[] LimitBreakGrowNames = ["Centered, side by side", "To the right", "To the left", "Centered, stacked", "Downward", "Upward"];
    private static readonly string[] LimitBreakTextNames = ["Percent (73.5%)", "Amount (7,350)", "Amount and full (7,350 / 10,000)"];

    private bool DrawLimitBreak(LimitBreakLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var bars = plugin.LimitBreakBars;
        ImGui.Spacing();
        if (plugin.OverlayWindows.Failed)
            ImGui.TextColored(Orange, "The limit break bars could not start, see /xllog.");
        var changed = Checkbox("Enable", () => look.Enabled, v => look.Enabled = v);
        using var off = ImRaii.Disabled(!look.Enabled);
        changed |= Checkbox("Hide the game's limit break", () => look.HideGameBars, v => look.HideGameBars = v);
        // Not settings: off again after a reload.
        Checkbox("Show test limit break", () => bars.Test, v => bars.Test = v);
        Tip("Three bars that fill up again and again.");
        ImGui.SameLine();
        Checkbox("Unlock position", () => bars.Unlocked, v => bars.Unlocked = v);
        Tip("Shows the test bars, to drag with the mouse. Locked again when this window closes.");
        ImGui.Spacing();

        changed |= ElementFold("Position and size", null, null, () =>
        {
            var c = SliderInt("X", () => look.X, v => look.X = v, -2000, 2000, scale);
            c |= SliderInt("Y", () => look.Y, v => look.Y = v, -1200, 1200, scale);
            Tip("From the middle of the screen. Centered: the middle of all bars together. Otherwise: the middle of the first bar, which stays there.");
            c |= SliderInt("Bar width", () => look.Width, v => look.Width = Math.Clamp(v, 10, 2000), 20, 600, scale);
            c |= SliderInt("Bar height", () => look.Height, v => look.Height = Math.Clamp(v, 4, 400), 4, 100, scale);
            c |= SliderInt("Spacing", () => look.Spacing, v => look.Spacing = Math.Clamp(v, -20, 1000), -1, 50, scale);
            return c | Dropdown("Grow direction", LimitBreakGrowNames, () => look.Grow, v => look.Grow = v, scale);
        });
        changed |= ElementFold("Look", null, null, () =>
        {
            var c = SliderInt("Border", () => look.Border, v => look.Border = Math.Clamp(v, 0, 20), 0, 5, scale);
            c |= SliderInt("Shading (%)", () => look.ShadePercent, v => look.ShadePercent = Math.Clamp(v, 0, 100), 0, 100, scale);
            c |= Color("Filling", () => look.ChargingColor, v => look.ChargingColor = v);
            ImGui.SameLine();
            c |= Color("Full", () => look.FullColor, v => look.FullColor = v);
            ImGui.SameLine();
            c |= Color("Background", () => look.BackColor, v => look.BackColor = v);
            ImGui.SameLine();
            return c | Color("Border color", () => look.BorderColor, v => look.BorderColor = v);
        });
        changed |= ElementFold("Progress text", () => look.Text.Show, v => look.Text.Show = v, () =>
        {
            var c = Dropdown("Shows", LimitBreakTextNames, () => look.TextContent, v => look.TextContent = v, scale);
            if (look.TextContent == LimitBreakTextContent.Percent)
                c |= SliderInt("Decimals", () => look.Decimals, v => look.Decimals = Math.Clamp(v, 0, 2), 0, 2, scale);
            c |= Dropdown("Place", UnitTextPlaceNames, () => look.TextPlace, v => look.TextPlace = v, scale);
            c |= SliderInt("X##text", () => look.TextX, v => look.TextX = v, -200, 200, scale);
            c |= SliderInt("Y##text", () => look.TextY, v => look.TextY = v, -100, 100, scale);
            return c | DrawTextLook(look.Text);
        });
        return changed;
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
                DrawHotbarEdges(hotbar, place);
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

    // With the border of our slots, which is just outside the icons.
    private void DrawHotbarEdges(int hotbar, HotbarPlace place)
    {
        var border = plugin.HotbarReskin.BorderOf(hotbar);
        var (first, size) = HotbarLayout.IconOnScreen(place, 0, Vector2.Zero);
        var (last, _) = HotbarLayout.IconOnScreen(place, Math.Clamp(place.PerRow, 1, 12) - 1, Vector2.Zero);
        DrawEdges(first.X - border, last.X + size.X + border);
    }

    // From the middle of the screen, in pixels.
    private static void DrawEdges(float left, float right)
    {
        ImGui.TextDisabled($"Edges from the middle of the screen: left {left:0}, right {right:0}.");
        Tip("Exactly in the middle when both are the same number, without the minus. The screen has an even number of pixels, so only an even width can be.");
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
