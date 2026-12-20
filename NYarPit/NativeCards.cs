using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Addon.Events;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;

namespace NYarPit;

// The cards of TitleCards with native pieces, in the same window of the game as NativeProgress (_ScreenText), and only on the title screen.
// Removed when the title screen is left, when the game changes its scene and in the window's PreFinalize. Writes nothing to the game's own pieces.
// That window never sees the mouse (tried 2026-12-19): the place of the mouse is compared with the cards here, and Dalamud shows the hand.
// Where this cannot be shown, TitleCards draws the cards with Dalamud.
public sealed unsafe class NativeCards : IDisposable
{
    private const string Name = "_ScreenText";
    private const int CardIds = TitleCards.Most + 2; // more than can be seen at once, so that a card keeps its pieces while it slides

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly SkinBoxes boxes, cards; // arrows and scrollbar; the cards, inside view
    private readonly CardSlide slide = new();
    private OwnHolder? view; // the game cuts off what is outside of it

    private readonly Dictionary<(ulong Id, int W, int H), Task<byte[]?>> portraits = [];
    private readonly Dictionary<(string Words, int Size), int> fitting = []; // the size at which a text that is too wide fits
    private nint window; // the one ours are in
    private int scene = -1;
    private bool hand, failed;

    public NativeCards(Plugin plugin)
    {
        this.plugin = plugin;
        boxes = new SkinBoxes(texts);
        cards = new SkinBoxes(texts);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, Name, OnClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        Remove("stopped");
        texts.Dispose();
    }

    public bool Shows => window != 0;

    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (args.Addon.Address == window)
            Remove("the game takes the window apart");
    }

    private void OnUpdate(IFramework framework)
    {
        if (failed)
            return;
        using var measured = SpeedTest.Of("NativeCards.OnUpdate");
        try
        {
            var module = RaptureAtkModule.Instance();
            var current = module == null ? -1 : (int)module->UIScene;
            if (current != scene)
                Remove("the scene changes");
            scene = current;

            var characters = TitleCards.ToShow(plugin);
            if (characters.Length == 0)
            {
                Remove("not on the title screen");
                slide.Reset();
                if (Plugin.ClientState.IsLoggedIn)
                    portraits.Clear(); // a plate may be saved again
                return;
            }
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(Name).Address;
            if (window != 0 && window != (nint)addon)
                Remove("another window");
            if (!Plugin.KamiReady || module == null || !module->IsUIReady(false) || addon == null || !addon->IsReady || !addon->IsVisible
                || addon->RootNode == null || !addon->RootNode->IsVisible() || addon->RootNode->Color.A < 255 || CopiedLines.Unsafe(addon))
            {
                Remove("not now");
                return;
            }
            if (PixelSpace.Of(addon->RootNode) is not { } at)
                return;
            var screen = AtkStage.Instance()->ScreenSize;
            var row = TitleCards.Row.Of(new Vector2(screen.Width, screen.Height), characters.Length, plugin.Configuration.MiscCharacters.CardPercent);
            if (row.IsCovered)
            {
                Remove("a game window is there");
                return;
            }
            if (window == 0)
                Plugin.Log.Information($"NativeCards: {characters.Length} characters, in {Name}.");
            window = (nint)addon;
            texts.NewFrame(12);
            var clicked = Draw(addon->RootNode, at, row, characters);
            if (clicked != null)
                plugin.CharacterSwitcher.StartFromTitle(clicked); // the cards go in the next frame
        }
        catch (Exception ex)
        {
            failed = true;
            Plugin.Log.Error(ex, "NativeCards failed, the cards are drawn by Dalamud from now on.");
            Remove("failed");
        }
    }

    // The character whose card was clicked.
    private KnownCharacter? Draw(AtkResNode* root, PixelSpace at, TitleCards.Row row, KnownCharacter[] characters)
    {
        var (mouse, down, wheel) = Mouse();
        // Not through a window of Dalamud that lies over the cards.
        var clicked = slide.Update(row, characters.Length, mouse, !ImGui.GetIO().WantCaptureMouse, down, wheel);
        if (down != wasDown)
            Plugin.Log.Information($"NativeCards: mouse {(down ? "down" : "up")} at {mouse.X:0},{mouse.Y:0}, {slide}{(down ? "" : $", moved {moved}, pushed {pushed}")}.");
        wasDown = down;
        Hand(slide.IsBusy);

        var look = plugin.Configuration.ReskinWindows;
        if (view is null or { Gone: true })
        {
            view = new OwnHolder { IsVisible = true }; // first, so it is cleaned up if attaching fails
            view.AddNodeFlags(NodeFlags.Clip);
            view.AttachNode(root, NodePosition.AsLastChild);
        }
        // As OwnPieces.Fit: one unit inside it is one pixel of the screen.
        view.Position = at.In(row.View.Left, row.View.Top);
        view.Size = new Vector2(row.View.W, row.View.H);
        view.Scale = Vector2.One / at.Scale;
        var inside = new PixelSpace(new Vector2(row.View.Left, row.View.Top), Vector2.One);
        cards.Begin((AtkResNode*)view.Node, true);
        for (var i = (int)slide.Position; i < characters.Length && i <= (int)slide.Position + row.Count; i++)
            Card(inside, row, i % CardIds, row.CardOf(i, slide.Position), characters[i], i == slide.Over, look);
        cards.End();

        boxes.Begin(root, NodePosition.AsLastChild);
        if (characters.Length > row.Count)
        {
            Arrow(at, row, -1, slide.Can(-1, row, characters.Length), slide.Over == CardSlide.Left, look);
            Arrow(at, row, 1, slide.Can(1, row, characters.Length), slide.Over == CardSlide.Right, look);
            boxes.Box(at, "bar", row.Bar, 1, look.Inside.Color with { W = 1f }, look.BorderColor);
            boxes.Box(at, "knob", row.Knob(slide.Position, characters.Length), 1, slide.Over == CardSlide.Bar ? look.Inside.SignColor : look.Inside.LineColor, look.BorderColor);
        }
        boxes.End();
        return clicked == CardSlide.None ? null : characters[clicked];
    }

    private bool wasDown;
    private int lastX, moved, pushed; // while the button is down: how far the cursor went, and how far the mouse itself

    // While the button is down next to its own pieces, the game may hold the cursor in its place (as when turning the camera). Then how far the mouse was pushed counts.
    private (Vector2 At, bool Down, float Wheel) Mouse()
    {
        ref var cursor = ref UIInputData.Instance()->CursorInputs;
        var down = (cursor.MouseButtonHeldFlags & MouseButtonFlags.LBUTTON) != 0 || ImGui.IsMouseDown(ImGuiMouseButton.Left);
        if (down && wasDown)
            (moved, pushed) = (moved + cursor.PositionX - lastX, pushed + cursor.DeltaX);
        else if (down)
            (moved, pushed) = (0, 0);
        lastX = cursor.PositionX;
        return (new Vector2(cursor.PositionX + (down && moved == 0 ? pushed : 0), cursor.PositionY), down, cursor.MouseWheel);
    }

    // Dalamud keeps the cursor like this until told otherwise.
    private void Hand(bool show)
    {
        if (hand == show)
            return;
        hand = show;
        if (show)
            Plugin.AddonEventManager.SetCursor(AddonCursorType.Clickable);
        else
            Plugin.AddonEventManager.ResetCursor();
    }

    private void Card(PixelSpace at, TitleCards.Row row, int index, PixelBox box, KnownCharacter character, bool over, WindowLook look)
    {
        var k = row.K;
        var (w, h) = (box.W, box.H);
        var border = (int)MathF.Round(Math.Max(1f, over ? 2f * k : k));
        var strip = (int)MathF.Round(TitleCards.StripHigh * k);
        var (line, back) = (over ? look.Inside.SignColor : look.BorderColor, look.BackColor with { W = 1f });
        var portrait = PortraitOf(character.Id, w, h);
        cards.Picture(at, "card" + index, box, (character.Id, portrait != null, new Vector4(w, h, border, strip), line, back),
            () => DrawCard(portrait, w, h, border, strip, line, back), PixelTint.None, false);

        // The number of the service account, only with more than one, like in the System menu. "?": not known yet, then the game asks.
        if (plugin.CharacterList.ManyAccounts)
        {
            var (side, away) = ((int)MathF.Round(TitleCards.AccountSide * k), (int)MathF.Round(TitleCards.AccountAway * k));
            var badge = new PixelBox(box.Left + away, box.Top + away, box.Left + away + side, box.Top + away + side);
            cards.Box(at, "account box" + index, badge, 1, look.Inside.Color with { W = 1f }, look.Inside.BorderColor);
            cards.Label(at, "account" + index, TitleCards.AccountOf(character), badge, (int)MathF.Round(TitleCards.AccountSize * k), look.Inside.Font, true, Vector4.One,
                PixelTint.None, 0f, AlignmentType.Center);
        }

        var middle = box.Left + w / 2;
        if (!plugin.PlatePictures.Has(character.Id))
            Text("question", "?", TitleCards.QuestionSize, look.Inside.SignColor, box.Top + (h - strip) / 2);
        // The name in white on the dark strip, the server below it. Smaller if it would not fit.
        var bottom = box.Bottom - border;
        Text("name", character.Name, TitleCards.NameSize, Vector4.One, bottom - (int)MathF.Round(strip * 0.66f));
        Text("server", CharacterList.WorldOf(character.Home).Name, TitleCards.ServerSize, PitButtonLook.Green, bottom - (int)MathF.Round(strip * 0.25f));

        void Text(string id, string words, int points, Vector4 color, int y)
        {
            var normal = (int)MathF.Round(points * k);
            var size = fitting.GetValueOrDefault((words, normal), normal);
            var half = (int)MathF.Round(points * 1.5f * k) + 4;
            // A box far wider than the card: SkinBoxes would cut the text off with dots.
            var width = cards.Label(at, id + index, words, new PixelBox(middle - 2000, y - half, middle + 2000, y + half), size, look.Inside.Font, look.Inside.Bold, color,
                PixelTint.None, 0f, AlignmentType.Center) * at.Scale.X;
            var most = w - 12f * k;
            if (width > most && size > 6)
                fitting[(words, normal)] = Math.Max(6, Math.Min(size - 1, (int)(size * most / width)));
        }
    }

    private void Arrow(PixelSpace at, TitleCards.Row row, int by, bool can, bool over, WindowLook look)
    {
        var (box, k) = (row.Arrow(by), row.K);
        var (w, h) = (box.W, box.H);
        var (line, back, sign) = (over ? look.Inside.SignColor : look.BorderColor, look.BackColor with { W = 1f }, look.Inside.SignColor with { W = can ? 1f : 0.25f });
        boxes.Picture(at, "arrow" + by, box, (w, h, k, line, back, sign), () => DrawArrow(w, h, k, by, line, back, sign), PixelTint.None, false);
    }

    private void Remove(string why)
    {
        if (window == 0)
            return;
        window = 0;
        slide.LetGo();
        Plugin.Log.Information($"NativeCards: removed, {why}.");
        try
        {
            Hand(false);
        }
        catch (Exception ex)
        {
            failed = true;
            Plugin.Log.Error(ex, "NativeCards: the normal cursor could not be put back.");
        }
        try
        {
            boxes.PutBack(null); // hides no game pieces
            cards.PutBack(null);
            if (view is { Gone: false })
                view.Dispose();
            view = null;
        }
        catch (Exception ex)
        {
            failed = true;
            Plugin.Log.Error(ex, "NativeCards: removing the cards failed.");
        }
    }

    // ---------- Pictures (no game access) ----------

    // As large as the card, 4 bytes per pixel (red, green, blue, alpha). Null: not saved, or not read yet.
    private byte[]? PortraitOf(ulong id, int w, int h)
    {
        if (!plugin.PlatePictures.Has(id))
            return null;
        if (!portraits.TryGetValue((id, w, h), out var reading))
        {
            var (file, back) = (plugin.PlatePictures.FileOf(id), plugin.Configuration.ReskinWindows.BackColor);
            portraits[(id, w, h)] = reading = Task.Run(() => ReadPortrait(file, w, h, back));
        }
        return reading.IsCompletedSuccessfully ? reading.Result : null;
    }

    private static byte[]? ReadPortrait(string file, int w, int h, Vector4 back)
    {
        try
        {
            using var saved = new MemoryStream(File.ReadAllBytes(file)); // the file itself stays free
            using var picture = new Bitmap(saved);
            using var card = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(card))
            using (var edges = new ImageAttributes())
            {
                var color = Vector4.Clamp(back, Vector4.Zero, Vector4.One) * 255f;
                g.Clear(Color.FromArgb(255, (int)color.X, (int)color.Y, (int)color.Z));
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                edges.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY); // else the edges mix with nothing
                g.DrawImage(picture, new Rectangle(0, 0, w, h), 0, 0, picture.Width, picture.Height, GraphicsUnit.Pixel, edges);
            }
            var pixels = new byte[w * h * 4];
            var data = card.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (var y = 0; y < h; y++)
                    Marshal.Copy(data.Scan0 + y * data.Stride, pixels, y * w * 4, w * 4);
            }
            finally
            {
                card.UnlockBits(data);
            }
            for (var i = 0; i < pixels.Length; i += 4)
                (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            return pixels;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "NativeCards: a saved plate could not be read.");
            return null;
        }
    }

    private static byte[] DrawCard(byte[]? portrait, int w, int h, int border, int strip, Vector4 line, Vector4 back)
    {
        var pixels = HotbarReskin.DrawSlot(w, h, border, line, back);
        for (var y = border; y < h - border; y++)
            for (var x = border; x < w - border; x++)
            {
                var at = (y * w + x) * 4;
                var light = y >= h - border - strip ? 1f - 0.72f : 1f;
                for (var c = 0; c < 3; c++)
                    pixels[at + c] = (byte)MathF.Round((portrait ?? pixels)[at + c] * light);
            }
        return pixels;
    }

    private static byte[] DrawArrow(int w, int h, float k, int by, Vector4 line, Vector4 back, Vector4 sign)
    {
        var pixels = HotbarReskin.DrawSlot(w, h, 1, line, back);
        var (halfW, halfH) = (5f * k, 9f * k);
        const int fine = 4; // smooth edges: 4 x 4 points in every pixel
        for (var y = 1; y < h - 1; y++)
            for (var x = 1; x < w - 1; x++)
            {
                var inside = 0;
                for (var p = 0; p < fine * fine; p++)
                {
                    // 0 at the flat side, 1 at the point
                    var along = ((x + (p % fine + 0.5f) / fine - w / 2f) * by + halfW) / (2f * halfW);
                    var aside = MathF.Abs(y + (p / fine + 0.5f) / fine - h / 2f);
                    if (along is >= 0f and <= 1f && aside <= halfH * (1f - along))
                        inside++;
                }
                if (inside == 0)
                    continue;
                var (at, much) = ((y * w + x) * 4, sign.W * inside / (fine * fine));
                for (var c = 0; c < 3; c++)
                    pixels[at + c] = (byte)Math.Clamp(MathF.Round(pixels[at + c] * (1f - much) + sign[c] * 255f * much), 0f, 255f);
            }
        return pixels;
    }
}
