using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Reskin > Misc.: the simple reskins, each in a fold with its own switch.
public partial class MainWindow
{
    private bool DrawReskinMisc(Configuration config)
    {
        ImGui.Spacing();
        var changed = ElementFold("Main Menu", () => config.ReskinMainMenu.Enabled, v => config.ReskinMainMenu.Enabled = v, () => DrawMainMenu(config.ReskinMainMenu));
        changed |= ElementFold("Main Scenario", () => config.ReskinScenario.Enabled, v => config.ReskinScenario.Enabled = v, () => DrawScenario(config.ReskinScenario));
        changed |= ElementFold("Click Menus", () => config.ReskinClickMenus.Enabled, v => config.ReskinClickMenus.Enabled = v, () => DrawClickMenus(config.ReskinClickMenus));
        changed |= ElementFold("Popups", () => config.ReskinPopups.Enabled, v => config.ReskinPopups.Enabled = v, () => DrawPopups(config.ReskinPopups));
        changed |= ElementFold("XP Bar", () => config.ReskinXpBar.Enabled, v => config.ReskinXpBar.Enabled = v, () => DrawXpBar(config.ReskinXpBar));
        changed |= ElementFold("Duty List", () => config.ReskinDutyList.Enabled, v => config.ReskinDutyList.Enabled = v, () => DrawDutyList(config.ReskinDutyList));
        // Both are in the window's frame, so they need that (WindowSkin).
        var look = config.ReskinWindows;
        using (ImRaii.Disabled(!look.Enabled || !look.Frame))
        {
            changed |= ElementFold("Teleport: row of shortcuts", () => look.TeleportShortcuts, v => look.TeleportShortcuts = v, () => DrawTeleport(look));
            changed |= Checkbox("Duty Finder: settings inside the window", () => look.DutyBarInside, v => look.DutyBarInside = v);
        }
        Tip("Our own buttons between your job and the tabs, instead of the game's bar above the window (its cog moves into the title). The window gets a little taller. Needs Windows > Frame and background.");
        return changed;
    }

    // TeleportShortcuts.cs
    private static bool DrawTeleport(WindowLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled("Return, your houses and the aetheryte tickets in your bags: only what you have. Needs Windows > Frame and background.");
        ImGui.TextUnformatted("Number of tickets");
        var changed = SliderInt("Text size", () => look.TicketTextSize, v => look.TicketTextSize = Math.Clamp(v, 6, 24), 6, 24, scale);
        changed |= Dropdown("Position", DebuffTextAnchorNames, () => look.TicketTextAnchor, v => look.TicketTextAnchor = v, scale);
        changed |= SliderInt("Left / right", () => look.TicketTextX, v => look.TicketTextX = Math.Clamp(v, -30, 30), -30, 30, scale);
        return changed | SliderInt("Up / down", () => look.TicketTextY, v => look.TicketTextY = Math.Clamp(v, -30, 30), -30, 30, scale);
    }

    // ToDoSkin.cs
    private bool DrawDutyList(DutyListLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled("Quests, duties and FATEs, in our font. Except for quest names, the colors are the game's.");
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("The text runs:");
        ImGui.SameLine();
        var toRight = look.ToRight;
        if (ImGui.RadioButton("To the left", !look.ToRight))
            toRight = false;
        Tip("The icons are on the right.");
        ImGui.SameLine();
        if (ImGui.RadioButton("To the right", look.ToRight))
            toRight = true;
        Tip("The icons are on the left.");
        var changed = toRight != look.ToRight;
        if (changed)
        {
            // X is the edge with the icons: the list turns around without leaving its place.
            look.ToRight = toRight;
            look.Place.X += (int)MathF.Round((toRight ? -1f : 1f) * ToDoSkin.Wide * look.Place.Size());
        }
        changed |= DrawPlace(look.Place, ref plugin.ToDoSkin.Unlocked, look.ToRight ? "The top left corner" : "The top right corner");
        ImGui.Spacing();
        changed |= DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
        changed |= SliderInt("Text size (%)", () => look.TextSize, v => look.TextSize = Math.Clamp(v, 50, 200), 60, 150, scale);
        Tip("Only the text. The game uses several sizes in this list, 100 = the same as the game's. Scale above makes everything larger.");
        changed |= Color("Outline", () => look.OutlineColor, v => look.OutlineColor = v);
        changed |= Color("Quest names and headings", () => look.QuestColor, v => look.QuestColor = v);

        ImGui.Spacing();
        ImGui.TextUnformatted("Level Sync button and progress bars");
        changed |= SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 4), 0, 4, scale);
        changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        changed |= Color("Mouse over", () => look.HoverColor, v => look.HoverColor = v);
        ImGui.SameLine();
        changed |= Color("Button while synced", () => look.SyncedColor, v => look.SyncedColor = v);
        changed |= SliderInt("Bar height", () => look.BarHeight, v => look.BarHeight = Math.Clamp(v, 4, 30), 4, 22, scale);
        changed |= SliderInt("Room beside short bars", () => look.BarGap, v => look.BarGap = Math.Clamp(v, 0, 40), 0, 30, scale);
        Tip("Between the text and the bar, such as behind \"1/1\" in duties.");
        changed |= Checkbox("Bar in the game's color", () => look.GameBarColor, v => look.GameBarColor = v);
        Tip("The game colors some bars by what they mean. Bars without a color of their own use the one next to this.");
        ImGui.SameLine();
        changed |= Color("Bar", () => look.BarColor, v => look.BarColor = v);
        changed |= Checkbox("Percentage on the bar", () => look.BarPercent, v => look.BarPercent = v);
        changed |= Checkbox("Number instead of the percentage, if there is one", () => look.BarNumber, v => look.BarNumber = v);
        Tip("Only FATEs where you hand in items have one: how many you handed in. For all others the game only gets the percentage.");
        changed |= SliderInt("Text size on the bar", () => look.BarTextSize, v => look.BarTextSize = Math.Clamp(v, 6, 24), 6, 18, scale);
        return changed;
    }

    // XpBar.cs
    private bool DrawXpBar(XpBarLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var bar = plugin.XpBar;
        ImGui.TextDisabled("Instead of the game's bar. Edit HUD does not move it.");
        // Not settings: off again after a reload.
        ImGui.Checkbox("Show made-up XP", ref bar.Test);
        Tip("To set it up at the highest level.");
        ImGui.SameLine();
        ImGui.Checkbox("Unlock position", ref bar.Unlocked);
        Tip("Drag it with the mouse, with made-up XP. Off again when this window closes.");
        ImGui.SameLine();
        var changed = false;
        if (ImGui.Button("Copy the place from Edit HUD"))
        {
            look.PlaceFilled = false;
            changed = true;
        }
        Tip("Takes over the place and width of the game's bar once.");
        changed |= Checkbox("Hide at max level", () => look.HideAtMaxLevel, v => look.HideAtMaxLevel = v);
        ImGui.Spacing();
        changed |= Dropdown("Anchor", UnitTextPlaceNames, () => look.Anchor, look.SetAnchor, scale);
        Tip("This corner or side stays where it is when the size changes. Choosing another one does not move the bar.");
        changed |= PixelSlider("X", () => look.X, v => look.X = v, -2000, 2000, scale);
        changed |= PixelSlider("Y", () => look.Y, v => look.Y = v, -1200, 1200, scale);
        Tip("The bar's anchor, from the middle of the screen, in pixels.");
        DrawEdges(look.Corner().X, look.Corner().X + look.Size().X);
        changed |= PixelSlider("Width (pixels)", () => look.Width, v => look.Width = Math.Clamp(v, 20, XpBarLook.MostWide), 50, 2600, scale);
        changed |= PixelSlider("Height (pixels)", () => look.Height, v => look.Height = Math.Clamp(v, 4, XpBarLook.MostHigh), 4, 60, scale);
        changed |= SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 10), 0, 4, scale);
        changed |= SliderInt("Shading (%)", () => look.ShadePercent, v => look.ShadePercent = Math.Clamp(v, 0, 100), 0, 100, scale);
        changed |= Color("XP", () => look.FillColor, v => look.FillColor = v);
        ImGui.SameLine();
        changed |= Color("Rested XP", () => look.RestedColor, v => look.RestedColor = v);
        ImGui.SameLine();
        changed |= Color("At max level", () => look.MaxColor, v => look.MaxColor = v);
        changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.BorderColor, v => look.BorderColor = v);
        ImGui.Spacing();
        changed |= Checkbox("Job icon", () => look.ShowJobIcon, v => look.ShowJobIcon = v);
        Tip("With the look of Reskin > Icons > Unit Frames.");
        ImGui.SameLine();
        changed |= Checkbox("Job and level", () => look.ShowJob, v => look.ShowJob = v);
        changed |= Checkbox("Percentage", () => look.ShowPercent, v => look.ShowPercent = v);
        using (ImRaii.Disabled(!look.ShowPercent))
        {
            ImGui.SameLine();
            changed |= SliderInt("Decimals", () => look.Decimals, v => look.Decimals = Math.Clamp(v, 0, 2), 0, 2, scale);
        }
        changed |= Checkbox("Amount", () => look.ShowAmount, v => look.ShowAmount = v);
        using (ImRaii.Disabled(!look.ShowAmount))
        {
            ImGui.SameLine();
            changed |= Dropdown("Separator", SeparatorNames, () => look.Separator, v => look.Separator = v, scale);
        }
        changed |= Checkbox("Rested XP in percent", () => look.ShowRested, v => look.ShowRested = v);
        changed |= Checkbox("EXP chain", () => look.ShowChain, v => look.ShowChain = v);
        Tip("What the game writes on its own bar while a chain runs, in the middle.");
        changed |= Checkbox("Signs", () => look.ShowSigns, v => look.ShowSigns = v);
        Tip("The moon in places where you rest, and the swords, right of the bar whenever the game shows its own.");
        ImGui.SameLine();
        changed |= Color("Sign color", () => look.SignColor, v => look.SignColor = v);
        changed |= SliderInt("Text up or down", () => look.TextY, v => look.TextY = v, -60, 60, scale);
        Tip("To put the text above or below a thin bar.");
        return changed | DrawTextLook(look.Text);
    }

    // Instead of Edit HUD's place. unlocked: not a setting. source: who else could move it.
    private bool DrawPlace(SkinPlace place, ref bool unlocked, string corner = "The top left corner", bool withScale = true, string source = "Edit HUD")
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Checkbox("Unlock position", ref unlocked);
        Tip("Drag it with the mouse. Off again when this window closes.");
        ImGui.SameLine();
        var changed = false;
        if (ImGui.Button($"Copy the place from {source}"))
        {
            place.Filled = false;
            changed = true;
        }
        Tip(withScale ? $"{source} does not move it while this is on. This takes over the game's place and size once." : $"{source} does not move it while this is on. This takes over the game's place once.");
        changed |= SliderInt("X", () => place.X, v => place.X = v, -2000, 2000, scale);
        changed |= SliderInt("Y", () => place.Y, v => place.Y = v, -1200, 1200, scale);
        Tip($"{corner}, from the middle of the screen, in pixels.");
        if (withScale)
            changed |= SliderInt("Scale (%)", () => place.Scale, v => place.Scale = Math.Clamp(v, 30, 400), 50, 300, scale);
        return changed;
    }

    // MenuSkin.cs
    private bool DrawMainMenu(MenuLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled("The seven round buttons: Character, Duty, Logs, Travel, Party, Social and System.");
        var changed = DrawPlace(look.Place, ref plugin.MenuSkin.Unlocked, "The menu's anchor");
        changed |= Dropdown("Anchor", UnitTextPlaceNames, () => look.Anchor, v => look.SetAnchor(v, plugin.MenuSkin.Boxes().Size), scale);
        Tip("This corner or side stays where it is when you change the scale, or add or remove the main scenario button. Choosing another one does not move the menu.");
        ImGui.Spacing();
        changed |= SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 6), 0, 4, scale);
        changed |= SliderInt("Space between (pixels)", () => look.Gap, v => look.Gap = Math.Clamp(v, 0, 12), 0, 12, scale);
        changed |= SliderInt("Sign size (%)", () => look.SignPercent, v => look.SignPercent = Math.Clamp(v, 30, 100), 30, 100, scale);
        changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Mouse over", () => look.HoverColor, v => look.HoverColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        changed |= Color("Sign", () => look.SignColor, v => look.SignColor = v);
        ImGui.SameLine();
        changed |= Color("Something new", () => look.NewColor, v => look.NewColor = v);
        return changed;
    }

    // ScenarioSkin.cs
    private bool DrawScenario(ScenarioLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = false;
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Show as:");
        ImGui.SameLine();
        if (ImGui.RadioButton("Scenario Guide", !look.InMenu) && look.InMenu)
            (look.InMenu, changed) = (false, true);
        Tip("The game's main scenario guide, with the quests below it.");
        ImGui.SameLine();
        if (ImGui.RadioButton("Merge with the Main Menu", look.InMenu) && !look.InMenu)
            (look.InMenu, changed) = (true, true);
        Tip("No guide on the screen. A button on the main menu opens a window with your progress in each expansion.");
        if (look.InMenu)
        {
            if (!plugin.Configuration.ReskinMainMenu.Enabled)
                ImGui.TextColored(new Vector4(1f, 0.6f, 0.3f, 1f), "Switch on \"Main Menu\" above: the button is part of it.");
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted("Button at:");
            ImGui.SameLine();
            if (ImGui.RadioButton("The left end", look.MenuLeft) && !look.MenuLeft)
                (look.MenuLeft, changed) = (true, true);
            ImGui.SameLine();
            if (ImGui.RadioButton("The right end", !look.MenuLeft) && look.MenuLeft)
                (look.MenuLeft, changed) = (false, true);
            var window = plugin.ScenarioWindow;
            ImGui.Checkbox("Show made-up progress", ref window.ShowTest);
            Tip("To see what the window looks like in the middle of the story. Not saved.");
            if (window.ShowTest)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(200f * scale);
                ImGui.SliderInt("##msqTest", ref window.TestPercent, 0, 100, "about %d%%");
            }
        }
        else
        {
            changed |= DrawPlace(look.Place, ref plugin.ScenarioSkin.Unlocked);
        }
        ImGui.Spacing();
        changed |= SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 4), 0, 4, scale);
        changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Title background", () => look.TitleColor, v => look.TitleColor = v);
        ImGui.SameLine();
        changed |= Color("Mouse over", () => look.HoverColor, v => look.HoverColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        changed |= Color(look.InMenu ? "Arrows" : "Meteor", () => look.SignColor, v => look.SignColor = v);
        ImGui.SameLine();
        changed |= Color(look.InMenu ? "Quest's sign" : "Other quests' sign", () => look.MarkColor, v => look.MarkColor = v);
        if (look.InMenu)
        {
            ImGui.SameLine();
            changed |= Color("Progress", () => look.BarColor, v => look.BarColor = v);
        }
        ImGui.SameLine();
        changed |= Color("Text", () => look.TextColor, v => look.TextColor = v);
        changed |= DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
        changed |= SliderInt("Text size", () => look.TextSize, v => look.TextSize = Math.Clamp(v, 8, 20), 8, 18, scale);
        return changed;
    }

    // ClickMenuSkin.cs
    private bool DrawPopups(PopupLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled("The small messages with a countdown, such as achievements and portraits. Each kind keeps the game's own color.");
        var changed = SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 4), 0, 4, scale);
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        changed |= DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
        changed |= SliderInt("Text size", () => look.TextSize, v => look.TextSize = Math.Clamp(v, 8, 20), 8, 18, scale);
        changed |= SliderInt("Number size", () => look.NumberSize, v => look.NumberSize = Math.Clamp(v, 8, 32), 10, 30, scale);
        return changed;
    }

    private bool DrawClickMenus(ClickMenuLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled("The menus of a right click, of the main menu and of the chat's channels. Lines with colors or symbols keep the game's font.");
        var changed = SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 4), 0, 4, scale);
        changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Title background", () => look.TitleColor, v => look.TitleColor = v);
        ImGui.SameLine();
        changed |= Color("Mouse over", () => look.HoverColor, v => look.HoverColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        ImGui.SameLine();
        changed |= Color("Channel in use", () => look.CheckColor, v => look.CheckColor = v);
        changed |= DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
        changed |= SliderInt("Text size", () => look.TextSize, v => look.TextSize = Math.Clamp(v, 8, 20), 8, 18, scale);
        return changed;
    }
}
