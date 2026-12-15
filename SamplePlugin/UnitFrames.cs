using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using static SamplePlugin.OwnPieces;

namespace SamplePlugin;

// What a unit frame shows.
public readonly record struct UnitValues(string Name, int Level, uint Job, uint Hp, uint MaxHp, uint Mana, uint MaxMana);

// Unit Frames tab: for now the player's own frame, made of our own native pieces. Hiding the game's bars is GameBarsHider.
// Everything runs on the game's main thread (Framework.Update).
public sealed unsafe class UnitFrames : IDisposable
{
    private static readonly string[] WindowNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private const int PicturesPerFrame = 3;

    private sealed class Entry
    {
        public required TrackerNode Node;
        public bool Made;
        public CollisionNode? ClickZone;
        // Back to front.
        public OwnPiece? Border, HealthBack, Health, ManaBack, Mana;
        public (int Height, int Percent) HealthShade, ManaShade;
        public readonly List<OwnText> Texts = [];

        public IEnumerable<OwnPiece> Pieces => new[] { Border, HealthBack, Health, ManaBack, Mana }.OfType<OwnPiece>();
        public bool AnyGone => Pieces.Any(p => p.Gone) || Texts.Exists(t => t.AnyGone);
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly HashSet<string> loggedErrors = [];
    private Entry? player;

    // Not a setting: TrackerMover lets the frame be dragged.
    public bool Unlocked;
    // Ours is on the screen: only then may the game's bars be hidden.
    public bool PlayerShown { get; private set; }
    // The mouse is on it: MouseoverCast then uses the player.
    public bool PlayerHovered { get; private set; }

    public UnitFrames(Plugin plugin)
    {
        this.plugin = plugin;
        // Registered before KamiToolKit's own listeners (made later), so our pieces are gone before the windows are.
        foreach (var name in WindowNames)
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnWindowsClosing);
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindowsClosing);
        Remove();
        texts.Dispose();
    }

    private void OnWindowsClosing(AddonEvent type, AddonArgs args) => Remove();

    private void OnUpdate(IFramework framework)
    {
        var config = plugin.Configuration;
        var frame = config.UnitFramePlayer;
        if (!config.UnitFramesEnabled || !frame.Enabled || plugin.OverlayWindows.Failed || !Plugin.KamiReady || Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            Remove();
            return;
        }

        try
        {
            texts.NewFrame(PicturesPerFrame);
            if (player != null && (player.AnyGone || (player.ClickZone != null) != frame.Clickable))
                Remove();
            PlayerShown = Show(frame, ValuesOf(me));
        }
        catch (Exception ex)
        {
            LogOnce(ex, "Unit frames: update failed.");
            Remove();
        }
    }

    private static UnitValues ValuesOf(IPlayerCharacter me)
    {
        // Gatherers have GP and crafters CP instead of MP. ClassJobCategory: 32 Disciple of the Land, 33 of the Hand.
        var (mana, maxMana) = (me.ClassJob.ValueNullable?.ClassJobCategory.RowId ?? 0) switch
        {
            32 => (me.CurrentGp, me.MaxGp),
            33 => (me.CurrentCp, me.MaxCp),
            _ => (me.CurrentMp, me.MaxMp),
        };
        return new UnitValues(me.Name.TextValue, me.Level, me.ClassJob.RowId, me.CurrentHp, me.MaxHp, mana, maxMana);
    }

    // ---------- Our pieces ----------

    private bool Show(UnitFrame frame, UnitValues values)
    {
        var size = new Vector2(Math.Max(10, frame.Width), Math.Max(8, frame.Height));
        if (player == null)
        {
            player = new Entry { Node = new TrackerNode(OverlayLayer.BehindUserInterface) { Size = size } };
            if (frame.Clickable)
            {
                // Before the window gets our node: it then knows about the click zone.
                var zone = player.ClickZone = new CollisionNode { Size = size, IsVisible = true, ShowClickableCursor = true };
                zone.AddEvent(AtkEventType.MouseOver, () => PlayerHovered = true);
                zone.AddEvent(AtkEventType.MouseOut, () => PlayerHovered = false);
                zone.AddEvent(AtkEventType.MouseClick, OnPlayerClicked);
                zone.AttachNode(player.Node);
            }
            plugin.OverlayWindows.Add(player.Node);
        }

        var entry = player;
        var corner = Trackers.ScreenMiddle + new Vector2(frame.X, frame.Y) - size / 2f;
        corner = new Vector2(MathF.Round(corner.X), MathF.Round(corner.Y));
        if (entry.Node.Position != corner)
            entry.Node.Position = corner;
        if (entry.Node.Size != size)
            entry.Node.Size = size;
        if (entry.ClickZone != null && entry.ClickZone.Size != size)
            entry.ClickZone.Size = size;

        // Attached as soon as KamiToolKit's window is ready.
        var native = (AtkResNode*)entry.Node.Node;
        if (native == null || native->ParentNode == null)
            return false;
        if (!entry.Made)
        {
            entry.Border = Attached(entry);
            entry.HealthBack = Attached(entry);
            entry.Health = Attached(entry);
            entry.ManaBack = Attached(entry);
            entry.Mana = Attached(entry);
            entry.Made = true;
        }

        var places = PlacesOf(frame, size);
        Look(entry.Border!, Vector2.Zero, size, 1f, frame.BorderColor);
        entry.Border!.IsVisible = true;

        var healthColor = frame.UseJobColor ? JobColors.Of(values.Job, frame.JobColorMode) ?? frame.HealthColor : frame.HealthColor;
        entry.HealthShade = Bar(entry.HealthBack!, entry.Health!, places.Health, Part(values.Hp, values.MaxHp), healthColor, frame, true, entry.HealthShade);
        if (places.Mana is { } mana)
            entry.ManaShade = Bar(entry.ManaBack!, entry.Mana!, mana, Part(values.Mana, values.MaxMana), frame.ManaColor, frame, false, entry.ManaShade);
        else
            entry.ManaBack!.IsVisible = entry.Mana!.IsVisible = false;

        LayoutTexts(entry, frame, values, places.Health);
        return true;
    }

    // Only what the player does with the mouse: the same as clicking a name in the game's party list.
    private void OnPlayerClicked(AtkEventListener* listener, AtkEventType type, int param, AtkEvent* atkEvent, AtkEventData* data)
    {
        if (data == null || Plugin.ObjectTable.LocalPlayer is not { } me)
            return;
        switch (data->MouseData.ButtonId)
        {
            case 0:
                Plugin.TargetManager.Target = me;
                break;
            case 1:
                var hud = AgentHUD.Instance();
                if (hud != null)
                    hud->OpenContextMenuFromTarget((GameObject*)me.Address);
                break;
        }
    }

    private static OwnPiece Attached(Entry entry)
    {
        var piece = NewPiece();
        piece.IsVisible = false;
        piece.AttachNode(entry.Node);
        return piece;
    }

    // Left, top, width and height of the bars inside the border.
    public static (Vector4 Health, Vector4? Mana) PlacesOf(UnitFrame frame, Vector2 size)
    {
        var border = Math.Clamp(frame.Border, 0, (int)(MathF.Min(size.X, size.Y) / 3f) - 1);
        var wide = size.X - 2 * border;
        var tall = size.Y - 2 * border;
        var mana = frame.ShowMana ? Math.Clamp(frame.ManaHeight, 1, Math.Max(1, (int)tall - border - 1)) : 0;
        var health = mana > 0 ? tall - border - mana : tall;
        return (new Vector4(border, border, wide, health), mana > 0 ? new Vector4(border, border + health + border, wide, mana) : null);
    }

    // Whole pixels. Never empty while something is left, never full while something is missing.
    public static float FillWidth(float wide, float part)
        => part <= 0f ? 0f : part >= 1f ? wide : Math.Clamp(MathF.Round(wide * part), 1f, MathF.Max(1f, wide - 1f));

    private static (int, int) Bar(OwnPiece back, OwnPiece fill, Vector4 place, float part, Vector4 color, UnitFrame frame, bool lightLine, (int Height, int Percent) shaded)
    {
        var at = new Vector2(place.X, place.Y);
        Look(back, at, new Vector2(place.Z, place.W), 1f, frame.BackColor);
        back.IsVisible = true;

        var wanted = ((int)place.W, Math.Clamp(frame.ShadePercent, 0, 100));
        if (shaded != wanted)
        {
            // A fresh texture: the piece takes it over, and frees the one it had.
            fill.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(ShadeWidth, wanted.Item1), Shade(wanted.Item1, wanted.Item2, lightLine), "N'yar'pit shade"));
            fill.TextureSize = new Vector2(ShadeWidth, wanted.Item1);
        }

        var wide = FillWidth(place.Z, part);
        Look(fill, at, new Vector2(MathF.Max(wide, 0.1f), place.W), 1f, color);
        // Multiply instead of Look's "add", so the shading stays.
        fill.AddColor = Vector3.Zero;
        fill.MultiplyColor = new Vector3(color.X, color.Y, color.Z);
        fill.IsVisible = wide > 0f;
        return wanted;
    }

    public const int ShadeWidth = 4;

    // Grey, a bit darker toward the bottom, with a light line on top: measured on the owner's screenshot. 4 bytes per pixel.
    public static byte[] Shade(int height, int percent, bool lightLine)
    {
        var pixels = new byte[ShadeWidth * height * 4];
        for (var y = 0; y < height; y++)
        {
            var shade = 0.82f - 0.10f * (y + 0.5f) / height;
            if (lightLine && height >= 12)
                shade = y switch { 0 => 0.925f, 1 => 0.914f, 2 => 0.847f, _ => shade };
            var grey = (byte)MathF.Round(255f * (1f + (shade - 1f) * percent / 100f));
            for (var x = 0; x < ShadeWidth; x++)
            {
                var at = (y * ShadeWidth + x) * 4;
                pixels[at] = pixels[at + 1] = pixels[at + 2] = grey;
                pixels[at + 3] = 255;
            }
        }
        return pixels;
    }

    private static float Part(uint value, uint max) => max == 0 ? 0f : Math.Clamp((float)value / max, 0f, 1f);

    // ---------- Texts ----------

    private void LayoutTexts(Entry entry, UnitFrame frame, UnitValues values, Vector4 bar)
    {
        for (var i = 0; i < Math.Max(frame.Texts.Length, entry.Texts.Count); i++)
        {
            var text = i < frame.Texts.Length ? frame.Texts[i] : null;
            var shown = text is { Look.Show: true } ? TextOf(text.Content, values) : "";
            if (shown == "")
            {
                if (i < entry.Texts.Count)
                    entry.Texts[i].Hide();
                continue;
            }

            while (entry.Texts.Count <= i)
            {
                var node = NewText();
                node.KeepsOld = true;
                entry.Texts.Add(node); // first, so it is cleaned up if attaching fails
                node.AttachNode(entry.Node);
            }
            var look = text!.Look;
            var (position, size, alignment) = TextPlace(text, bar);
            texts.Update(entry.Texts[i], position, size, 1f, alignment, shown, look.Size, look.Font, look.Bold, look.Color, look.OutlineColor);
        }
    }

    public static (Vector2 Position, Vector2 Size, AlignmentType Alignment) TextPlace(UnitText text, Vector4 bar)
    {
        var (column, row) = ((int)text.Place % 3, (int)text.Place / 3);
        var tall = text.Look.Size * 2f;
        var inset = column == 1 ? 0 : text.Look.Inset;
        var y = row switch { 0 => 0f, 1 => MathF.Round((bar.W - tall) / 2f), _ => bar.W - tall };
        var alignment = column switch { 0 => AlignmentType.Left, 1 => AlignmentType.Center, _ => AlignmentType.Right };
        return (new Vector2(bar.X + inset + text.X, bar.Y + y + text.Y), new Vector2(MathF.Max(1f, bar.Z - 2 * inset), tall), alignment);
    }

    public static string TextOf(UnitTextContent content, UnitValues v) => content switch
    {
        UnitTextContent.Name => v.Name,
        UnitTextContent.HpPercentAndShort => v.MaxHp == 0 ? "" : $"{Percent(v.Hp, v.MaxHp)}% | {Short(v.Hp)}",
        UnitTextContent.HpPercent => v.MaxHp == 0 ? "" : $"{Percent(v.Hp, v.MaxHp)}%",
        UnitTextContent.HpAmount => v.MaxHp == 0 ? "" : Full(v.Hp),
        UnitTextContent.HpShort => v.MaxHp == 0 ? "" : Short(v.Hp),
        UnitTextContent.ManaAmount => v.MaxMana == 0 ? "" : Full(v.Mana),
        UnitTextContent.ManaPercent => v.MaxMana == 0 ? "" : $"{Percent(v.Mana, v.MaxMana)}%",
        UnitTextContent.Level => $"Lv{v.Level}",
        _ => "",
    };

    // 100 only when full, 0 only when nothing is left.
    private static int Percent(uint value, uint max) => value == 0 ? 0 : value >= max ? 100 : Math.Clamp((int)(100.0 * value / max), 1, 99);

    private static string Full(uint value) => value.ToString("N0", CultureInfo.InvariantCulture);

    // 950, 9.5K, 184K, 1.2M. Never rounded up.
    private static string Short(uint value) => value switch
    {
        < 1_000 => value.ToString(CultureInfo.InvariantCulture),
        < 10_000 => (value / 100 / 10f).ToString("0.#", CultureInfo.InvariantCulture) + "K",
        < 1_000_000 => (value / 1_000).ToString(CultureInfo.InvariantCulture) + "K",
        _ => (value / 100_000 / 10f).ToString("0.0", CultureInfo.InvariantCulture) + "M",
    };

    private void Remove()
    {
        PlayerShown = PlayerHovered = false;
        if (player is not { } entry)
            return;
        player = null;
        try
        {
            // Front to back: our pieces first, then what holds them.
            foreach (var text in entry.Texts)
                text.DisposeAll();
            foreach (var piece in entry.Pieces.Reverse().Where(p => !p.Gone))
                piece.Dispose();
            entry.ClickZone?.Dispose();
            plugin.OverlayWindows.Remove(entry.Node);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "Unit frames: removing the player's frame failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
