using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Reskin > Map: the big map (MapSkin.cs for the look, MapWindow.cs for the rest).
public partial class MainWindow
{
    private bool DrawMap(WindowLook windows)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var map = windows.Map;
        ImGui.Spacing();
        var changed = Checkbox("Enable", () => map.Enabled, v => map.Enabled = v);
        Tip("The big map. Off: it is the game's again, also its place and size.");
        using var off = ImRaii.Disabled(!map.Enabled);
        if (windows.Skip.Contains(MapSkin.Name))
            ImGui.TextColored(Orange, "AreaMap is ticked under Windows > Windows that keep the game's look, so nothing here works.");
        ImGui.Spacing();

        changed |= ElementFold("Position and size", () => map.OwnPlace, v => map.OwnPlace = v, () =>
        {
            using var own = ImRaii.Disabled(!map.OwnPlace);
            var place = map.Place;
            var c = Checkbox("Lock position", () => map.PlaceLocked, v => map.PlaceLocked = v);
            Tip("On: the map cannot be dragged by its top bar. Off: drag it, and the numbers below follow.");
            c |= PixelField("X", () => place.X, v => place.X = v);
            c |= PixelField("Y", () => place.Y, v => place.Y = v);
            Tip("The top left corner, from the middle of the screen, in pixels.");
            c |= SliderInt("Scale (%)", () => place.Scale, v => place.Scale = Math.Clamp(v, 30, 400), 50, 200, scale);
            Tip("Everything in the window, also its texts and icons.");
            ImGui.Spacing();
            c |= Checkbox("Fit the window to the whole map", () => map.FitMap, v => map.FitMap = v);
            Tip("Exactly as large as the map when it is zoomed out all the way. Width, height and Lock size do nothing then, the scale still does.");
            using (ImRaii.Disabled(map.FitMap))
            {
                c |= Checkbox("Lock size", () => map.SizeLocked, v => map.SizeLocked = v);
                Tip("On: the handle in the bottom right corner is gone. Off: drag it, and the numbers below follow.");
                c |= PixelField("Width", () => map.Width, v => map.Width = Math.Max(v, 150));
                c |= PixelField("Height", () => map.Height, v => map.Height = Math.Max(v, 150));
                Tip("With the top bar, without the border, in pixels.");
            }
            if (!place.Filled || !map.SizeFilled)
                ImGui.TextDisabled("Starts from the game's place and size: open the map once.");
            if (ImGui.Button("Copy place and size from the game"))
            {
                // MapWindow puts the game's back while these are not filled, and then reads them.
                plugin.MapWindow.CopyFromGame();
                c = true;
            }
            return c;
        });
        changed |= ElementFold("Look", null, null, () =>
        {
            ImGui.TextDisabled("Colors, border and font are those of Reskin > Windows.");
            if (!windows.Enabled)
                ImGui.TextColored(Orange, "Reskin > Windows is off, so these three do nothing.");
            var c = Checkbox("Frame, background and X", () => map.Frame, v => map.Frame = v);
            c |= Checkbox("Buttons and zoom", () => map.Buttons, v => map.Buttons = v);
            c |= Checkbox("Texts and menus", () => map.Texts, v => map.Texts = v);
            Tip("Coordinates, names of the area and the menus. The names on the map itself stay the game's.");
            c |= Checkbox("Buttons in the top bar", () => map.TopBar, v => map.TopBar = v);
            Tip("Side by side instead of in a column, with the names of the region further to the left. The zoom slider lies down between - and +.");
            c |= Checkbox("No empty space around the map", () => map.NoEmptySpace, v => map.NoEmptySpace = v);
            Tip("The map stops at its own edge when you drag it.");
            c |= Checkbox("Aetherytes in front of other icons", () => map.AetherytesInFront, v => map.AetherytesInFront = v);
            if (map.AetherytesInFront)
            {
                using var indent = ImRaii.PushIndent();
                c |= Checkbox("Separate aetheryte scale", () => map.AetheryteOwnScale, v => map.AetheryteOwnScale = v);
                if (map.AetheryteOwnScale)
                    c |= SliderInt("Aetheryte scale (%)", () => map.AetheryteScale, v => map.AetheryteScale = Math.Clamp(v, 20, 400), 50, 200, scale);
            }
            c |= SliderInt("Icon scale (%)", () => map.IconScale, v => map.IconScale = Math.Clamp(v, 20, 400), 50, 200, scale);
            Tip("All icons on the map. Areas and circles keep their size, so they still show the right place.");
            return c;
        });
        changed |= ElementFold("Coordinates (X, Y, Z)", () => map.Coordinates.Own, v => map.Coordinates.Own = v, () =>
        {
            using var own = ImRaii.Disabled(!map.Coordinates.Own);
            return DrawCoordinates(map.Coordinates, "From that corner or side. Under the map, where the game has them: anchor Bottom, X 0, Y 25.", scale);
        });
        changed |= ElementFold("Icons on the map", null, null, () =>
        {
            var currents = Checkbox("Aether currents you don't have yet", () => map.AetherCurrents, v => map.AetherCurrents = v);
            Tip("Those you find in the zone itself. Currents you get from quests have no place on the map.");
            ImGui.TextDisabled("Untick an icon to hide it on the big map. The minimap has its own list.");
            var hidden = DrawIconFilter(map.HiddenIcons, plugin.MapWindow.SeenIcons, "Others your map showed so far (quests, FATEs, ...). These have no name in the game:");
            if (hidden == map.HiddenIcons)
                return currents;
            map.HiddenIcons = hidden;
            return true;
        });
        return changed;
    }

    private static bool DrawCoordinates(MapCoordinates at, string tip, float scale)
    {
        var c = Dropdown("Anchor", UnitTextPlaceNames, () => at.Anchor, v => (at.Anchor, at.X, at.Y) = (v, 0, 0), scale);
        Tip("Bottom right = its bottom right corner on the bottom right corner of the map. Choosing one puts it exactly there: X and Y become 0.");
        c |= PixelSlider("X (pixels)", () => at.X, v => at.X = v, -300, 300, scale);
        c |= PixelSlider("Y (pixels)", () => at.Y, v => at.Y = v, -300, 300, scale);
        Tip(tip);
        c |= SliderInt("Scale (%)", () => at.Size, v => at.Size = Math.Clamp(v, 20, 400), 50, 200, scale);
        return c;
    }

    // The window of an aethernet shard, with its own small map.
    private bool DrawTown(WindowLook windows)
    {
        var town = windows.Town;
        return ElementFold("Aethernet window", () => town.Enabled, v => town.Enabled = v, () =>
        {
            using var off = ImRaii.Disabled(!town.Enabled);
            ImGui.TextDisabled("What opens at an aethernet shard. Colors, border and font are those of Reskin > Windows.");
            if (!windows.Enabled)
                ImGui.TextColored(Orange, "Reskin > Windows is off, so the first two do nothing.");
            if (windows.Skip.Contains(TownSkin.Name))
                ImGui.TextColored(Orange, "TelepotTown is ticked under Windows > Windows that keep the game's look, so nothing here works.");
            var c = Checkbox("Frame around its map, and both X", () => town.Frame, v => town.Frame = v);
            using (ImRaii.Disabled(!town.Frame))
            {
                using var indent = ImRaii.PushIndent();
                c |= Checkbox("Map as high as the list", () => town.SameHeight, v => town.SameHeight = v);
            }
            c |= Checkbox("Texts and list", () => town.Texts, v => town.Texts = v);
            Tip("The names on the map itself stay the game's.");
            c |= Checkbox("Zoom", () => town.Zoom, v => town.Zoom = v);
            Tip("The mouse wheel on the map, or - and + in its top bar. Each time the window opens, it starts with the game's zoom.");
            c |= Checkbox("No empty space around its map", () => town.NoEmptySpace, v => town.NoEmptySpace = v);
            Tip("The map stops at its own edge when you drag it.");
            c |= Checkbox("Own place and size for the coordinates", () => town.Coordinates.Own, v => town.Coordinates.Own = v);
            Tip("Yours, under the map. Off: where the game has them.");
            if (town.Coordinates.Own)
            {
                using var indent = ImRaii.PushIndent();
                c |= DrawCoordinates(town.Coordinates, "From that corner or side. Under the map, where the game has them: anchor Bottom, X 0, Y 32.", ImGuiHelpers.GlobalScale);
            }
            c |= Checkbox("Crosshair on the shard you pick in the list", () => town.RingOnShard, v => town.RingOnShard = v);
            Tip("Off: the game's, always in the middle of the map. It is what a controller aims with, so it also stays there while you use one.");
            c |= Checkbox("Aetherytes and aethernet shards in front of other icons", () => town.ShardsInFront, v => town.ShardsInFront = v);
            if (town.ShardsInFront)
            {
                using var indent = ImRaii.PushIndent();
                c |= Checkbox("Separate scale for them", () => town.ShardOwnScale, v => town.ShardOwnScale = v);
                if (town.ShardOwnScale)
                    c |= SliderInt("Aetheryte and shard scale (%)", () => town.ShardScale, v => town.ShardScale = Math.Clamp(v, 20, 400), 50, 200, ImGuiHelpers.GlobalScale);
            }
            c |= SliderInt("Icon scale (%)", () => town.IconScale, v => town.IconScale = Math.Clamp(v, 20, 400), 50, 200, ImGuiHelpers.GlobalScale);
            Tip("All icons on its map. Areas and circles keep their size, so they still show the right place.");
            using (var icons = ImRaii.TreeNode("Icons on its map"))
            {
                if (icons.Success)
                {
                    ImGui.TextDisabled("Untick an icon to hide it in this window. The big map and the minimap have their own lists.");
                    var hidden = DrawIconFilter(town.HiddenIcons, plugin.TownSkin.SeenIcons, "Others this map showed so far (quests, FATEs, ...). These have no name in the game:");
                    c |= hidden != town.HiddenIcons;
                    town.HiddenIcons = hidden;
                }
            }
            return c;
        });
    }
}
