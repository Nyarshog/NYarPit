using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace NYarPit;

// On the title screen: the player's characters as cards, with the portrait of their adventurer plate (PlatePictures), in a row at the top. A click
// logs in with that one (CharacterSwitcher). At most 5 at once, arrows on both sides for more. Same characters and order as in the System menu.
// NativeCards shows them with native pieces; this is the same row drawn by Dalamud, for when that one cannot (KamiToolKit did not start, or the
// game's window is not there).
public sealed class TitleCards : IDisposable
{
    // Shared with NativeCards.
    public const int Most = 5;
    private const float Top = 0.02f, High = 0.235f; // of the screen (the owner's sketch, 2026-12-19)
    private const float PortraitWide = 256f, PortraitHigh = 420f;
    private const float ScreenHigh = 1440f;         // the sizes below are for a screen this high
    private const float Gap = 8f;
    public const float StripHigh = 46f, ArrowWide = 30f, BarHigh = 12f;
    public const int NameSize = 12, ServerSize = 9, QuestionSize = 60; // points
    public const float AccountSide = 24f, AccountAway = 7f; // the box with the account number, from the card's top left corner
    public const int AccountSize = 12;
    public const int MinPercent = 50, MaxPercent = 150;
    private const int WaitMs = 1500; // how long the native ones get to appear

    private readonly Plugin plugin;
    private readonly ScreenTexts texts;
    private readonly CardSlide slide = new();
    private long since;
    private bool shown, logged;

    public TitleCards(Plugin plugin)
    {
        this.plugin = plugin;
        texts = new ScreenTexts(plugin);
        Plugin.PluginInterface.UiBuilder.Draw += Draw;
    }

    public void Dispose()
    {
        Plugin.PluginInterface.UiBuilder.Draw -= Draw;
        texts.Dispose();
    }

    public static string AccountOf(KnownCharacter character) => character.Account < 0 ? "?" : $"{character.Account + 1}";

    // Empty: no cards now.
    public static KnownCharacter[] ToShow(Plugin plugin)
    {
        var config = plugin.Configuration;
        var look = config.MiscCharacters;
        return config.MiscEnabled && look.Enabled && look.TitleCards && plugin.CharacterSwitcher.Progress == null && CharacterSwitcher.OnTitleScreen
            ? plugin.CharacterList.InOrder(look.Sort).Where(c => c.Show).ToArray() : [];
    }

    // Where everything is, in whole screen pixels. View: the room for the cards, between the arrows; those that slide are cut off at its edges.
    // Step: from one card to the next. K: how large everything else is.
    public readonly record struct Row(PixelBox View, Vector2 Card, int Count, int Gap, int ArrowWide, int BarHigh, float K)
    {
        public float Step => Card.X + Gap;
        private bool Slides => ArrowWide > 0;
        public Vector2 Place => new(View.Left - (Slides ? ArrowWide + Gap : 0), View.Top);
        public Vector2 Size => new(View.W + (Slides ? 2 * (ArrowWide + Gap) : 0), View.H + (Slides ? Gap + BarHigh : 0));

        // The scrollbar, as wide as the cards. Only with more characters than places.
        public PixelBox Bar => new(View.Left, View.Bottom + Gap, View.Right, View.Bottom + Gap + BarHigh);

        public static Row Of(Vector2 screen, int characters, int percent)
        {
            var part = Math.Clamp(percent, MinPercent, MaxPercent) / 100f;
            var k = Math.Max(0.5f, screen.Y / ScreenHigh) * part;
            var count = Math.Min(Most, characters);
            var high = (int)MathF.Round(screen.Y * High * part);
            var wide = (int)MathF.Round(high * PortraitWide / PortraitHigh);
            var gap = (int)MathF.Round(TitleCards.Gap * k);
            var all = count * wide + (count - 1) * gap;
            var slides = characters > Most;
            var (left, top) = ((int)MathF.Round((screen.X - all) / 2f), (int)MathF.Round(screen.Y * Top));
            return new Row(new PixelBox(left, top, left + all, top + high), new Vector2(wide, high), count, gap,
                slides ? (int)MathF.Round(TitleCards.ArrowWide * k) : 0, slides ? Math.Max(6, (int)MathF.Round(TitleCards.BarHigh * k)) : 0, k);
        }

        public PixelBox CardOf(int character, float position)
        {
            var left = View.Left + (int)MathF.Round((character - position) * Step);
            return new PixelBox(left, View.Top, left + (int)Card.X, View.Bottom);
        }

        // by: -1 left, 1 right. As high as the cards (owner).
        public PixelBox Arrow(int by)
        {
            var left = by < 0 ? View.Left - Gap - ArrowWide : View.Right + Gap;
            return new PixelBox(left, View.Top, left + ArrowWide, View.Bottom);
        }

        public PixelBox Knob(float position, int characters)
        {
            var bar = Bar;
            var wide = Math.Max(2 * bar.H, bar.W * Count / Math.Max(1, characters));
            var left = bar.Left + (int)MathF.Round((bar.W - wide) * position / Math.Max(1, characters - Count));
            return new PixelBox(left, bar.Top, left + wide, bar.Bottom);
        }

        public bool Contains(Vector2 at) => at.X >= Place.X && at.X < Place.X + Size.X && at.Y >= Place.Y && at.Y < Place.Y + Size.Y;

        // By a window of the game.
        public bool IsCovered
        {
            get
            {
                for (var x = 0f; x < Size.X; x += Size.Y)
                    if (PitButton.IsCovered(Place + new Vector2(x, 0f), Math.Min(Size.Y, Size.X - x)))
                        return true;
                return false;
            }
        }
    }

    private void Draw()
    {
        try
        {
            var characters = ToShow(plugin);
            var now = Environment.TickCount64;
            if (characters.Length == 0 || plugin.NativeCards.Shows)
                since = now;
            if (characters.Length > 0 && now - since > WaitMs && Draw(characters, plugin.Configuration.MiscCharacters))
            {
                if (!shown)
                    Plugin.Log.Information($"TitleCards: {characters.Length} characters, the native cards are not there, drawn by Dalamud.");
                shown = true;
                return;
            }
        }
        catch (Exception ex)
        {
            if (!logged)
                Plugin.Log.Error(ex, "TitleCards failed.");
            logged = true;
        }
        if (shown)
            texts.Forget();
        shown = false;
        slide.Reset();
    }

    // False: a game window is there (its settings), then we are not.
    private bool Draw(KnownCharacter[] characters, CharacterListLook look)
    {
        var view = ImGui.GetMainViewport();
        var row = Row.Of(view.Size, characters.Length, look.CardPercent);
        if (row.IsCovered)
            return false;
        var corner = view.Pos + row.Place;

        ImGui.SetNextWindowViewport(view.ID);
        ImGui.SetNextWindowPos(corner);
        ImGui.SetNextWindowSize(row.Size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        var open = ImGui.Begin("##NYarPitTitleCards", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoDocking);
        ImGui.PopStyleVar(3);
        try
        {
            if (open)
                DrawRow(characters, row, view.Pos);
        }
        finally
        {
            ImGui.End();
        }
        return true;
    }

    private void DrawRow(KnownCharacter[] characters, Row row, Vector2 screen)
    {
        var look = plugin.Configuration.ReskinWindows;
        var list = ImGui.GetWindowDrawList();
        var (card, k) = (row.Card, row.K);
        ImGui.SetCursorScreenPos(screen + row.Place);
        ImGui.InvisibleButton("##row", row.Size); // a click here is not one for the game
        var io = ImGui.GetIO();
        var clicked = slide.Update(row, characters.Length, io.MousePos - screen, ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem), ImGui.IsMouseDown(ImGuiMouseButton.Left), io.MouseWheel);
        if (slide.IsBusy)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

        list.PushClipRect(screen + new Vector2(row.View.Left, row.View.Top), screen + new Vector2(row.View.Right, row.View.Bottom), true);
        for (var i = (int)slide.Position; i < characters.Length && i <= (int)slide.Position + row.Count; i++)
            Card(characters[i], screen + Corner(row.CardOf(i, slide.Position)), i == slide.Over);
        list.PopClipRect();
        if (characters.Length > row.Count)
        {
            Arrow(CardSlide.Left, -1);
            Arrow(CardSlide.Right, 1);
            Box(row.Bar, look.Inside.Color with { W = 1f }, look.BorderColor);
            Box(row.Knob(slide.Position, characters.Length), slide.Over == CardSlide.Bar ? look.Inside.SignColor : look.Inside.LineColor, look.BorderColor);
        }
        if (clicked != CardSlide.None)
            plugin.CharacterSwitcher.StartFromTitle(characters[clicked]);

        static Vector2 Corner(PixelBox box) => new(box.Left, box.Top);

        void Box(PixelBox box, Vector4 back, Vector4 line)
        {
            var (from, to) = (screen + Corner(box), screen + new Vector2(box.Right, box.Bottom));
            list.AddRectFilled(from, to, Color(line));
            list.AddRectFilled(from + Vector2.One, to - Vector2.One, Color(back));
        }

        void Card(KnownCharacter character, Vector2 at, bool over)
        {
            var border = MathF.Round(Math.Max(1f, over ? 2f * k : k));
            var (from, to) = (at + new Vector2(border), at + card - new Vector2(border));
            list.AddRectFilled(at, at + card, Color(over ? look.Inside.SignColor : look.BorderColor));
            list.AddRectFilled(from, to, Color(look.BackColor with { W = 1f }));
            if (plugin.PlatePictures.Of(character.Id) is { } picture)
                list.AddImage(picture.Handle, from, to);
            else if (!plugin.PlatePictures.Has(character.Id))
            {
                var question = texts.Of("?", QuestionSize, look.Inside.SignColor);
                ScreenTexts.Put(list, question, at.X + (card.X - question.Width * k) / 2f, at.Y + (card.Y - StripHigh * k) / 2f, k);
            }

            if (plugin.CharacterList.ManyAccounts)
            {
                var side = new Vector2(MathF.Round(AccountSide * k));
                var badge = at + new Vector2(MathF.Round(AccountAway * k));
                list.AddRectFilled(badge, badge + side, Color(look.Inside.BorderColor));
                list.AddRectFilled(badge + Vector2.One, badge + side - Vector2.One, Color(look.Inside.Color with { W = 1f }));
                var number = texts.Of(AccountOf(character), AccountSize, Vector4.One);
                ScreenTexts.Put(list, number, badge.X + (side.X - number.Width * k) / 2f, badge.Y + side.Y / 2f, k);
            }

            // The name in white on a dark strip, the server below it. Smaller if it would not fit.
            var strip = MathF.Round(StripHigh * k);
            list.AddRectFilled(new Vector2(from.X, to.Y - strip), to, Color(new Vector4(0f, 0f, 0f, 0.72f)));
            Line(texts.Of(character.Name, NameSize, Vector4.One), to.Y - strip * 0.66f);
            Line(texts.Of(CharacterList.WorldOf(character.Home).Name, ServerSize, PitButtonLook.Green), to.Y - strip * 0.25f);

            void Line(ScreenTexts.Text text, float y)
            {
                var fit = Math.Min(k, (card.X - 12f * k) / Math.Max(1f, text.Width));
                ScreenTexts.Put(list, text, at.X + (card.X - text.Width * fit) / 2f, y, fit);
            }
        }

        void Arrow(int id, int by)
        {
            var (box, can) = (row.Arrow(by), slide.Can(by, row, characters.Length));
            Box(box, look.BackColor with { W = 1f }, slide.Over == id ? look.Inside.SignColor : look.BorderColor);
            var (middle, half) = (screen + Corner(box) + new Vector2(box.W, box.H) / 2f, new Vector2(5f, 9f) * k);
            var color = Color(look.Inside.SignColor with { W = can ? 1f : 0.25f });
            list.AddTriangleFilled(middle + new Vector2(by * half.X, 0f), middle + new Vector2(-by * half.X, -by * half.Y), middle + new Vector2(-by * half.X, by * half.Y), color);
        }
    }

    private static uint Color(Vector4 color) => ImGui.ColorConvertFloat4ToU32(color);
}
