using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Unit Frames: one sub-tab per frame (UnitFrames.cs).
public partial class MainWindow
{
    private static readonly string[] UnitTextContentNames = ["Name", "HP % and amount (short)", "HP %", "HP amount", "HP amount (short)", "MP amount", "MP %", "Level"];
    private static readonly string[] UnitTextPlaceNames = ["Top left", "Top", "Top right", "Left", "Center", "Right", "Bottom left", "Bottom", "Bottom right"];

    private static readonly string[] UnitIconPlaceNames =
    [
        "Top left", "Top", "Top right", "Left", "Center", "Right", "Bottom left", "Bottom", "Bottom right",
        "Outside, left", "Outside, right", "Above, left", "Above", "Above, right", "Below, left", "Below", "Below, right",
    ];

    private static readonly (UnitKind Kind, string Tab, string HideGame)[] UnitTabs =
    [
        (UnitKind.Player, "Player", "Hide the game's HP and MP bars"),
        (UnitKind.Target, "Target", "Hide the game's target bar (its buffs and debuffs stay)"),
        (UnitKind.TargetOfTarget, "Target's Target", "Hide the game's target's target bar"),
        (UnitKind.Focus, "Focus", "Hide the game's focus bar (its buffs and debuffs stay)"),
        (UnitKind.Party, "Party", "Hide the game's party list (with everything on it: names, buffs, castbars)"),
        (UnitKind.Alliance, "Alliance", "Hide the game's alliance lists"),
        (UnitKind.Enemies, "Enemy List", "Hide the game's enemy list"),
    ];

    private void DrawUnitFrames()
    {
        var config = plugin.Configuration;
        if (plugin.OverlayWindows.Failed)
            ImGui.TextColored(Orange, Lang.Of("Unit frames could not start, see /xllog."));

        Checkbox("Unlock positions", () => plugin.UnitFrames.Unlocked, v => plugin.UnitFrames.Unlocked = v);
        Tip("Shows all frames and castbars, so you can drag them with the mouse. Empty ones show you or test players. They lock again when you close this window.");
        ImGui.Separator();

        if (!ImGui.BeginTabBar("UnitFrameTabs"))
            return;
        foreach (var (kind, tab, hideGame) in UnitTabs)
        {
            if (!Theme.Tab(tab))
                continue;
            if (DrawUnitFrame(kind, config.UnitFrameOf(kind), hideGame))
                config.Save();
            ImGui.EndTabItem();
        }
        ImGui.EndTabBar();
    }

    private bool DrawUnitFrame(UnitKind kind, UnitFrame frame, string hideGame)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = SwitchLine("Enable", () => frame.Enabled, v => frame.Enabled = v);
        using var off = ImRaii.Disabled(!frame.Enabled);
        changed |= Checkbox(hideGame, () => frame.HideGameFrame, v => frame.HideGameFrame = v);
        changed |= Checkbox("Clickable", () => frame.Clickable, v => frame.Clickable = v);
        Tip("Left click: target. Right click: the game's menu. Off: clicks go through the frame.");
        var group = frame as GroupFrame;
        if (group != null)
        {
            // Not a setting: off again after a reload.
            var tests = plugin.UnitFrames.TestGroups;
            Checkbox(kind == UnitKind.Enemies ? "Show test enemies" : "Show test members", () => tests.Contains(kind), v => { if (v) tests.Add(kind); else tests.Remove(kind); });
            ImGui.Spacing();
            changed |= ElementFold("Layout", null, null, () => DrawGroupLayout(kind, group, scale));
        }
        else
            ImGui.Spacing();

        changed |= ElementFold("Frame", null, null, () =>
        {
            var two = kind == UnitKind.Alliance;
            var c = SliderInt(two ? "X, first alliance" : "X", () => frame.X, v => frame.X = v, -2000, 2000, scale);
            c |= SliderInt(two ? "Y, first alliance" : "Y", () => frame.Y, v => frame.Y = v, -1200, 1200, scale);
            if (two && group != null)
            {
                group.PlaceSecond();
                c |= SliderInt("X, second alliance", () => group.SecondX ?? 0, v => group.SecondX = v, -2000, 2000, scale);
                c |= SliderInt("Y, second alliance", () => group.SecondY ?? 0, v => group.SecondY = v, -1200, 1200, scale);
            }
            c |= SliderInt("Width", () => frame.Width, v => frame.Width = Math.Clamp(v, 10, 1000), 10, 1000, scale);
            c |= SliderInt("Height", () => frame.Height, v => frame.Height = Math.Clamp(v, 8, 400), 10, 200, scale);
            c |= SliderInt("Border", () => frame.Border, v => frame.Border = Math.Clamp(v, 0, 20), 0, 5, scale);
            c |= SliderInt("Shading (%)", () => frame.ShadePercent, v => frame.ShadePercent = Math.Clamp(v, 0, 100), 0, 100, scale);
            c |= Color("Border color", () => frame.BorderColor, v => frame.BorderColor = v);
            ImGui.SameLine();
            return c | Color("Empty part of the bars", () => frame.BackColor, v => frame.BackColor = v);
        });
        changed |= ElementFold("HP bar", null, null, () =>
        {
            if (kind == UnitKind.Enemies)
                return Color("Enemies", () => frame.HostileColor, v => frame.HostileColor = v);
            var c = DrawJobColor(kind == UnitKind.Player ? "(replaces the color below)" : "(players only)", () => frame.UseJobColor, v => frame.UseJobColor = v, () => frame.JobColorMode, v => frame.JobColorMode = v);
            c |= Color(kind == UnitKind.Player ? "HP color" : group != null ? "Others" : "Friendly", () => frame.HealthColor, v => frame.HealthColor = v);
            if (kind != UnitKind.Player && group == null)
            {
                ImGui.SameLine();
                c |= Color("Enemies", () => frame.HostileColor, v => frame.HostileColor = v);
            }
            return c;
        });
        if (group != null && kind == UnitKind.Party)
            changed |= ElementFold("Shields", () => group.ShowShield, v => group.ShowShield = v, () =>
            {
                ImGui.TextDisabled(Lang.Of("\"Show test members\" above shows test shields too."));
                var c = SliderInt("Height", () => group.ShieldHeight, v => group.ShieldHeight = Math.Clamp(v, 1, 400), 1, 100, scale);
                Tip("Counted from the top of the HP bar. As high as the bar or higher: it covers all of it.");
                return c | Color("Shield color", () => group.ShieldColor, v => group.ShieldColor = v);
            });
        if (kind != UnitKind.Enemies)
            changed |= ElementFold("MP bar (also GP and CP)", () => frame.ShowMana, v => frame.ShowMana = v, () =>
        {
            var c = SliderInt("Height", () => frame.ManaHeight, v => frame.ManaHeight = Math.Clamp(v, 1, 200), 1, 50, scale);
            if (group != null)
                c |= Checkbox("Only for healers", () => group.HealerManaOnly, v => group.HealerManaOnly = v);
            return c | Color("MP color", () => frame.ManaColor, v => frame.ManaColor = v);
        });
        if (group != null && kind != UnitKind.Enemies)
        {
            changed |= ElementFold("Job icon", () => group.JobIcon.Show, v => group.JobIcon.Show = v, () => DrawUnitIcon(group.JobIcon, scale));
            if (kind == UnitKind.Alliance)
                changed |= ElementFold("Alliance letter (A, B, C)", () => group.LetterIcon.Show, v => group.LetterIcon.Show = v, () => DrawUnitIcon(group.LetterIcon, scale));
        }
        if (group != null && kind == UnitKind.Enemies)
            changed |= ElementFold("Enmity icon", () => group.EnmityIcon.Show, v => group.EnmityIcon.Show = v, () =>
            {
                var c = DrawUnitIcon(group.EnmityIcon, scale);
                c |= SliderInt("Round corners (%)", () => group.EnmityRounding, v => group.EnmityRounding = Math.Clamp(v, 0, 100), 0, 100, scale);
                c |= SliderInt("Black border", () => group.EnmityBorder, v => group.EnmityBorder = Math.Clamp(v, 0, 20), 0, 10, scale);
                for (var i = 0; i < EnmityNames.Length; i++)
                {
                    var level = i;
                    if (i > 0)
                        ImGui.SameLine();
                    c |= Color(EnmityNames[i], () => group.EnmityColors[level], v => group.EnmityColors[level] = v);
                }
                ImGui.TextDisabled(Lang.Of("Low: hardly any enmity. You: it is attacking you."));
                return c;
            });
        if (group != null && kind == UnitKind.Enemies)
            changed |= ElementFold("Debuffs", () => group.Debuffs.Show, v => group.Debuffs.Show = v, () =>
            {
                ImGui.TextDisabled(Lang.Of("\"Show test enemies\" above shows test debuffs too."));
                return DrawDebuffOptions(group.Debuffs, false);
            });
        if (group != null && kind == UnitKind.Enemies)
        {
            changed |= ElementFold("Corner Brackets on your target", () => group.TargetedCorners.Show, v => group.TargetedCorners.Show = v, () =>
            {
                ImGui.TextDisabled(Lang.Of("\"Show test enemies\" above shows them on the first one."));
                return DrawCorners(group.TargetedCorners);
            });
            changed |= ElementFold("Corner Brackets under the mouse", () => group.HoveredCorners.Show, v => group.HoveredCorners.Show = v, () =>
            {
                ImGui.TextDisabled(Lang.Of("They also show while the mouse is on the enemy itself or its nameplate. \"Show test enemies\" above shows them on the second one."));
                return DrawCorners(group.HoveredCorners);
            });
        }
        if (group == null || kind == UnitKind.Enemies)
            changed |= ElementFold("Castbar", () => frame.ActiveCastbar.Show, v => frame.ActiveCastbar.Show = v, () =>
        {
            // The game has none for the target's target, and those in its enemy list go with the list.
            var c = kind is not (UnitKind.TargetOfTarget or UnitKind.Enemies) && Checkbox("Hide the game's castbar", () => frame.HideGameCastbar, v => frame.HideGameCastbar = v);
            if (kind == UnitKind.Player)
            {
                c |= Checkbox("Attach to the unit frame", () => frame.CastbarAttached, v => frame.CastbarAttached = v);
                Tip("On: it moves along with the frame. Off: you place it on the screen yourself. Both keep their own settings for everything below.");
            }
            // Not a setting: off again after a reload.
            var tests = plugin.UnitFrames.TestCasts;
            return c | DrawCastbar(frame.ActiveCastbar, () => tests.Contains(kind), v => { if (v) tests.Add(kind); else tests.Remove(kind); }, "(while the frame shows: a normal cast, then an interruptible one)", 2000, 1200, 1000);
        });

        ImGui.Spacing();
        ImGui.TextDisabled(Lang.Of("Texts on the HP bar:"));
        UnitText? remove = null;
        for (var i = 0; i < frame.Texts.Length; i++)
        {
            var text = frame.Texts[i];
            using var id = ImRaii.PushId(i);
            changed |= ElementFold(Lang.With($"Text {i + 1}"), () => text.Look.Show, v => text.Look.Show = v, () =>
            {
                var c = Dropdown("Shows", UnitTextContentNames, () => text.Content, v => text.Content = v, scale);
                c |= Dropdown("Position", UnitTextPlaceNames, () => text.Place, v => text.Place = v, scale);
                c |= SliderInt("X", () => text.X, v => text.X = v, -200, 200, scale);
                c |= SliderInt("Y", () => text.Y, v => text.Y = v, -100, 100, scale);
                c |= DrawTextLook(text.Look);
                if (text.Content == UnitTextContent.Name)
                    c |= DrawShorten(() => text.Look.ShortenNames, v => text.Look.ShortenNames = v, () => text.Look.ShortenOver, v => text.Look.ShortenOver = v);
                if (RemoveButton("Remove text"))
                    remove = text;
                return c;
            });
        }
        if (remove != null)
        {
            frame.Texts = frame.Texts.Where(t => t != remove).ToArray();
            changed = true;
        }
        ImGui.Spacing();
        if (AddButton("Add text"))
        {
            frame.Texts = [.. frame.Texts, new UnitText { Content = UnitTextContent.Level, Place = UnitTextPlace.TopRight }];
            changed = true;
        }
        return changed;
    }

    private static bool DrawGroupLayout(UnitKind kind, GroupFrame group, float scale)
    {
        var changed = Choice("Grow downward", GroupDirection.Down, () => group.Direction, v => group.Direction = v);
        ImGui.SameLine();
        changed |= Choice("Grow upward", GroupDirection.Up, () => group.Direction, v => group.Direction = v);
        ImGui.SameLine();
        changed |= Choice("Grow to the right", GroupDirection.Right, () => group.Direction, v => group.Direction = v);
        ImGui.SameLine();
        changed |= Choice("Grow to the left", GroupDirection.Left, () => group.Direction, v => group.Direction = v);
        Tip("Where the next one is added. The first one stays where it is.");
        changed |= SliderInt(kind == UnitKind.Enemies ? "Space between enemies" : "Space between members", () => group.Gap, v => group.Gap = Math.Clamp(v, -1, 200), -1, 50, scale);
        changed |= SliderInt("Space between rows", () => group.LineGap, v => group.LineGap = Math.Clamp(v, -1, 1000), -1, 200, scale);
        changed |= SliderInt(kind == UnitKind.Enemies ? "Enemies per row" : "Members per row", () => group.PerLine, v => group.PerLine = Math.Clamp(v, 1, 8), 1, 8, scale);
        if (kind != UnitKind.Party)
            return changed;
        changed |= Checkbox("Show yourself", () => group.ShowMe, v => group.ShowMe = v);
        changed |= Checkbox("Show while alone", () => group.ShowAlone, v => group.ShowAlone = v);
        changed |= Checkbox("Show your chocobo", () => group.ShowChocobo, v => group.ShowChocobo = v);
        return changed;
    }

    private static readonly string[] EnmityNames = ["Low", "Medium", "High", "You"];

    private static bool DrawUnitIcon(UnitIcon icon, float scale)
    {
        var changed = Dropdown("Position", UnitIconPlaceNames, () => icon.Place, v => icon.Place = v, scale);
        changed |= SliderInt("Size", () => icon.Size, v => icon.Size = Math.Clamp(v, 4, 200), 8, 100, scale);
        changed |= SliderInt("X", () => icon.X, v => icon.X = v, -200, 200, scale);
        changed |= SliderInt("Y", () => icon.Y, v => icon.Y = v, -200, 200, scale);
        return changed;
    }
}
