using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Reskin > Misc.: the simple reskins, each in a fold with its own switch.
public partial class MainWindow
{
    // TeleportShortcuts.cs
    private static bool DrawTeleport(WindowLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled(Lang.Of("You only see shortcuts for what you have, such as your own houses and the tickets in your bags."));
        ImGui.TextUnformatted(Lang.Of("Number of tickets on the button"));
        var changed = SliderInt("Text size", () => look.TicketTextSize, v => look.TicketTextSize = Math.Clamp(v, 6, 24), 6, 24, scale);
        changed |= Dropdown("Position", DebuffTextAnchorNames, () => look.TicketTextAnchor, v => look.TicketTextAnchor = v, scale);
        changed |= SliderInt("Move left or right", () => look.TicketTextX, v => look.TicketTextX = Math.Clamp(v, -30, 30), -30, 30, scale);
        return changed | SliderInt("Move up or down", () => look.TicketTextY, v => look.TicketTextY = Math.Clamp(v, -30, 30), -30, 30, scale);
    }

    // ToDoSkin.cs
    private bool DrawDutyList(DutyListLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled(Lang.Of("Colors that are not listed here stay the game's."));
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(Lang.Of("Write the text:"));
        ImGui.SameLine();
        var toRight = look.ToRight;
        if (ImGui.RadioButton(Lang.Label("From the right edge"), !look.ToRight))
            toRight = false;
        Tip("The icons are on the right.");
        ImGui.SameLine();
        if (ImGui.RadioButton(Lang.Label("From the left edge"), look.ToRight))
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
        Tip("Only the text: 100 is the game's size. Scale above changes everything together.");
        changed |= Color("Outline", () => look.OutlineColor, v => look.OutlineColor = v);
        changed |= Color("Quest names and headings", () => look.QuestColor, v => look.QuestColor = v);

        ImGui.Spacing();
        ImGui.TextUnformatted(Lang.Of("Level Sync button and progress bars"));
        changed |= SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 4), 0, 4, scale);
        changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        changed |= Color("Under the mouse", () => look.HoverColor, v => look.HoverColor = v);
        ImGui.SameLine();
        changed |= Color("Button while synced", () => look.SyncedColor, v => look.SyncedColor = v);
        changed |= SliderInt("Bar height", () => look.BarHeight, v => look.BarHeight = Math.Clamp(v, 4, 30), 4, 22, scale);
        changed |= SliderInt("Space before short bars", () => look.BarGap, v => look.BarGap = Math.Clamp(v, 0, 40), 0, 30, scale);
        Tip("Between a text and the bar behind it, such as \"1/1\" in duties.");
        changed |= Checkbox("Bars in the game's colors", () => look.GameBarColor, v => look.GameBarColor = v);
        Tip("The game gives some bars a color with a meaning. All others use the color next to this.");
        ImGui.SameLine();
        changed |= Color("Bar", () => look.BarColor, v => look.BarColor = v);
        changed |= Checkbox("Percentage on the bar", () => look.BarPercent, v => look.BarPercent = v);
        changed |= Checkbox("Number instead of the percentage, if known", () => look.BarNumber, v => look.BarNumber = v);
        Tip("Only for FATEs where you hand in items: how many you handed in. For all others the game only knows the percentage.");
        changed |= SliderInt("Text size on the bar", () => look.BarTextSize, v => look.BarTextSize = Math.Clamp(v, 6, 24), 6, 18, scale);
        return changed;
    }

    // XpBar.cs
    private bool DrawXpBar(XpBarLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var bar = plugin.XpBar;
        ImGui.TextDisabled(Lang.Of("Replaces the game's bar. You move it here and not in the HUD Layout."));
        // Not settings: off again after a reload.
        Theme.Check("Show test XP", ref bar.Test);
        Tip("So you can set it up at the highest level too.");
        ImGui.SameLine();
        Theme.Check("Unlock position", ref bar.Unlocked);
        Tip("Shows test XP, so you can drag the bar with the mouse. It locks again when you close this window.");
        ImGui.SameLine();
        var changed = false;
        if (ImGui.Button(Lang.Label("Copy the position from the HUD Layout")))
        {
            look.PlaceFilled = false;
            changed = true;
        }
        Tip("Puts it where the game's bar is, with the same width.");
        changed |= Checkbox("Hide at max level", () => look.HideAtMaxLevel, v => look.HideAtMaxLevel = v);
        ImGui.Spacing();
        changed |= Dropdown("Anchor", UnitTextPlaceNames, () => look.Anchor, look.SetAnchor, scale);
        Tip("This corner or side stays in place when the size changes. Choosing another one does not move the bar.");
        changed |= PixelSlider("X", () => look.X, v => look.X = v, -2000, 2000, scale);
        changed |= PixelSlider("Y", () => look.Y, v => look.Y = v, -1200, 1200, scale);
        Tip("Where the anchor above is, counted in pixels from the middle of the screen.");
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
        Tip("The one of Job Icons > Unit Frames.");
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
        Tip("In the middle of the bar, while an EXP chain runs.");
        changed |= Checkbox("Symbols", () => look.ShowSigns, v => look.ShowSigns = v);
        Tip("A moon where you gain rested XP, and swords, right of the bar whenever the game shows them.");
        ImGui.SameLine();
        changed |= Color("Symbol color", () => look.SignColor, v => look.SignColor = v);
        changed |= SliderInt("Move the text up or down", () => look.TextY, v => look.TextY = v, -60, 60, scale);
        Tip("To put the text above or below a thin bar.");
        return changed | DrawTextLook(look.Text);
    }

    // Instead of Edit HUD's place. unlocked: not a setting. source: who else could move it.
    private bool DrawPlace(SkinPlace place, ref bool unlocked, string corner = "The top left corner", bool withScale = true, string source = "the HUD Layout")
    {
        var scale = ImGuiHelpers.GlobalScale;
        Theme.Check("Unlock position", ref unlocked);
        Tip("Drag it with the mouse. It locks again when you close this window.");
        ImGui.SameLine();
        var changed = false;
        if (ImGui.Button(Lang.With($"Copy the position from {source}")))
        {
            place.Filled = false;
            changed = true;
        }
        Tip(withScale ? Lang.With($"While this feature is on, you move it here and not in {source}. This button puts it where it is in the game, with the same size.") : Lang.With($"While this feature is on, you move it here and not in {source}. This button puts it where it is in the game."));
        changed |= SliderInt("X", () => place.X, v => place.X = v, -2000, 2000, scale);
        changed |= SliderInt("Y", () => place.Y, v => place.Y = v, -1200, 1200, scale);
        Tip(Lang.With($"{corner}, counted in pixels from the middle of the screen."));
        if (withScale)
            changed |= SliderInt("Scale (%)", () => place.Scale, v => place.Scale = Math.Clamp(v, 30, 400), 50, 300, scale);
        return changed;
    }

    // MenuSkin.cs
    private bool DrawMainMenu(MenuLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextDisabled(Lang.Of("For the buttons Character, Duty, Logs, Travel, Party, Social and System."));
        var changed = DrawPlace(look.Place, ref plugin.MenuSkin.Unlocked, "The menu's anchor");
        changed |= Dropdown("Anchor", UnitTextPlaceNames, () => look.Anchor, v => look.SetAnchor(v, plugin.MenuSkin.Boxes().Size), scale);
        Tip("This corner or side stays in place when the menu gets larger or smaller. Choosing another one does not move the menu.");
        ImGui.Spacing();
        changed |= SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 6), 0, 4, scale);
        changed |= SliderInt("Space between (pixels)", () => look.Gap, v => look.Gap = Math.Clamp(v, 0, 12), 0, 12, scale);
        changed |= SliderInt("Symbol size (%)", () => look.SignPercent, v => look.SignPercent = Math.Clamp(v, 30, 100), 30, 100, scale);
        changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Under the mouse", () => look.HoverColor, v => look.HoverColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        changed |= Color("Symbol", () => look.SignColor, v => look.SignColor = v);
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
        ImGui.TextUnformatted(Lang.Of("Show as:"));
        ImGui.SameLine();
        if (ImGui.RadioButton(Lang.Label("The game's guide"), !look.InMenu) && look.InMenu)
            (look.InMenu, changed) = (false, true);
        Tip("The Main Scenario Guide on your screen, with the quests below it.");
        ImGui.SameLine();
        if (ImGui.RadioButton(Lang.Label("A button on the Main Menu"), look.InMenu) && !look.InMenu)
            (look.InMenu, changed) = (true, true);
        Tip("Hides the guide. A new button on the Main Menu opens a window with your progress in each expansion.");
        if (look.InMenu)
        {
            if (!plugin.Configuration.ReskinMainMenu.Enabled)
                ImGui.TextColored(new Vector4(1f, 0.6f, 0.3f, 1f), Lang.Of("Switch on the feature Main Menu too: the button is part of it."));
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Lang.Of("Where on the menu:"));
            ImGui.SameLine();
            if (ImGui.RadioButton(Lang.Label("Left"), look.MenuLeft) && !look.MenuLeft)
                (look.MenuLeft, changed) = (true, true);
            ImGui.SameLine();
            if (ImGui.RadioButton(Lang.Label("Right"), !look.MenuLeft) && look.MenuLeft)
                (look.MenuLeft, changed) = (false, true);
            var window = plugin.ScenarioWindow;
            Theme.Check("Show test progress", ref window.ShowTest);
            Tip("Shows what the window looks like in the middle of the story.");
            if (window.ShowTest)
            {
                ImGui.SameLine();
                ImGui.SetNextItemWidth(200f * scale);
                ImGui.SliderInt("##msqTest", ref window.TestPercent, 0, 100, Lang.Of("about %d%%"));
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
        changed |= Color("Under the mouse", () => look.HoverColor, v => look.HoverColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        changed |= Color(look.InMenu ? "Arrows" : "Meteor", () => look.SignColor, v => look.SignColor = v);
        ImGui.SameLine();
        changed |= Color(look.InMenu ? "Quest symbol" : "Symbol of other quests", () => look.MarkColor, v => look.MarkColor = v);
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
        ImGui.TextDisabled(Lang.Of("Also for achievements and portraits. Each kind keeps the game's own color."));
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
        ImGui.TextDisabled(Lang.Of("Also the menus of the Main Menu and of the chat channels. Lines with colors or symbols keep the game's font."));
        var changed = SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 4), 0, 4, scale);
        changed |= Color("Background", () => look.BackColor, v => look.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Title background", () => look.TitleColor, v => look.TitleColor = v);
        ImGui.SameLine();
        changed |= Color("Under the mouse", () => look.HoverColor, v => look.HoverColor = v);
        ImGui.SameLine();
        changed |= Color("Border color", () => look.LineColor, v => look.LineColor = v);
        ImGui.SameLine();
        changed |= Color("Channel in use", () => look.CheckColor, v => look.CheckColor = v);
        changed |= DrawFont(() => look.Font, v => look.Font = v, () => look.Bold, v => look.Bold = v);
        changed |= SliderInt("Text size", () => look.TextSize, v => look.TextSize = Math.Clamp(v, 8, 20), 8, 18, scale);
        return changed;
    }
}
