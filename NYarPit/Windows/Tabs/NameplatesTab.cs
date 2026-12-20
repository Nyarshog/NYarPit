using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Nameplates tab: our own nameplates inside the game's (NameplateBars).
// Layout: "Replace the game's nameplates" (the whole module), then one sub-tab per kind of character,
// each with its own on/off switch and its own full set of settings (NameplateStyle).
// Inside: choose Nameplate (Healthbar, Left text, Right text, Icon) or Text only (Name with FC tag, Title, Icon).
public partial class MainWindow
{
    private const ImGuiColorEditFlags NpColorFlags = ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar;

    private void DrawNameplates()
    {
        var config = plugin.Configuration;
        var changed = false;

        ImGui.TextDisabled(Lang.Of("While this is on, the game's \"Display Name\" settings are set to Always. Your own choices come back when you switch it off."));
        ImGui.Separator();

        using (ImRaii.Disabled(!config.NameplateSimple))
        {
            if (ImGui.BeginTabBar("NameplateTypes"))
            {
                changed |= DrawNameplateType(NameplateType.HostileNpc, "All enemies, also those that leave you alone until you attack.");
                changed |= DrawNameplateType(NameplateType.FriendlyNpc, "Quest NPCs, vendors, retainers... Text only: they have no HP or level.");
                changed |= DrawNameplateType(NameplateType.HostilePlayer, "Players you can fight (PvP).");
                changed |= DrawNameplateType(NameplateType.FriendlyPlayer, "You, your party and every other player.");
                changed |= DrawNameplateType(NameplateType.Companion, "Pets, chocobos, and NPCs fighting on your side.");
                changed |= DrawNameplateType(NameplateType.Minion, "Minions, yours and other players'. Text only.");
                changed |= DrawNameplateType(NameplateType.Object, "Treasure coffers, gathering points, furniture, and things you can click on. Text only.");
                if (Theme.Tab("Target & Mouse"))
                {
                    changed |= DrawTargetedHovered();
                    ImGui.EndTabItem();
                }
                ImGui.EndTabBar();
            }
        }

        if (changed)
            config.Save();
    }

    // Corners around the nameplate of the target and of the character under the mouse, the same for every kind.
    private bool DrawTargetedHovered()
    {
        var config = plugin.Configuration;
        ImGui.Spacing();
        ImGui.TextDisabled(Lang.Of("Brackets around the corners of a nameplate, so you see at once which one is your target. Only on nameplates that are switched on here."));
        ImGui.TextDisabled(Lang.Of("While your target has Corner Brackets, the game's arrow above it is hidden."));
        var changed = ElementFold("Corner Brackets on your target", () => config.NameplateTargeted.Show, v => config.NameplateTargeted.Show = v, () => DrawCorners(config.NameplateTargeted));
        changed |= ElementFold("Corner Brackets under the mouse", () => config.NameplateHovered.Show, v => config.NameplateHovered.Show = v, () => DrawCorners(config.NameplateHovered));
        return changed;
    }

    private static bool DrawCorners(NameplateCorners corners)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = Color("Color", () => corners.Color, v => corners.Color = v);
        changed |= SliderInt("Size", () => corners.Size, v => corners.Size = Math.Clamp(v, 4, 64), 6, 32, scale);
        changed |= SliderInt("Thickness", () => corners.Thickness, v => corners.Thickness = Math.Clamp(v, 1, 20), 1, 8, scale);
        changed |= SliderInt("Distance", () => corners.Distance, v => corners.Distance = Math.Clamp(v, -50, 50), -10, 20, scale);
        return changed;
    }

    private bool DrawNameplateType(NameplateType type, string description)
    {
        var label = NameplateTypes.Label(type);
        if (!Theme.Tab(label))
            return false;

        // The ID keeps each sub-tab's sliders and folds separate.
        ImGui.PushID($"np{type}");
        var style = plugin.Configuration.NameplateStyleOf(type);
        var changed = SwitchLine(Lang.With($"Enable nameplates: {Lang.Of(label)}"), () => style.Enabled, v => style.Enabled = v);
        ImGui.SameLine();
        ImGui.TextDisabled(Lang.Of("(off: these keep the game's nameplate)"));
        ImGui.TextDisabled(Lang.Of(description));
        ImGui.Separator();

        using (ImRaii.Disabled(!style.Enabled))
        {
            // Friendly NPCs, minions and objects have no HP or level: only the text choice.
            changed |= NameplateTypes.IsTextOnly(type)
                ? DrawTextOnlyMode(style.TextOnly, false, type == NameplateType.FriendlyNpc)
                : DrawNameplateStyle(type, style, type is NameplateType.HostilePlayer or NameplateType.FriendlyPlayer);
        }

        ImGui.PopID();
        ImGui.EndTabItem();
        return changed;
    }

    // Two choices, each a fold with its choice button before the label: Nameplate (HP bar) or Text only.
    // Picking one opens its fold and closes the other; the one not picked is greyed out.
    private bool DrawNameplateStyle(NameplateType type, NameplateStyle style, bool isPlayer)
    {
        var changed = false;
        NameplateMode? picked = null;

        ImGui.Spacing();
        if (type == NameplateType.HostileNpc)
        {
            changed |= Checkbox("Color by whether it attacks first", () => style.UseAggroColor, v => style.UseAggroColor = v);
            ImGui.SameLine();
            ImGui.TextDisabled(Lang.Of("(instead of the color below)"));
            using (ImRaii.Disabled(!style.UseAggroColor))
            using (ImRaii.PushIndent())
            {
                changed |= Color("Attacks first", () => style.AggroColor, v => style.AggroColor = v);
                ImGui.SameLine();
                changed |= Color("Does not attack first", () => style.PassiveColor, v => style.PassiveColor = v);
                ImGui.TextDisabled(Lang.Of("The game marks these with an icon. Enemies without that icon keep the usual color."));
            }
            ImGui.Spacing();
        }
        changed |= ModeFold("Nameplate", NameplateMode.Nameplate, style, ref picked, () => DrawBarMode(style, isPlayer));
        changed |= ModeFold("Text only", NameplateMode.TextOnly, style, ref picked, () => DrawTextOnlyMode(style.TextOnly, isPlayer, false));

        ImGui.Separator();
        changed |= ElementFold("Castbar", () => style.Castbar.Show, v => style.Castbar.Show = v, () =>
        {
            // Not a setting: off again after a reload.
            var tests = plugin.NameplateBars.TestCasts;
            return DrawCastbar(style.Castbar, () => tests.Contains(type), v => { if (v) tests.Add(type); else tests.Remove(type); }, "(on every nameplate of this tab: a normal cast, then an interruptible one)", 200, 100, 400);
        });
        changed |= ElementFold("Debuffs", () => style.Debuffs.Show, v => style.Debuffs.Show = v, () => DrawDebuffs(type, style.Debuffs));

        if (picked is { } mode)
        {
            style.Mode = mode;
            changed = true;
        }

        ImGui.Spacing();
        ImGui.TextDisabled(Lang.Of("Tip: Ctrl + click a slider to type an exact number."));
        return changed;
    }

    private bool DrawCastbar(NameplateCastbar bar, Func<bool> getTest, Action<bool> setTest, string testNote, int farX, int farY, int farWidth)
    {
        var scale = ImGuiHelpers.GlobalScale;

        Checkbox("Show test castbar", getTest, setTest);
        ImGui.SameLine();
        ImGui.TextDisabled(Lang.Of(testNote));

        var changed = SliderInt("X", () => bar.X, v => bar.X = v, -farX, farX, scale);
        changed |= SliderInt("Y", () => bar.Y, v => bar.Y = v, -farY, farY, scale);
        changed |= SliderInt("Width", () => bar.Width, v => bar.Width = Math.Clamp(v, 4, 1000), 4, farWidth, scale);
        changed |= SliderInt("Height", () => bar.Height, v => bar.Height = Math.Clamp(v, 2, 200), 2, 100, scale);
        changed |= SliderInt("Border width", () => bar.Padding, v => bar.Padding = v, 0, 20, scale);
        changed |= Color("Background", () => bar.BackColor, v => bar.BackColor = v);
        ImGui.SameLine();
        changed |= Color("Fill", () => bar.FillColor, v => bar.FillColor = v);

        changed |= ElementFold("Interruptible casts", null, null, () =>
        {
            var c = Checkbox("Own colors", () => bar.UseInterruptColors, v => bar.UseInterruptColors = v);
            using (ImRaii.Disabled(!bar.UseInterruptColors))
            using (ImRaii.PushIndent())
            {
                c |= Color("Background", () => bar.InterruptBackColor, v => bar.InterruptBackColor = v);
                ImGui.SameLine();
                c |= Color("Fill", () => bar.InterruptFillColor, v => bar.InterruptFillColor = v);
            }
            c |= Checkbox("Glow", () => bar.Glow, v => bar.Glow = v);
            using (ImRaii.Disabled(!bar.Glow))
            using (ImRaii.PushIndent())
            {
                c |= Color("Glow color", () => bar.GlowColor, v => bar.GlowColor = v);
                c |= SliderInt("Glow size", () => bar.GlowSize, v => bar.GlowSize = Math.Clamp(v, 1, 64), 1, 32, scale);
                c |= SliderInt("Pulse speed (0 = no pulse)", () => bar.GlowPulse, v => bar.GlowPulse = Math.Clamp(v, 0, 50), 0, 30, scale);
            }
            return c;
        });
        changed |= ElementFold("Cast name (left)", () => bar.NameText.Show, v => bar.NameText.Show = v, () =>
            DrawTextLook(bar.NameText) | DrawShorten(() => bar.NameText.ShortenNames, v => bar.NameText.ShortenNames = v, () => bar.NameText.ShortenOver, v => bar.NameText.ShortenOver = v));
        changed |= ElementFold("Cast time (right)", () => bar.TimeText.Show, v => bar.TimeText.Show = v, () => DrawTextLook(bar.TimeText));
        return changed;
    }

    // Same for Nameplate and Text only.
    private static readonly string[] DebuffAnchorNames = ["Top", "Top left", "Top right", "Bottom", "Bottom left", "Bottom right", "Left", "Right"];
    private static readonly string[] DebuffGrowthNames = ["Centered row", "Right", "Left", "Up", "Down", "Centered column"];
    private static readonly string[] DebuffTextAnchorNames = ["Below the icon", "Above the icon", "Top left", "Top", "Top right", "Left", "Center", "Right", "Bottom left", "Bottom", "Bottom right"];

    // A dropdown for an enum, names in the order of its numbers.
    private static bool Dropdown<T>(string label, string[] names, Func<T> get, Action<T> set, float scale) where T : struct, Enum
    {
        var value = Convert.ToInt32(get());
        ImGui.SetNextItemWidth(220 * scale);
        if (!ImGui.Combo(Lang.Label(label), ref value, Lang.List(names), names.Length))
            return false;
        set((T)Enum.ToObject(typeof(T), value));
        return true;
    }

    private bool DrawDebuffs(NameplateType type, NameplateDebuffs debuffs)
    {
        // Not a setting: off again after a reload.
        var tests = plugin.NameplateBars.TestDebuffs;
        Checkbox("Show test debuffs", () => tests.Contains(type), v => { if (v) tests.Add(type); else tests.Remove(type); });
        ImGui.SameLine();
        ImGui.TextDisabled(Lang.Of("(on every nameplate of this tab, as many as \"Maximum shown\")"));

        return DrawDebuffOptions(debuffs, type is not (NameplateType.HostileNpc or NameplateType.HostilePlayer));
    }

    // Also used by the enemy list (Unit Frames).
    private bool DrawDebuffOptions(NameplateDebuffs debuffs, bool canMark)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = Checkbox("Only mine", () => debuffs.OnlyMine, v => debuffs.OnlyMine = v);
        ImGui.SameLine();
        ImGui.TextDisabled(Lang.Of("(off: from everyone)"));
        changed |= SliderInt("Maximum shown", () => debuffs.Max, v => debuffs.Max = Math.Clamp(v, 1, 20), 1, 20, scale);
        changed |= DrawAuraLook(debuffs, canMark, 64, () =>
        {
            var c = Dropdown("Anchor", DebuffAnchorNames, () => debuffs.Anchor, v => debuffs.Anchor = v, scale);
            c |= Dropdown("Direction", DebuffGrowthNames, () => debuffs.Growth, v => debuffs.Growth = v, scale);
            c |= SliderInt("Spacing", () => debuffs.Gap, v => debuffs.Gap = v, 0, 20, scale);
            c |= SliderInt("X", () => debuffs.X, v => debuffs.X = v, -200, 200, scale);
            c |= SliderInt("Y", () => debuffs.Y, v => debuffs.Y = v, -100, 100, scale);
            return c;
        });
        return changed;
    }

    // The look of the debuff icons. place: the options for where the icons go.
    private bool DrawAuraLook(NameplateDebuffs debuffs, bool canMark, int mostSize, Func<bool> place)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = SliderInt("Icon size", () => debuffs.Size, v => debuffs.Size = Math.Clamp(v, 4, 128), 12, mostSize, scale);
        changed |= Checkbox("Square icons", () => debuffs.Square, v => debuffs.Square = v);
        ImGui.SameLine();
        ImGui.TextDisabled(Lang.Of("(off: the game's shape)"));
        using (ImRaii.Disabled(!debuffs.Square))
        using (ImRaii.PushIndent())
        {
            changed |= BorderLook(debuffs, scale);
            if (canMark)
            {
                changed |= Checkbox("Special border for debuffs you can remove", () => debuffs.MarkDispellable, v => debuffs.MarkDispellable = v);
                ImGui.SameLine();
                using (ImRaii.Disabled(!debuffs.MarkDispellable))
                    changed |= Color("##dispellable", () => debuffs.DispellableColor, v => debuffs.DispellableColor = v);
            }
            changed |= SwipeLook(debuffs);
        }
        changed |= place();
        changed |= TimeLook(debuffs, scale);
        using (ImRaii.Disabled(!debuffs.Square))
            changed |= StackLook(debuffs, scale);
        return changed;
    }

    // The parts below are also used by the Trackers tab.
    private static bool BorderLook(NameplateDebuffs look, float scale)
        => SliderInt("Border", () => look.Border, v => look.Border = Math.Clamp(v, 0, 20), 0, 6, scale)
           | Color("Border color", () => look.BorderColor, v => look.BorderColor = v);

    private static bool SwipeLook(NameplateDebuffs look)
    {
        var changed = Checkbox("Cooldown Swipe", () => look.Swipe, v => look.Swipe = v);
        Tip("A shade that turns around the icon and shows the time left.");
        using (ImRaii.Disabled(!look.Swipe))
        using (ImRaii.PushIndent())
        {
            changed |= Color("Swipe color", () => look.SwipeColor, v => look.SwipeColor = v);
            changed |= Choice("Clockwise", false, () => look.SwipeCounterClockwise, v => look.SwipeCounterClockwise = v);
            ImGui.SameLine();
            changed |= Choice("Counter-clockwise", true, () => look.SwipeCounterClockwise, v => look.SwipeCounterClockwise = v);
            changed |= Checkbox("Reversed (starts dark and clears up)", () => look.SwipeReversed, v => look.SwipeReversed = v);
        }
        return changed;
    }

    private bool TimeLook(NameplateDebuffs look, float scale)
        => ElementFold("Time left", () => look.ShowTime, v => look.ShowTime = v, () =>
        {
            var c = SliderInt("Text size", () => look.TimeSize, v => look.TimeSize = Math.Clamp(v, 6, 64), 8, 32, scale);
            c |= DrawFont(() => look.TimeFont, v => look.TimeFont = v, () => look.TimeBold, v => look.TimeBold = v);
            c |= Dropdown("Position", DebuffTextAnchorNames, () => look.TimeAnchor, v => look.TimeAnchor = v, scale);
            c |= SliderInt("X", () => look.TimeX, v => look.TimeX = v, -50, 50, scale);
            return c | SliderInt("Y", () => look.TimeY, v => look.TimeY = v, -50, 50, scale);
        });

    private bool StackLook(NameplateDebuffs look, float scale)
        => ElementFold("Stacks", () => look.ShowStacks, v => look.ShowStacks = v, () =>
        {
            var c = SliderInt("Text size", () => look.StackSize, v => look.StackSize = Math.Clamp(v, 6, 64), 8, 32, scale);
            c |= DrawFont(() => look.StackFont, v => look.StackFont = v, () => look.StackBold, v => look.StackBold = v);
            c |= Dropdown("Position", DebuffTextAnchorNames, () => look.StackAnchor, v => look.StackAnchor = v, scale);
            c |= SliderInt("X", () => look.StackX, v => look.StackX = v, -50, 50, scale);
            return c | SliderInt("Y", () => look.StackY, v => look.StackY = v, -50, 50, scale);
        });

    private static bool ModeFold(string label, NameplateMode mode, NameplateStyle style, ref NameplateMode? picked, Func<bool> draw)
    {
        ImGui.PushID(label);
        var isOn = style.Mode == mode;
        if (ImGui.RadioButton("##choose", isOn) && !isOn)
            picked = mode;
        ImGui.SameLine();

        // Follow the choice when it changes (and when the tab is first shown); in between, fold and unfold freely.
        var storage = ImGui.GetStateStorage();
        var seenId = ImGui.GetID("seen");
        var seenNow = isOn ? 1 : 2;
        if (storage.GetInt(seenId, 0) != seenNow)
        {
            storage.SetInt(seenId, seenNow);
            ImGui.SetNextItemOpen(isOn, ImGuiCond.Always);
        }

        var changed = false;
        if (Theme.Fold(label))
            DrawInside(isOn, () => changed = draw());
        ImGui.PopID();
        return changed;
    }

    // A fold for one element. With get/set: a switch at its right end, and off greys out the label and what is inside.
    private static bool ElementFold(string label, Func<bool>? get, Action<bool>? set, Func<bool> draw)
    {
        ImGui.PushID(label);
        var changed = false;
        bool open;
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Dim, get != null && !get()))
            open = Theme.Fold(label, get != null ? ImGuiTreeNodeFlags.AllowItemOverlap : ImGuiTreeNodeFlags.None);
        if (get != null && set != null)
        {
            var (from, to, next) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.GetCursorScreenPos());
            var size = Theme.SwitchSize;
            ImGui.SetCursorScreenPos(new Vector2(to.X - size.X - ImGui.GetStyle().FramePadding.X, from.Y + (to.Y - from.Y - size.Y) / 2f));
            if (Theme.Switch("##show", get()))
            {
                set(!get());
                changed = true;
            }
            ImGui.SetCursorScreenPos(next);
        }
        if (open)
            DrawInside(get == null || get(), () => changed |= draw());
        ImGui.PopID();
        return changed;
    }

    private static void DrawInside(bool on, Action draw)
    {
        var from = ImGui.GetCursorScreenPos();
        using (ImRaii.PushIndent())
        using (ImRaii.Disabled(!on))
            draw();
        Theme.SideLine(from, ImGui.GetCursorScreenPos().Y - ImGui.GetStyle().ItemSpacing.Y);
        ImGui.Spacing();
    }

    // ---------- Nameplate ----------

    private bool DrawBarMode(NameplateStyle style, bool isPlayer)
    {
        var changed = false;
        changed |= ElementFold("HP bar", null, null, () => DrawHealthbar(style, isPlayer));
        changed |= ElementFold("Left text", () => style.LeftText.Show, v => style.LeftText.Show = v, () => DrawBarText(style.LeftText));
        changed |= ElementFold("Right text", () => style.RightText.Show, v => style.RightText.Show = v, () => DrawBarText(style.RightText));
        changed |= ElementFold("Icon", () => style.Icon.Show, v => style.Icon.Show = v, () => DrawBarIcon(style.Icon));
        if (isPlayer)
            changed |= ElementFold("Online status", () => style.Status.Show, v => style.Status.Show = v, () =>
            {
                ImGui.TextDisabled(StatusHint);
                return DrawBarIcon(style.Status);
            });
        return changed;
    }

    private static bool DrawHealthbar(NameplateStyle style, bool isPlayer)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = DrawDistanceOptions(() => style.FixedSize, v => style.FixedSize = v, () => style.AlwaysInFront, v => style.AlwaysInFront = v);
        ImGui.TextDisabled(Lang.Of("Size and position, in the game's units: a whole nameplate is 288x112."));
        changed |= SliderInt("X", () => style.X, v => style.X = v, -100, 300, scale);
        changed |= SliderInt("Y", () => style.Y, v => style.Y = v, -50, 200, scale);
        changed |= SliderInt("Width", () => style.Width, v => style.Width = v, 4, 400, scale);
        changed |= SliderInt("Height", () => style.Height, v => style.Height = v, 2, 100, scale);
        changed |= SliderInt("Border width", () => style.Padding, v => style.Padding = v, 0, 20, scale);
        if (ImGui.Button(Lang.Label("Back to the default size and position")))
        {
            style.X = 44;
            style.Y = 80;
            style.Width = 200;
            style.Height = 24;
            changed = true;
        }

        changed |= Color("Background", () => style.BackColor, v => style.BackColor = v);
        ImGui.SameLine();
        using (ImRaii.Disabled(isPlayer && style.UseJobColor))
            changed |= Color("Fill", () => style.FillColor, v => style.FillColor = v);
        if (isPlayer)
            changed |= DrawJobColor("(instead of the Fill color)", () => style.UseJobColor, v => style.UseJobColor = v, () => style.JobColorMode, v => style.JobColorMode = v);
        return changed;
    }

    private bool DrawBarText(NameplateText text)
    {
        var changed = false;
        changed |= Choice("Name", NameplateTextContent.Name, () => text.Content, v => text.Content = v);
        ImGui.SameLine();
        changed |= Choice("Level", NameplateTextContent.Level, () => text.Content, v => text.Content = v);
        ImGui.SameLine();
        changed |= Choice("HP %", NameplateTextContent.HpPercent, () => text.Content, v => text.Content = v);

        changed |= DrawTextLook(text);
        if (text.Content == NameplateTextContent.Name)
            changed |= DrawShorten(() => text.ShortenNames, v => text.ShortenNames = v, () => text.ShortenOver, v => text.ShortenOver = v);
        return changed;
    }

    private bool DrawTextLook(NameplateText text)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = SliderInt("Text size", () => text.Size, v => text.Size = v, 6, 64, scale);
        changed |= DrawFont(() => text.Font, v => text.Font = v, () => text.Bold, v => text.Bold = v);
        changed |= SliderInt("Distance from the edge", () => text.Inset, v => text.Inset = v, 0, 100, scale);
        changed |= Color("Text", () => text.Color, v => text.Color = v);
        ImGui.SameLine();
        changed |= Color("Text outline", () => text.OutlineColor, v => text.OutlineColor = v);
        return changed;
    }

    private const string StatusHint = "Busy, away from keyboard and so on, when the game shows one. It is between the name and the icon if both are on the same side.";

    private static bool DrawBarIcon(NameplateIcon icon)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = false;

        ImGui.Text(Lang.Of("HP bar:"));
        ImGui.SameLine(100 * scale + ImGui.GetCursorPosX());
        changed |= Choice("Left##bar", NameplateIconAnchor.BarLeft, () => icon.Anchor, v => icon.Anchor = v);
        ImGui.SameLine();
        changed |= Choice("Right##bar", NameplateIconAnchor.BarRight, () => icon.Anchor, v => icon.Anchor = v);

        ImGui.Text(Lang.Of("Left text:"));
        ImGui.SameLine(100 * scale + ImGui.GetCursorPosX());
        changed |= Choice("Left##lt", NameplateIconAnchor.LeftTextLeft, () => icon.Anchor, v => icon.Anchor = v);
        ImGui.SameLine();
        changed |= Choice("Right##lt", NameplateIconAnchor.LeftTextRight, () => icon.Anchor, v => icon.Anchor = v);

        ImGui.Text(Lang.Of("Right text:"));
        ImGui.SameLine(100 * scale + ImGui.GetCursorPosX());
        changed |= Choice("Left##rt", NameplateIconAnchor.RightTextLeft, () => icon.Anchor, v => icon.Anchor = v);
        ImGui.SameLine();
        changed |= Choice("Right##rt", NameplateIconAnchor.RightTextRight, () => icon.Anchor, v => icon.Anchor = v);

        changed |= SliderInt("Scale (%)", () => icon.ScalePercent, v => icon.ScalePercent = Math.Max(1, v), 10, 400, scale);
        changed |= SliderInt("X", () => icon.X, v => icon.X = v, -200, 200, scale);
        changed |= SliderInt("Y", () => icon.Y, v => icon.Y = v, -100, 100, scale);
        ImGui.TextDisabled(Lang.Of("100% is as tall as the HP bar. X and Y move it away from its place."));
        return changed;
    }

    // ---------- Text only ----------

    private bool DrawTextOnlyMode(NameplateTextOnly style, bool isPlayer, bool isFriendlyNpc)
    {
        var changed = false;
        changed |= ElementFold("Name", null, null, () => DrawTextOnlyName(style, isPlayer));
        changed |= Checkbox("Title", () => style.ShowTitle, v => style.ShowTitle = v);
        if (isFriendlyNpc)
            ImGui.TextDisabled(Lang.Of("What the NPC is there for, such as \"Tomestone Exchange\". Most NPCs have none."));
        changed |= ElementFold(isFriendlyNpc ? "Quest icon" : "Icon", () => style.ShowIcon, v => style.ShowIcon = v, () =>
        {
            var c = Choice("Before the name", false, () => style.IconAfter, v => style.IconAfter = v);
            ImGui.SameLine();
            c |= Choice("After the name", true, () => style.IconAfter, v => style.IconAfter = v);
            var scale = ImGuiHelpers.GlobalScale;
            c |= SliderInt("Scale (%)", () => style.IconScalePercent, v => style.IconScalePercent = Math.Max(1, v), 10, 400, scale);
            c |= SliderInt("X", () => style.IconX, v => style.IconX = v, -200, 200, scale);
            c |= SliderInt("Y", () => style.IconY, v => style.IconY = v, -100, 100, scale);
            ImGui.TextDisabled(Lang.Of("100% is as tall as the name. X and Y move it away from its place."));
            return c;
        });
        if (isPlayer)
            changed |= ElementFold("Online status", () => style.ShowStatus, v => style.ShowStatus = v, () =>
            {
                var c = Choice("Before the name", false, () => style.StatusAfter, v => style.StatusAfter = v);
                ImGui.SameLine();
                c |= Choice("After the name", true, () => style.StatusAfter, v => style.StatusAfter = v);
                var scale = ImGuiHelpers.GlobalScale;
                c |= SliderInt("Scale (%)", () => style.StatusScalePercent, v => style.StatusScalePercent = Math.Max(1, v), 10, 400, scale);
                c |= SliderInt("X", () => style.StatusX, v => style.StatusX = v, -200, 200, scale);
                c |= SliderInt("Y", () => style.StatusY, v => style.StatusY = v, -100, 100, scale);
                ImGui.TextDisabled(StatusHint);
                return c;
            });
        if (isFriendlyNpc)
            changed |= ElementFold("NPC icon", () => style.ShowService, v => style.ShowService = v, () =>
            {
                var c = Choice("Before the name", false, () => style.ServiceAfter, v => style.ServiceAfter = v);
                ImGui.SameLine();
                c |= Choice("After the name", true, () => style.ServiceAfter, v => style.ServiceAfter = v);
                var scale = ImGuiHelpers.GlobalScale;
                c |= SliderInt("Scale (%)", () => style.ServiceScalePercent, v => style.ServiceScalePercent = Math.Max(1, v), 10, 400, scale);
                c |= SliderInt("X", () => style.ServiceX, v => style.ServiceX = v, -200, 200, scale);
                c |= SliderInt("Y", () => style.ServiceY, v => style.ServiceY = v, -100, 100, scale);
                ImGui.TextDisabled(Lang.Of("An icon for what the NPC does: shop, repairs, materia and so on. It is next to the quest icon."));
                return c;
            });
        return changed;
    }

    private bool DrawTextOnlyName(NameplateTextOnly style, bool isPlayer)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var changed = DrawDistanceOptions(() => style.FixedSize, v => style.FixedSize = v, () => style.AlwaysInFront, v => style.AlwaysInFront = v);
        ImGui.TextDisabled(Lang.Of("Where the middle of the name is, in the game's units: a whole nameplate is 288x112."));
        changed |= SliderInt("X", () => style.X, v => style.X = v, -100, 400, scale);
        changed |= SliderInt("Y", () => style.Y, v => style.Y = v, -50, 200, scale);
        changed |= SliderInt("Text size", () => style.Size, v => style.Size = v, 6, 64, scale);
        changed |= DrawFont(() => style.Font, v => style.Font = v, () => style.Bold, v => style.Bold = v);
        using (ImRaii.Disabled(isPlayer && style.UseJobColor))
            changed |= Color("Text", () => style.Color, v => style.Color = v);
        ImGui.SameLine();
        changed |= Color("Text outline", () => style.OutlineColor, v => style.OutlineColor = v);
        if (isPlayer)
            changed |= DrawJobColor("(instead of the Text color)", () => style.UseJobColor, v => style.UseJobColor = v, () => style.JobColorMode, v => style.JobColorMode = v);
        changed |= DrawShorten(() => style.ShortenNames, v => style.ShortenNames = v, () => style.ShortenOver, v => style.ShortenOver = v);

        if (isPlayer)
        {
            changed |= ElementFold("Free Company tag", () => style.ShowTag, v => style.ShowTag = v, () =>
            {
                var c = Choice("Before the name", true, () => style.TagBefore, v => style.TagBefore = v);
                ImGui.SameLine();
                return c | Choice("After the name", false, () => style.TagBefore, v => style.TagBefore = v);
            });
        }
        return changed;
    }

    // ---------- Shared pieces ----------

    private static bool DrawDistanceOptions(Func<bool> getFixed, Action<bool> setFixed, Func<bool> getFront, Action<bool> setFront)
    {
        var changed = Checkbox("Same size at any distance", getFixed, setFixed);
        ImGui.SameLine();
        ImGui.TextDisabled(Lang.Of("(off: smaller when far away, like the game's)"));
        changed |= Checkbox("Show through walls", getFront, setFront);
        ImGui.SameLine();
        ImGui.TextDisabled(Lang.Of("(off: walls and objects hide them, except your target's, like the game's)"));
        return changed;
    }

    private static bool DrawJobColor(string note, Func<bool> getOn, Action<bool> setOn, Func<JobColorMode> getMode, Action<JobColorMode> setMode)
    {
        var changed = Checkbox("Color by role or job", getOn, setOn);
        ImGui.SameLine();
        ImGui.TextDisabled(Lang.Of(note));
        using var off = ImRaii.Disabled(!getOn());
        using var indent = ImRaii.PushIndent();
        changed |= Choice("Role", JobColorMode.Role, getMode, setMode);
        ImGui.SameLine();
        changed |= Choice("Job (FF Logs colors)", JobColorMode.Job, getMode, setMode);
        return changed;
    }

    private string FontName(NameplateFont font)
    {
        var name = font switch
        {
            NameplateFont.Overpass => "Overpass",
            NameplateFont.RobotoCondensed => "Roboto Condensed",
            _ => Lang.Of("Axis (the game's)"),
        };
        return plugin.NameplateBars.IsFontInstalled(font) ? name : name + Lang.Of(" (not installed, shows Axis)");
    }

    private bool DrawFont(Func<NameplateFont> getFont, Action<NameplateFont> setFont, Func<bool> getBold, Action<bool> setBold)
    {
        var changed = false;
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo(Lang.Label("Font"), FontName(getFont())))
        {
            foreach (var font in Enum.GetValues<NameplateFont>())
            {
                if (!ImGui.Selectable(FontName(font), font == getFont()))
                    continue;
                setFont(font);
                changed = true;
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        // Axis is the game's font, which has no working bold.
        using (ImRaii.Disabled(getFont() is not (NameplateFont.Overpass or NameplateFont.RobotoCondensed)))
            changed |= Checkbox("Bold", getBold, setBold);
        return changed;
    }

    private static bool DrawShorten(Func<bool> getOn, Action<bool> setOn, Func<int> getOver, Action<int> setOver)
    {
        var changed = Checkbox("Shorten long names", getOn, setOn);
        ImGui.SameLine();
        ImGui.TextDisabled(Lang.Of("(\"Molten Phoebad\" -> \"Molten P.\")"));
        if (getOn())
            changed |= SliderInt("From how many letters", getOver, setOver, 1, 40, ImGuiHelpers.GlobalScale);
        return changed;
    }

    // One button of a "pick one" group.
    private static bool Choice<T>(string label, T value, Func<T> get, Action<T> set) where T : struct
    {
        var isOn = get().Equals(value);
        if (!ImGui.RadioButton(Lang.Label(label), isOn) || isOn)
            return false;
        set(value);
        return true;
    }

    internal static bool Checkbox(string label, Func<bool> get, Action<bool> set)
    {
        var value = get();
        if (!Theme.Check(label, ref value))
            return false;
        set(value);
        return true;
    }

    private static bool SwitchLine(string label, Func<bool> get, Action<bool> set)
    {
        if (!Theme.SwitchLine(label, get()))
            return false;
        set(!get());
        return true;
    }

    private static bool Color(string label, Func<Vector4> get, Action<Vector4> set)
    {
        var value = get();
        if (!ImGui.ColorEdit4(Lang.Label(label), ref value, NpColorFlags))
            return false;
        set(value);
        return true;
    }

    private static bool SliderInt(string label, Func<int> get, Action<int> set, int min, int max, float scale)
    {
        var value = get();
        ImGui.SetNextItemWidth(220 * scale);
        if (!ImGui.SliderInt(Lang.Label(label), ref value, min, max))
            return false;
        set(value);
        return true;
    }
}
