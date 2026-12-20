using System;
using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// The look of the plugin's own windows: that of our game windows (flat, dark, thin black borders, Overpass), with the red of the pit. Its green is only for single things, such as the server in the character switcher (owner, 2026-12-19).
// Push before the window is drawn, Pop after it (PreDraw and PostDraw). Also the parts that ImGui does not have: switch, brackets, icons.
public sealed class Theme : IDisposable
{
    public static readonly Vector4 Accent = PitButtonLook.Red;
    public static readonly Vector4 Bright = new(0.92f, 0.36f, 0.54f, 1f); // the same red for texts and small icons: Accent is too dark to read
    public static readonly Vector4 Back = Gray(0.095f), Band = Gray(0.15f), Card = Gray(0.135f), CardOver = Gray(0.175f), Edge = Gray(0f);
    public static readonly Vector4 Text = Gray(0.92f), Dim = Gray(0.6f), Off = Gray(0.42f);
    private static readonly Vector4 Field = Gray(0.17f), FieldOver = Gray(0.23f), FieldDown = Gray(0.28f);
    private static readonly Vector4 DarkAccent = Accent * new Vector4(0.65f, 0.65f, 0.65f, 1f);

    private static readonly (ImGuiCol Part, Vector4 Color)[] Colors =
    [
        (ImGuiCol.WindowBg, Back), (ImGuiCol.ChildBg, Vector4.Zero), (ImGuiCol.PopupBg, Gray(0.12f)), (ImGuiCol.Border, Edge), (ImGuiCol.BorderShadow, Vector4.Zero),
        (ImGuiCol.Text, Text), (ImGuiCol.TextDisabled, Dim), (ImGuiCol.TextSelectedBg, DarkAccent),
        (ImGuiCol.TitleBg, Band), (ImGuiCol.TitleBgActive, Band), (ImGuiCol.TitleBgCollapsed, Band),
        (ImGuiCol.FrameBg, Field), (ImGuiCol.FrameBgHovered, FieldOver), (ImGuiCol.FrameBgActive, FieldDown),
        (ImGuiCol.Button, Field), (ImGuiCol.ButtonHovered, FieldOver), (ImGuiCol.ButtonActive, FieldDown),
        (ImGuiCol.Header, Field), (ImGuiCol.HeaderHovered, FieldOver), (ImGuiCol.HeaderActive, FieldDown),
        (ImGuiCol.Tab, Gray(0.13f)), (ImGuiCol.TabHovered, FieldOver), (ImGuiCol.TabActive, FieldDown), (ImGuiCol.TabUnfocused, Gray(0.13f)), (ImGuiCol.TabUnfocusedActive, FieldDown),
        (ImGuiCol.CheckMark, Bright), (ImGuiCol.SliderGrab, Accent), (ImGuiCol.SliderGrabActive, Bright),
        (ImGuiCol.ScrollbarBg, Vector4.Zero), (ImGuiCol.ScrollbarGrab, Gray(0.28f)), (ImGuiCol.ScrollbarGrabHovered, Gray(0.36f)), (ImGuiCol.ScrollbarGrabActive, Gray(0.45f)),
        (ImGuiCol.Separator, Gray(0.24f)), (ImGuiCol.SeparatorHovered, Accent), (ImGuiCol.SeparatorActive, Accent),
        (ImGuiCol.ResizeGrip, Gray(0.28f)), (ImGuiCol.ResizeGripHovered, Accent), (ImGuiCol.ResizeGripActive, Accent),
        (ImGuiCol.TableHeaderBg, Band), (ImGuiCol.TableBorderStrong, Edge), (ImGuiCol.TableBorderLight, Gray(0.24f)), (ImGuiCol.NavHighlight, Accent),
    ];

    private readonly IFontHandle? font, titleFont;
    // Overpass has no Japanese letters: for our texts, and for the names of jobs and statuses in a Japanese game, Dalamud's own font.
    private static bool NoJapanese => Lang.Now != ClientLanguage.Japanese && Plugin.ClientState.ClientLanguage != ClientLanguage.Japanese;
    private IDisposable? pushedFont;
    private bool pushed;
    private IDalamudTextureWrap? logo;
    private int logoSide;

    public Theme()
    {
        var path = Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName ?? "", "Fonts", "Overpass-Bold.ttf");
        // Without the file: Dalamud's own font.
        if (!File.Exists(path))
            return;
        try
        {
            font = Font(path, 1f);
            titleFont = Font(path, 1.45f);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Theme: our font could not be prepared, Dalamud's is used.");
        }
    }

    private static IFontHandle Font(string path, float larger) => Plugin.PluginInterface.UiBuilder.FontAtlas.NewDelegateFontHandle(e => e.OnPreBuild(kit =>
    {
        var size = UiBuilder.DefaultFontSizePx * larger;
        // The letters of Overpass sit high in their line.
        var ours = kit.AddFontFromFile(path, new SafeFontConfig { SizePx = size, GlyphOffset = new Vector2(0f, size * 0.07f), GlyphRanges = [0x20, 0x24F, 0x2010, 0x2044, 0x20AC, 0x20AC, 0x2122, 0x2122, 0] });
        kit.AddGameSymbol(new SafeFontConfig { SizePx = size, MergeFont = ours });
        kit.Font = ours;
    }));

    public void Push()
    {
        if (pushed)
            Pop();
        pushed = true;
        var scale = ImGuiHelpers.GlobalScale;
        foreach (var (part, color) in Colors)
            ImGui.PushStyleColor(part, color);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10, 10) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(7, 4) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8, 6) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 11 * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 1f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        foreach (var rounding in Roundings)
            ImGui.PushStyleVar(rounding, 0f);
        pushedFont = NoJapanese ? font?.Push() : null;
    }

    private static readonly ImGuiStyleVar[] Roundings =
        [ImGuiStyleVar.WindowRounding, ImGuiStyleVar.ChildRounding, ImGuiStyleVar.PopupRounding, ImGuiStyleVar.FrameRounding, ImGuiStyleVar.ScrollbarRounding, ImGuiStyleVar.GrabRounding, ImGuiStyleVar.TabRounding];

    public void Pop()
    {
        if (!pushed)
            return;
        pushed = false;
        pushedFont?.Dispose();
        pushedFont = null;
        ImGui.PopStyleVar(8 + Roundings.Length);
        ImGui.PopStyleColor(Colors.Length);
    }

    public void Dispose()
    {
        logo?.Dispose();
        font?.Dispose();
        titleFont?.Dispose();
    }

    // ---------- Parts ----------

    public void Title(string text, Vector4 color)
    {
        using var large = NoJapanese ? titleFont?.Push() : null;
        ImGui.TextColored(color, Lang.Of(text));
    }

    // The pit, drawn for exactly this size.
    public void Logo(int side)
    {
        if (logo == null || logoSide != side)
        {
            logo?.Dispose();
            logo = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(side, side), PluginIcon.Draw(JobIconStyle.Sign, side, 0, 0, Accent), "N'yar'pit logo");
            logoSide = side;
        }
        var at = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new Vector2(MathF.Round(at.X), MathF.Round(at.Y)));
        ImGui.Image(logo.Handle, new Vector2(side));
    }

    private Vector2 grabbedMouse, grabbedWindow;
    private bool moved;

    // The pit in the middle of this place. True: clicked. Dragging it moves the window it is in.
    public bool LogoButton(string id, int side, Vector2 from, Vector2 size, string tip)
    {
        ImGui.SetCursorScreenPos(from);
        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();
        var mouse = ImGui.GetMousePos();
        if (ImGui.IsItemActivated())
            (grabbedMouse, grabbedWindow, moved) = (mouse, ImGui.GetWindowPos(), false);
        if (ImGui.IsItemActive())
        {
            moved |= Vector2.Distance(mouse, grabbedMouse) > 4f * ImGuiHelpers.GlobalScale;
            if (moved)
                ImGui.SetWindowPos(Snap(grabbedWindow + mouse - grabbedMouse));
        }
        if (hovered)
        {
            ImGui.GetWindowDrawList().AddRectFilled(from + Vector2.One, from + size - Vector2.One, ImGui.GetColorU32(FieldOver));
            if (!ImGui.IsItemActive())
                ImGui.SetTooltip(Lang.Of(tip));
        }
        ImGui.SetCursorScreenPos(from + (size - new Vector2(side)) / 2f);
        Logo(side);
        return clicked && !moved;
    }

    public static void Box(Vector2 from, Vector2 to, Vector4 back, Vector4 border)
    {
        var list = ImGui.GetWindowDrawList();
        list.AddRectFilled(from, to, ImGui.GetColorU32(border));
        list.AddRectFilled(from + Vector2.One, to - Vector2.One, ImGui.GetColorU32(back));
    }

    // The same brackets as on the game's tabs and slots.
    public static void Brackets(Vector2 from, Vector2 to, Vector4 color)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var (length, thick) = (MathF.Round(8 * scale), MathF.Max(1f, MathF.Round(2 * scale)));
        var list = ImGui.GetWindowDrawList();
        var paint = ImGui.GetColorU32(color);
        foreach (var right in (bool[])[false, true])
        {
            foreach (var low in (bool[])[false, true])
            {
                var x = right ? to.X - length : from.X;
                var y = low ? to.Y - thick : from.Y;
                list.AddRectFilled(new Vector2(x, y), new Vector2(x + length, y + thick), paint);
                x = right ? to.X - thick : from.X;
                y = low ? to.Y - length : from.Y;
                list.AddRectFilled(new Vector2(x, y), new Vector2(x + thick, y + length), paint);
            }
        }
    }

    // In the middle of a place of this width; the cursor goes on behind it only with SameLine, like after any text.
    public static void Icon(FontAwesomeIcon icon, Vector4 color, float width)
    {
        using var symbols = ImRaii.PushFont(UiBuilder.IconFont);
        var text = icon.ToIconString();
        var at = ImGui.GetCursorScreenPos();
        var size = ImGui.CalcTextSize(text);
        ImGui.GetWindowDrawList().AddText(new Vector2(MathF.Round(at.X + (width - size.X) / 2f), MathF.Round(at.Y)), ImGui.GetColorU32(color), text);
        ImGui.Dummy(new Vector2(width, size.Y));
    }

    // A flat button with only an icon, as high as a text field.
    public static bool IconButton(string id, FontAwesomeIcon icon, string tip, Vector4 over, bool picked = false)
    {
        var side = ImGui.GetFrameHeight();
        var from = Snap(ImGui.GetCursorScreenPos());
        var clicked = ImGui.InvisibleButton(id, new Vector2(side));
        var hovered = ImGui.IsItemHovered();
        var to = from + new Vector2(MathF.Floor(side));
        Box(from, to, hovered ? FieldOver : Back, Edge);
        if (picked)
            Brackets(from, to, Vector4.One);
        using (var symbols = ImRaii.PushFont(UiBuilder.IconFont))
        {
            var text = icon.ToIconString();
            var size = ImGui.CalcTextSize(text);
            ImGui.GetWindowDrawList().AddText(Snap(from + (to - from - size) / 2f + new Vector2(0.5f)), ImGui.GetColorU32(hovered ? over : picked ? Bright : Text), text);
        }
        if (hovered)
            ImGui.SetTooltip(Lang.Of(tip));
        return clicked;
    }

    public static Vector2 SwitchSize => Snap(new Vector2(30, 15) * ImGuiHelpers.GlobalScale);

    // On or off. Returns true when clicked.
    public static bool Switch(string id, bool on)
    {
        var size = SwitchSize;
        var from = Snap(ImGui.GetCursorScreenPos());
        ImGui.SetCursorScreenPos(from);
        var clicked = ImGui.InvisibleButton(id, size);
        DrawSwitch(from, on, ImGui.IsItemHovered());
        return clicked;
    }

    private static void DrawSwitch(Vector2 from, bool on, bool hovered)
    {
        var size = SwitchSize;
        Box(from, from + size, on ? DarkAccent : Gray(0.07f), hovered ? Dim : Edge);
        var knob = size.Y - 4f;
        var at = from + new Vector2(on ? size.X - 2f - knob : 2f, 2f);
        ImGui.GetWindowDrawList().AddRectFilled(at, at + new Vector2(knob), ImGui.GetColorU32(on ? Bright : Off));
        if (hovered)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
    }

    // A switch with its words behind it, as high as any other line: for what switches a whole part on or off.
    public static bool SwitchLine(string label, bool on)
    {
        label = Lang.Label(label);
        var from = ImGui.GetCursorScreenPos();
        var high = ImGui.GetFrameHeight();
        var (words, width) = WordsOf(label);
        var size = SwitchSize;
        var gap = ImGui.GetStyle().ItemInnerSpacing.X;
        ImGui.AlignTextToFramePadding(); // what follows on the same line stands as high as our words
        var clicked = ImGui.InvisibleButton(label, new Vector2(size.X + (width > 0f ? gap + width : 0f), high));
        DrawSwitch(Snap(from + new Vector2(0f, (high - size.Y) / 2f)), on, ImGui.IsItemHovered());
        ImGui.GetWindowDrawList().AddText(new Vector2(from.X + size.X + gap, from.Y + ImGui.GetStyle().FramePadding.Y), ImGui.GetColorU32(ImGuiCol.Text), words);
        return clicked;
    }

    // ImGui's check box is as high as a text field. Ours is smaller, in the middle of the same height, so that nothing else moves.
    public static bool Check(string label, ref bool value)
    {
        label = Lang.Label(label);
        var from = ImGui.GetCursorScreenPos();
        var high = ImGui.GetFrameHeight();
        var (words, width) = WordsOf(label);
        var side = MathF.Round(high * 0.68f);
        var gap = ImGui.GetStyle().ItemInnerSpacing.X;
        ImGui.AlignTextToFramePadding();
        var clicked = ImGui.InvisibleButton(label, new Vector2(side + (width > 0f ? gap + width : 0f), high));
        var hovered = ImGui.IsItemHovered();
        if (clicked)
            value = !value;
        var box = Snap(from + new Vector2(0f, (high - side) / 2f));
        Box(box, box + new Vector2(side), hovered ? FieldOver : Field, hovered ? Dim : Edge);
        var list = ImGui.GetWindowDrawList();
        if (value)
        {
            var (thick, paint) = (MathF.Max(2f, side * 0.14f), ImGui.GetColorU32(Bright));
            var low = box + new Vector2(side * 0.42f, side * 0.74f);
            list.AddLine(box + new Vector2(side * 0.2f, side * 0.5f), low, paint, thick);
            list.AddLine(low, box + new Vector2(side * 0.8f, side * 0.27f), paint, thick);
        }
        list.AddText(new Vector2(from.X + side + gap, from.Y + ImGui.GetStyle().FramePadding.Y), ImGui.GetColorU32(ImGuiCol.Text), words);
        return clicked;
    }

    // Like in ImGui: what follows ## is only a name for itself.
    private static (string Words, float Width) WordsOf(string label)
    {
        var cut = label.IndexOf("##", StringComparison.Ordinal);
        var words = cut < 0 ? label : label[..cut];
        return (words, words == "" ? 0f : ImGui.CalcTextSize(words).X);
    }

    // A section that folds. ImGui draws it half a margin further to the left than everything else.
    public static bool Fold(string label, ImGuiTreeNodeFlags flags = ImGuiTreeNodeFlags.None)
    {
        var margin = ImGui.GetWindowContentRegionMin().X + ImGui.GetScrollX();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Floor(margin * 0.5f - 1f));
        return ImGui.CollapsingHeader(Lang.Label(label), flags);
    }

    // A tab inside a page: ImGui's, with our line on top of the open one.
    public static bool Tab(string label)
    {
        if (!ImGui.BeginTabItem(Lang.Label(label)))
            return false;
        var from = ImGui.GetItemRectMin();
        ImGui.GetWindowDrawList().AddRectFilled(from, new Vector2(ImGui.GetItemRectMax().X, from.Y + MathF.Round(2 * ImGuiHelpers.GlobalScale)), ImGui.GetColorU32(Accent));
        return true;
    }

    // The line left of what belongs to an open section.
    public static void SideLine(Vector2 from, float bottom)
    {
        var x = MathF.Floor(from.X + ImGui.GetStyle().IndentSpacing * 0.4f);
        if (bottom > from.Y)
            ImGui.GetWindowDrawList().AddRectFilled(new Vector2(x, from.Y), new Vector2(x + 1f, bottom), ImGui.GetColorU32(Gray(0.28f)));
    }

    public static Vector2 Snap(Vector2 at) => new(MathF.Floor(at.X), MathF.Floor(at.Y));

    private static Vector4 Gray(float shade) => new(shade, shade, shade, 1f);

    public static FontAwesomeIcon IconOf(FeatureId id) => id switch
    {
        FeatureId.HotbarRules => FontAwesomeIcon.Magic,
        FeatureId.Trackers => FontAwesomeIcon.Stopwatch,
        FeatureId.Meter => FontAwesomeIcon.ChartBar,
        FeatureId.BossCastbars => FontAwesomeIcon.Dragon,
        FeatureId.MouseoverCast => FontAwesomeIcon.MousePointer,
        FeatureId.UnitFrames => FontAwesomeIcon.Heart,
        FeatureId.Auras => FontAwesomeIcon.HourglassHalf,
        FeatureId.Nameplates => FontAwesomeIcon.Tag,
        FeatureId.Hotbars => FontAwesomeIcon.Th,
        FeatureId.Minimap => FontAwesomeIcon.Compass,
        FeatureId.Chat => FontAwesomeIcon.Comments,
        FeatureId.DutyList => FontAwesomeIcon.ListUl,
        FeatureId.MainScenario => FontAwesomeIcon.BookOpen,
        FeatureId.MainMenu => FontAwesomeIcon.Bars,
        FeatureId.XpBar => FontAwesomeIcon.Star,
        FeatureId.LimitBreak => FontAwesomeIcon.Fire,
        FeatureId.Currency => FontAwesomeIcon.Coins,
        FeatureId.HideElements => FontAwesomeIcon.EyeSlash,
        FeatureId.WindowStyle => FontAwesomeIcon.WindowMaximize,
        FeatureId.Tooltips => FontAwesomeIcon.CommentDots,
        FeatureId.CharacterWindow => FontAwesomeIcon.UserShield,
        FeatureId.Bags => FontAwesomeIcon.ShoppingBag,
        FeatureId.Map => FontAwesomeIcon.Map,
        FeatureId.Duties => FontAwesomeIcon.Dungeon,
        FeatureId.Teleport => FontAwesomeIcon.Gem,
        FeatureId.ClickMenus => FontAwesomeIcon.HandPointer,
        FeatureId.Popups => FontAwesomeIcon.Bell,
        FeatureId.JobIcons => FontAwesomeIcon.Shapes,
        FeatureId.Profiles => FontAwesomeIcon.Save,
        FeatureId.Setup => FontAwesomeIcon.ClipboardList,
        FeatureId.Language => FontAwesomeIcon.Language,
        FeatureId.Characters => FontAwesomeIcon.UserFriends,
        FeatureId.PitButtons => FontAwesomeIcon.Eye,
        FeatureId.ReloadUi => FontAwesomeIcon.SyncAlt,
        FeatureId.AoeMarkers => FontAwesomeIcon.Bullseye,
        FeatureId.PopotoScaler => FontAwesomeIcon.ExpandArrowsAlt,
        _ => FontAwesomeIcon.Circle,
    };
}
