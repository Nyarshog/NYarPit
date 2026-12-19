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
    public const float StripHigh = 46f, ArrowWide = 30f, ArrowHigh = 64f;
    public const int NameSize = 12, ServerSize = 9, QuestionSize = 60; // points
    public const float AccountSide = 24f, AccountAway = 7f; // the box with the account number, from the card's top left corner
    public const int AccountSize = 12;
    public const int MinPercent = 50, MaxPercent = 150;
    private const int WaitMs = 1500; // how long the native ones get to appear

    private readonly Plugin plugin;
    private readonly ScreenTexts texts;
    private int first;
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

    // Where the cards are, in whole screen pixels. K: how large everything else is. Arrow: the room for one, with its gap.
    public readonly record struct Row(Vector2 Place, Vector2 Size, Vector2 Card, int Count, float Gap, float Arrow, float K)
    {
        public static Row Of(Vector2 screen, int characters, int percent)
        {
            var part = Math.Clamp(percent, MinPercent, MaxPercent) / 100f;
            var k = Math.Max(0.5f, screen.Y / ScreenHigh) * part;
            var count = Math.Min(Most, characters);
            var high = MathF.Round(screen.Y * High * part);
            var wide = MathF.Round(high * PortraitWide / PortraitHigh);
            var gap = MathF.Round(TitleCards.Gap * k);
            var arrow = characters > Most ? MathF.Round(ArrowWide * k) + gap : 0f;
            var size = new Vector2(count * wide + (count - 1) * gap + 2f * arrow, high);
            return new Row(new Vector2(MathF.Round((screen.X - size.X) / 2f), MathF.Round(screen.Y * Top)), size, new Vector2(wide, high), count, gap, arrow, k);
        }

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
        first = 0;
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
                DrawRow(characters, row.Count, corner, row.Card, row.Gap, row.Arrow, row.K);
        }
        finally
        {
            ImGui.End();
        }
        return true;
    }

    private void DrawRow(KnownCharacter[] characters, int count, Vector2 corner, Vector2 card, float gap, float arrow, float k)
    {
        var look = plugin.Configuration.ReskinWindows;
        var list = ImGui.GetWindowDrawList();
        var last = characters.Length - count;
        if (last > 0 && ImGui.IsWindowHovered() && ImGui.GetIO().MouseWheel is not 0f and var wheel)
            first += wheel > 0f ? -1 : 1;
        first = Math.Clamp(first, 0, last);

        for (var i = 0; i < count; i++)
            Card(characters[first + i], corner + new Vector2(arrow + i * (card.X + gap), 0f));
        if (last > 0)
        {
            Arrow("left", corner.X, -1, first > 0);
            Arrow("right", corner.X + arrow + count * (card.X + gap), 1, first < last);
        }

        void Card(KnownCharacter character, Vector2 at)
        {
            ImGui.SetCursorScreenPos(at);
            if (ImGui.InvisibleButton($"##{character.Id}", card))
                plugin.CharacterSwitcher.StartFromTitle(character);
            var over = ImGui.IsItemHovered();
            if (over)
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);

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

        void Arrow(string id, float x, int by, bool can)
        {
            var size = new Vector2(MathF.Round(ArrowWide * k), MathF.Round(ArrowHigh * k));
            var at = new Vector2(x, MathF.Round(corner.Y + (card.Y - size.Y) / 2f));
            ImGui.SetCursorScreenPos(at);
            if (ImGui.InvisibleButton("##" + id, size) && can)
                first += by; // kept inside the list in the next frame
            var over = can && ImGui.IsItemHovered();
            if (over)
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            list.AddRectFilled(at, at + size, Color(over ? look.Inside.SignColor : look.BorderColor));
            list.AddRectFilled(at + Vector2.One, at + size - Vector2.One, Color(look.BackColor with { W = 1f }));
            var (middle, half) = (at + size / 2f, new Vector2(5f, 9f) * k);
            var color = Color(look.Inside.SignColor with { W = can ? 1f : 0.25f });
            list.AddTriangleFilled(middle + new Vector2(by * half.X, 0f), middle + new Vector2(-by * half.X, -by * half.Y), middle + new Vector2(-by * half.X, by * half.Y), color);
        }
    }

    private static uint Color(Vector4 color) => ImGui.ColorConvertFloat4ToU32(color);
}
