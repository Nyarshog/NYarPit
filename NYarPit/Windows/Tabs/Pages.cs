using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// The structure of the window (owner, 2026-12-19): Home with a card for every feature, then the categories with a page for each.
// Which features there are: Features.cs. What is on a page: DrawBody.
public partial class MainWindow
{
    private Feature? goTo; // a page to open: both its tabs must be picked, which takes the window a few frames
    private string search = "";

    private void DrawPages(string currentJob)
    {
        if (ImGui.BeginTabItem("Home"))
        {
            DrawHome();
            ImGui.EndTabItem();
        }
        foreach (var (category, name) in Features.Categories)
        {
            if (!ImGui.BeginTabItem(name, goTo?.Category == category ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
                continue;
            if (ImGui.BeginTabBar($"{category}Pages", ImGuiTabBarFlags.FittingPolicyScroll))
            {
                foreach (var feature in Features.Of(category))
                {
                    var wanted = goTo == feature;
                    if (!ImGui.BeginTabItem($"{feature.Name}###{feature.Id}", wanted ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
                        continue;
                    if (wanted)
                        goTo = null;
                    using (ImRaii.PushId(feature.Id.ToString()))
                        DrawFeature(feature, currentJob);
                    ImGui.EndTabItem();
                }
                // Tools for making the plugin: only in a development copy, not for those who install it.
                if (category == FeatureCategory.System && Plugin.PluginInterface.IsDev)
                    DrawToolTabs();
                ImGui.EndTabBar();
            }
            ImGui.EndTabItem();
        }
    }

    // ---------- Home ----------

    private void DrawHome()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        ImGui.SetNextItemWidth(260 * scale);
        ImGui.InputTextWithHint("##search", "Search", ref search, 60);
        ImGui.SameLine();
        ImGui.TextDisabled("Tick a feature to use it, click it for its settings.");

        using var page = ImRaii.Child("home");
        if (!page)
            return;
        var any = false;
        foreach (var (category, name) in Features.Categories)
        {
            var shown = Features.Of(category).Where(f => f.Matches(search)).ToArray();
            if (shown.Length == 0)
                continue;
            any = true;
            using var id = ImRaii.PushId((int)category);
            ImGui.Spacing();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Cyan, name);
            if (search == "")
            {
                ImGui.SameLine();
                DrawAllSwitch(category, true, "All on");
                ImGui.SameLine();
                DrawAllSwitch(category, false, "All off");
            }

            var style = ImGui.GetStyle();
            var gap = style.ItemSpacing.X;
            var room = ImGui.GetContentRegionAvail().X;
            var columns = Math.Max(1, (int)((room + gap) / (240 * scale + gap)));
            var high = ImGui.GetFrameHeight() + style.ItemSpacing.Y + ImGui.GetTextLineHeight() * 3 + style.WindowPadding.Y * 2;
            var size = new Vector2(MathF.Floor((room - gap * (columns - 1)) / columns), high);
            for (var i = 0; i < shown.Length; i++)
            {
                if (i % columns != 0)
                    ImGui.SameLine();
                DrawCard(shown[i], config, size);
            }
        }
        if (!any)
            ImGui.TextDisabled("Nothing found.");
    }

    // With Ctrl: a wrong click would take a while to undo.
    private void DrawAllSwitch(FeatureCategory category, bool on, string label)
    {
        using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
            if (ImGui.SmallButton(label))
            {
                Features.Switch(plugin.Configuration, on, category);
                plugin.Configuration.Save();
            }
        if (!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            return;
        var extras = on ? Features.Of(category).Where(f => f.Extra).Select(f => f.Name).ToArray() : [];
        ImGui.SetTooltip($"Hold Ctrl and click to switch {(on ? "on" : "off")} everything here{(extras.Length > 0 ? $", except {string.Join(" and ", extras)}" : "")}.");
    }

    private void DrawCard(Feature feature, Configuration config, Vector2 size)
    {
        using var card = ImRaii.Child($"card{feature.Id}", size, true, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        if (!card)
            return;
        var overSwitch = false;
        if (feature is { Get: { } get, Set: { } set })
        {
            if (Checkbox("##on", () => get(config), v => set(config, v)))
                config.Save();
            overSwitch = ImGui.IsItemHovered();
            ImGui.SameLine();
        }
        else
            ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(feature.Name);
        var needs = feature.Get?.Invoke(config) == true ? feature.Needs?.Invoke(config) : null;
        using (ImRaii.PushColor(ImGuiCol.Text, needs != null ? Orange : ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]))
            ImGui.TextWrapped(needs ?? feature.Text);

        if (!ImGui.IsWindowHovered() || overSwitch)
            return;
        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            goTo = feature;
        // The card has room for three lines.
        if (ImGui.CalcTextSize(feature.Text).X > (size.X - ImGui.GetStyle().WindowPadding.X * 2) * 2.5f)
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(300 * ImGuiHelpers.GlobalScale);
            ImGui.TextUnformatted(feature.Text);
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
    }

    // ---------- A page ----------

    private void DrawFeature(Feature feature, string currentJob)
    {
        var config = plugin.Configuration;
        ImGui.Spacing();
        var on = true;
        if (feature is { Get: { } get, Set: { } set })
        {
            if (Checkbox("Enable", () => get(config), v => set(config, v)))
                config.Save();
            on = get(config);
            ImGui.SameLine();
        }
        using (ImRaii.PushColor(ImGuiCol.Text, ImGui.GetStyle().Colors[(int)ImGuiCol.TextDisabled]))
            ImGui.TextWrapped(feature.Text);
        if (on && feature.Needs?.Invoke(config) is { } needs)
            ImGui.TextColored(Orange, needs);
        ImGui.Separator();
        // Parts have a switch of their own: each can be ticked while the others are off.
        using var off = ImRaii.Disabled(!on && !feature.Parts);
        using var wrap = ImRaii.TextWrapPos(0f); // long grey texts go on on the next line
        if (DrawBody(feature.Id, config, currentJob))
            config.Save();
    }

    // True: something changed. Those that save by themselves say false.
    private bool DrawBody(FeatureId id, Configuration config, string currentJob)
    {
        var windows = config.ReskinWindows;
        switch (id)
        {
            case FeatureId.HotbarRules: DrawHotbarRulesPage(currentJob); return false;
            case FeatureId.Trackers: DrawTrackers(currentJob); return false;
            case FeatureId.Meter: DrawMeter(); return false;
            case FeatureId.BossCastbars: return DrawBossCasts(config.MiscBossCasts);
            case FeatureId.MouseoverCast: DrawMouseoverNotes(); return false;

            case FeatureId.UnitFrames: DrawUnitFrames(); return false;
            case FeatureId.Auras: DrawAuras(); return false;
            case FeatureId.Nameplates: DrawNameplates(); return false;

            case FeatureId.Hotbars: DrawHotbarLooks(config); return false;
            case FeatureId.Minimap: return DrawMinimap(config.ReskinMinimap);
            case FeatureId.Chat: return DrawChat(config.ReskinChat);
            case FeatureId.DutyList: return DrawDutyList(config.ReskinDutyList);
            case FeatureId.MainScenario: return DrawScenario(config.ReskinScenario);
            case FeatureId.MainMenu: return DrawMainMenu(config.ReskinMainMenu);
            case FeatureId.XpBar: return DrawXpBar(config.ReskinXpBar);
            case FeatureId.LimitBreak: return DrawLimitBreak(config.ReskinLimitBreak);
            case FeatureId.Currency: return DrawCurrency(config.ReskinCurrency);
            case FeatureId.HideElements: return DrawHideElements();

            case FeatureId.WindowStyle: return DrawWindows(windows);
            case FeatureId.Tooltips: return DrawTooltips(config);
            case FeatureId.CharacterWindow: return DrawCharacterWindow(windows);
            case FeatureId.Bags: return DrawBags(config.ReskinBags);
            case FeatureId.Map: return DrawMap(windows) | DrawTown(windows); // | and not ||: both are always drawn
            case FeatureId.Duties: return DrawDuties(config);
            case FeatureId.Teleport: return DrawTeleport(windows);
            case FeatureId.ClickMenus: return DrawClickMenus(config.ReskinClickMenus);
            case FeatureId.Popups: return DrawPopups(config.ReskinPopups);
            case FeatureId.JobIcons: return DrawIcons(config.ReskinIcons);

            case FeatureId.Profiles: DrawProfiles(); return false;
            case FeatureId.Setup:
                if (ImGui.Button("Run the setup again"))
                    plugin.SetupWindow.Start();
                ImGui.TextDisabled("Nothing changes until you change it there.");
                return false;
            case FeatureId.Characters: return DrawCharacters(config.MiscCharacters);
            case FeatureId.PitButtons: return DrawPitButtons(config);
            case FeatureId.ReloadUi: DrawUiReload(); return false;
            default: return false;
        }
    }

    // ---------- Pages made of several parts ----------

    private void DrawHotbarRulesPage(string currentJob)
    {
        if (!ImGui.BeginTabBar("HotbarTabs"))
            return;
        if (ImGui.BeginTabItem("Rules"))
        {
            DrawHotbarRules(currentJob);
            ImGui.EndTabItem();
        }
        if (BeginPresetsTab("Hotbars"))
        {
            DrawHotbarPresets();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private void DrawHotbarLooks(Configuration config)
    {
        if (!ImGui.BeginTabBar("HotbarLookTabs"))
            return;
        var changed = false;
        if (ImGui.BeginTabItem("Look"))
        {
            ImGui.Spacing();
            changed |= ElementFold("Hotbars and pet hotbar###Hotbars", () => config.ReskinHotbars.Enabled, v => config.ReskinHotbars.Enabled = v, () => DrawSlotChoice(config.ReskinHotbars));
            changed |= ElementFold("Cross hotbars", () => config.ReskinCrossHotbars.Enabled, v => config.ReskinCrossHotbars.Enabled = v, () => DrawSlotChoice(config.ReskinCrossHotbars));
            changed |= ElementFold("QoL Bar", () => config.ReskinQolBar.Enabled, v => config.ReskinQolBar.Enabled = v, DrawQolBar);
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Position and size"))
        {
            changed |= DrawHotbarPlaces(config.ReskinHotbarPlaces);
            ImGui.EndTabItem();
        }
        if (ImGui.BeginTabItem("Cooldowns and texts"))
        {
            ImGui.Spacing();
            changed |= Checkbox("Hide the cost", () => config.HideResourceCost, v => config.HideResourceCost = v);
            Tip("The number in the bottom left of a button: what the action costs, such as 50 Soul for Blood Stalk.");
            changed |= Checkbox("Hide the key", () => config.HideShortcutText, v => config.HideShortcutText = v);
            Tip("The key in the top left of a button. Your keys keep working.");
            DrawCooldownOptions();
            ImGui.EndTabItem();
        }
        if (BeginPresetsTab("Slots"))
        {
            DrawSlotPresets();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
        if (changed)
            config.Save();
    }

    private bool DrawTooltips(Configuration config)
    {
        ImGui.Spacing();
        var changed = Checkbox("Show action ID in tooltips", () => config.ShowActionIdInTooltip, v => config.ShowActionIdInTooltip = v);
        Tip("Adds its number to the action's name, such as \"Gluttony [ID:24'393]\". Useful if you write rules or macros.");
        return changed | DrawTooltipLook(config.ReskinWindows.Tooltips);
    }

    private bool DrawDuties(Configuration config)
    {
        ImGui.Spacing();
        var look = config.ReskinWindows;
        var changed = ElementFold("Duty loot", () => config.MiscLoot.Enabled, v => config.MiscLoot.Enabled = v, () => DrawLoot(config.MiscLoot));
        changed |= Checkbox("Duty Finder settings inside its window", () => look.DutyBarInside, v => look.DutyBarInside = v);
        Tip("The buttons for unrestricted party, level sync and so on move from above the window into it, and the cog into the title. The window gets a little taller. Needs Window Style > Frame and background.");
        if (look.DutyBarInside && !(look.Enabled && look.Frame))
            ImGui.TextColored(Orange, "Window Style > Frame and background is off, so this does nothing.");
        return changed;
    }

    private bool DrawPitButtons(Configuration config)
    {
        ImGui.Spacing();
        var changed = ElementFold("Button on the minimap", () => config.MiscMinimapButton.Enabled, v => config.MiscMinimapButton.Enabled = v, () => DrawMinimapButton(config.MiscMinimapButton));
        changed |= Checkbox("N'yar'pit Settings in the System menu", () => config.MiscSystemMenuLine, v => config.MiscSystemMenuLine = v);
        Tip("A line in the game's System menu that opens this window, below those of Dalamud.");
        return changed;
    }
}
