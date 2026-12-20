using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// The structure of the window (owner, 2026-12-19): Home with a card for every feature, then the categories with a page for each.
// System has no tab: the cog at the top right opens it. The look: Theme.cs.
// Which features there are: Features.cs. What is on a page: DrawBody.
public partial class MainWindow
{
    private FeatureCategory? category; // null: Home
    private readonly Dictionary<FeatureCategory, FeatureId> lastPage = []; // the page that was open in each category
    private string tool = ""; // "Inspector" or "Lab", on System in the development copy
    private string search = "";

    private void Open(Feature feature)
    {
        (category, lastPage[feature.Category], tool, search) = (feature.Category, feature.Id, "", "");
    }

    // The band at the top: name, search, cog and X, with the categories below it. Always there, also when not logged in.
    private void DrawTop(bool ready)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var style = ImGui.GetStyle();
        var from = ImGui.GetWindowPos();
        var wide = ImGui.GetWindowSize().X;
        var line = ImGui.GetFrameHeight();
        var pad = style.WindowPadding;
        var rowHigh = line + MathF.Round(8 * scale);
        var bottom = from.Y + pad.Y + line + MathF.Round(6 * scale) + (ready ? rowHigh : 0f);
        var list = ImGui.GetWindowDrawList();
        // ImGui leaves half of the margin empty: the band goes up to the border.
        ImGui.PushClipRect(from, from + ImGui.GetWindowSize(), false);
        list.AddRectFilled(from + Vector2.One, new Vector2(from.X + wide - 1f, bottom), ImGui.GetColorU32(Theme.Band));
        list.AddRectFilled(new Vector2(from.X, bottom), new Vector2(from.X + wide, bottom + 1f), ImGui.GetColorU32(Theme.Edge));
        ImGui.PopClipRect();

        var top = ImGui.GetCursorPos();
        var logo = (int)MathF.Round(line * 1.15f);
        var around = MathF.Round(3 * scale);
        var logoAt = Theme.Snap(ImGui.GetCursorScreenPos() - new Vector2(around, MathF.Round((logo - line) / 2f) + around));
        if (theme.LogoButton("minimize", logo, logoAt, new Vector2(logo + 2 * around), "Minimize: only this icon stays. Click it to open the window again."))
            Minimized = true;
        ImGui.SetCursorPos(new Vector2(top.X + logo + style.ItemSpacing.X, top.Y - MathF.Round(1 * scale)));
        theme.Title("N'yar'pit", Theme.Text);

        var gap = MathF.Round(6 * scale);
        var searchWide = MathF.Round(190 * scale);
        ImGui.SetCursorPos(new Vector2(wide - pad.X - line * 2 - gap * 2 - searchWide, top.Y));
        if (ready)
        {
            ImGui.SetNextItemWidth(searchWide);
            using (ImRaii.PushColor(ImGuiCol.FrameBg, Theme.Back))
                ImGui.InputTextWithHint("##search", Lang.Of("Search"), ref search, 60);
            ImGui.SetCursorPos(new Vector2(wide - pad.X - line * 2 - gap, top.Y));
            if (Theme.IconButton("cog", FontAwesomeIcon.Cog, "Profiles, setup, character switcher and other things of N'yar'pit itself", Theme.Bright, category == FeatureCategory.System && search == ""))
                (category, search) = (FeatureCategory.System, "");
        }
        ImGui.SetCursorPos(new Vector2(wide - pad.X - line, top.Y));
        if (Theme.IconButton("close", FontAwesomeIcon.Times, "Close", new Vector4(1f, 0.35f, 0.3f, 1f)))
            IsOpen = false;

        if (ready)
        {
            ImGui.SetCursorPos(new Vector2(pad.X, top.Y + line + MathF.Round(6 * scale)));
            DrawCategory(null, "Home", rowHigh);
            foreach (var (one, name) in Features.Categories)
            {
                if (one == FeatureCategory.System)
                    continue;
                ImGui.SameLine(0f, MathF.Round(4 * scale));
                DrawCategory(one, name, rowHigh);
            }
        }

        // Without a title bar, the band is what the window is dragged by. ImGui does it by itself, unless told to only use title bars.
        if (ImGui.GetIO().ConfigWindowsMoveFromTitleBarOnly)
        {
            if (ImGui.IsWindowHovered() && !ImGui.IsAnyItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Left) && ImGui.GetMousePos().Y < bottom)
                dragging = true;
            if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                dragging = false;
            if (dragging)
                ImGui.SetWindowPos(from + ImGui.GetIO().MouseDelta);
        }
        ImGui.SetCursorScreenPos(new Vector2(from.X + pad.X, bottom + 1f + MathF.Round(10 * scale)));
    }

    private bool dragging;

    private void DrawCategory(FeatureCategory? one, string name, float high)
    {
        var shown = Lang.Of(name);
        var scale = ImGuiHelpers.GlobalScale;
        var picked = category == one && search == "";
        var words = ImGui.CalcTextSize(shown);
        var size = new Vector2(MathF.Round(words.X + 24 * scale), high);
        var from = Theme.Snap(ImGui.GetCursorScreenPos());
        if (ImGui.InvisibleButton($"category{name}", size))
            (category, search) = (one, "");
        var hovered = ImGui.IsItemHovered();
        var list = ImGui.GetWindowDrawList();
        if (picked)
            list.AddRectFilled(from, from + size, ImGui.GetColorU32(Theme.Back));
        if (picked || hovered)
            list.AddRectFilled(from, new Vector2(from.X + size.X, from.Y + MathF.Round(2 * scale)), ImGui.GetColorU32(picked ? Theme.Accent : Theme.Off));
        list.AddText(Theme.Snap(from + (size - words) / 2f), ImGui.GetColorU32(picked ? Theme.Bright : hovered ? Theme.Text : Theme.Dim), shown);
    }

    private void DrawPages(string currentJob)
    {
        if (category is not { } open || search != "")
        {
            DrawHome();
            return;
        }

        var features = Features.Of(open).ToArray();
        var feature = features.FirstOrDefault(f => lastPage.TryGetValue(open, out var last) && f.Id == last) ?? features[0];
        // Tools for making the plugin: only in a development copy, not for those who install it.
        var tools = open == FeatureCategory.System && Plugin.PluginInterface.IsDev;
        if (!tools)
            tool = "";
        if (open == FeatureCategory.Experimental) // for the whole category, so above its pages
        {
            DrawExperimentalWarning();
            ImGui.Spacing();
        }
        var first = true;
        foreach (var one in features)
            if (DrawChip(one.Name, one.Get?.Invoke(plugin.Configuration), tool == "" && one == feature, ref first))
                (lastPage[open], tool) = (one.Id, "");
        foreach (var name in tools ? (string[])["Inspector", "Lab"] : [])
            if (DrawChip(name, null, tool == name, ref first))
                tool = name;
        ImGui.Spacing();

        // A name for each page: every one keeps its own scroll position.
        using var page = ImRaii.Child(tool != "" ? tool : $"page{feature.Id}");
        if (!page)
            return;
        if (tool != "")
            DrawTool(tool);
        else
            using (ImRaii.PushId(feature.Id.ToString()))
                DrawFeature(feature, currentJob);
    }

    // A feature in the rows below the categories, with a dot that says whether it is on. Goes to the next row when there is no room.
    private static bool DrawChip(string name, bool? on, bool picked, ref bool first)
    {
        var shown = Lang.Of(name);
        var scale = ImGuiHelpers.GlobalScale;
        var gap = MathF.Round(6 * scale);
        var dot = MathF.Round(6 * scale);
        var words = ImGui.CalcTextSize(shown);
        var size = Theme.Snap(new Vector2(words.X + 20 * scale + (on == null ? 0f : dot + 7 * scale), ImGui.GetFrameHeight()));
        if (!first)
        {
            ImGui.SameLine(0f, gap);
            if (ImGui.GetContentRegionAvail().X < size.X)
                ImGui.NewLine();
        }
        first = false;
        var from = Theme.Snap(ImGui.GetCursorScreenPos());
        var clicked = ImGui.InvisibleButton($"chip{name}", size);
        var hovered = ImGui.IsItemHovered();
        Theme.Box(from, from + size, picked || hovered ? Theme.CardOver : Theme.Card, Theme.Edge);
        if (picked)
            Theme.Brackets(from, from + size, Vector4.One);
        var x = from.X + 10 * scale;
        if (on is { } works)
        {
            var at = Theme.Snap(new Vector2(x, from.Y + (size.Y - dot) / 2f));
            ImGui.GetWindowDrawList().AddRectFilled(at, at + new Vector2(dot), ImGui.GetColorU32(works ? Theme.Bright : Theme.Off));
            x += dot + 7 * scale;
        }
        ImGui.GetWindowDrawList().AddText(Theme.Snap(new Vector2(x, from.Y + (size.Y - words.Y) / 2f)), ImGui.GetColorU32(picked || hovered ? Theme.Text : Theme.Dim), shown);
        return clicked;
    }

    // ---------- Home ----------

    private void DrawHome()
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        using var page = ImRaii.Child("home");
        if (!page)
            return;
        var any = false;
        foreach (var (one, name) in Features.Categories)
        {
            var shown = Features.Of(one).Where(f => f.Matches(search)).ToArray();
            if (shown.Length == 0)
                continue;
            using var id = ImRaii.PushId((int)one);
            if (any)
                ImGui.Dummy(new Vector2(0f, 4 * scale));
            any = true;
            theme.Title(name, Theme.Text);
            if (search == "")
            {
                var switches = shown.Where(f => f.Get != null).ToArray();
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled(Lang.With($"{switches.Count(f => f.Get!(config))} of {switches.Length} on"));
                var style = ImGui.GetStyle();
                var wide = ImGui.CalcTextSize(Lang.Of("All on")).X + ImGui.CalcTextSize(Lang.Of("All off")).X + style.FramePadding.X * 4 + style.ItemSpacing.X;
                ImGui.SameLine(ImGui.GetContentRegionMax().X - wide);
                if (switches.Any(f => !f.Extra)) // not for Experimental and Nonsense: there is nothing that "All on" may switch on
                {
                    DrawAllSwitch(one, true, "All on");
                    ImGui.SameLine();
                    DrawAllSwitch(one, false, "All off");
                }
                else
                    ImGui.NewLine();
            }
            if (one == FeatureCategory.Experimental)
                DrawExperimentalWarning();
            DrawCards(shown, config);
        }
        if (!any)
            ImGui.TextDisabled(Lang.Of("Nothing found."));
    }

    // With Ctrl: a wrong click would take a while to undo.
    private void DrawAllSwitch(FeatureCategory one, bool on, string label)
    {
        using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl))
            if (ImGui.Button(Lang.Label(label)))
            {
                Features.Switch(plugin.Configuration, on, one);
                plugin.Configuration.Save();
            }
        var extras = on ? Features.Of(one).Where(f => f.Extra).Select(f => Lang.Of(f.Name)).ToArray() : [];
        Tip(!on ? Lang.Of("Hold Ctrl and click to switch everything here off.") : extras.Length == 0 ? Lang.Of("Hold Ctrl and click to switch everything here on.")
            : Lang.With($"Hold Ctrl and click to switch everything here on, except {string.Join(", ", extras)}."));
    }

    // As many side by side as fit. All of a category are as high as the longest text needs.
    private void DrawCards(Feature[] shown, Configuration config)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var gap = MathF.Round(8 * scale);
        var pad = MathF.Round(10 * scale);
        var room = ImGui.GetContentRegionAvail().X;
        var columns = Math.Max(1, (int)((room + gap) / (250 * scale + gap)));
        var wide = MathF.Floor((room - gap * (columns - 1)) / columns);
        var head = MathF.Round(ImGui.GetTextLineHeight() + 6 * scale);
        var texts = shown.Select(f => f.Get?.Invoke(config) == true && f.Needs?.Invoke(config) is { } needs ? Lang.Of(needs) : Lang.Of(f.Text)).ToArray();
        var size = new Vector2(wide, MathF.Ceiling(pad * 2 + head + texts.Max(t => ImGui.CalcTextSize(t, false, wide - pad * 2).Y)));
        for (var i = 0; i < shown.Length; i++)
        {
            if (i % columns != 0)
                ImGui.SameLine(0f, gap);
            var from = Theme.Snap(ImGui.GetCursorScreenPos());
            DrawCard(shown[i], texts[i], config, from, size, pad, head);
            ImGui.SetCursorScreenPos(from);
            ImGui.Dummy(size);
        }
    }

    private void DrawCard(Feature feature, string text, Configuration config, Vector2 from, Vector2 size, float pad, float head)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var to = from + size;
        var on = feature.Get?.Invoke(config);
        var hovered = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(from, to);
        Theme.Box(from, to, hovered ? Theme.CardOver : Theme.Card, Theme.Edge);
        if (on == true)
            ImGui.GetWindowDrawList().AddRectFilled(from + Vector2.One, new Vector2(from.X + 1f + MathF.Round(2 * scale), to.Y - 1f), ImGui.GetColorU32(Theme.Accent));
        if (hovered)
            Theme.Brackets(from, to, Vector4.One);

        var icon = MathF.Round(20 * scale);
        ImGui.SetCursorScreenPos(from + new Vector2(pad));
        Theme.Icon(Theme.IconOf(feature.Id), on == false ? Theme.Off : Theme.Bright, icon);
        ImGui.GetWindowDrawList().AddText(from + new Vector2(pad + icon + MathF.Round(7 * scale), pad), ImGui.GetColorU32(on == false ? Theme.Dim : Theme.Text), Lang.Of(feature.Name));

        var overSwitch = false;
        if (feature is { Get: not null, Set: { } set })
        {
            var button = Theme.SwitchSize;
            ImGui.SetCursorScreenPos(new Vector2(to.X - pad - button.X, from.Y + pad));
            if (Theme.Switch($"on{feature.Id}", on == true))
            {
                set(config, on != true);
                config.Save();
            }
            overSwitch = ImGui.IsItemHovered() || ImGui.IsItemActive();
        }

        ImGui.SetCursorScreenPos(from + new Vector2(pad, pad + head));
        using (ImRaii.TextWrapPos(ImGui.GetCursorPosX() + size.X - pad * 2))
        using (ImRaii.PushColor(ImGuiCol.Text, text != Lang.Of(feature.Text) ? Orange : on == false ? Theme.Off : Theme.Dim))
            ImGui.TextUnformatted(text);

        if (!hovered || overSwitch)
            return;
        ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            (pressed, pressedAt) = (feature.Id, ImGui.GetMousePos());
        // On letting go, and only without moving: dragging a card moves the window.
        if (ImGui.IsMouseReleased(ImGuiMouseButton.Left) && pressed == feature.Id && Vector2.Distance(pressedAt, ImGui.GetMousePos()) < 4f)
            Open(feature);
    }

    private FeatureId? pressed;
    private Vector2 pressedAt;

    // ---------- A page ----------

    private void DrawFeature(Feature feature, string currentJob)
    {
        var config = plugin.Configuration;
        var scale = ImGuiHelpers.GlobalScale;
        var on = feature.Get?.Invoke(config) ?? true;
        var start = ImGui.GetCursorPos();
        theme.Title(feature.Name, on ? Theme.Text : Theme.Dim);
        if (feature is { Get: not null, Set: { } set })
        {
            var high = ImGui.GetItemRectSize().Y;
            ImGui.SameLine(0f, MathF.Round(12 * scale));
            ImGui.SetCursorPosY(start.Y + MathF.Round((high - Theme.SwitchSize.Y) / 2f));
            if (Theme.Switch("##on", on))
            {
                set(config, !on);
                config.Save();
                on = feature.Get(config);
            }
            ImGui.SameLine();
            ImGui.SetCursorPosY(start.Y + MathF.Round((high - ImGui.GetTextLineHeight()) / 2f));
            ImGui.TextColored(on ? Theme.Bright : Theme.Off, on ? Lang.Of("On") : Lang.Of("Off"));
            ImGui.SetCursorPosY(start.Y + high + ImGui.GetStyle().ItemSpacing.Y);
        }
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Dim))
            ImGui.TextWrapped(Lang.Of(feature.Text));
        if (on && feature.Needs?.Invoke(config) is { } needs)
            ImGui.TextColored(Orange, Lang.Of(needs));
        ImGui.Separator();
        ImGui.Spacing();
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

            case FeatureId.AoeMarkers: return DrawAoeMarkers(config.AoeMarkers);

            case FeatureId.PopotoScaler: return DrawPopotoScaler(config.PopotoScaler);

            case FeatureId.Profiles: DrawProfiles(); return false;
            case FeatureId.Setup:
                if (ImGui.Button(Lang.Label("Run the setup again")))
                    plugin.SetupWindow.Start();
                ImGui.TextDisabled(Lang.Of("Nothing changes until you change it there."));
                return false;
            case FeatureId.Language: DrawLanguage(config); return false;
            case FeatureId.Characters: return DrawCharacters(config.MiscCharacters);
            case FeatureId.PitButtons: return DrawPitButtons(config);
            case FeatureId.ReloadUi: DrawUiReload(); return false;
            default: return false;
        }
    }

    // ---------- Pages made of several parts ----------

    private static void DrawLanguage(Configuration config)
    {
        Pick("", Lang.Of("The language of the game"));
        foreach (var language in Lang.All)
            Pick(language.ToString(), language switch { ClientLanguage.German => "Deutsch", ClientLanguage.French => "Français", ClientLanguage.Japanese => "Japanese", _ => "English" });
        ImGui.Spacing();
        ImGui.TextDisabled(Lang.Of("What is not translated yet is in English. Names in your rules and trackers are always in the language of the game."));

        void Pick(string name, string words)
        {
            var picked = config.TextLanguage == name;
            if (!ImGui.RadioButton($"{words}###language{name}", picked) || picked)
                return;
            config.TextLanguage = name;
            Lang.Use(name);
            config.Save();
        }
    }

    private void DrawHotbarRulesPage(string currentJob)
    {
        if (!ImGui.BeginTabBar("HotbarTabs"))
            return;
        if (Theme.Tab("Rules"))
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
        if (Theme.Tab("Look"))
        {
            ImGui.Spacing();
            changed |= ElementFold("Hotbars and pet hotbar###Hotbars", () => config.ReskinHotbars.Enabled, v => config.ReskinHotbars.Enabled = v, () => DrawSlotChoice(config.ReskinHotbars));
            changed |= ElementFold("Cross hotbars", () => config.ReskinCrossHotbars.Enabled, v => config.ReskinCrossHotbars.Enabled = v, () => DrawSlotChoice(config.ReskinCrossHotbars));
            changed |= ElementFold("QoL Bar", () => config.ReskinQolBar.Enabled, v => config.ReskinQolBar.Enabled = v, DrawQolBar);
            ImGui.EndTabItem();
        }
        if (Theme.Tab("Position and size"))
        {
            changed |= DrawHotbarPlaces(config.ReskinHotbarPlaces);
            ImGui.EndTabItem();
        }
        if (Theme.Tab("Cooldowns and texts"))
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
            ImGui.TextColored(Orange, Lang.Of("Window Style > Frame and background is off, so this does nothing."));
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
