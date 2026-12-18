using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace SamplePlugin.Windows;

// Reskin > Minimap (MinimapSkin.cs).
public partial class MainWindow
{
    private List<(uint Icon, string Name)>? mapIcons;
    private string mapIconSearch = "";

    // A slider with a button for one pixel less and more.
    private static bool PixelSlider(string label, Func<int> get, Action<int> set, int min, int max, float scale)
    {
        using var id = ImRaii.PushId(label);
        var changed = SliderInt("###slider", get, set, min, max, scale);
        foreach (var (sign, step) in new[] { ("-", -1), ("+", 1) })
        {
            ImGui.SameLine(0f, 3f * scale);
            if (!ImGui.Button(sign, new Vector2(ImGui.GetFrameHeight())))
                continue;
            set(get() + step);
            changed = true;
        }
        ImGui.SameLine();
        ImGui.TextUnformatted(label);
        return changed;
    }

    private bool DrawMinimap(MinimapLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        var changed = Checkbox("Enable", () => look.Enabled, v => look.Enabled = v);
        ImGui.TextDisabled("Switch off \"Minimap Adjustments\" in Simple Tweaks, both change the same things.");
        using var off = ImRaii.Disabled(!look.Enabled);
        ImGui.Spacing();

        changed |= ElementFold("Own position and scale", () => look.OwnPlace, v => look.OwnPlace = v, () =>
        {
            ImGui.TextDisabled("Edit HUD no longer moves the minimap; it still shows its frame at the game's place.");
            ImGui.Checkbox("Unlock position", ref plugin.MinimapSkin.Unlocked);
            Tip("Drag the minimap with the mouse. Off again when this window closes.");
            var c = SliderInt("X", () => look.X, v => look.X = v, -2000, 2000, scale);
            c |= SliderInt("Y", () => look.Y, v => look.Y = v, -1200, 1200, scale);
            Tip("The map's anchor, from the middle of the screen, in pixels.");
            c |= Dropdown("Anchor", UnitTextPlaceNames, () => look.Anchor, look.SetAnchor, scale);
            Tip("This corner or side stays where it is when you change the width or height. Choosing another one does not move the map.");
            c |= SliderInt("Scale (%)", () => look.Scale, v => look.Scale = Math.Clamp(v, 30, 400), 50, 300, scale);
            Tip("The symbols around the map and how large the map itself is drawn. A square map keeps its width and height, see below.");
            if (MathF.Round(look.DrawnScale() * 100f) > look.Scale)
                ImGui.TextDisabled($"Drawn at {look.DrawnScale() * 100f:0}%: this width and height need at least that.");
            if (ImGui.Button("Use the game's place and size"))
            {
                look.OwnPlace = look.PlaceFilled = false;
                c = true;
            }
            Tip("Switches this off. Switched on again, it starts from the game's place.");
            return c;
        });

        changed |= ElementFold("Square map and border", () => look.Square, v => look.Square = v, () =>
        {
            var zoom = plugin.MinimapSkin.ScaleNow();
            var most = look.OwnPlace ? MinimapLook.MostPixels : Math.Max(MinimapLook.LeastPixels, (int)(176f * zoom));
            var c = PixelSlider("Width (pixels)", () => (int)MathF.Round(look.Pixels(zoom).X), v => look.PixelWidth = Math.Clamp(v, MinimapLook.LeastPixels, most), MinimapLook.LeastPixels, most, scale);
            c |= PixelSlider("Height (pixels)", () => (int)MathF.Round(look.Pixels(zoom).Y), v => look.PixelHeight = Math.Clamp(v, MinimapLook.LeastPixels, most), MinimapLook.LeastPixels, most, scale);
            Tip("The size on your screen, without the border. Ctrl + click on the bar to type a number. Larger than the game's map needs \"Own position and scale\". Which side it grows from: the Anchor above, in \"Own position and scale\".");
            c |= SliderInt("Round corners (%)", () => look.Rounding, v => look.Rounding = Math.Clamp(v, 0, 100), 0, 100, scale);
            Tip("0 = square corners, 100 = as round as it gets: a circle if width and height are the same.");
            c |= SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 20), 0, 5, scale);
            return c | Color("Border color", () => look.BorderColor, v => look.BorderColor = v);
        });

        ImGui.Spacing();
        ImGui.Text("Symbols around the map");
        foreach (var (name, symbol) in new[]
                 {
                     ("Zoom in (+)", look.ZoomIn), ("Zoom out (-)", look.ZoomOut), ("North lock (cog)", look.NorthLock),
                     ("Coordinates", look.Coordinates), ("Weather", look.Weather),
                 })
        {
            changed |= ElementFold(name, () => symbol.Show, v => symbol.Show = v, () =>
            {
                var c = Dropdown("Anchor", UnitTextPlaceNames, () => symbol.Anchor, v => (symbol.Anchor, symbol.X, symbol.Y) = (v, 0, 0), scale);
                Tip("Bottom right = its bottom right corner on the bottom right corner of the map. Choosing one puts it exactly there: X and Y become 0.");
                c |= PixelSlider("X (pixels)", () => symbol.X, v => symbol.X = v, -300, 300, scale);
                c |= PixelSlider("Y (pixels)", () => symbol.Y, v => symbol.Y = v, -300, 300, scale);
                Tip("From that corner or side, border included.");
                c |= SliderInt("Size (%)", () => symbol.Size, v => symbol.Size = Math.Clamp(v, 20, 400), 50, 200, scale);
                if (symbol == look.Weather)
                {
                    c |= Checkbox("Our own round border", () => look.WeatherOwnBorder, v => look.WeatherOwnBorder = v);
                    using var noBorder = ImRaii.Disabled(!look.WeatherOwnBorder);
                    c |= SliderInt("Icon zoom (%)", () => look.WeatherZoom, v => look.WeatherZoom = Math.Clamp(v, 100, 300), 100, 200, scale);
                    Tip("100 = the whole icon, with its own dark edge.");
                    c |= SliderInt("Border (pixels)", () => look.WeatherBorder, v => look.WeatherBorder = Math.Clamp(v, 0, 20), 0, 6, scale);
                    return c | Color("Border color", () => look.WeatherBorderColor, v => look.WeatherBorderColor = v);
                }
                if (symbol != look.Coordinates)
                    return c;
                c |= Checkbox("Our own font", () => look.CoordinatesOwnFont, v => look.CoordinatesOwnFont = v);
                Tip("Axis is the game's font: with Axis the coordinates stay as the game shows them.");
                using var noFont = ImRaii.Disabled(!look.CoordinatesOwnFont);
                var text = look.CoordinatesText;
                c |= SliderInt("Text size", () => text.Size, v => text.Size = Math.Clamp(v, 6, 64), 6, 40, scale);
                c |= DrawFont(() => text.Font, v => text.Font = v, () => text.Bold, v => text.Bold = v);
                c |= Color("Text", () => text.Color, v => text.Color = v);
                ImGui.SameLine();
                return c | Color("Text outline", () => text.OutlineColor, v => text.OutlineColor = v);
            });
        }
        changed |= ElementFold("Our own icons for zoom and cog", () => look.ButtonsOwnIcons, v => look.ButtonsOwnIcons = v, () =>
        {
            ImGui.TextDisabled("One look for all three. Place and size are in the folds above.");
            var c = SliderInt("Round corners (%)", () => look.ButtonRounding, v => look.ButtonRounding = Math.Clamp(v, 0, 100), 0, 100, scale);
            Tip("0 = square, 100 = a circle.");
            c |= SliderInt("Border (pixels)", () => look.ButtonBorder, v => look.ButtonBorder = Math.Clamp(v, 0, 10), 0, 4, scale);
            c |= Color("Sign", () => look.ButtonColor, v => look.ButtonColor = v);
            ImGui.SameLine();
            c |= Color("Highlight", () => look.ButtonHighlight, v => look.ButtonHighlight = v);
            Tip("The sign while the mouse is over the button, and the cog while it is switched on.");
            c |= Color("Background", () => look.ButtonBack, v => look.ButtonBack = v);
            ImGui.SameLine();
            return c | Color("Border color", () => look.ButtonBorderColor, v => look.ButtonBorderColor = v);
        });
        changed |= ElementFold("Compass letters (N, E, S, W)", () => look.Compass.Show, v => look.Compass.Show = v, () =>
        {
            var text = look.CompassText;
            var c = DrawFont(() => text.Font, v => text.Font = v, () => text.Bold, v => text.Bold = v);
            Tip("Axis is the game's font: with Axis the game's own letters show, and the settings below do nothing.");
            using var gameLetters = ImRaii.Disabled(text.Font == NameplateFont.Axis);
            c |= SliderInt("Text size", () => text.Size, v => text.Size = Math.Clamp(v, 6, 64), 6, 40, scale);
            c |= SliderInt("Offset from the border", () => look.CompassOffset, v => look.CompassOffset = Math.Clamp(v, -80, 80), -40, 40, scale);
            Tip("0 = on the border, above 0 = outside of it, below 0 = inside the map.");
            c |= Color("Text", () => text.Color, v => text.Color = v);
            ImGui.SameLine();
            c |= Color("Text outline", () => text.OutlineColor, v => text.OutlineColor = v);
            c |= Checkbox("Different color for north", () => look.CompassNorthOwnColor, v => look.CompassNorthOwnColor = v);
            using var noNorth = ImRaii.Disabled(!look.CompassNorthOwnColor);
            ImGui.SameLine();
            return c | Color("North", () => look.CompassNorthColor, v => look.CompassNorthColor = v);
        });
        changed |= ElementFold("Sun", () => look.Sun.Show, v => look.Sun.Show = v, () =>
        {
            var c = Checkbox("Follow our border", () => look.SunSnap, v => look.SunSnap = v);
            Tip("Off = it moves on the game's circle.");
            using (ImRaii.Disabled(!look.SunSnap))
                c |= SliderInt("Offset from the border", () => look.SunOffset, v => look.SunOffset = Math.Clamp(v, -80, 80), -40, 40, scale);
            Tip("0 = on the border, above 0 = outside of it, below 0 = inside the map.");
            c |= Checkbox("Our own icon", () => look.SunOwnIcon, v => look.SunOwnIcon = v);
            using var gameIcon = ImRaii.Disabled(!look.SunOwnIcon);
            c |= SliderInt("Size (%)", () => look.Sun.Size, v => look.Sun.Size = Math.Clamp(v, 20, 400), 50, 200, scale);
            c |= Color("Sun", () => look.SunColor, v => look.SunColor = v);
            ImGui.SameLine();
            return c | Color("Outline", () => look.SunOutline, v => look.SunOutline = v);
        });
        ImGui.Spacing();

        return changed | ElementFold("Icons inside the map", null, null, () => DrawMapIcons(look));
    }

    private bool DrawMapIcons(MinimapLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var resized = SliderInt("Icon scale (%)", () => look.IconScale, v => look.IconScale = Math.Clamp(v, 30, 300), 50, 200, scale);
        Tip("All icons at once. Icons with a circle around them (FATE and quest areas) and the arrows at the edge keep their size.");
        ImGui.TextDisabled("Untick an icon to hide it on the minimap. The large map is not changed.");
        var hidden = DrawIconFilter(look.HiddenIcons, plugin.MinimapSkin.SeenIcons, "Others your minimap showed so far (quests, FATEs, ...). These have no name in the game:");
        if (hidden == look.HiddenIcons)
            return resized;
        look.HiddenIcons = hidden; // a new array each time: that is how MinimapSkin notices
        return true;
    }

    // Also for the big map (MapTab.cs). The same array again: nothing changed.
    private uint[] DrawIconFilter(uint[] before, IReadOnlyCollection<uint> seen, string othersText)
    {
        var scale = ImGuiHelpers.GlobalScale;
        mapIcons ??= MinimapSkin.KnownIcons();
        var hidden = before;
        if (ImGui.Button("Show all"))
            hidden = [];
        ImGui.SameLine();
        if (ImGui.Button("Hide all in this list"))
            hidden = [.. hidden.Union(mapIcons.Select(i => i.Icon))];
        Tip("Only the named ones, not the quests and others below.");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(180 * scale);
        ImGui.InputTextWithHint("##mapIconSearch", "Search", ref mapIconSearch, 50);

        hidden = DrawMapIconList("named", mapIcons, hidden, scale);

        // Quests, FATEs, flags...: the game has no names for these pictures.
        var named = mapIcons.Select(i => i.Icon).ToHashSet();
        var others = seen.Union(before).Where(i => !named.Contains(i)).Order().Select(i => (i, $"Icon {i}")).ToList();
        if (others.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextDisabled(othersText);
            hidden = DrawMapIconList("others", others, hidden, scale);
        }
        return hidden;
    }

    private uint[] DrawMapIconList(string id, List<(uint Icon, string Name)> icons, uint[] hidden, float scale)
    {
        var columns = Math.Max(1, (int)(ImGui.GetContentRegionAvail().X / (240 * scale)));
        using var table = ImRaii.Table($"mapIcons{id}", columns);
        if (!table.Success)
            return hidden;
        var side = new Vector2(ImGui.GetFrameHeight());
        foreach (var (icon, name) in icons)
        {
            if (!name.Contains(mapIconSearch, StringComparison.OrdinalIgnoreCase))
                continue;
            ImGui.TableNextColumn();
            using var push = ImRaii.PushId((int)icon);
            var show = !hidden.Contains(icon);
            var clicked = ImGui.Checkbox("##show", ref show);
            ImGui.SameLine();
            if (Plugin.TextureProvider.TryGetFromGameIcon(new GameIconLookup(icon), out var picture))
                ImGui.Image(picture.GetWrapOrEmpty().Handle, side);
            else
                ImGui.Dummy(side);
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(name);
            if (clicked)
                hidden = show ? hidden.Where(i => i != icon).ToArray() : [.. hidden, icon];
        }
        return hidden;
    }
}
