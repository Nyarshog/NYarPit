using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;

namespace SamplePlugin;

// Nameplates: our own HP bar, and the "Simple nameplate" (rectangle + name left + level right + icon left of it),
// inside every nameplate where the game shows its HP bar.
//
// Our pieces (KamiToolKit nodes) are attached BESIDE the game's pieces (after the click zone Collision #11, never
// inside it). Plates are reused by the game for other characters, so our pieces stay on the plate and read whoever
// owns the plate right now (owner and icon from Dalamud's nameplate service, via NameplateInspector).
//
// Writes to the game, all in the NamePlate PreDraw (like CostHider), originals remembered per piece (re-remembered if
// the game writes new values) and written back when switched off and in Dispose (main thread):
// - "Hide the game's HP bar" and Simple nameplate: ONLY the color alpha of the bar background (#8), fill (#6), container (#7).
// - Simple nameplate: ONLY the color alpha of the name text (#3) and name icon (#4).
// - No distance fade: only OUR pieces' drawn alpha (Alpha_2), in PostUpdate.
// - Simple nameplate: position, size and on-screen spot (ScreenX/Y) of the click zone (Collision #11), set to our rectangle, in the NamePlate PostUpdate.
// Our own text and icon pieces, with a way to see if the game already destroyed them (like OwnPiece).
public class OwnText : TextNode
{
    // What it shows now, and how wide that is (measured when it changes).
    public string Shown = "";
    public float ShownWidth;

    // Bold: extra copies of this text (made the first time bold is used, then kept). The game's own Bold flag did nothing
    // (owner, 2026-12-15).
    public OwnText[] Copies = System.Array.Empty<OwnText>();

    public bool AnyGone => Gone || System.Array.Exists(Copies, c => c.Gone);

    public void Hide()
    {
        if (!Gone)
            IsVisible = false;
        HideCopies();
    }

    public void HideCopies()
    {
        foreach (var copy in Copies)
        {
            if (!copy.Gone)
                copy.IsVisible = false;
        }
    }

    public void DisposeAll()
    {
        foreach (var copy in Copies)
        {
            if (!copy.Gone)
                copy.Dispose();
        }
        Copies = System.Array.Empty<OwnText>();
        if (!Gone)
            Dispose();
    }
    public bool Gone => IsDisposed;
}

public class OwnIcon : IconImageNode
{
    public bool Gone => IsDisposed;
}

public unsafe class NameplateBars : IDisposable
{
    private readonly Plugin plugin;

    private sealed class PlateBar
    {
        public OwnPiece? Back;
        public OwnPiece? Fill;
        public OwnIcon? Icon;
        // Nameplate: left and right text. Text only: name (with FC tag) and title.
        public OwnText? TextA;
        public OwnText? TextB;
        public bool SimpleShown;

        // Our size correction for this plate (1 / plate scale) and the point everything is placed around, in plate units.
        public float K = 1f;
        public Vector2 Center;

        // The point the game scales the plate around (bottom middle), in plate units. Our size correction uses it too, so
        // ours keeps its distance from the character's head whatever the plate scale.
        public Vector2 Pivot;

        // The click zone: its middle from the center, and its size (before the size correction).
        public Vector2 ZoneOffset;
        public Vector2 ZoneSize;

        // The settings of the kind of character that owns the plate right now.
        public NameplateStyle Style = new();
    }

    private readonly record struct SavedZone(float X, float Y, ushort W, ushort H);

    // Plate address -> our pieces on it.
    private readonly Dictionary<nint, PlateBar> bars = new();

    // Game piece address -> its original color alpha (only while we hide it).
    private readonly Dictionary<nint, byte> hiddenAlpha = new();

    // Click zone address -> the game's own place and size (only while we change it), and what we set.
    private readonly Dictionary<nint, (SavedZone Game, SavedZone Ours)> movedZones = new();

    private bool loggedUpdateError, loggedDrawError, loggedZoneError;

    public NameplateBars(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += OnUpdate;
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, "NamePlate", OnPreDraw);
        Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, "NamePlate", OnPostUpdate);
    }

    private Configuration Config => plugin.Configuration;
    // Nameplates tab "Replace the game's nameplates" (the whole Nameplates module).
    private bool BarOn => Config.NameplateSimple;

    // Only guards against dividing by (almost) zero. It used to be 0.70, the smallest scale measured on one dummy, but
    // other plates go lower at normal distances (0.63 in a PvP dump, about 0.50 on dummies in a screenshot), so ours shrank.
    private const float SmallestScale = 0.05f;

    // ---------- Our own pieces (Framework.Update, main thread) ----------

    private void OnUpdate(IFramework framework)
    {
        try
        {
            if (!BarOn || !Plugin.KamiReady)
            {
                RemoveAll("switched off");
                return;
            }

            var addon = (AddonNamePlate*)Plugin.GameGui.GetAddonByName("NamePlate").Address;
            if (addon == null || addon->NamePlateObjectArray == null)
            {
                RemoveAll("no NamePlate window");
                return;
            }

            for (var i = 0; i < AddonNamePlate.NumNamePlateObjects; i++)
            {
                var plate = &addon->NamePlateObjectArray[i];
                UpdatePlate((nint)plate, plate);
            }
        }
        catch (Exception ex)
        {
            if (!loggedUpdateError)
            {
                loggedUpdateError = true;
                Plugin.Log.Error(ex, "NameplateBars: update failed.");
            }
        }
    }

    private void UpdatePlate(nint key, AddonNamePlate.NamePlateObject* plate)
    {
        var gameBack = (AtkResNode*)plate->GaugeBackground;
        var gameName = (AtkResNode*)plate->NameText;
        var hasBar = gameBack != null && gameBack->IsVisible();
        var hasName = gameName != null && gameName->IsVisible();
        var show = plate->IsVisible && (hasBar || hasName);

        IBattleChara? owner = null;
        if (show)
        {
            var id = plugin.NameplateInspector.OwnerOf(key);
            owner = id == 0 ? null : Plugin.ObjectTable.SearchById(id) as IBattleChara;
            show = owner != null && owner.MaxHp > 0;
        }

        // Which kind of nameplate this is, and that kind's settings. Kind switched off: the game's own nameplate stays.
        NameplateStyle? style = null;
        if (show)
        {
            style = Config.NameplateStyleOf(NameplateTypes.Of(plate->NamePlateKind, plate->UseAttackCursor, owner!));
            // Nameplate only where the game shows an HP bar; Text only also where it shows just a name.
            show = style.Enabled && (hasBar || style.Mode == NameplateMode.TextOnly);
        }

        bars.TryGetValue(key, out var bar);
        if (!show)
        {
            if (bar != null)
                HideOurs(bar);
            return;
        }

        if (bar == null || IsBroken(bar))
        {
            if (bar != null)
                DisposeBar(bar);
            bar = CreateBar(plate);
            if (bar == null)
                return;
            bars[key] = bar;
        }

        bar.Style = style!;
        bar.SimpleShown = true;

        // The game scales the whole plate with distance (seen 0.77 to 1.26). To keep ours the same size, each of our
        // pieces gets scale k = 1 / plate scale, and is placed around a center c (which still follows the plate).
        // On screen: plate scale x k = 1, so sizes stay as set.
        // The plate scale used here is last frame's; FixDrawnSize redoes it right after the game's update.
        var plateScale = plate->RootComponentNode != null ? ((AtkResNode*)plate->RootComponentNode)->ScaleX : 1f;
        bar.K = style!.IsFixedSize() ? 1f / MathF.Max(SmallestScale, plateScale) : 1f;
        bar.Pivot = PivotOf((AtkResNode*)plate->RootComponentNode);

        if (style.Mode == NameplateMode.TextOnly)
            LayoutTextOnly(key, bar, owner!, style.TextOnly);
        else
            LayoutNameplate(key, bar, owner!, style);
    }

    // The game's own scaling point of the plate. Dumps: (144,112), the bottom middle (root screen = pos + origin x (1 - scale)).
    private static Vector2 PivotOf(AtkResNode* root)
        => root != null && (root->OriginX != 0f || root->OriginY != 0f) ? new Vector2(root->OriginX, root->OriginY) : new Vector2(144f, 112f);

    // Nameplate: healthbar, left and right text inside it, icon where it is anchored.
    private void LayoutNameplate(nint key, PlateBar bar, IBattleChara owner, NameplateStyle style)
    {
        var w = Math.Max(1, style.Width);
        var h = Math.Max(1, style.Height);
        var pad = Math.Clamp(style.Padding, 0, Math.Min(w, h) / 2);
        var hp = Math.Clamp(owner.CurrentHp / (float)owner.MaxHp, 0f, 1f);
        var k = bar.K;
        var c = Place(bar.Pivot, k, style.X + w / 2f - bar.Pivot.X, style.Y + h / 2f - bar.Pivot.Y);
        bar.Center = c;
        bar.ZoneOffset = Vector2.Zero;
        bar.ZoneSize = new Vector2(w, h);

        Look(bar.Back!, Place(c, k, -w / 2f, -h / 2f), new Vector2(w, h), k, style.BackColor);
        var fillWidth = (w - 2 * pad) * hp;
        Look(bar.Fill!, Place(c, k, -w / 2f + pad, -h / 2f + pad), new Vector2(MathF.Max(0f, fillWidth), h - 2 * pad), k, FillColor(owner, style));
        bar.Back!.IsVisible = true;
        bar.Fill!.IsVisible = fillWidth >= 0.5f;

        // An icon on the outer side of a text takes the text's place at the edge: the text moves over to make room.
        var icon = style.Icon;
        var iconId = icon.Show ? plugin.NameplateInspector.IconOf(key) : 0;
        var iconSize = MathF.Max(1f, MathF.Round(h * icon.ScalePercent / 100f));
        var room = iconSize + NameplateStyle.BaseIconGap;
        var left = -w / 2f + style.LeftText.Inset;
        var right = w / 2f - style.RightText.Inset;
        var leftStart = left + (iconId > 0 && style.LeftText.Show && icon.Anchor == NameplateIconAnchor.LeftTextLeft ? room : 0f);
        var rightEnd = right - (iconId > 0 && style.RightText.Show && icon.Anchor == NameplateIconAnchor.RightTextRight ? room : 0f);

        var leftWidth = BarText(bar.TextA!, style.LeftText, owner, Place(c, k, leftStart, -h / 2f), new Vector2(MathF.Max(1f, w / 2f - leftStart), h), k, AlignmentType.Left);
        var rightWidth = BarText(bar.TextB!, style.RightText, owner, Place(c, k, -w / 2f, -h / 2f), new Vector2(MathF.Max(1f, rightEnd + w / 2f), h), k, AlignmentType.Right);

        var iconX = icon.Anchor switch
        {
            NameplateIconAnchor.BarRight => w / 2f + NameplateStyle.BaseIconGap,
            NameplateIconAnchor.LeftTextLeft => left,
            NameplateIconAnchor.LeftTextRight => leftStart + leftWidth + NameplateStyle.BaseIconGap,
            NameplateIconAnchor.RightTextLeft => rightEnd - rightWidth - room,
            NameplateIconAnchor.RightTextRight => right - iconSize,
            _ => -w / 2f - room,
        };
        UpdateIcon(bar.Icon!, iconId, Place(c, k, iconX + icon.X, -iconSize / 2f + icon.Y), iconSize, k);
    }

    // Text only: the name (with FC tag) centered on X/Y, the title above or below it like the game, the icon beside the name.
    private void LayoutTextOnly(nint key, PlateBar bar, IBattleChara owner, NameplateTextOnly style)
    {
        bar.Back!.IsVisible = bar.Fill!.IsVisible = false;

        var k = bar.K;
        var c = Place(bar.Pivot, k, style.X - bar.Pivot.X, style.Y - bar.Pivot.Y);
        bar.Center = c;

        var isPlayer = owner is IPlayerCharacter;
        var name = ShortName(owner.Name.TextValue, style.ShortenNames, style.ShortenOver);
        var tag = style.ShowTag && isPlayer ? plugin.NameplateInspector.TagOf(key) : "";
        if (tag != "")
            name = style.TagBefore ? $"{tag} {name}" : $"{name} {tag}";

        var color = isPlayer && style.UseJobColor ? JobColors.Of(owner.ClassJob.RowId, style.JobColorMode) ?? style.Color : style.Color;
        var line = MathF.Round(Math.Clamp(style.Size, 6, 64) * 1.4f);
        const float Box = 600f; // wide enough for any name; the text is centered in it
        var nameWidth = UpdateText(bar.TextA!, Place(c, k, -Box / 2f, -line / 2f), new Vector2(Box, line), k, AlignmentType.Center, name, style.Size, style.Font, style.Bold, color, style.OutlineColor);

        // Around everything shown: this becomes the click zone.
        var min = new Vector2(-nameWidth / 2f, -line / 2f);
        var max = -min;

        var title = style.ShowTitle ? plugin.NameplateInspector.TitleOf(key) : ("", false);
        if (title.Item1 != "")
        {
            var titleTop = title.Item2 ? -line * 1.5f : line / 2f;
            var titleWidth = UpdateText(bar.TextB!, Place(c, k, -Box / 2f, titleTop), new Vector2(Box, line), k, AlignmentType.Center, ForFont(title.Item1, style.Font), style.Size, style.Font, style.Bold, color, style.OutlineColor);
            min = Vector2.Min(min, new Vector2(-titleWidth / 2f, titleTop));
            max = Vector2.Max(max, new Vector2(titleWidth / 2f, titleTop + line));
        }
        else
        {
            bar.TextB!.Hide();
        }

        var iconId = style.ShowIcon ? plugin.NameplateInspector.IconOf(key) : 0;
        var iconX = style.IconAfter ? nameWidth / 2f + NameplateStyle.BaseIconGap : -nameWidth / 2f - NameplateStyle.BaseIconGap - line;
        UpdateIcon(bar.Icon!, iconId, Place(c, k, iconX, -line / 2f), line, k);
        if (iconId > 0)
        {
            min.X = MathF.Min(min.X, iconX);
            max.X = MathF.Max(max.X, iconX + line);
        }

        bar.ZoneOffset = (min + max) / 2f;
        bar.ZoneSize = max - min;
    }

    private static void UpdateIcon(OwnIcon node, int iconId, Vector2 position, float size, float k)
    {
        if (iconId <= 0)
        {
            node.IsVisible = false;
            return;
        }

        if (node.IconId != (uint)iconId)
            node.IconId = (uint)iconId;
        if (node.Position != position)
            node.Position = position;
        if (node.Size != new Vector2(size, size))
            node.Size = new Vector2(size, size);
        if (node.Scale != new Vector2(k, k))
            node.Scale = new Vector2(k, k);
        node.IsVisible = true;
    }

    // Left or right text of the healthbar. Returns its width (0 when off).
    private static float BarText(OwnText node, NameplateText text, IBattleChara owner, Vector2 position, Vector2 size, float k, AlignmentType alignment)
    {
        if (!text.Show)
        {
            node.Hide();
            return 0f;
        }

        var shown = text.Content switch
        {
            NameplateTextContent.Level => $"Lv{owner.Level}",
            NameplateTextContent.HpPercent => HpPercent(owner),
            _ => ShortName(owner.Name.TextValue, text.ShortenNames, text.ShortenOver),
        };
        return UpdateText(node, position, size, k, alignment, shown, text.Size, text.Font, text.Bold, text.Color, text.OutlineColor);
    }

    // 100% only when really full, 0% only when really at 0.
    private static string HpPercent(IBattleChara owner)
    {
        if (owner.CurrentHp == 0)
            return "0%";
        if (owner.CurrentHp >= owner.MaxHp)
            return "100%";
        return $"{Math.Clamp((int)(owner.CurrentHp * 100.0 / owner.MaxHp), 1, 99)}%";
    }

    // Players can be colored by role or job; everyone else, and unknown jobs, use the tab's own Fill color.
    private static Vector4 FillColor(IBattleChara owner, NameplateStyle style)
        => style.UseJobColor && owner is IPlayerCharacter
            ? JobColors.Of(owner.ClassJob.RowId, style.JobColorMode) ?? style.FillColor
            : style.FillColor;

    // "Molten Phoebad" -> "Molten P.", "Molten Phoebad Zeta" -> "Molten P.Z." (only when the option is on and the name is too long).
    private static string ShortName(string name, bool shorten, int over)
    {
        if (!shorten || name.Length <= over)
            return name;

        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2)
            return name;

        var sb = new System.Text.StringBuilder(words[0]).Append(' ');
        for (var i = 1; i < words.Length; i++)
            sb.Append(words[i][0]).Append('.');
        return sb.ToString();
    }

    // Where a piece goes (plate units): offset from the center c, shrunk/grown by k like the piece itself.
    private static Vector2 Place(Vector2 c, float k, float dx, float dy) => new(c.X + dx * k, c.Y + dy * k);

    // Only Axis has the title marks (font files checked 2026-12-15); the other fonts have the similar FC tag marks.
    private static string ForFont(string text, NameplateFont font)
        => font == NameplateFont.Axis ? text : text.Replace('\u300A', '\u00AB').Replace('\u300B', '\u00BB');

    // Returns the text's drawn width (before our size correction k).
    // Bold = three layers: the text, the same text a little to the right, and the text once more without outline on top
    // (the second layer's outline would otherwise cut into the first one's letters).
    private static float UpdateText(OwnText node, Vector2 position, Vector2 size, float k, AlignmentType alignment, string text, int textSize, NameplateFont font, bool bold, Vector4 color, Vector4 outline)
    {
        var width = SetText(node, position, size, k, alignment, text, textSize, font, TextFlags.Edge, color, outline);
        if (!bold)
        {
            node.HideCopies();
            return width;
        }

        if (node.Copies.Length == 0)
        {
            node.Copies = new[] { NewText(), NewText() };
            foreach (var copy in node.Copies)
                copy.AttachNode((AtkResNode*)node.Node, NodePosition.AfterAllSiblings);
        }

        var shift = MathF.Max(1f, MathF.Round(textSize / 16f));
        SetText(node.Copies[0], position + new Vector2(shift * k, 0f), size, k, alignment, text, textSize, font, TextFlags.Edge, color, outline);
        SetText(node.Copies[1], position, size, k, alignment, text, textSize, font, TextFlags.None, color, outline);
        return width + shift;
    }

    private static float SetText(OwnText node, Vector2 position, Vector2 size, float k, AlignmentType alignment, string text, int textSize, NameplateFont font, TextFlags flags, Vector4 color, Vector4 outline)
    {
        if (node.Position != position)
            node.Position = position;
        if (node.Size != size)
            node.Size = size;
        if (node.Scale != new Vector2(k, k))
            node.Scale = new Vector2(k, k);
        if (node.AlignmentType != alignment)
            node.AlignmentType = alignment;
        node.TextColor = color;
        node.TextOutlineColor = outline;

        var fontSize = (uint)Math.Clamp(textSize, 6, 64);
        var changed = node.FontSize != fontSize;
        if (changed)
            node.FontSize = fontSize;
        var fontType = font switch
        {
            NameplateFont.MiedingerMed => FontType.MiedingerMed,
            NameplateFont.TrumpGothic => FontType.TrumpGothic,
            NameplateFont.Jupiter => FontType.Jupiter,
            _ => FontType.Axis,
        };
        if (node.FontType != fontType)
        {
            node.FontType = fontType;
            changed = true;
        }
        if (node.TextFlags != flags)
        {
            node.TextFlags = flags;
            changed = true;
        }
        if (node.Shown != text)
        {
            node.String = new Lumina.Text.SeStringBuilder().Append(text).ToReadOnlySeString();
            node.Shown = text;
            changed = true;
        }
        // Measuring asks the game, so only when the text or its size changed.
        if (changed)
            node.ShownWidth = node.GetTextDrawSize(false).X;
        node.IsVisible = true;
        return node.ShownWidth;
    }

    private static void Look(OwnPiece piece, Vector2 position, Vector2 size, float k, Vector4 color)
    {
        if (piece.Position != position)
            piece.Position = position;
        if (piece.Size != size)
            piece.Size = size;
        if (piece.Scale != new Vector2(k, k))
            piece.Scale = new Vector2(k, k);
        piece.MultiplyColor = Vector3.Zero;
        piece.AddColor = new Vector3(color.X, color.Y, color.Z);
        piece.Alpha = Math.Clamp(color.W, 0f, 1f);
    }

    private static bool IsBroken(PlateBar bar)
        => bar.Back == null || bar.Back.Gone || bar.Fill == null || bar.Fill.Gone ||
           bar.Icon == null || bar.Icon.Gone || bar.TextA == null || bar.TextA.AnyGone || bar.TextB == null || bar.TextB.AnyGone;

    private PlateBar? CreateBar(AddonNamePlate.NamePlateObject* plate)
    {
        var root = plate->RootComponentNode;
        if (root == null || root->Component == null || root->Component->UldManager.RootNode == null)
            return null;

        // The component's first piece is the click zone (Collision #11): attach beside it, not inside it.
        // Each new piece goes after all others, so this order is back to front.
        var first = root->Component->UldManager.RootNode;
        var bar = new PlateBar
        {
            Back = NewPiece(),
            Fill = NewPiece(),
            Icon = new OwnIcon { IsVisible = false },
            TextA = NewText(),
            TextB = NewText(),
        };
        bar.Back.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Fill.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Icon.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.TextA.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.TextB.AttachNode(first, NodePosition.AfterAllSiblings);
        return bar;
    }

    private static OwnText NewText()
        => new() { IsVisible = false, TextFlags = TextFlags.Edge };

    private static OwnPiece NewPiece()
    {
        // A fresh texture per piece: the node takes it over and frees it with itself.
        var pixels = new byte[4 * 4 * 4];
        Array.Fill(pixels, (byte)255);
        var white = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(4, 4), pixels, "N'yar'pit white");

        var node = new OwnPiece { Size = new Vector2(4, 4) };
        node.WrapMode = WrapMode.Stretch;
        node.LoadTexture(white);
        node.TextureSize = new Vector2(4, 4);
        node.TextureCoordinates = Vector2.Zero;
        return node;
    }

    private static void HideOurs(PlateBar bar)
    {
        bar.SimpleShown = false;
        if (bar.Back is { Gone: false })
            bar.Back.IsVisible = false;
        if (bar.Fill is { Gone: false })
            bar.Fill.IsVisible = false;
        if (bar.Icon is { Gone: false })
            bar.Icon.IsVisible = false;
        bar.TextA?.Hide();
        bar.TextB?.Hide();
    }

    private static void DisposeBar(PlateBar bar)
    {
        if (bar.Back is { Gone: false })
            bar.Back.Dispose();
        if (bar.Fill is { Gone: false })
            bar.Fill.Dispose();
        if (bar.Icon is { Gone: false })
            bar.Icon.Dispose();
        bar.TextA?.DisposeAll();
        bar.TextB?.DisposeAll();
        bar.Back = bar.Fill = null;
        bar.Icon = null;
        bar.TextA = bar.TextB = null;
    }

    private void RemoveAll(string why)
    {
        if (bars.Count == 0)
            return;

        foreach (var bar in bars.Values)
        {
            try
            {
                DisposeBar(bar);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "NameplateBars: removing a bar failed.");
            }
        }

        Plugin.Log.Information($"NameplateBars: removed {bars.Count} bars ({why}).");
        bars.Clear();
    }

    // ---------- Writes to the game's pieces (NamePlate PreDraw) ----------

    private void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        try
        {
            var addon = (AddonNamePlate*)args.Addon.Address;
            if (addon == null || addon->NamePlateObjectArray == null)
                return;

            for (var i = 0; i < AddonNamePlate.NumNamePlateObjects; i++)
            {
                var plate = &addon->NamePlateObjectArray[i];
                // Simple nameplate only where ours is really showing, so a plate never ends up with nothing.
                var simple = Config.NameplateSimple && Plugin.KamiReady &&
                             bars.TryGetValue((nint)plate, out var bar) && bar.SimpleShown && !IsBroken(bar);
                var hideBar = simple;

                HideOrRestore((AtkResNode*)plate->GaugeBackground, hideBar);
                HideOrRestore((AtkResNode*)plate->GaugeFill, hideBar);
                HideOrRestore((AtkResNode*)plate->GaugeContainer, hideBar);
                HideOrRestore((AtkResNode*)plate->NameText, simple);
                HideOrRestore((AtkResNode*)plate->NameIcon, simple);
            }
        }
        catch (Exception ex)
        {
            if (!loggedDrawError)
            {
                loggedDrawError = true;
                Plugin.Log.Error(ex, "NameplateBars: changing the game's pieces failed.");
            }
        }
    }

    // The click zone: the game rewrites its place every frame and then works out where it is on screen, BEFORE
    // PreDraw. Changing it in PreDraw gave a zone with our size at the game's place (dump 2026-12-14), so it is
    // changed right after the NamePlate update instead.
    private void OnPostUpdate(AddonEvent type, AddonArgs args)
    {
        try
        {
            var addon = (AddonNamePlate*)args.Addon.Address;
            if (addon == null || addon->NamePlateObjectArray == null)
                return;

            for (var i = 0; i < AddonNamePlate.NumNamePlateObjects; i++)
            {
                var plate = &addon->NamePlateObjectArray[i];
                var simple = Config.NameplateSimple && Plugin.KamiReady &&
                             bars.TryGetValue((nint)plate, out var bar) && bar.SimpleShown && !IsBroken(bar);
                if (simple && bars[(nint)plate].Style.IsFixedSize())
                    FixDrawnSize(bars[(nint)plate], (AtkResNode*)plate->RootComponentNode);
                FitOrRestoreZone((AtkResNode*)plate->NameplateCollision, (AtkResNode*)plate->RootComponentNode, simple ? bars[(nint)plate] : null);
                if (simple)
                    NoDistanceFade(bars[(nint)plate], bars[(nint)plate].Style.IsInFront());
            }
        }
        catch (Exception ex)
        {
            if (!loggedZoneError)
            {
                loggedZoneError = true;
                Plugin.Log.Error(ex, "NameplateBars: changing the click zone failed.");
            }
        }
    }

    // Same size at any distance, without a one-frame delay. During its update the game changes the plate scale and then
    // works out every piece's drawn size (Transform) and place (ScreenX/Y), using our pieces' scale from BEFORE the
    // update (set in Framework.Update from last frame's plate scale). When the plate scale steps, that showed for one
    // frame as a small jump. Right after the update, redo OUR pieces' drawn size and place with the new plate scale.
    // Only our own nodes are written.
    private static void FixDrawnSize(PlateBar bar, AtkResNode* root)
    {
        if (root == null)
            return;

        var kNow = 1f / MathF.Max(SmallestScale, root->ScaleX);
        var kOld = bar.K;
        if (MathF.Abs(kNow - kOld) < 0.0001f)
            return;

        if (bar.Back is { Gone: false }) Redraw((AtkResNode*)bar.Back.Node, root, bar.Pivot, kOld, kNow);
        if (bar.Fill is { Gone: false }) Redraw((AtkResNode*)bar.Fill.Node, root, bar.Pivot, kOld, kNow);
        if (bar.Icon is { Gone: false }) Redraw((AtkResNode*)bar.Icon.Node, root, bar.Pivot, kOld, kNow);
        RedrawText(bar.TextA, root, bar.Pivot, kOld, kNow);
        RedrawText(bar.TextB, root, bar.Pivot, kOld, kNow);

        // The click zone (fitted right after this) uses the new value too.
        bar.Center = bar.Pivot + (bar.Center - bar.Pivot) / kOld * kNow;
        bar.K = kNow;
    }

    private static void RedrawText(OwnText? text, AtkResNode* root, Vector2 c, float kOld, float kNow)
    {
        if (text == null)
            return;
        if (!text.Gone)
            Redraw((AtkResNode*)text.Node, root, c, kOld, kNow);
        foreach (var copy in text.Copies)
        {
            if (!copy.Gone)
                Redraw((AtkResNode*)copy.Node, root, c, kOld, kNow);
        }
    }

    private static void Redraw(AtkResNode* node, AtkResNode* root, Vector2 c, float kOld, float kNow)
    {
        if (node == null)
            return;

        // Offset from the pivot as placed with the old k, then placed again with the new k (plate units).
        var x = c.X + (node->X - c.X) / kOld * kNow;
        var y = c.Y + (node->Y - c.Y) / kOld * kNow;
        node->ScreenX = root->ScreenX + x * root->Transform.M11;
        node->ScreenY = root->ScreenY + y * root->Transform.M22;
        node->Transform.M11 = root->Transform.M11 * kNow;
        node->Transform.M22 = root->Transform.M22 * kNow;
        node->Transform.M12 = 0;
        node->Transform.M21 = 0;
    }

    // The game fades plates with distance: during its update it works out each piece's drawn alpha (Alpha_2) from the
    // plate's fade (dump 2026-12-14: alpha2=140 on every piece, ours included). Right after the update, set OUR pieces'
    // drawn alpha back to their own alpha, so they never fade. Only our own nodes are written here.
    private static void NoDistanceFade(PlateBar bar, bool inFront)
    {
        if (bar.Back is { Gone: false }) Unfade((AtkResNode*)bar.Back.Node, inFront);
        if (bar.Fill is { Gone: false }) Unfade((AtkResNode*)bar.Fill.Node, inFront);
        if (bar.Icon is { Gone: false }) Unfade((AtkResNode*)bar.Icon.Node, inFront);
        UnfadeText(bar.TextA, inFront);
        UnfadeText(bar.TextB, inFront);
    }

    private static void UnfadeText(OwnText? text, bool inFront)
    {
        if (text == null)
            return;
        if (!text.Gone)
            Unfade((AtkResNode*)text.Node, inFront);
        foreach (var copy in text.Copies)
        {
            if (!copy.Gone)
                Unfade((AtkResNode*)copy.Node, inFront);
        }
    }

    // inFront: the game marks every piece of an untargeted plate "UseDepthBasedPriority" (drawn in the 3D world, so walls
    // and gates hide it; dump 2026-12-14) and clears it on the target's plate. Clearing it on OUR pieces keeps our
    // nameplate in front of obstacles. Only our own nodes are written.
    private static void Unfade(AtkResNode* node, bool inFront)
    {
        if (node == null)
            return;
        node->Alpha_2 = node->Color.A;
        if (inFront)
            node->NodeFlags &= ~NodeFlags.UseDepthBasedPriority;
    }

    private void HideOrRestore(AtkResNode* node, bool hide)
    {
        if (node == null)
            return;

        var key = (nint)node;
        if (hide)
        {
            // Remember the game's value (again, if the game wrote a new one), then hide.
            if (node->Color.A != 0 || !hiddenAlpha.ContainsKey(key))
                hiddenAlpha[key] = node->Color.A;
            node->Color.A = 0;
        }
        else if (hiddenAlpha.Remove(key, out var original))
        {
            if (node->Color.A == 0)
                node->Color.A = original;
        }
    }

    // fitTo = our pieces on that plate (fit the zone to our rectangle), or null (give the game its zone back).
    private void FitOrRestoreZone(AtkResNode* node, AtkResNode* plateRoot, PlateBar? fitTo)
    {
        if (node == null)
            return;

        var key = (nint)node;
        var now = new SavedZone(node->X, node->Y, node->Width, node->Height);

        if (fitTo != null)
        {
            // What we show as drawn: around fitTo.Center, offset and size x k (k = our size correction, 1 when off).
            var w = MathF.Max(1f, fitTo.ZoneSize.X) * fitTo.K;
            var h = MathF.Max(1f, fitTo.ZoneSize.Y) * fitTo.K;
            var middle = fitTo.Center + fitTo.ZoneOffset * fitTo.K;
            var ours = new SavedZone(middle.X - w / 2f, middle.Y - h / 2f,
                                     (ushort)Math.Max(1, MathF.Round(w)), (ushort)Math.Max(1, MathF.Round(h)));

            // Remember the game's values (again, if the game wrote new ones since our last change).
            if (!movedZones.TryGetValue(key, out var saved) || now != saved.Ours)
                saved = (now, ours);
            movedZones[key] = (saved.Game, ours);

            if (now != ours)
            {
                node->SetPositionFloat(ours.X, ours.Y);
                node->SetWidth(ours.W);
                node->SetHeight(ours.H);
            }

            // The game already worked out where the zone is on screen (from its own values) during its update:
            // set that too, the same way (plate position + our place x plate scale).
            SetScreenPlace(node, plateRoot, ours);
        }
        else if (movedZones.Remove(key, out var saved))
        {
            // Put the game's values back only if the zone still has ours (the game may have set its own already).
            if (now == saved.Ours)
            {
                node->SetPositionFloat(saved.Game.X, saved.Game.Y);
                node->SetWidth(saved.Game.W);
                node->SetHeight(saved.Game.H);
                SetScreenPlace(node, plateRoot, saved.Game);
            }
        }
    }

    private static void SetScreenPlace(AtkResNode* node, AtkResNode* plateRoot, SavedZone place)
    {
        if (plateRoot == null)
            return;
        node->ScreenX = plateRoot->ScreenX + place.X * plateRoot->ScaleX;
        node->ScreenY = plateRoot->ScreenY + place.Y * plateRoot->ScaleY;
    }

    // Puts every changed game piece back. Only writes to pieces found right now.
    private void RestoreAll()
    {
        if (hiddenAlpha.Count == 0 && movedZones.Count == 0)
            return;

        var addon = (AddonNamePlate*)Plugin.GameGui.GetAddonByName("NamePlate").Address;
        if (addon != null && addon->NamePlateObjectArray != null)
        {
            for (var i = 0; i < AddonNamePlate.NumNamePlateObjects; i++)
            {
                var plate = &addon->NamePlateObjectArray[i];
                HideOrRestore((AtkResNode*)plate->GaugeBackground, false);
                HideOrRestore((AtkResNode*)plate->GaugeFill, false);
                HideOrRestore((AtkResNode*)plate->GaugeContainer, false);
                HideOrRestore((AtkResNode*)plate->NameText, false);
                HideOrRestore((AtkResNode*)plate->NameIcon, false);
                FitOrRestoreZone((AtkResNode*)plate->NameplateCollision, (AtkResNode*)plate->RootComponentNode, null);
            }
        }

        hiddenAlpha.Clear();
        movedZones.Clear();
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreDraw, "NamePlate", OnPreDraw);
        Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PostUpdate, "NamePlate", OnPostUpdate);
        Plugin.Framework.Update -= OnUpdate;

        try
        {
            RestoreAll();
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "NameplateBars: putting the game's pieces back failed.");
        }

        RemoveAll("plugin unload");
    }
}
