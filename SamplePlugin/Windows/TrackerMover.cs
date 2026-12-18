using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Trackers and Unit Frames > "Unlock positions": a frame around each tracker, and a name bar above each group, to drag with the mouse.
// Only the frames are drawn here (ImGui); the trackers themselves are native.
public sealed class TrackerMover(Plugin plugin)
{
    private const uint FrameColor = 0xFFFFFF00;   // cyan
    private const uint GroupColor = 0xFF66FF66;   // green
    private const uint BackColor = 0x80000000;
    private Vector2 dragged; // less than a pixel so far
    private bool moved;

    public void Draw()
    {
        using var measured = SpeedTest.Of("TrackerMover.Draw");
        DrawUnitFrames();
        DrawAuras();
        DrawTrackers();
        DrawLimitBreak();
        DrawXpBar();
        DrawMinimap();
        DrawCurrency();
        DrawMeter();
        DrawBossCasts();
        var config = plugin.Configuration;
        var (_, menuSize) = plugin.MenuSkin.Boxes();
        DrawSkin("mainMenu", plugin.MenuSkin.Unlocked && config.ReskinMainMenu.Enabled, config.ReskinMainMenu.Place, menuSize * config.ReskinMainMenu.Place.Size(), config.ReskinMainMenu.AnchorPart());
        DrawSkin("scenario", plugin.ScenarioSkin.Unlocked && config.ReskinScenario.Enabled && !plugin.ScenarioWindow.Merged, config.ReskinScenario.Place, ScenarioSkin.BoxesSize * config.ReskinScenario.Place.Size(), Vector2.Zero);
        DrawSkin("dutyList", plugin.ToDoSkin.Unlocked && config.ReskinDutyList.Enabled, config.ReskinDutyList.Place, plugin.ToDoSkin.BoxesSize * config.ReskinDutyList.Place.Size(), new Vector2(config.ReskinDutyList.ToRight ? 0f : 1f, 0f));
        DrawSkin("chat", plugin.ChatSkin.Unlocked && config.ReskinChat.Enabled, config.ReskinChat.Place, plugin.ChatSkin.BoxesSize, new Vector2(0f, 1f));
    }

    // Reskin > Misc. and Chat. size: in pixels. corner: the one X and Y stand for, 0,0 = top left and 1,1 = bottom right.
    private void DrawSkin(string id, bool unlocked, SkinPlace place, Vector2 size, Vector2 corner)
    {
        if (!unlocked || !plugin.Configuration.ReskinEnabled || !place.Filled || size.X < 1f || size.Y < 1f)
            return;
        Handle(id, "", ImGui.GetMainViewport().Pos + Trackers.ScreenMiddle + new Vector2(place.X, place.Y) + size * (new Vector2(0.5f) - corner), size, FrameColor, (x, y) => { place.X += x; place.Y += y; });
    }

    // The first one: the others follow it.
    private void DrawBossCasts()
    {
        var config = plugin.Configuration;
        var look = config.MiscBossCasts;
        if (!plugin.BossCastbars.Unlocked || !config.MiscEnabled || !look.Enabled)
            return;
        Handle("bossCasts", "", ImGui.GetMainViewport().Pos + Trackers.ScreenMiddle + look.PlaceOf(0), UnitCastbar.SizeOf(look.Castbar), FrameColor, (x, y) => { look.Castbar.X += x; look.Castbar.Y += y; });
    }

    private void DrawAuras()
    {
        var rows = plugin.UnitAuraRows;
        var config = plugin.Configuration;
        if (!rows.Unlocked || !config.AurasEnabled || Plugin.ObjectTable.LocalPlayer == null)
            return;
        foreach (var kind in UnitAuraRows.Kinds)
        {
            foreach (var debuffs in new[] { false, true })
            {
                var auras = config.AurasOf(kind);
                if (!UnitAuraRows.HasRow(auras, debuffs))
                    continue;
                var look = (debuffs ? auras.Debuffs : auras.Buffs).Active;
                var (from, to) = rows.BoxOf(kind, debuffs);
                Handle($"aura{kind}{debuffs}", "", ImGui.GetMainViewport().Pos + Trackers.ScreenMiddle + (from + to) / 2f, to - from, debuffs ? FrameColor : GroupColor, (x, y) => { look.X += x; look.Y += y; });
            }
        }
    }

    private void DrawMeter()
    {
        var meter = plugin.MeterBars;
        if (!meter.Unlocked || meter.ShownBox is not { } box)
            return;
        var look = plugin.Configuration.Meter;
        var middle = ImGui.GetMainViewport().Pos + Trackers.ScreenMiddle + new Vector2(look.X, look.Y) + (box.From + box.To) / 2f;
        Handle("meter", "", middle, box.To - box.From, FrameColor, (x, y) => { look.X += x; look.Y += y; });
    }

    private void DrawCurrency()
    {
        var display = plugin.CurrencyDisplay;
        if (!display.Unlocked || display.ShownBox is not { } box)
            return;
        var look = plugin.Configuration.ReskinCurrency;
        var middle = ImGui.GetMainViewport().Pos + CurrencyDisplay.FirstCorner(look) + (box.From + box.To) / 2f;
        Handle("currency", "", middle, box.To - box.From, FrameColor, (x, y) => { look.X += x; look.Y += y; look.PlaceFilled = true; });
    }

    private void DrawMinimap()
    {
        var config = plugin.Configuration;
        var look = config.ReskinMinimap;
        if (!plugin.MinimapSkin.Unlocked || !config.ReskinEnabled || look is not { Enabled: true, OwnPlace: true, PlaceFilled: true })
            return;
        var size = look.Pixels(look.DrawnScale());
        size = new Vector2(MathF.Round(size.X), MathF.Round(size.Y));
        Handle("minimap", "", ImGui.GetMainViewport().Pos + Trackers.ScreenMiddle + new Vector2(look.X, look.Y) + look.ToMiddle(), size, FrameColor, (x, y) => { look.X += x; look.Y += y; });
    }

    private void DrawXpBar()
    {
        if (!plugin.XpBar.Unlocked || !plugin.XpBar.IsShown)
            return;
        var look = plugin.Configuration.ReskinXpBar;
        var size = look.Size();
        Handle("xpBar", "", ImGui.GetMainViewport().Pos + Trackers.ScreenMiddle + look.Corner() + size / 2f, size, FrameColor, (x, y) => { look.X += x; look.Y += y; look.PlaceFilled = true; });
    }

    private void DrawLimitBreak()
    {
        var limitBreak = plugin.LimitBreakBars;
        if (!limitBreak.Unlocked || !limitBreak.IsShown || limitBreak.Count == 0)
            return;
        var look = plugin.Configuration.ReskinLimitBreak;
        var (from, to) = LimitBreakBars.Box(look.Corners(limitBreak.Count), look.BarSize());
        Handle("limitBreak", "", ImGui.GetMainViewport().Pos + Trackers.ScreenMiddle + (from + to) / 2f, to - from, FrameColor, (x, y) => { look.X += x; look.Y += y; });
    }

    private void DrawUnitFrames()
    {
        var frames = plugin.UnitFrames;
        if (!frames.Unlocked)
            return;
        foreach (var kind in Enum.GetValues<UnitKind>())
        {
            if (!frames.IsShown(kind))
                continue;
            var frame = plugin.Configuration.UnitFrameOf(kind);
            var size = new Vector2(frame.Width, frame.Height);
            var corner = UnitFrames.CornerOf(frame);
            var middle = ImGui.GetMainViewport().Pos + Trackers.ScreenMiddle;
            if (frame is GroupFrame group)
            {
                var (start, block) = UnitFrames.BlockBox(group);
                Handle($"unit{kind}", "", middle + corner + start + block / 2f, block, FrameColor, (x, y) => { frame.X += x; frame.Y += y; });
                if (kind == UnitKind.Alliance)
                {
                    group.PlaceSecond();
                    Handle($"unit{kind}2", "", middle + corner + group.BlockPlace(1) + start + block / 2f, block, FrameColor, (x, y) => { group.SecondX += x; group.SecondY += y; });
                }
                continue;
            }
            Handle($"unit{kind}", "", middle + corner + size / 2f, size, FrameColor, (x, y) => { frame.X += x; frame.Y += y; });

            var bar = frame.ActiveCastbar;
            if (!bar.Show)
                continue;
            var barSize = UnitCastbar.SizeOf(bar);
            Handle($"cast{kind}", "", middle + corner + UnitCastbar.PlaceOf(frame, corner) + barSize / 2f, barSize, GroupColor, (x, y) => { bar.X += x; bar.Y += y; });
        }
    }

    private void DrawTrackers()
    {
        var config = plugin.Configuration;
        if (!plugin.Trackers.Unlocked || !config.TrackersEnabled || plugin.Trackers.Failed || RuleEngine.CurrentJob() == "")
            return;

        var middle = ImGui.GetMainViewport().Pos + Trackers.ScreenMiddle;
        foreach (var group in config.TrackerGroups)
        {
            var place = middle + new Vector2(group.X, group.Y);
            var above = 20f;
            foreach (var tracker in config.Trackers)
            {
                if (tracker.GroupId != group.Id)
                    continue;
                above = MathF.Max(above, tracker.ScreenSize().Y / 2f);
                if (group.Layout == TrackerLayout.Free)
                    Handle(tracker.Id, "", place + new Vector2(tracker.X, tracker.Y), tracker.ScreenSize(), FrameColor, (x, y) => { tracker.X += x; tracker.Y += y; });
            }

            var label = ImGui.CalcTextSize(group.Name) + new Vector2(16f, 6f);
            Handle(group.Id, group.Name, place - new Vector2(0f, above + 6f + label.Y / 2f), label, GroupColor, (x, y) => { group.X += x; group.Y += y; });
        }

        foreach (var tracker in config.Trackers)
        {
            if (!config.TrackerGroups.Exists(g => g.Id == tracker.GroupId))
                Handle(tracker.Id, "", middle + new Vector2(tracker.X, tracker.Y), tracker.ScreenSize(), FrameColor, (x, y) => { tracker.X += x; tracker.Y += y; });
        }
    }

    private void Handle(string id, string label, Vector2 center, Vector2 size, uint color, Action<int, int> move)
    {
        var corner = new Vector2(MathF.Round(center.X - size.X / 2f), MathF.Round(center.Y - size.Y / 2f));
        ImGui.SetNextWindowPos(corner);
        ImGui.SetNextWindowSize(size);
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        using var smallest = ImRaii.PushStyle(ImGuiStyleVar.WindowMinSize, Vector2.One);
        if (ImGui.Begin($"###NYarPitMove{id}", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoSavedSettings
                                               | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoBringToFrontOnFocus))
        {
            ImGui.InvisibleButton("drag", size);
            if (ImGui.IsItemHovered())
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
            if (ImGui.IsItemActivated())
                dragged = Vector2.Zero;
            if (ImGui.IsItemActive())
            {
                dragged += ImGui.GetIO().MouseDelta;
                var step = new Vector2(MathF.Truncate(dragged.X), MathF.Truncate(dragged.Y));
                if (step != Vector2.Zero)
                {
                    dragged -= step;
                    move((int)step.X, (int)step.Y);
                    moved = true;
                }
            }
            if (ImGui.IsItemDeactivated() && moved)
            {
                moved = false;
                plugin.Configuration.Save();
            }

            var list = ImGui.GetWindowDrawList();
            if (label != "")
            {
                list.AddRectFilled(corner, corner + size, BackColor);
                list.AddText(corner + new Vector2(8f, 3f), color, label);
            }
            list.AddRect(corner, corner + size, color);
        }
        ImGui.End();
    }
}
