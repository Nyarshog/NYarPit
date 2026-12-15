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
// Everything that decides how a text in one of our fonts looks.
public readonly record struct PictureLook(string Text, NameplateFont Font, int Size, bool Bold, Vector4 Color, Vector4 Outline);

public class OwnText : TextNode
{
    // What it shows now, and how wide that is (measured when it changes).
    public string Shown = "";
    public float ShownWidth;

    // One of our fonts: this picture is shown instead of the text (made the first time it is needed).
    public OwnPiece? Picture;
    public PictureLook PictureLook;
    public FontPictures.Picture? Drawn;
    // While a new picture waits for its turn: keep showing the last one (timers), instead of nothing (names).
    public bool KeepsOld;

    public bool AnyGone => Gone || Picture is { Gone: true };

    public void HidePicture()
    {
        if (Picture is { Gone: false })
            Picture.IsVisible = false;
    }

    public void Hide()
    {
        if (!Gone)
            IsVisible = false;
        HidePicture();
    }

    public void DisposeAll()
    {
        if (Picture is { Gone: false })
            Picture.Dispose();
        Picture = null;
        Drawn = null;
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

    // One debuff: the game's icon, or our square (border behind, picture, stack number). Time left under it.
    private sealed class DebuffSlot
    {
        public OwnIcon? Icon;
        public OwnPiece? Border;
        public OwnPiece? Square;
        public (uint Icon, int MaxStacks) SquareShows;
        public bool HasPicture;
        public OwnPiece? Swipe;
        public int SwipeSheetShown = -1;
        public int SwipeFrame = -1;
        public OwnText? Stacks;
        public required OwnText Time;

        public bool AnyGone => Icon is { Gone: true } || Border is { Gone: true } || Square is { Gone: true } || Swipe is { Gone: true } || Stacks is { AnyGone: true } || Time.AnyGone;

        public void Hide()
        {
            if (Icon is { Gone: false }) Icon.IsVisible = false;
            if (Border is { Gone: false }) Border.IsVisible = false;
            if (Square is { Gone: false }) Square.IsVisible = false;
            if (Swipe is { Gone: false }) Swipe.IsVisible = false;
            Stacks?.Hide();
            Time.Hide();
        }

        public void DisposeAll()
        {
            if (Icon is { Gone: false }) Icon.Dispose();
            if (Border is { Gone: false }) Border.Dispose();
            if (Square is { Gone: false }) Square.Dispose();
            if (Swipe is { Gone: false }) Swipe.Dispose();
            Stacks?.DisposeAll();
            Time.DisposeAll();
        }
    }

    private sealed class CastPieces
    {
        public required OwnPiece Back;
        public required OwnPiece Fill;
        public required OwnText Name;
        public required OwnText Time;
        public required OwnText Total;

        public bool AnyGone => Back.Gone || Fill.Gone || Name.AnyGone || Time.AnyGone || Total.AnyGone;

        public void Hide()
        {
            if (!Back.Gone) Back.IsVisible = false;
            if (!Fill.Gone) Fill.IsVisible = false;
            Name.Hide();
            Time.Hide();
            Total.Hide();
        }

        public void DisposeAll()
        {
            if (!Back.Gone) Back.Dispose();
            if (!Fill.Gone) Fill.Dispose();
            Name.DisposeAll();
            Time.DisposeAll();
            Total.DisposeAll();
        }
    }

    private sealed class PlateBar
    {
        // Behind everything: the glow of an interruptible cast, and the size it was drawn for.
        public OwnPiece? Glow;
        public (int W, int H, int Size) GlowDrawn;
        public OwnPiece? Back;
        public OwnPiece? Fill;
        public OwnIcon? Icon;
        // Friendly NPCs: what they do (shop, repairs...).
        public OwnIcon? Service;
        // Debuffs: made as needed, then kept for the next ones.
        public readonly List<DebuffSlot> Debuffs = [];
        public readonly List<ShownDebuff> ShownDebuffs = [];
        public ulong DebuffsOf;
        public long DebuffsReadAt;
        public bool SquareDebuffs;
        public CastPieces? Cast;

        // From the center to the point that is kept on a whole screen pixel: the bar's top left corner.
        public Vector2 Corner;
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

        // The icon beside the name or bar (0 = none), and whether it is the game's big marker (then the game's is hidden).
        public int IconId;
        public int ServiceId;
        public bool MarkerMoved;
    }

    private readonly record struct SavedZone(float X, float Y, ushort W, ushort H);

    // Plate address -> our pieces on it.
    private readonly Dictionary<nint, PlateBar> bars = new();

    // Game piece address -> its original color alpha (only while we hide it).
    private readonly Dictionary<nint, byte> hiddenAlpha = new();

    // Click zone address -> the game's own place and size (only while we change it), and what we set.
    private readonly Dictionary<nint, (SavedZone Game, SavedZone Ours)> movedZones = new();

    // Texts in our own fonts, and how many new ones may still be drawn this frame.
    private readonly FontPictures fontPictures;

    // Straight from the game's own files, so texture mods do not change where the frame is.
    private readonly Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap?[] swipeSheets = new Dalamud.Interface.Textures.TextureWraps.IDalamudTextureWrap?[2]; // 0: grows clockwise, 1: the other way

    // Tabs whose "Show test debuffs" is on (not saved).
    public readonly HashSet<NameplateType> TestDebuffs = [];
    public readonly HashSet<NameplateType> TestCasts = [];
    private readonly SquareIcons squareIcons = new(icon => Plugin.DataManager.GetFile<Lumina.Data.Files.TexFile>($"ui/icon/{icon / 1000 * 1000:D6}/{icon:D6}_hr1.tex")?.ImageData);
    private int picturesLeft;
    private const int PicturesPerFrame = 2;

    public bool IsFontInstalled(NameplateFont font) => FontPictures.FileName(font, false) == "" || fontPictures.IsInstalled(font);

    private bool loggedUpdateError, loggedDrawError, loggedZoneError;

    public NameplateBars(Plugin plugin)
    {
        this.plugin = plugin;
        fontPictures = new FontPictures(System.IO.Path.Combine(Plugin.PluginInterface.AssemblyLocation.DirectoryName ?? "", "Fonts"));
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
            picturesLeft = PicturesPerFrame;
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
        // While the game rebuilds its UI the plates exist before their content (NullReferenceException, owner 2026-12-15).
        if (plate->RootComponentNode == null)
            return;

        var gameBack = (AtkResNode*)plate->GaugeBackground;
        var gameName = (AtkResNode*)plate->NameText;
        var hasBar = gameBack != null && gameBack->IsVisible();
        var hasName = gameName != null && gameName->IsVisible();
        var show = plate->IsVisible && (hasBar || hasName);

        ICharacter? owner = null;
        NameplateType? kind = null;
        if (show)
        {
            var id = plugin.NameplateInspector.OwnerOf(key);
            owner = id == 0 ? null : Plugin.ObjectTable.SearchById(id) as ICharacter;
            kind = owner == null ? null : NameplateTypes.Of(plate->NamePlateKind, plate->UseAttackCursor, owner);
            show = kind != null;
        }

        // Which kind of nameplate this is, and that kind's settings. Kind switched off: the game's own nameplate stays.
        NameplateStyle? style = null;
        if (show)
        {
            style = Config.NameplateStyleOf(kind!.Value);
            // Nameplate only where the game shows an HP bar; Text only also where it shows just a name. Friendly NPCs
            // (quest NPCs, vendors) never have an HP bar in the game: they need only their name.
            show = style.Enabled && (kind == NameplateType.FriendlyNpc
                ? hasName && owner!.Name.TextValue != ""
                : hasBar || style.Mode == NameplateMode.TextOnly);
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

        // Icon numbers can be left over from the character that had the plate before (owner, 2026-12-15: quest NPCs with the
        // job icons of players nearby), so only while the game shows that piece. Friendly NPCs have no small icon: theirs is
        // the quest marker, moved from above the head.
        var isNpc = kind == NameplateType.FriendlyNpc;
        var gameIcon = isNpc ? (AtkResNode*)plate->MarkerIcon : (AtkResNode*)plate->NameIcon;
        var iconShown = gameIcon != null && gameIcon->IsVisible();
        bar.IconId = !iconShown ? 0 : isNpc ? plugin.NameplateInspector.MarkerOf(key) : plugin.NameplateInspector.IconOf(key);
        bar.MarkerMoved = isNpc && style!.TextOnly.ShowIcon && bar.IconId > 0;
        bar.ServiceId = isNpc && style.TextOnly.ShowService && owner!.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc ? NpcServices.IconOf(owner.BaseId) : 0;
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
        LayoutDebuffs(plate, bar, owner!, kind!.Value, style.Debuffs);
        LayoutCastbar(plate, bar, owner!, kind!.Value, style.Castbar);
    }

    // The game's own scaling point of the plate. Dumps: (144,112), the bottom middle (root screen = pos + origin x (1 - scale)).
    private static Vector2 PivotOf(AtkResNode* root)
        => root != null && (root->OriginX != 0f || root->OriginY != 0f) ? new Vector2(root->OriginX, root->OriginY) : new Vector2(144f, 112f);

    // Nameplate: healthbar, left and right text inside it, icon where it is anchored.
    private void LayoutNameplate(nint key, PlateBar bar, ICharacter owner, NameplateStyle style)
    {
        bar.Service!.IsVisible = false; // friendly NPCs only, and they are text only
        var w = Math.Max(1, style.Width);
        var h = Math.Max(1, style.Height);
        var pad = Math.Clamp(style.Padding, 0, Math.Min(w, h) / 2);
        var hp = Math.Clamp(owner.CurrentHp / (float)owner.MaxHp, 0f, 1f);
        var k = bar.K;
        var c = Place(bar.Pivot, k, style.X + w / 2f - bar.Pivot.X, style.Y + h / 2f - bar.Pivot.Y);
        bar.Center = c;
        bar.ZoneOffset = Vector2.Zero;
        bar.ZoneSize = new Vector2(w, h);
        bar.Corner = new Vector2(-w / 2f, -h / 2f);

        Look(bar.Back!, Place(c, k, -w / 2f, -h / 2f), new Vector2(w, h), k, style.BackColor);
        var fillWidth = (w - 2 * pad) * hp;
        Look(bar.Fill!, Place(c, k, -w / 2f + pad, -h / 2f + pad), new Vector2(MathF.Max(0f, fillWidth), h - 2 * pad), k, FillColor(owner, style));
        bar.Back!.IsVisible = true;
        bar.Fill!.IsVisible = fillWidth >= 0.5f;

        // An icon on the outer side of a text takes the text's place at the edge: the text moves over to make room.
        var icon = style.Icon;
        var iconId = icon.Show ? bar.IconId : 0;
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
    private void LayoutTextOnly(nint key, PlateBar bar, ICharacter owner, NameplateTextOnly style)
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
            var titleWidth = UpdateText(bar.TextB!, Place(c, k, -Box / 2f, titleTop), new Vector2(Box, line), k, AlignmentType.Center, title.Item1, style.Size, style.Font, style.Bold, color, style.OutlineColor);
            min = Vector2.Min(min, new Vector2(-titleWidth / 2f, titleTop));
            max = Vector2.Max(max, new Vector2(titleWidth / 2f, titleTop + line));
        }
        else
        {
            bar.TextB!.Hide();
        }

        var iconId = style.ShowIcon ? bar.IconId : 0;
        var iconSize = MathF.Max(1f, MathF.Round(line * style.IconScalePercent / 100f));
        var iconX = (style.IconAfter ? nameWidth / 2f + NameplateStyle.BaseIconGap : -nameWidth / 2f - NameplateStyle.BaseIconGap - iconSize) + style.IconX;
        var iconY = -iconSize / 2f + style.IconY;
        UpdateIcon(bar.Icon!, iconId, Place(c, k, iconX, iconY), iconSize, k);
        if (iconId > 0)
        {
            min = Vector2.Min(min, new Vector2(iconX, iconY));
            max = Vector2.Max(max, new Vector2(iconX + iconSize, iconY + iconSize));
        }

        // What the NPC does: beside the name, or beyond the head marker when that is on the same side.
        var serviceSize = MathF.Max(1f, MathF.Round(line * style.ServiceScalePercent / 100f));
        var beyondMarker = iconId > 0 && style.IconAfter == style.ServiceAfter;
        var serviceX = (style.ServiceAfter
            ? (beyondMarker ? iconX + iconSize : nameWidth / 2f) + NameplateStyle.BaseIconGap
            : (beyondMarker ? iconX : -nameWidth / 2f) - NameplateStyle.BaseIconGap - serviceSize) + style.ServiceX;
        var serviceY = -serviceSize / 2f + style.ServiceY;
        UpdateIcon(bar.Service!, bar.ServiceId, Place(c, k, serviceX, serviceY), serviceSize, k);
        if (bar.ServiceId > 0)
        {
            min = Vector2.Min(min, new Vector2(serviceX, serviceY));
            max = Vector2.Max(max, new Vector2(serviceX + serviceSize, serviceY + serviceSize));
        }

        bar.ZoneOffset = (min + max) / 2f;
        bar.ZoneSize = max - min;
        bar.Corner = Vector2.Zero;
    }

    private static void UpdateIcon(OwnIcon node, int iconId, Vector2 position, float size, float k)
        => UpdateIcon(node, iconId, position, new Vector2(size, size), k);

    private static void UpdateIcon(OwnIcon node, int iconId, Vector2 position, Vector2 size, float k)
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
        if (node.Size != size)
            node.Size = size;
        if (node.Scale != new Vector2(k, k))
            node.Scale = new Vector2(k, k);
        node.IsVisible = true;
    }

    private static readonly Vector4 White = new(1f, 1f, 1f, 1f), Black = new(0f, 0f, 0f, 1f);
    private const int DebuffsReadEveryMs = 100;

    // A centered row above everything shown (the click zone), time left under each icon.
    private void LayoutDebuffs(AddonNamePlate.NamePlateObject* plate, PlateBar bar, ICharacter owner, NameplateType kind, NameplateDebuffs style)
    {
        // Friendly NPCs (quest NPCs, vendors) never have any.
        if (!style.Show || kind == NameplateType.FriendlyNpc || owner is not IBattleChara fighter)
        {
            bar.ShownDebuffs.Clear();
            bar.DebuffsOf = 0;
        }
        else if (bar.DebuffsOf != owner.GameObjectId || Environment.TickCount64 - bar.DebuffsReadAt >= DebuffsReadEveryMs)
        {
            // Ten times a second is enough for a timer in seconds; at once when the plate changes hands.
            if (TestDebuffs.Contains(kind))
                DebuffReader.ReadTest(style.Max, bar.ShownDebuffs);
            else
                DebuffReader.Read(fighter, style.OnlyMine, style.Max, bar.ShownDebuffs);
            bar.DebuffsOf = owner.GameObjectId;
            bar.DebuffsReadAt = Environment.TickCount64;
        }

        // Switched between the game's icons and our squares: start over with the other kind of pieces.
        if (bar.Debuffs.Count > 0 && bar.SquareDebuffs != style.Square)
        {
            foreach (var old in bar.Debuffs)
                old.DisposeAll();
            bar.Debuffs.Clear();
        }
        bar.SquareDebuffs = style.Square;

        var count = bar.ShownDebuffs.Count;
        var root = plate->RootComponentNode;
        while (bar.Debuffs.Count < count && root != null)
            bar.Debuffs.Add(NewDebuffSlot(root->Component->UldManager.RootNode, style.Square));

        var k = bar.K;
        var size = new Vector2(style.Square ? style.Size : MathF.Round(style.Size * 0.75f), style.Size);

        // Time above or below the icon: each debuff takes that much more room.
        var timeHeight = TextHeight(style.TimeSize);
        var above = style.ShowTime && style.TimeAnchor == DebuffTextAnchor.Above ? timeHeight : 0f;
        var below = style.ShowTime && style.TimeAnchor == DebuffTextAnchor.Below ? timeHeight : 0f;
        var cell = new Vector2(size.X, size.Y + above + below);
        var (start, step) = DebuffPlaces(bar, style, cell, count);
        for (var i = 0; i < bar.Debuffs.Count; i++)
        {
            var slot = bar.Debuffs[i];
            if (i >= count)
            {
                slot.Hide();
                continue;
            }

            var debuff = bar.ShownDebuffs[i];
            var at = start + i * step + new Vector2(0f, above);
            if (style.Square)
                LayoutSquare(slot, debuff, bar.Center, k, at.X, at.Y, style);
            else
                UpdateIcon(slot.Icon!, (int)debuff.IconId, Place(bar.Center, k, at.X, at.Y), size, k);

            var time = style.ShowTime ? DebuffReader.TimeText(debuff.SecondsLeft) : "";
            IconText(slot.Time, time, bar.Center, k, at, size, style.TimeAnchor, style.TimeX, style.TimeY, style.TimeSize, style.TimeFont, style.TimeBold);
        }
    }

    // Top left corner of the first debuff, and the way to the next one (from the center, before the size correction).
    private static (Vector2 Start, Vector2 Step) DebuffPlaces(PlateBar bar, NameplateDebuffs style, Vector2 cell, int count)
    {
        var step = style.Growth switch
        {
            DebuffGrowth.Left => new Vector2(-cell.X - style.Gap, 0f),
            DebuffGrowth.Up => new Vector2(0f, -cell.Y - style.Gap),
            DebuffGrowth.Down or DebuffGrowth.CenteredColumn => new Vector2(0f, cell.Y + style.Gap),
            _ => new Vector2(cell.X + style.Gap, 0f),
        };

        // What is lined up with the anchor: the whole row or column when centered, else only the first debuff.
        var block = cell;
        if (style.Growth is DebuffGrowth.CenteredRow or DebuffGrowth.CenteredColumn && count > 1)
            block += (count - 1) * step;

        const float Away = NameplateStyle.BaseIconGap;
        var min = bar.ZoneOffset - bar.ZoneSize / 2f;
        var max = bar.ZoneOffset + bar.ZoneSize / 2f;
        var x = style.Anchor switch
        {
            DebuffAnchor.TopLeft or DebuffAnchor.BottomLeft => min.X,
            DebuffAnchor.TopRight or DebuffAnchor.BottomRight => max.X - block.X,
            DebuffAnchor.Left => min.X - Away - block.X,
            DebuffAnchor.Right => max.X + Away,
            _ => -block.X / 2f,
        };
        var y = style.Anchor switch
        {
            DebuffAnchor.Left or DebuffAnchor.Right => bar.ZoneOffset.Y - block.Y / 2f,
            DebuffAnchor.Bottom or DebuffAnchor.BottomLeft or DebuffAnchor.BottomRight => max.Y + Away,
            _ => min.Y - Away - block.Y,
        };

        // Whole steps from the bar's corner, so every edge falls on a whole pixel (see FixDrawnSize).
        return (new Vector2(MathF.Round(x + style.X - bar.Corner.X) + bar.Corner.X, MathF.Round(y + style.Y - bar.Corner.Y) + bar.Corner.Y), step);
    }

    private static float TextHeight(int textSize) => MathF.Round(textSize * 1.4f);

    // A short text on or around an icon.
    private void IconText(OwnText node, string text, Vector2 c, float k, Vector2 icon, Vector2 size, DebuffTextAnchor anchor, int moveX, int moveY, int textSize, NameplateFont font, bool bold)
    {
        if (text == "")
        {
            node.Hide();
            return;
        }

        const float Box = 60f; // wider than the text, which is lined up inside it
        var height = TextHeight(textSize);
        var (x, alignment) = anchor switch
        {
            DebuffTextAnchor.TopLeft or DebuffTextAnchor.Left or DebuffTextAnchor.BottomLeft => (0f, AlignmentType.Left),
            DebuffTextAnchor.TopRight or DebuffTextAnchor.Right or DebuffTextAnchor.BottomRight => (size.X + 1f - Box, AlignmentType.Right),
            _ => ((size.X - Box) / 2f, AlignmentType.Center),
        };
        var y = anchor switch
        {
            DebuffTextAnchor.Above => -height,
            DebuffTextAnchor.Below => size.Y,
            DebuffTextAnchor.TopLeft or DebuffTextAnchor.Top or DebuffTextAnchor.TopRight => -3f,
            DebuffTextAnchor.BottomLeft or DebuffTextAnchor.Bottom or DebuffTextAnchor.BottomRight => size.Y - height + 3f,
            _ => (size.Y - height) / 2f,
        };
        UpdateText(node, Place(c, k, icon.X + x + moveX, icon.Y + y + moveY), new Vector2(Box, height), k, alignment, text, textSize, font, bold, White, Black);
    }

    private static DebuffSlot NewDebuffSlot(AtkResNode* first, bool square)
    {
        var slot = new DebuffSlot { Time = NewText() };
        slot.Time.KeepsOld = true;
        // Back to front.
        if (square)
        {
            slot.Border = NewPiece();
            slot.Square = NewPiece();
            slot.Swipe = NewPiece();
            slot.Stacks = NewText();
            slot.Border.IsVisible = slot.Square.IsVisible = slot.Swipe.IsVisible = false;
            slot.Border.AttachNode(first, NodePosition.AfterAllSiblings);
            slot.Square.AttachNode(first, NodePosition.AfterAllSiblings);
            slot.Swipe.AttachNode(first, NodePosition.AfterAllSiblings);
            slot.Stacks.AttachNode(first, NodePosition.AfterAllSiblings);
        }
        else
        {
            slot.Icon = new OwnIcon { IsVisible = false, TextureSize = new Vector2(24, 32), FitTexture = true };
            slot.Icon.AttachNode(first, NodePosition.AfterAllSiblings);
        }
        slot.Time.AttachNode(first, NodePosition.AfterAllSiblings);
        return slot;
    }

    private void LayoutSquare(DebuffSlot slot, ShownDebuff debuff, Vector2 c, float k, float x, float y, NameplateDebuffs style)
    {
        var side = style.Size;
        var border = Math.Clamp(style.Border, 0, side / 2 - 1);
        Look(slot.Border!, Place(c, k, x, y), new Vector2(side, side), k, style.BorderColor);
        slot.Border!.IsVisible = border > 0;

        var square = slot.Square!;
        var wanted = (debuff.FirstIcon, debuff.MaxStacks);
        if (slot.SquareShows != wanted)
        {
            slot.SquareShows = wanted;
            // A fresh texture each time: the piece takes it over, and frees the one it had.
            slot.HasPicture = false;
            if (squareIcons.Get(debuff.FirstIcon, debuff.MaxStacks) is { } pixels)
            {
                square.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(SquareIcons.Side, SquareIcons.Side), pixels, "N'yar'pit debuff"));
                square.TextureSize = new Vector2(SquareIcons.Side, SquareIcons.Side);
                slot.HasPicture = true;
            }
        }

        var place = Place(c, k, x + border, y + border);
        var inside = new Vector2(side - 2 * border, side - 2 * border);
        if (square.Position != place)
            square.Position = place;
        if (square.Size != inside)
            square.Size = inside;
        if (square.Scale != new Vector2(k, k))
            square.Scale = new Vector2(k, k);
        square.IsVisible = slot.HasPicture;

        LayoutSwipe(slot, debuff, place, inside, k, style);

        IconText(slot.Stacks!, debuff.Stacks == 0 || !style.ShowStacks ? "" : debuff.Stacks.ToString(), c, k, new Vector2(x, y), new Vector2(side, side), style.StackAnchor, style.StackX, style.StackY, style.StackSize, style.StackFont, style.StackBold);
    }

    private void LayoutSwipe(DebuffSlot slot, ShownDebuff debuff, Vector2 place, Vector2 size, float k, NameplateDebuffs style)
    {
        var swipe = slot.Swipe!;
        if (!style.Swipe || debuff.FullSeconds <= 0f)
        {
            swipe.IsVisible = false;
            return;
        }

        // The edge always moves in the chosen direction. Reversed covers the time still LEFT, so there the covered part lies
        // on the other side of the edge: the sheet that grows the other way, played backwards.
        var sheet = style.SwipeCounterClockwise != style.SwipeReversed ? 1 : 0;
        if (slot.SwipeSheetShown != sheet)
        {
            // One sheet for all icons: each piece only gets (and frees) its own reference to it.
            var shared = swipeSheets[sheet] ??= Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(SwipeSheet.Width, SwipeSheet.Height), SwipeSheet.Draw(sheet == 0), "N'yar'pit swipe");
            swipe.LoadTexture(shared.CreateWrapSharingLowLevelResource());
            swipe.TextureSize = new Vector2(SwipeSheet.Side, SwipeSheet.Side);
            slot.SwipeSheetShown = sheet;
            slot.SwipeFrame = -1;
        }

        var gone = 1f - Math.Clamp(debuff.SecondsLeft / debuff.FullSeconds, 0f, 1f);
        var frame = SwipeSheet.FrameOf(gone);
        if (style.SwipeReversed)
            frame = SwipeSheet.Frames - 1 - frame;
        if (slot.SwipeFrame != frame)
        {
            var (u, v) = SwipeSheet.Place(frame);
            swipe.TextureCoordinates = new Vector2(u, v);
            slot.SwipeFrame = frame;
        }
        Look(swipe, place, size, k, style.SwipeColor);
        swipe.IsVisible = true;
    }

    // Castbar: like the healthbar, centered right under everything else (the click zone).
    private void LayoutCastbar(AddonNamePlate.NamePlateObject* plate, PlateBar bar, ICharacter owner, NameplateType kind, NameplateCastbar style)
    {
        ShownCast? casting = null;
        if (style.Show && kind != NameplateType.FriendlyNpc && owner is IBattleChara fighter)
            casting = TestCasts.Contains(kind) ? CastReader.ReadTest() : CastReader.Read(fighter);

        var root = plate->RootComponentNode;
        if (casting is not { } cast || root == null)
        {
            bar.Glow!.IsVisible = false;
            bar.Cast?.Hide();
            return;
        }

        if (bar.Cast == null)
        {
            // Made at the first cast, then kept on the plate. Back to front.
            var first = root->Component->UldManager.RootNode;
            var made = new CastPieces { Back = NewPiece(), Fill = NewPiece(), Name = NewText(), Time = NewText(), Total = NewText() };
            made.Back.AttachNode(first, NodePosition.AfterAllSiblings);
            made.Fill.AttachNode(first, NodePosition.AfterAllSiblings);
            made.Name.AttachNode(first, NodePosition.AfterAllSiblings);
            made.Time.AttachNode(first, NodePosition.AfterAllSiblings);
            made.Total.AttachNode(first, NodePosition.AfterAllSiblings);
            // The time changes ten times a second: better the last one for a moment than nothing.
            made.Time.KeepsOld = true;
            bar.Cast = made;
        }

        var pieces = bar.Cast;
        var k = bar.K;
        var c = bar.Center;
        var w = Math.Max(1, style.Width);
        var h = Math.Max(1, style.Height);
        var pad = Math.Clamp(style.Padding, 0, Math.Min(w, h) / 2);
        // Whole steps from the bar's corner, so every edge falls on a whole pixel (see FixDrawnSize).
        var x = MathF.Round(-w / 2f + style.X - bar.Corner.X) + bar.Corner.X;
        var y = MathF.Round(bar.ZoneOffset.Y + bar.ZoneSize.Y / 2f + NameplateStyle.BaseIconGap + style.Y - bar.Corner.Y) + bar.Corner.Y;

        var special = cast.Interruptible && style.UseInterruptColors;
        Look(pieces.Back, Place(c, k, x, y), new Vector2(w, h), k, special ? style.InterruptBackColor : style.BackColor);
        pieces.Back.IsVisible = true;
        var fillWidth = (w - 2 * pad) * Math.Clamp(cast.Current / cast.Total, 0f, 1f);
        Look(pieces.Fill, Place(c, k, x + pad, y + pad), new Vector2(fillWidth, h - 2 * pad), k, special ? style.InterruptFillColor : style.FillColor);
        pieces.Fill.IsVisible = fillWidth >= 0.5f;

        LayoutGlow(bar, cast.Interruptible && style.Glow, new Vector2(x, y), w, h, style);

        var name = style.NameText;
        if (name.Show && cast.Name != "")
            UpdateText(pieces.Name, Place(c, k, x + name.Inset, y), new Vector2(MathF.Max(1f, w - name.Inset), h), k, AlignmentType.Left,
                ShortName(cast.Name, name.ShortenNames, name.ShortenOver), name.Size, name.Font, name.Bold, name.Color, name.OutlineColor);
        else
            pieces.Name.Hide();

        // "1.2" and "/ 2.5" apart: only the first one changes, and its numbers are the same for every cast.
        var time = style.TimeText;
        if (time.Show)
        {
            var end = w - time.Inset;
            var totalWidth = UpdateText(pieces.Total, Place(c, k, x, y), new Vector2(MathF.Max(1f, end), h), k, AlignmentType.Right, "/ " + Tenths(cast.Total), time.Size, time.Font, time.Bold, time.Color, time.OutlineColor);
            var space = MathF.Round(time.Size * 0.3f);
            UpdateText(pieces.Time, Place(c, k, x, y), new Vector2(MathF.Max(1f, end - totalWidth - space), h), k, AlignmentType.Right, Tenths(cast.Current), time.Size, time.Font, time.Bold, time.Color, time.OutlineColor);
        }
        else
        {
            pieces.Time.Hide();
            pieces.Total.Hide();
        }
    }

    private static string Tenths(float seconds) => (MathF.Floor(seconds * 10f + 0.001f) / 10f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    // A soft, pulsing glow around the castbar. Its piece is behind all our others.
    private static void LayoutGlow(PlateBar bar, bool show, Vector2 corner, int w, int h, NameplateCastbar style)
    {
        var glow = bar.Glow!;
        var size = Math.Clamp(style.GlowSize, 1, 64);
        if (!show)
        {
            glow.IsVisible = false;
            return;
        }

        if (bar.GlowDrawn != (w, h, size))
        {
            // A fresh texture: the piece takes it over, and frees the one it had.
            var full = new Vector2(w + 2 * size, h + 2 * size);
            glow.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32((int)full.X, (int)full.Y), GlowSheet.Draw(w, h, size), "N'yar'pit glow"));
            glow.TextureSize = full;
            bar.GlowDrawn = (w, h, size);
        }

        // Between 40% and 100% strong. The same clock for all, so they pulse together.
        var turns = Environment.TickCount64 % 600_000 / 1000f * style.GlowPulse / 10f;
        var pulse = style.GlowPulse <= 0 ? 1f : 0.7f + 0.3f * MathF.Cos(turns * MathF.Tau);
        var color = style.GlowColor with { W = style.GlowColor.W * pulse };
        Look(glow, Place(bar.Center, bar.K, corner.X - size, corner.Y - size), new Vector2(w + 2 * size, h + 2 * size), bar.K, color);
        glow.IsVisible = true;
    }

    // Left or right text of the healthbar. Returns its width (0 when off).
    private float BarText(OwnText node, NameplateText text, ICharacter owner, Vector2 position, Vector2 size, float k, AlignmentType alignment)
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
    private static string HpPercent(ICharacter owner)
    {
        if (owner.CurrentHp == 0)
            return "0%";
        if (owner.CurrentHp >= owner.MaxHp)
            return "100%";
        return $"{Math.Clamp((int)(owner.CurrentHp * 100.0 / owner.MaxHp), 1, 99)}%";
    }

    // Players can be colored by role or job; everyone else, and unknown jobs, use the tab's own Fill color.
    private static Vector4 FillColor(ICharacter owner, NameplateStyle style)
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

    // Returns the text's drawn width (before our size correction k).
    // One of our fonts: a picture of the text (FontPictures). Axis, the game's font: the game's own text piece.
    private float UpdateText(OwnText node, Vector2 position, Vector2 size, float k, AlignmentType alignment, string text, int textSize, NameplateFont font, bool bold, Vector4 color, Vector4 outline)
    {
        if (font != NameplateFont.Axis)
        {
            // The game's title marks are not in our fonts: the similar FC tag marks are.
            var ours = text.Replace('《', '«').Replace('》', '»');
            if (ours != "" && fontPictures.CanShow(font, ours))
                return ShowPicture(node, position, size, k, alignment, new PictureLook(ours, font, Math.Clamp(textSize, 6, 64), bold, color, outline));
        }

        node.HidePicture();
        return SetText(node, position, size, k, alignment, text, textSize, TextFlags.Edge, color, outline);
    }

    private float ShowPicture(OwnText node, Vector2 position, Vector2 size, float k, AlignmentType alignment, PictureLook look)
    {
        if (!node.Gone)
            node.IsVisible = false;

        if (node.Picture == null || node.PictureLook != look)
        {
            // Drawing a new text takes about 1.5 ms, so only a few per frame; texts seen before are kept and cost nothing.
            if (!fontPictures.TryGetKept(look.Text, look.Font, look.Size, look.Bold, look.Color, look.Outline, out var drawn) && picturesLeft > 0)
            {
                picturesLeft--;
                drawn = fontPictures.Draw(look.Text, look.Font, look.Size, look.Bold, look.Color, look.Outline);
            }

            if (drawn != null)
            {
                // A fresh texture each time: the piece takes it over, and frees the one it had.
                var texture = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(drawn.PixelWidth, drawn.PixelHeight), drawn.Pixels, "N'yar'pit text");
                if (node.Picture == null)
                {
                    node.Picture = new OwnPiece { WrapMode = WrapMode.Stretch, TextureCoordinates = Vector2.Zero };
                    node.Picture.LoadTexture(texture);
                    node.Picture.AttachNode((AtkResNode*)node.Node, NodePosition.AfterAllSiblings);
                }
                else
                {
                    node.Picture.LoadTexture(texture);
                }
                node.Picture.TextureSize = new Vector2(drawn.PixelWidth, drawn.PixelHeight);
                node.Picture.Size = drawn.Size;
                node.Drawn = drawn;
                node.PictureLook = look;
            }
            else if (node.Picture == null || node.Drawn == null || (node.PictureLook.Text != look.Text && !node.KeepsOld))
            {
                // Its turn comes in one of the next frames. Never show another character's text meanwhile.
                node.HidePicture();
                return 0f;
            }
        }

        var picture = node.Drawn!;
        var left = alignment switch
        {
            AlignmentType.Right => size.X - picture.TextWidth,
            AlignmentType.Center => (size.X - picture.TextWidth) / 2f,
            _ => 0f,
        };
        var place = position + new Vector2(left - picture.Margin, size.Y / 2f - picture.MiddleY) * k;
        if (node.Picture!.Position != place)
            node.Picture.Position = place;
        if (node.Picture.Scale != new Vector2(k, k))
            node.Picture.Scale = new Vector2(k, k);
        node.Picture.IsVisible = true;
        return picture.TextWidth;
    }

    // The game's own font (Axis). No bold: the game ignores its own Bold flag here.
    private static float SetText(OwnText node, Vector2 position, Vector2 size, float k, AlignmentType alignment, string text, int textSize, TextFlags flags, Vector4 color, Vector4 outline)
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
        => bar.Glow == null || bar.Glow.Gone || bar.Cast is { AnyGone: true } || bar.Back == null || bar.Back.Gone || bar.Fill == null || bar.Fill.Gone ||
           bar.Icon == null || bar.Icon.Gone || bar.Service == null || bar.Service.Gone || bar.TextA == null || bar.TextA.AnyGone || bar.TextB == null || bar.TextB.AnyGone ||
           bar.Debuffs.Exists(d => d.AnyGone);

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
            Glow = NewPiece(),
            Back = NewPiece(),
            Fill = NewPiece(),
            Icon = new OwnIcon { IsVisible = false },
            Service = new OwnIcon { IsVisible = false },
            TextA = NewText(),
            TextB = NewText(),
        };
        bar.Glow.IsVisible = false;
        bar.Glow.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Back.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Fill.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Icon.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Service.AttachNode(first, NodePosition.AfterAllSiblings);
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
        if (bar.Glow is { Gone: false })
            bar.Glow.IsVisible = false;
        bar.Cast?.Hide();
        if (bar.Back is { Gone: false })
            bar.Back.IsVisible = false;
        if (bar.Fill is { Gone: false })
            bar.Fill.IsVisible = false;
        if (bar.Icon is { Gone: false })
            bar.Icon.IsVisible = false;
        if (bar.Service is { Gone: false })
            bar.Service.IsVisible = false;
        bar.TextA?.Hide();
        bar.TextB?.Hide();
        foreach (var debuff in bar.Debuffs)
            debuff.Hide();
    }

    private static void DisposeBar(PlateBar bar)
    {
        if (bar.Glow is { Gone: false })
            bar.Glow.Dispose();
        bar.Cast?.DisposeAll();
        bar.Cast = null;
        if (bar.Back is { Gone: false })
            bar.Back.Dispose();
        if (bar.Fill is { Gone: false })
            bar.Fill.Dispose();
        if (bar.Icon is { Gone: false })
            bar.Icon.Dispose();
        if (bar.Service is { Gone: false })
            bar.Service.Dispose();
        bar.TextA?.DisposeAll();
        bar.TextB?.DisposeAll();
        foreach (var debuff in bar.Debuffs)
            debuff.DisposeAll();
        bar.Debuffs.Clear();
        bar.Glow = bar.Back = bar.Fill = null;
        bar.Icon = bar.Service = null;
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
                HideGamePieces(plate, simple, simple && bars[(nint)plate].MarkerMoved);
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
                if (simple)
                    HideGamePieces(plate, true, bars[(nint)plate].MarkerMoved);
                if (simple && bars[(nint)plate].Style.IsFixedSize())
                    FixDrawnSize(bars[(nint)plate], (AtkResNode*)plate->RootComponentNode);
                FitOrRestoreZone((AtkResNode*)plate->NameplateCollision, (AtkResNode*)plate->RootComponentNode, simple ? bars[(nint)plate] : null);
                // The marker has its own click zone above the head: when the marker moves, so does the zone.
                FitOrRestoreZone((AtkResNode*)plate->MarkerCollision, (AtkResNode*)plate->RootComponentNode, simple && bars[(nint)plate].MarkerMoved ? bars[(nint)plate] : null);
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

        // Whole pixels: a plate's place on screen is rarely a whole pixel (dump: 1732.7), which made thin borders uneven.
        // All our pieces move together by the same part of a pixel, so that the bar's corner falls on a whole one.
        var center = bar.Pivot + (bar.Center - bar.Pivot) / kOld * kNow;
        var corner = center + bar.Corner * kNow;
        var screen = new Vector2(root->ScreenX + corner.X * root->Transform.M11, root->ScreenY + corner.Y * root->Transform.M22);
        var shift = new Vector2(MathF.Round(screen.X) - screen.X, MathF.Round(screen.Y) - screen.Y);

        if (bar.Glow is { Gone: false }) Redraw((AtkResNode*)bar.Glow.Node, root, bar.Pivot, kOld, kNow, shift);
        if (bar.Back is { Gone: false }) Redraw((AtkResNode*)bar.Back.Node, root, bar.Pivot, kOld, kNow, shift);
        if (bar.Cast is { } cast)
        {
            if (!cast.Back.Gone) Redraw((AtkResNode*)cast.Back.Node, root, bar.Pivot, kOld, kNow, shift);
            if (!cast.Fill.Gone) Redraw((AtkResNode*)cast.Fill.Node, root, bar.Pivot, kOld, kNow, shift);
            RedrawText(cast.Name, root, bar.Pivot, kOld, kNow, shift);
            RedrawText(cast.Time, root, bar.Pivot, kOld, kNow, shift);
            RedrawText(cast.Total, root, bar.Pivot, kOld, kNow, shift);
        }
        if (bar.Fill is { Gone: false }) Redraw((AtkResNode*)bar.Fill.Node, root, bar.Pivot, kOld, kNow, shift);
        if (bar.Icon is { Gone: false }) Redraw((AtkResNode*)bar.Icon.Node, root, bar.Pivot, kOld, kNow, shift);
        if (bar.Service is { Gone: false }) Redraw((AtkResNode*)bar.Service.Node, root, bar.Pivot, kOld, kNow, shift);
        RedrawText(bar.TextA, root, bar.Pivot, kOld, kNow, shift);
        RedrawText(bar.TextB, root, bar.Pivot, kOld, kNow, shift);
        foreach (var debuff in bar.Debuffs)
        {
            if (debuff.Icon is { Gone: false }) Redraw((AtkResNode*)debuff.Icon.Node, root, bar.Pivot, kOld, kNow, shift);
            if (debuff.Border is { Gone: false }) Redraw((AtkResNode*)debuff.Border.Node, root, bar.Pivot, kOld, kNow, shift);
            if (debuff.Square is { Gone: false }) Redraw((AtkResNode*)debuff.Square.Node, root, bar.Pivot, kOld, kNow, shift);
            if (debuff.Swipe is { Gone: false }) Redraw((AtkResNode*)debuff.Swipe.Node, root, bar.Pivot, kOld, kNow, shift);
            RedrawText(debuff.Stacks, root, bar.Pivot, kOld, kNow, shift);
            RedrawText(debuff.Time, root, bar.Pivot, kOld, kNow, shift);
        }

        // The click zone (fitted right after this) uses the new value too.
        bar.Center = center;
        bar.K = kNow;
    }

    private static void RedrawText(OwnText? text, AtkResNode* root, Vector2 c, float kOld, float kNow, Vector2 shift)
    {
        if (text == null)
            return;
        if (!text.Gone)
            Redraw((AtkResNode*)text.Node, root, c, kOld, kNow, shift);
        if (text.Picture is { Gone: false })
            Redraw((AtkResNode*)text.Picture.Node, root, c, kOld, kNow, shift);
    }

    private static void Redraw(AtkResNode* node, AtkResNode* root, Vector2 c, float kOld, float kNow, Vector2 shift)
    {
        if (node == null)
            return;

        // Offset from the pivot as placed with the old k, then placed again with the new k (plate units).
        var x = c.X + (node->X - c.X) / kOld * kNow;
        var y = c.Y + (node->Y - c.Y) / kOld * kNow;
        node->ScreenX = root->ScreenX + x * root->Transform.M11 + shift.X;
        node->ScreenY = root->ScreenY + y * root->Transform.M22 + shift.Y;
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
        if (bar.Glow is { Gone: false }) Unfade((AtkResNode*)bar.Glow.Node, inFront);
        if (bar.Back is { Gone: false }) Unfade((AtkResNode*)bar.Back.Node, inFront);
        if (bar.Cast is { } cast)
        {
            if (!cast.Back.Gone) Unfade((AtkResNode*)cast.Back.Node, inFront);
            if (!cast.Fill.Gone) Unfade((AtkResNode*)cast.Fill.Node, inFront);
            UnfadeText(cast.Name, inFront);
            UnfadeText(cast.Time, inFront);
            UnfadeText(cast.Total, inFront);
        }
        if (bar.Fill is { Gone: false }) Unfade((AtkResNode*)bar.Fill.Node, inFront);
        if (bar.Icon is { Gone: false }) Unfade((AtkResNode*)bar.Icon.Node, inFront);
        if (bar.Service is { Gone: false }) Unfade((AtkResNode*)bar.Service.Node, inFront);
        UnfadeText(bar.TextA, inFront);
        UnfadeText(bar.TextB, inFront);
        foreach (var debuff in bar.Debuffs)
        {
            if (debuff.Icon is { Gone: false }) Unfade((AtkResNode*)debuff.Icon.Node, inFront);
            if (debuff.Border is { Gone: false }) Unfade((AtkResNode*)debuff.Border.Node, inFront);
            if (debuff.Square is { Gone: false }) Unfade((AtkResNode*)debuff.Square.Node, inFront);
            if (debuff.Swipe is { Gone: false }) Unfade((AtkResNode*)debuff.Swipe.Node, inFront);
            UnfadeText(debuff.Stacks, inFront);
            UnfadeText(debuff.Time, inFront);
        }
    }

    private static void UnfadeText(OwnText? text, bool inFront)
    {
        if (text == null)
            return;
        if (!text.Gone)
            Unfade((AtkResNode*)text.Node, inFront);
        if (text.Picture is { Gone: false })
            Unfade((AtkResNode*)text.Picture.Node, inFront);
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

    // The game's HP bar, name and icon (and the marker above the head when ours shows it). Done in PreDraw and also right after the game's update: at low HP the game seems to
    // rewrite the bar's transparency every frame (pulse), and works out the drawn alpha (Alpha_2) before PreDraw, so its
    // bar came back (owner, 2026-12-15).
    private void HideGamePieces(AddonNamePlate.NamePlateObject* plate, bool hide, bool hideMarker)
    {
        HideOrRestore((AtkResNode*)plate->MarkerIcon, hideMarker);
        HideOrRestore((AtkResNode*)plate->GaugeBackground, hide);
        HideOrRestore((AtkResNode*)plate->GaugeFill, hide);
        HideOrRestore((AtkResNode*)plate->GaugeContainer, hide);
        HideOrRestore((AtkResNode*)plate->NameText, hide);
        HideOrRestore((AtkResNode*)plate->NameIcon, hide);

        // Image #5: a red copy of the bar, normally hidden (dumps), probably the low HP or damage flash.
        var root = plate->RootComponentNode;
        if (root != null && root->Component != null)
            HideOrRestore(root->Component->UldManager.SearchNodeById(5), hide);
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
            // What is really drawn; the game works it out again at each update, so nothing to put back.
            node->Alpha_2 = 0;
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
                HideGamePieces(plate, false, false);
                FitOrRestoreZone((AtkResNode*)plate->NameplateCollision, (AtkResNode*)plate->RootComponentNode, null);
                FitOrRestoreZone((AtkResNode*)plate->MarkerCollision, (AtkResNode*)plate->RootComponentNode, null);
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
        fontPictures.Dispose();
        foreach (var sheet in swipeSheets)
            sheet?.Dispose();
        Array.Clear(swipeSheets);
    }
}
