using System;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Reskin > Map: the big map (MapSkin.cs for the look, MapWindow.cs for the rest).
public partial class MainWindow
{
    private bool DrawMap(WindowLook windows)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var map = windows.Map;
        ImGui.Spacing();
        var changed = Checkbox("Big map", () => map.Enabled, v => map.Enabled = v);
        Tip("Off: the map is the game's again, also its position and size.");
        using var off = ImRaii.Disabled(!map.Enabled);
        if (windows.Skip.Contains(MapSkin.Name))
            ImGui.TextColored(Orange, Lang.Of("AreaMap is ticked under Window Style > Windows to leave alone, so nothing here works."));
        ImGui.Spacing();

        changed |= ElementFold("Position and size", () => map.OwnPlace, v => map.OwnPlace = v, () =>
        {
            using var own = ImRaii.Disabled(!map.OwnPlace);
            var place = map.Place;
            var c = Checkbox("Lock position", () => map.PlaceLocked, v => map.PlaceLocked = v);
            Tip("On: the map stays where it is. Off: drag it by its top bar, and the numbers below change along.");
            c |= PixelField("X", () => place.X, v => place.X = v);
            c |= PixelField("Y", () => place.Y, v => place.Y = v);
            Tip("The top left corner, counted in pixels from the middle of the screen.");
            c |= SliderInt("Scale (%)", () => place.Scale, v => place.Scale = Math.Clamp(v, 30, 400), 50, 200, scale);
            Tip("The whole window, with its texts and icons.");
            ImGui.Spacing();
            c |= Checkbox("Fit the window to the whole map", () => map.FitMap, v => map.FitMap = v);
            Tip("As large as the map when you zoom out all the way. Width, height and Lock size do nothing then.");
            using (ImRaii.Disabled(map.FitMap))
            {
                c |= Checkbox("Lock size", () => map.SizeLocked, v => map.SizeLocked = v);
                Tip("Hides the handle in the bottom right corner. Off: drag the handle, and the numbers below change along.");
                c |= PixelField("Width", () => map.Width, v => map.Width = Math.Max(v, 150));
                c |= PixelField("Height", () => map.Height, v => map.Height = Math.Max(v, 150));
                Tip("In pixels, with the top bar and without the border.");
            }
            if (!place.Filled || !map.SizeFilled)
                ImGui.TextDisabled(Lang.Of("Open the map once, so its position and size in the game can be copied."));
            if (ImGui.Button(Lang.Label("Copy position and size from the game")))
            {
                // MapWindow puts the game's back while these are not filled, and then reads them.
                plugin.MapWindow.CopyFromGame();
                c = true;
            }
            return c;
        });
        changed |= ElementFold("Look", null, null, () =>
        {
            ImGui.TextDisabled(Lang.Of("Colors, border and font are those of Window Style."));
            if (!windows.Enabled)
                ImGui.TextColored(Orange, Lang.Of("Window Style is off, so these three do nothing."));
            var c = Checkbox("Frame, background and X", () => map.Frame, v => map.Frame = v);
            c |= Checkbox("Buttons and zoom", () => map.Buttons, v => map.Buttons = v);
            c |= Checkbox("Texts and menus", () => map.Texts, v => map.Texts = v);
            Tip("For the coordinates, the name of the area and the menus. The names on the map itself do not change.");
            c |= Checkbox("Buttons in the top bar", () => map.TopBar, v => map.TopBar = v);
            Tip("Next to each other in the top bar instead of below each other on the map. The zoom slider is there too.");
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
            return DrawCoordinates(map.Coordinates, "Counted from the anchor. To put them below the map, like the game: anchor Bottom, X 0, Y 25.", scale);
        });
        changed |= ElementFold("Icons on the map", null, null, () =>
        {
            var currents = Checkbox("Aether currents you don't have yet", () => map.AetherCurrents, v => map.AetherCurrents = v);
            Tip("Those you find in the zone. Currents you get from quests are not on the map.");
            ImGui.TextDisabled(Lang.Of("Untick an icon to hide it on the big map. The minimap has its own list."));
            var hidden = DrawIconFilter(map.HiddenIcons, plugin.MapWindow.SeenIcons, "Other icons your map showed so far, such as quests and FATEs. The game has no names for these:");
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
        Tip("Which corner or side of the map it belongs to. Choosing one puts it exactly there, and X and Y become 0.");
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
            ImGui.TextDisabled(Lang.Of("The window that opens at an aethernet shard. Colors, border and font are those of Window Style."));
            if (!windows.Enabled)
                ImGui.TextColored(Orange, Lang.Of("Window Style is off, so the first two do nothing."));
            if (windows.Skip.Contains(TownSkin.Name))
                ImGui.TextColored(Orange, Lang.Of("TelepotTown is ticked under Window Style > Windows to leave alone, so nothing here works."));
            var c = Checkbox("Frame around its map, and both X", () => town.Frame, v => town.Frame = v);
            using (ImRaii.Disabled(!town.Frame))
            {
                using var indent = ImRaii.PushIndent();
                c |= Checkbox("Map as high as the list", () => town.SameHeight, v => town.SameHeight = v);
            }
            c |= Checkbox("Texts and list", () => town.Texts, v => town.Texts = v);
            Tip("The names on the map itself do not change.");
            c |= Checkbox("Zoom", () => town.Zoom, v => town.Zoom = v);
            Tip("With the mouse wheel on the map, or - and + in its top bar. The window always opens with the game's zoom.");
            c |= Checkbox("No empty space around its map", () => town.NoEmptySpace, v => town.NoEmptySpace = v);
            Tip("The map stops at its own edge when you drag it.");
            c |= Checkbox("Move the coordinates", () => town.Coordinates.Own, v => town.Coordinates.Own = v);
            Tip("Your own coordinates, shown with the map. Off: they stay where the game has them.");
            if (town.Coordinates.Own)
            {
                using var indent = ImRaii.PushIndent();
                c |= DrawCoordinates(town.Coordinates, "Counted from the anchor. To put them below the map, like the game: anchor Bottom, X 0, Y 32.", ImGuiHelpers.GlobalScale);
            }
            c |= Checkbox("Crosshair on the shard you pick in the list", () => town.RingOnShard, v => town.RingOnShard = v);
            Tip("Off: it stays in the middle of the map, like the game's. With a controller it always does, because you aim with it.");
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
            using (var icons = ImRaii.TreeNode(Lang.Label("Icons on its map")))
            {
                if (icons.Success)
                {
                    ImGui.TextDisabled(Lang.Of("Untick an icon to hide it in this window. The big map and the minimap have their own lists."));
                    var hidden = DrawIconFilter(town.HiddenIcons, plugin.TownSkin.SeenIcons, "Other icons this map showed so far, such as quests and FATEs. The game has no names for these:");
                    c |= hidden != town.HiddenIcons;
                    town.HiddenIcons = hidden;
                }
            }
            return c;
        });
    }
}
