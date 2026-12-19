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
using static NYarPit.OwnPieces;

namespace NYarPit;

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
    // How many frames in a row nothing shows because its picture waits for its turn. Too long: the game's text should show again.
    public int Waited;
    public bool IsWaiting => Waited is > 0 and < 30;
    // On a stretched hotbar button: the opposite, so letters keep their shape.
    public System.Numerics.Vector2 Unstretch = System.Numerics.Vector2.One;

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
        // Our own job icon (Reskin > Icons), in the same place as Icon and instead of it.
        public OwnPiece? Job;
        public JobPicture? JobShown;
        // Friendly NPCs: what they do (shop, repairs...). Players: their online status (busy, away...).
        public OwnIcon? Service;
        // Debuffs: made as needed, then kept for the next ones.
        public readonly DebuffList Debuffs = new();
        public readonly List<ShownDebuff> ShownDebuffs = [];
        public ulong DebuffsOf;
        public long DebuffsReadAt;
        public CastPieces? Cast;
        // Around the targeted or hovered nameplate; made when first needed.
        public CornerPieces? Corners;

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
    private readonly OwnTexts texts = new();

    // Straight from the game's own files, so texture mods do not change where the frame is.

    // Tabs whose "Show test debuffs" is on (not saved).
    public readonly HashSet<NameplateType> TestDebuffs = [];
    public readonly HashSet<NameplateType> TestCasts = [];
    private readonly AuraIcons auraIcons;
    private const int PicturesPerFrame = 2;

    public bool IsFontInstalled(NameplateFont font) => texts.IsFontInstalled(font);

    private bool loggedUpdateError, loggedDrawError, loggedZoneError;

    // Seen alive as an enemy. A body may get another label from the game, and then it would be a "companion".
    private readonly HashSet<ulong> enemies = [];
    private readonly HashSet<string> loggedBodies = [];
    private const int MostEnemies = 2000; // then it starts again: only bodies lying around at that moment are forgotten

    // A dead enemy, whatever the game calls it now.
    private bool IsBody(AddonNamePlate.NamePlateObject* plate, IGameObject owner)
    {
        if (owner is not IBattleNpc fighter)
            return false;
        var isEnemy = plate->NamePlateKind == UIObjectKind.BattleNpcEnemy;
        if (!fighter.IsDead && (fighter.CurrentHp > 0 || fighter.MaxHp == 0))
        {
            if (enemies.Count >= MostEnemies)
                enemies.Clear();
            if (isEnemy)
                enemies.Add(fighter.GameObjectId);
            else
                enemies.Remove(fighter.GameObjectId); // it changed sides
            return false;
        }
        if (!isEnemy && !enemies.Contains(fighter.GameObjectId) && !fighter.StatusFlags.HasFlag(Dalamud.Game.ClientState.Objects.Enums.StatusFlags.Hostile))
            return false;
        var state = $"plate kind {plate->NamePlateKind}, dead {fighter.IsDead}, has HP {fighter.MaxHp > 0}";
        if (loggedBodies.Add(state))
            Plugin.Log.Information($"NameplateBars: first dead enemy like this: {state}, HP {fighter.CurrentHp}, marks {fighter.StatusFlags}.");
        return true;
    }

    public NameplateBars(Plugin plugin)
    {
        auraIcons = new AuraIcons(texts);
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

    // Our Targeted corners are on the target's nameplate right now (TargetArrowHider).
    public bool TargetCornersShown { get; private set; }

    // Characters whose nameplate is ours right now, with our castbar switched on (BossCastHider).
    private readonly HashSet<uint> castbarsOf = [];
    public bool HasCastbars => castbarsOf.Count > 0;
    public bool ReplacesCastbarOf(uint entityId) => castbarsOf.Contains(entityId);

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("NameplateBars.OnUpdate");
        TargetCornersShown = false;
        castbarsOf.Clear();
        try
        {
            texts.NewFrame(PicturesPerFrame);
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

        IGameObject? owner = null;
        NameplateType? kind = null;
        var isBody = false;
        if (show)
        {
            var id = plugin.NameplateInspector.OwnerOf(key);
            owner = id == 0 ? null : Plugin.ObjectTable.SearchById(id);
            isBody = owner != null && IsBody(plate, owner);
            kind = owner == null ? null : isBody ? NameplateType.HostileNpc : NameplateTypes.Of(plate->NamePlateKind, plate->UseAttackCursor, owner);
            show = kind != null;
        }

        // Which kind of nameplate this is, and that kind's settings. Kind switched off: the game's own nameplate stays.
        NameplateStyle? style = null;
        if (show)
        {
            style = Config.NameplateStyleOf(kind!.Value);
            // Wherever the game shows a name or an HP bar: its own HP bar settings do not count (owner, 2026-12-16; the names
            // are kept on by GameNameplateSettings). Friendly NPCs (quest NPCs, vendors), minions and objects need their name.
            show = style.Enabled && (!NameplateTypes.IsTextOnly(kind.Value) || hasName && NameOf(key, owner!) != "");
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
        bar.ServiceId = isNpc && style.TextOnly.ShowService && owner!.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc ? NpcServices.IconOf(owner.BaseId)
            : owner is IPlayerCharacter someone && plugin.NameplateInspector.HasStatus(key) ? (int)(someone.OnlineStatus.ValueNullable?.Icon ?? 0) : 0;
        bar.SimpleShown = true;

        // The game scales the whole plate with distance (seen 0.77 to 1.26). To keep ours the same size, each of our
        // pieces gets scale k = 1 / plate scale, and is placed around a center c (which still follows the plate).
        // On screen: plate scale x k = 1, so sizes stay as set.
        // The plate scale used here is last frame's; FixDrawnSize redoes it right after the game's update.
        var plateScale = plate->RootComponentNode != null ? ((AtkResNode*)plate->RootComponentNode)->ScaleX : 1f;
        bar.K = style!.IsFixedSize() ? 1f / MathF.Max(SmallestScale, plateScale) : 1f;
        bar.Pivot = PivotOf((AtkResNode*)plate->RootComponentNode);

        // A dead enemy has no nameplate, however long its body stays (owner, 2026-12-18: very visible in duties). The game
        // keeps the plate, so the game's pieces stay hidden too (SimpleShown), and the click zone shrinks to one point.
        if (isBody)
        {
            HideOurs(bar);
            bar.SimpleShown = true;
            bar.ZoneOffset = bar.ZoneSize = Vector2.Zero;
            // Still the target for a moment: the game's arrow must not flash up now that our corners are gone.
            if (Config.NameplateTargeted.Show && Plugin.TargetManager.Target?.GameObjectId == owner!.GameObjectId)
                TargetCornersShown = true;
            return;
        }

        if (style.Mode == NameplateMode.TextOnly)
            LayoutTextOnly(key, bar, owner!, style.TextOnly);
        else
            LayoutNameplate(key, bar, (ICharacter)owner!, style); // the others are text only
        LayoutDebuffs(plate, bar, owner!, kind!.Value, style.Debuffs);
        LayoutCastbar(plate, bar, owner!, kind!.Value, style.Castbar);
        LayoutCorners(plate, bar, owner!);
        if (style.Castbar.Show && !NameplateTypes.IsTextOnly(kind!.Value))
            castbarsOf.Add(owner!.EntityId);
    }

    // Objects often have a longer name on the plate than of their own ("Lv. 90 ..."): the game's.
    private string NameOf(nint key, IGameObject owner)
        => plugin.NameplateInspector.ShownNameOf(key) is { Length: > 0 } shown ? shown : owner.Name.TextValue;

    // Corners around the healthbar, or around everything shown in Text only. Targeted wins over hovered.
    private void LayoutCorners(AddonNamePlate.NamePlateObject* plate, PlateBar bar, IGameObject owner)
    {
        // Hovered: the mouse is on the nameplate, or on the character itself.
        var targets = Plugin.TargetManager;
        var style = IsOwner(targets.Target) && Config.NameplateTargeted.Show ? Config.NameplateTargeted
            : (IsOwner(targets.MouseOverNameplateTarget) || IsOwner(targets.MouseOverTarget)) && Config.NameplateHovered.Show ? Config.NameplateHovered
            : null;
        if (style == null)
        {
            bar.Corners?.Hide();
            return;
        }

        bar.Corners ??= new CornerPieces(plate->RootComponentNode->Component->UldManager.RootNode);
        // Whole steps from the point that is kept on a whole pixel (see FixDrawnSize).
        var min = Whole(bar.ZoneOffset - bar.ZoneSize / 2f);
        var max = Whole(bar.ZoneOffset + bar.ZoneSize / 2f);
        bar.Corners.Layout(bar.Center, bar.K, min, max, style == Config.NameplateTargeted, style);
        if (style == Config.NameplateTargeted)
            TargetCornersShown = true;

        bool IsOwner(IGameObject? target) => target != null && target.GameObjectId == owner.GameObjectId;
        Vector2 Whole(Vector2 v) => new(MathF.Round(v.X - bar.Corner.X) + bar.Corner.X, MathF.Round(v.Y - bar.Corner.Y) + bar.Corner.Y);
    }

    // The game's own scaling point of the plate. Dumps: (144,112), the bottom middle (root screen = pos + origin x (1 - scale)).
    private static Vector2 PivotOf(AtkResNode* root)
        => root != null && (root->OriginX != 0f || root->OriginY != 0f) ? new Vector2(root->OriginX, root->OriginY) : new Vector2(144f, 112f);

    // Nameplate: healthbar, left and right text inside it, icon where it is anchored.
    private void LayoutNameplate(nint key, PlateBar bar, ICharacter owner, NameplateStyle style)
    {
        var w = Math.Max(1, style.Width);
        var h = Math.Max(1, style.Height);
        var pad = Math.Clamp(style.Padding, 0, Math.Min(w, h) / 2);
        var hp = owner.MaxHp == 0 ? 1f : Math.Clamp(owner.CurrentHp / (float)owner.MaxHp, 0f, 1f);
        var k = bar.K;
        var c = Place(bar.Pivot, k, style.X + w / 2f - bar.Pivot.X, style.Y + h / 2f - bar.Pivot.Y);
        bar.Center = c;
        bar.ZoneOffset = Vector2.Zero;
        bar.ZoneSize = new Vector2(w, h);
        bar.Corner = new Vector2(-w / 2f, -h / 2f);

        Look(bar.Back!, Place(c, k, -w / 2f, -h / 2f), new Vector2(w, h), k, style.BackColor);
        var fillWidth = (w - 2 * pad) * hp;
        Look(bar.Fill!, Place(c, k, -w / 2f + pad, -h / 2f + pad), new Vector2(MathF.Max(0f, fillWidth), h - 2 * pad), k, AggroColor(bar) ?? FillColor(owner, style));
        bar.Back!.IsVisible = true;
        bar.Fill!.IsVisible = fillWidth >= 0.5f;

        // The icon, and the online status. An icon on the outer side of a text takes the text's place at the edge: the text
        // moves over to make room. Both in the same place: the status comes between the icon and the text (or the bar).
        var icon = style.Icon;
        var iconId = icon.Show ? bar.IconId : 0;
        var status = style.Status;
        var statusId = status.Show ? bar.ServiceId : 0;
        var iconSize = MathF.Max(1f, MathF.Round(h * icon.ScalePercent / 100f));
        var statusSize = MathF.Max(1f, MathF.Round(h * status.ScalePercent / 100f));
        var leftStart = -w / 2f + style.LeftText.Inset + Room(NameplateIconAnchor.LeftTextLeft);
        var rightEnd = w / 2f - style.RightText.Inset - Room(NameplateIconAnchor.RightTextRight);

        var leftWidth = BarText(bar.TextA!, style.LeftText, owner, Place(c, k, leftStart, -h / 2f), new Vector2(MathF.Max(1f, w / 2f - leftStart), h), k, AlignmentType.Left);
        var rightWidth = BarText(bar.TextB!, style.RightText, owner, Place(c, k, -w / 2f, -h / 2f), new Vector2(MathF.Max(1f, rightEnd + w / 2f), h), k, AlignmentType.Right);

        var statusRoom = statusId > 0 && status.Anchor == icon.Anchor ? statusSize + NameplateStyle.BaseIconGap : 0f;
        ShowNameIcon(bar, iconId, new Vector2(AnchorX(icon.Anchor, iconSize, statusRoom) + icon.X, -iconSize / 2f + icon.Y), iconSize);
        UpdateIcon(bar.Service!, statusId, Place(c, k, AnchorX(status.Anchor, statusSize, 0f) + status.X, -statusSize / 2f + status.Y), statusSize, k);

        float Room(NameplateIconAnchor anchor)
            => (iconId > 0 && icon.Anchor == anchor ? iconSize + NameplateStyle.BaseIconGap : 0f)
             + (statusId > 0 && status.Anchor == anchor ? statusSize + NameplateStyle.BaseIconGap : 0f);

        // Left side of an icon; further = the room of what comes between it and its anchor.
        float AnchorX(NameplateIconAnchor anchor, float size, float further) => anchor switch
        {
            NameplateIconAnchor.BarRight => w / 2f + NameplateStyle.BaseIconGap + further,
            NameplateIconAnchor.LeftTextLeft => leftStart - NameplateStyle.BaseIconGap - size - further,
            NameplateIconAnchor.LeftTextRight => leftStart + leftWidth + NameplateStyle.BaseIconGap + further,
            NameplateIconAnchor.RightTextLeft => rightEnd - rightWidth - NameplateStyle.BaseIconGap - size - further,
            NameplateIconAnchor.RightTextRight => rightEnd + NameplateStyle.BaseIconGap + further,
            _ => -w / 2f - NameplateStyle.BaseIconGap - size - further,
        };
    }

    // Text only: the name (with FC tag) centered on X/Y, the title above or below it like the game, the icon beside the name.
    private void LayoutTextOnly(nint key, PlateBar bar, IGameObject owner, NameplateTextOnly style)
    {
        bar.Back!.IsVisible = bar.Fill!.IsVisible = false;

        var k = bar.K;
        var c = Place(bar.Pivot, k, style.X - bar.Pivot.X, style.Y - bar.Pivot.Y);
        bar.Center = c;

        var isPlayer = owner is IPlayerCharacter;
        var name = ShortName(NameOf(key, owner), style.ShortenNames, style.ShortenOver);
        var tag = style.ShowTag && isPlayer ? plugin.NameplateInspector.TagOf(key) : "";
        if (tag != "")
            name = style.TagBefore ? $"{tag} {name}" : $"{name} {tag}";

        var color = owner is IPlayerCharacter player && style.UseJobColor ? JobColors.Of(player.ClassJob.RowId, style.JobColorMode) ?? style.Color : AggroColor(bar) ?? style.Color;
        var line = MathF.Round(Math.Clamp(style.Size, 6, 64) * 1.4f);
        const float Box = 600f; // wide enough for any name; the text is centered in it
        var nameWidth = texts.Update(bar.TextA!, Place(c, k, -Box / 2f, -line / 2f), new Vector2(Box, line), k, AlignmentType.Center, name, style.Size, style.Font, style.Bold, color, style.OutlineColor);

        // Around everything shown: this becomes the click zone.
        var min = new Vector2(-nameWidth / 2f, -line / 2f);
        var max = -min;

        var title = style.ShowTitle ? plugin.NameplateInspector.TitleOf(key) : ("", false);
        // Friendly NPCs: from the game's data, in the marks the game puts around titles.
        if (style.ShowTitle && title.Item1 == "" && owner.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventNpc
            && NpcServices.TitleOf(owner.BaseId) is var job and not "")
            title = ($"《{job}》", false);
        if (title.Item1 != "")
        {
            var titleTop = title.Item2 ? -line * 1.5f : line / 2f;
            var titleWidth = texts.Update(bar.TextB!, Place(c, k, -Box / 2f, titleTop), new Vector2(Box, line), k, AlignmentType.Center, title.Item1, style.Size, style.Font, style.Bold, color, style.OutlineColor);
            min = Vector2.Min(min, new Vector2(-titleWidth / 2f, titleTop));
            max = Vector2.Max(max, new Vector2(titleWidth / 2f, titleTop + line));
        }
        else
        {
            bar.TextB!.Hide();
        }

        // NPCs: the icons go beside the widest of name and title, and in the middle of the height of both.
        var halfText = isPlayer ? nameWidth / 2f : max.X;
        var middleY = isPlayer ? 0f : (min.Y + max.Y) / 2f;

        // Players: the online status is right beside the name, and the icon beyond it when both are on the same side.
        var statusSize = MathF.Max(1f, MathF.Round(line * style.StatusScalePercent / 100f));
        var statusId = isPlayer && style.ShowStatus ? bar.ServiceId : 0;
        var besideName = halfText + NameplateStyle.BaseIconGap;
        var iconFrom = besideName + (statusId > 0 && style.StatusAfter == style.IconAfter ? statusSize + NameplateStyle.BaseIconGap : 0f);

        var iconId = style.ShowIcon ? bar.IconId : 0;
        var iconSize = MathF.Max(1f, MathF.Round(line * style.IconScalePercent / 100f));
        var iconX = (style.IconAfter ? iconFrom : -iconFrom - iconSize) + style.IconX;
        var iconY = middleY - iconSize / 2f + style.IconY;
        ShowNameIcon(bar, iconId, new Vector2(iconX, iconY), iconSize);
        if (iconId > 0)
        {
            min = Vector2.Min(min, new Vector2(iconX, iconY));
            max = Vector2.Max(max, new Vector2(iconX + iconSize, iconY + iconSize));
        }

        // What the NPC does: beside the name, or beyond the head marker when that is on the same side.
        var serviceId = isPlayer ? statusId : bar.ServiceId;
        var serviceSize = isPlayer ? statusSize : MathF.Max(1f, MathF.Round(line * style.ServiceScalePercent / 100f));
        var beyondMarker = iconId > 0 && style.IconAfter == style.ServiceAfter;
        var serviceX = (style.ServiceAfter
            ? (beyondMarker ? iconX + iconSize : halfText) + NameplateStyle.BaseIconGap
            : (beyondMarker ? iconX : -halfText) - NameplateStyle.BaseIconGap - serviceSize) + style.ServiceX;
        var serviceY = middleY - serviceSize / 2f + (isPlayer ? style.StatusY : style.ServiceY);
        if (isPlayer)
            serviceX = (style.StatusAfter ? besideName : -besideName - statusSize) + style.StatusX;
        UpdateIcon(bar.Service!, serviceId, Place(c, k, serviceX, serviceY), serviceSize, k);
        if (serviceId > 0)
        {
            min = Vector2.Min(min, new Vector2(serviceX, serviceY));
            max = Vector2.Max(max, new Vector2(serviceX + serviceSize, serviceY + serviceSize));
        }

        bar.ZoneOffset = (min + max) / 2f;
        bar.ZoneSize = max - min;
        bar.Corner = Vector2.Zero;
    }

    // The icon beside the name or bar. A job's: ours, when that is on and drawn already.
    private void ShowNameIcon(PlateBar bar, int iconId, Vector2 from, float size)
    {
        var job = iconId > 0 ? plugin.JobIcons.Replacing(plugin.Configuration, (uint)iconId) : null;
        // Without "same size at any distance" it can get larger than set: drawn with more pixels then.
        var side = (int)size * (bar.Style.IsFixedSize() ? 1 : 2);
        var ours = job is { } found && plugin.JobIcons.Put(bar.Job!, ref bar.JobShown, found.Look.PictureOf(found.Job, side, side));
        UpdateIcon(bar.Icon!, ours ? 0 : iconId, Place(bar.Center, bar.K, from.X, from.Y), size, bar.K);
        bar.Job!.IsVisible = ours;
        if (!ours)
            return;
        // Whole pixels away from the corner that FixDrawnSize keeps on a whole pixel, so the thin lines stay sharp.
        var steps = from - bar.Corner;
        var at = bar.Corner + new Vector2(MathF.Round(steps.X), MathF.Round(steps.Y));
        bar.Job.Position = Place(bar.Center, bar.K, at.X, at.Y);
        bar.Job.Size = new Vector2(size);
        bar.Job.Scale = new Vector2(bar.K);
    }

    public static void UpdateIcon(OwnIcon node, int iconId, Vector2 position, float size, float k)
        => UpdateIcon(node, iconId, position, new Vector2(size, size), k);

    public static void UpdateIcon(OwnIcon node, int iconId, Vector2 position, Vector2 size, float k)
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
    private void LayoutDebuffs(AddonNamePlate.NamePlateObject* plate, PlateBar bar, IGameObject owner, NameplateType kind, NameplateDebuffs style)
    {
        // Friendly NPCs (quest NPCs, vendors), minions and objects never have any.
        if (!style.Show || NameplateTypes.IsTextOnly(kind) || owner is not IBattleChara fighter)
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

        var root = plate->RootComponentNode;
        // Enemies: my own damage effects (Dia, Higanbana) are marked as dispellable too, which means nothing there.
        var hostile = kind is NameplateType.HostileNpc or NameplateType.HostilePlayer;
        auraIcons.LayoutList(bar.Debuffs, bar.ShownDebuffs, style, !hostile, bar.ZoneOffset - bar.ZoneSize / 2f, bar.ZoneOffset + bar.ZoneSize / 2f, 0f, bar.Corner, bar.Center, bar.K,
            root == null ? null : root->Component->UldManager.RootNode, NodePosition.AfterAllSiblings);
    }

    // Castbar: like the healthbar, centered right under everything else (the click zone).
    private void LayoutCastbar(AddonNamePlate.NamePlateObject* plate, PlateBar bar, IGameObject owner, NameplateType kind, NameplateCastbar style)
    {
        ShownCast? casting = null;
        if (style.Show && !NameplateTypes.IsTextOnly(kind) && owner is IBattleChara fighter)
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
            texts.Update(pieces.Name, Place(c, k, x + name.Inset, y), new Vector2(MathF.Max(1f, w - name.Inset), h), k, AlignmentType.Left,
                ShortName(cast.Name, name.ShortenNames, name.ShortenOver), name.Size, name.Font, name.Bold, name.Color, name.OutlineColor);
        else
            pieces.Name.Hide();

        // "1.2" and "/ 2.5" apart: only the first one changes, and its numbers are the same for every cast.
        var time = style.TimeText;
        if (time.Show)
        {
            var end = w - time.Inset;
            var totalWidth = texts.Update(pieces.Total, Place(c, k, x, y), new Vector2(MathF.Max(1f, end), h), k, AlignmentType.Right, "/ " + Tenths(cast.Total), time.Size, time.Font, time.Bold, time.Color, time.OutlineColor);
            var space = MathF.Round(time.Size * 0.3f);
            texts.Update(pieces.Time, Place(c, k, x, y), new Vector2(MathF.Max(1f, end - totalWidth - space), h), k, AlignmentType.Right, Tenths(cast.Current), time.Size, time.Font, time.Bold, time.Color, time.OutlineColor);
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

        var color = style.GlowColor with { W = style.GlowColor.W * GlowSheet.Pulse(style.GlowPulse) };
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
        return texts.Update(node, position, size, k, alignment, shown, text.Size, text.Font, text.Bold, text.Color, text.OutlineColor);
    }

    // 100% only when really full, 0% only when really at 0.
    private static string HpPercent(ICharacter owner)
    {
        if (owner.MaxHp == 0)
            return "";
        if (owner.CurrentHp == 0)
            return "0%";
        if (owner.CurrentHp >= owner.MaxHp)
            return "100%";
        return $"{Math.Clamp((int)(owner.CurrentHp * 100.0 / owner.MaxHp), 1, 99)}%";
    }

    // Enemies: whether they attack first, by the game's rank icon (NameplateStyle.AggroColorOf).
    private Vector4? AggroColor(PlateBar bar) => bar.Style == Config.NameplateHostileNpc ? bar.Style.AggroColorOf(bar.IconId) : null;

    // Players can be colored by role or job; everyone else, and unknown jobs, use the tab's own Fill color.
    private static Vector4 FillColor(ICharacter owner, NameplateStyle style)
        => style.UseJobColor && owner is IPlayerCharacter
            ? JobColors.Of(owner.ClassJob.RowId, style.JobColorMode) ?? style.FillColor
            : style.FillColor;

    // "Molten Phoebad" -> "Molten P.", "Molten Phoebad Zeta" -> "Molten P.Z." (only when the option is on and the name is too long).
    public static string ShortName(string name, bool shorten, int over)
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

    private static bool IsBroken(PlateBar bar)
        => bar.Glow == null || bar.Glow.Gone || bar.Cast is { AnyGone: true } || bar.Corners is { AnyGone: true } || bar.Back == null || bar.Back.Gone || bar.Fill == null || bar.Fill.Gone ||
           bar.Icon == null || bar.Icon.Gone || bar.Job == null || bar.Job.Gone || bar.Service == null || bar.Service.Gone || bar.TextA == null || bar.TextA.AnyGone || bar.TextB == null || bar.TextB.AnyGone ||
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
            Job = NewPiece(),
            Service = new OwnIcon { IsVisible = false },
            TextA = NewText(),
            TextB = NewText(),
        };
        bar.Glow.IsVisible = false;
        bar.Glow.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Back.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Fill.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Icon.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Job.IsVisible = false;
        bar.Job.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Service.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.TextA.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.TextB.AttachNode(first, NodePosition.AfterAllSiblings);
        return bar;
    }

    private static void HideOurs(PlateBar bar)
    {
        bar.SimpleShown = false;
        if (bar.Glow is { Gone: false })
            bar.Glow.IsVisible = false;
        bar.Corners?.Hide();
        bar.Cast?.Hide();
        if (bar.Back is { Gone: false })
            bar.Back.IsVisible = false;
        if (bar.Fill is { Gone: false })
            bar.Fill.IsVisible = false;
        if (bar.Icon is { Gone: false })
            bar.Icon.IsVisible = false;
        if (bar.Job is { Gone: false })
            bar.Job.IsVisible = false;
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
        bar.Corners?.DisposeAll();
        bar.Corners = null;
        bar.Cast?.DisposeAll();
        bar.Cast = null;
        if (bar.Back is { Gone: false })
            bar.Back.Dispose();
        if (bar.Fill is { Gone: false })
            bar.Fill.Dispose();
        if (bar.Icon is { Gone: false })
            bar.Icon.Dispose();
        if (bar.Job is { Gone: false })
            bar.Job.Dispose();
        if (bar.Service is { Gone: false })
            bar.Service.Dispose();
        bar.TextA?.DisposeAll();
        bar.TextB?.DisposeAll();
        foreach (var debuff in bar.Debuffs)
            debuff.DisposeAll();
        bar.Debuffs.Clear();
        bar.Glow = bar.Back = bar.Fill = null;
        bar.Icon = bar.Service = null;
        bar.Job = null;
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
        using var measured = SpeedTest.Of("NameplateBars.OnPreDraw");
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
        using var measured = SpeedTest.Of("NameplateBars.OnPostUpdate");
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
        if (bar.Corners is { } corners)
            foreach (var piece in corners.All)
                if (!piece.Gone) Redraw((AtkResNode*)piece.Node, root, bar.Pivot, kOld, kNow, shift);
        if (bar.Fill is { Gone: false }) Redraw((AtkResNode*)bar.Fill.Node, root, bar.Pivot, kOld, kNow, shift);
        if (bar.Job is { Gone: false }) Redraw((AtkResNode*)bar.Job.Node, root, bar.Pivot, kOld, kNow, shift);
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
        if (bar.Corners is { } corners)
            foreach (var piece in corners.All)
                if (!piece.Gone) Unfade((AtkResNode*)piece.Node, inFront);
        if (bar.Fill is { Gone: false }) Unfade((AtkResNode*)bar.Fill.Node, inFront);
        if (bar.Job is { Gone: false }) Unfade((AtkResNode*)bar.Job.Node, inFront);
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
        texts.Dispose();
        auraIcons.Dispose();
    }
}
