using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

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
        ImGui.TextUnformatted(Lang.Of(label));
        return changed;
    }

    private bool DrawMinimap(MinimapLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.Spacing();
        var changed = false;
        ImGui.TextDisabled(Lang.Of("Using the plugin Simple Tweaks? Switch off its \"Minimap Adjustments\", both change the same things."));
        ImGui.Spacing();

        changed |= ElementFold("Position and scale", () => look.OwnPlace, v => look.OwnPlace = v, () =>
        {
            ImGui.TextDisabled(Lang.Of("While this is on, the game's HUD Layout no longer moves the minimap."));
            Theme.Check("Unlock position", ref plugin.MinimapSkin.Unlocked);
            Tip("Drag the minimap with the mouse. It locks again when you close this window.");
            var c = SliderInt("X", () => look.X, v => look.X = v, -2000, 2000, scale);
            c |= SliderInt("Y", () => look.Y, v => look.Y = v, -1200, 1200, scale);
            Tip("Where the anchor below is, counted in pixels from the middle of the screen.");
            c |= Dropdown("Anchor", UnitTextPlaceNames, () => look.Anchor, look.SetAnchor, scale);
            Tip("This corner or side stays in place when you change the width or height. Choosing another one does not move the map.");
            c |= SliderInt("Scale (%)", () => look.Scale, v => look.Scale = Math.Clamp(v, 30, 400), 50, 300, scale);
            Tip("The size of the symbols around the map and of what is drawn on it. A square map keeps its width and height, see below.");
            if (MathF.Round(look.DrawnScale() * 100f) > look.Scale)
                ImGui.TextDisabled(Lang.With($"The map is drawn at {look.DrawnScale() * 100f:0}%, because this width and height need it."));
            if (ImGui.Button(Lang.Label("Back to the game's position and size")))
            {
                look.OwnPlace = look.PlaceFilled = false;
                c = true;
            }
            Tip("Switches this off. If you switch it on again, it starts from the game's position.");
            return c;
        });

        changed |= ElementFold("Square map and border", () => look.Square, v => look.Square = v, () =>
        {
            var zoom = plugin.MinimapSkin.ScaleNow();
            var most = look.OwnPlace ? MinimapLook.MostPixels : Math.Max(MinimapLook.LeastPixels, (int)(176f * zoom));
            var c = PixelSlider("Width (pixels)", () => (int)MathF.Round(look.Pixels(zoom).X), v => look.PixelWidth = Math.Clamp(v, MinimapLook.LeastPixels, most), MinimapLook.LeastPixels, most, scale);
            c |= PixelSlider("Height (pixels)", () => (int)MathF.Round(look.Pixels(zoom).Y), v => look.PixelHeight = Math.Clamp(v, MinimapLook.LeastPixels, most), MinimapLook.LeastPixels, most, scale);
            Tip("The size on your screen, without the border. Ctrl + click the slider to type a number. For a map larger than the game's, switch on \"Position and scale\" above. The anchor there decides which side stays in place.");
            c |= SliderInt("Round corners (%)", () => look.Rounding, v => look.Rounding = Math.Clamp(v, 0, 100), 0, 100, scale);
            Tip("0: square corners. 100: as round as possible, a circle if width and height are the same.");
            c |= SliderInt("Border (pixels)", () => look.Border, v => look.Border = Math.Clamp(v, 0, 20), 0, 5, scale);
            return c | Color("Border color", () => look.BorderColor, v => look.BorderColor = v);
        });

        ImGui.Spacing();
        ImGui.Text(Lang.Of("Symbols around the map"));
        foreach (var (name, symbol) in new[]
                 {
                     ("Zoom in (+)", look.ZoomIn), ("Zoom out (-)", look.ZoomOut), ("North lock (cog)", look.NorthLock),
                     ("Coordinates", look.Coordinates), ("Weather", look.Weather),
                 })
        {
            changed |= ElementFold(name, () => symbol.Show, v => symbol.Show = v, () =>
            {
                var c = Dropdown("Anchor", UnitTextPlaceNames, () => symbol.Anchor, v => (symbol.Anchor, symbol.X, symbol.Y) = (v, 0, 0), scale);
                Tip("Which corner or side of the map it belongs to. Choosing one puts it exactly there, and X and Y become 0.");
                c |= PixelSlider("X (pixels)", () => symbol.X, v => symbol.X = v, -300, 300, scale);
                c |= PixelSlider("Y (pixels)", () => symbol.Y, v => symbol.Y = v, -300, 300, scale);
                Tip("Counted from the anchor, with the border.");
                c |= SliderInt("Size (%)", () => symbol.Size, v => symbol.Size = Math.Clamp(v, 20, 400), 50, 200, scale);
                if (symbol == look.Weather)
                {
                    c |= Checkbox("Custom round border", () => look.WeatherOwnBorder, v => look.WeatherOwnBorder = v);
                    using var noBorder = ImRaii.Disabled(!look.WeatherOwnBorder);
                    c |= SliderInt("Icon zoom (%)", () => look.WeatherZoom, v => look.WeatherZoom = Math.Clamp(v, 100, 300), 100, 200, scale);
                    Tip("100 shows the whole icon, with its dark edge.");
                    c |= SliderInt("Border (pixels)", () => look.WeatherBorder, v => look.WeatherBorder = Math.Clamp(v, 0, 20), 0, 6, scale);
                    return c | Color("Border color", () => look.WeatherBorderColor, v => look.WeatherBorderColor = v);
                }
                if (symbol != look.Coordinates)
                    return c;
                c |= Checkbox("Custom font", () => look.CoordinatesOwnFont, v => look.CoordinatesOwnFont = v);
                Tip("Axis is the game's own font: with it, the coordinates stay as the game shows them.");
                using var noFont = ImRaii.Disabled(!look.CoordinatesOwnFont);
                var text = look.CoordinatesText;
                c |= SliderInt("Text size", () => text.Size, v => text.Size = Math.Clamp(v, 6, 64), 6, 40, scale);
                c |= DrawFont(() => text.Font, v => text.Font = v, () => text.Bold, v => text.Bold = v);
                c |= Color("Text", () => text.Color, v => text.Color = v);
                ImGui.SameLine();
                return c | Color("Text outline", () => text.OutlineColor, v => text.OutlineColor = v);
            });
        }
        changed |= ElementFold("Custom zoom buttons and cog", () => look.ButtonsOwnIcons, v => look.ButtonsOwnIcons = v, () =>
        {
            ImGui.TextDisabled(Lang.Of("These three share one look. Their position and size are set above, each on its own."));
            var c = SliderInt("Round corners (%)", () => look.ButtonRounding, v => look.ButtonRounding = Math.Clamp(v, 0, 100), 0, 100, scale);
            Tip("0: square. 100: a circle.");
            c |= SliderInt("Border (pixels)", () => look.ButtonBorder, v => look.ButtonBorder = Math.Clamp(v, 0, 10), 0, 4, scale);
            c |= Color("Symbol", () => look.ButtonColor, v => look.ButtonColor = v);
            ImGui.SameLine();
            c |= Color("Highlight", () => look.ButtonHighlight, v => look.ButtonHighlight = v);
            Tip("The symbol while you point at it, and the cog while it is switched on.");
            c |= Color("Background", () => look.ButtonBack, v => look.ButtonBack = v);
            ImGui.SameLine();
            return c | Color("Border color", () => look.ButtonBorderColor, v => look.ButtonBorderColor = v);
        });
        changed |= ElementFold("Compass letters (N, E, S, W)", () => look.Compass.Show, v => look.Compass.Show = v, () =>
        {
            var text = look.CompassText;
            var c = DrawFont(() => text.Font, v => text.Font = v, () => text.Bold, v => text.Bold = v);
            Tip("Axis is the game's own font: with it, the game's letters show and the settings below do nothing.");
            using var gameLetters = ImRaii.Disabled(text.Font == NameplateFont.Axis);
            c |= SliderInt("Text size", () => text.Size, v => text.Size = Math.Clamp(v, 6, 64), 6, 40, scale);
            c |= SliderInt("Distance from the border", () => look.CompassOffset, v => look.CompassOffset = Math.Clamp(v, -80, 80), -40, 40, scale);
            Tip("0: on the border. Above 0: outside of it. Below 0: inside the map.");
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
            var c = Checkbox("Follow the border", () => look.SunSnap, v => look.SunSnap = v);
            Tip("Off: it moves in the game's circle.");
            using (ImRaii.Disabled(!look.SunSnap))
                c |= SliderInt("Distance from the border", () => look.SunOffset, v => look.SunOffset = Math.Clamp(v, -80, 80), -40, 40, scale);
            Tip("0: on the border. Above 0: outside of it. Below 0: inside the map.");
            c |= Checkbox("Custom icon", () => look.SunOwnIcon, v => look.SunOwnIcon = v);
            using var gameIcon = ImRaii.Disabled(!look.SunOwnIcon);
            c |= SliderInt("Size (%)", () => look.Sun.Size, v => look.Sun.Size = Math.Clamp(v, 20, 400), 50, 200, scale);
            c |= Color("Sun", () => look.SunColor, v => look.SunColor = v);
            ImGui.SameLine();
            return c | Color("Outline", () => look.SunOutline, v => look.SunOutline = v);
        });
        ImGui.Spacing();

        return changed | ElementFold("Icons on the map", null, null, () => DrawMapIcons(look));
    }

    private bool DrawMapIcons(MinimapLook look)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var resized = SliderInt("Icon scale (%)", () => look.IconScale, v => look.IconScale = Math.Clamp(v, 30, 300), 50, 200, scale);
        Tip("All icons at once. Areas of FATEs and quests and the arrows at the edge keep their size.");
        ImGui.TextDisabled(Lang.Of("Untick an icon to hide it on the minimap. The big map has its own list."));
        var hidden = DrawIconFilter(look.HiddenIcons, plugin.MinimapSkin.SeenIcons, "Other icons your minimap showed so far, such as quests and FATEs. The game has no names for these:");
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
        if (ImGui.Button(Lang.Label("Show all")))
            hidden = [];
        ImGui.SameLine();
        if (ImGui.Button(Lang.Label("Hide all in this list")))
            hidden = [.. hidden.Union(mapIcons.Select(i => i.Icon))];
        Tip("Only the named ones, not the quests and others below.");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(180 * scale);
        ImGui.InputTextWithHint("##mapIconSearch", Lang.Of("Search"), ref mapIconSearch, 50);

        hidden = DrawMapIconList("named", mapIcons, hidden, scale);

        // Quests, FATEs, flags...: the game has no names for these pictures.
        var named = mapIcons.Select(i => i.Icon).ToHashSet();
        var others = seen.Union(before).Where(i => !named.Contains(i)).Order().Select(i => (i, Lang.With($"Icon {i}"))).ToList();
        if (others.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextDisabled(Lang.Of(othersText));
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
            var clicked = Theme.Check("##show", ref show);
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
