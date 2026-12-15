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
        public OwnText? Name;
        public OwnText? Level;
        public string ShownName = "";
        public string ShownLevel = "";
        public bool SimpleShown;

        // Our size correction for this plate (1 / plate scale) and the rectangle's center, in plate units.
        public float K = 1f;
        public Vector2 Center;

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

    // Smallest plate scale of the game's normal distance scaling (measured in game, 2026-12-14).
    private const float NormalMinScale = 0.70f;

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
        var show = plate->IsVisible && gameBack != null && gameBack->IsVisible();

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
            show = style.Enabled;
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
        var x = style!.X;
        var y = style.Y;
        var w = Math.Max(1, style.Width);
        var h = Math.Max(1, style.Height);
        var pad = Math.Clamp(style.Padding, 0, Math.Min(w, h) / 2);
        var hp = Math.Clamp(owner!.CurrentHp / (float)owner.MaxHp, 0f, 1f);

        // The game scales the whole plate with distance (seen 0.77 to 1.26). To keep ours the same size, each of our
        // pieces gets scale k = 1 / plate scale, and is placed around the rectangle's center c (which still follows the
        // plate). On screen: plate scale x k = 1, so sizes stay as set.
        var plateScale = plate->RootComponentNode != null ? ((AtkResNode*)plate->RootComponentNode)->ScaleX : 1f;
        // Only within the game's normal distance range (1.40 close to 0.70 far, measured 2026-12-14). Below 0.70 the game
        // plays a fast shrink (about 0.028 per frame) as the plate disappears or appears: we follow it instead of
        // correcting, because our correction is one frame late and jittered there.
        var k = style.FixedSize ? 1f / MathF.Max(NormalMinScale, plateScale) : 1f;
        var c = new Vector2(x + w / 2f, y + h / 2f);
        bar.K = k;
        bar.Center = c;

        Look(bar.Back!, Place(c, k, -w / 2f, -h / 2f), new Vector2(w, h), k, style.BackColor);
        var fillWidth = (w - 2 * pad) * hp;
        Look(bar.Fill!, Place(c, k, -w / 2f + pad, -h / 2f + pad), new Vector2(MathF.Max(0f, fillWidth), h - 2 * pad), k, FillColor(owner, style));
        bar.Back!.IsVisible = true;
        bar.Fill!.IsVisible = fillWidth >= 0.5f;

        bar.SimpleShown = Config.NameplateSimple;
        if (!Config.NameplateSimple)
        {
            bar.Icon!.IsVisible = bar.Name!.IsVisible = bar.Level!.IsVisible = false;
            return;
        }

        // Text inside the rectangle: name on the left, level on the right.
        var inset = style.TextInset;
        var textPos = Place(c, k, -w / 2f + inset, -h / 2f);
        var textSize = new Vector2(Math.Max(1, w - 2 * inset), h);
        UpdateText(bar.Name!, style, textPos, textSize, k, AlignmentType.Left, ShortName(owner.Name.TextValue, style), ref bar.ShownName);
        UpdateText(bar.Level!, style, textPos, textSize, k, AlignmentType.Right, $"Lv{owner.Level}", ref bar.ShownLevel);

        // Icon: just left of the rectangle, square, as tall as the rectangle.
        var iconId = plugin.NameplateInspector.IconOf(key);
        if (iconId > 0)
        {
            if (bar.Icon!.IconId != (uint)iconId)
                bar.Icon.IconId = (uint)iconId;
            var iconPos = Place(c, k, -w / 2f - h - style.IconGap, -h / 2f);
            if (bar.Icon.Position != iconPos)
                bar.Icon.Position = iconPos;
            if (bar.Icon.Size != new Vector2(h, h))
                bar.Icon.Size = new Vector2(h, h);
            if (bar.Icon.Scale != new Vector2(k, k))
                bar.Icon.Scale = new Vector2(k, k);
            bar.Icon.IsVisible = true;
        }
        else
        {
            bar.Icon!.IsVisible = false;
        }
    }

    // Players can be colored by role or job; everyone else, and unknown jobs, use the tab's own Fill color.
    private static Vector4 FillColor(IBattleChara owner, NameplateStyle style)
        => style.UseJobColor && owner is IPlayerCharacter
            ? JobColors.Of(owner.ClassJob.RowId, style.JobColorMode) ?? style.FillColor
            : style.FillColor;

    // "Molten Phoebad" -> "Molten P.", "Molten Phoebad Zeta" -> "Molten P.Z." (only when the option is on and the name is too long).
    private static string ShortName(string name, NameplateStyle style)
    {
        if (!style.ShortenNames || name.Length <= style.ShortenOver)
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

    private static void UpdateText(TextNode node, NameplateStyle style, Vector2 position, Vector2 size, float k, AlignmentType alignment, string text, ref string shown)
    {
        if (node.Position != position)
            node.Position = position;
        if (node.Size != size)
            node.Size = size;
        if (node.Scale != new Vector2(k, k))
            node.Scale = new Vector2(k, k);
        if (node.AlignmentType != alignment)
            node.AlignmentType = alignment;
        var fontSize = (uint)Math.Clamp(style.TextSize, 6, 64);
        if (node.FontSize != fontSize)
            node.FontSize = fontSize;
        node.TextColor = style.TextColor;
        node.TextOutlineColor = style.TextOutlineColor;
        if (shown != text)
        {
            node.String = new Lumina.Text.SeStringBuilder().Append(text).ToReadOnlySeString();
            shown = text;
        }
        node.IsVisible = true;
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
           bar.Icon == null || bar.Icon.Gone || bar.Name == null || bar.Name.Gone || bar.Level == null || bar.Level.Gone;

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
            Name = NewText(),
            Level = NewText(),
        };
        bar.Back.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Fill.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Icon.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Name.AttachNode(first, NodePosition.AfterAllSiblings);
        bar.Level.AttachNode(first, NodePosition.AfterAllSiblings);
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
        if (bar.Name is { Gone: false })
            bar.Name.IsVisible = false;
        if (bar.Level is { Gone: false })
            bar.Level.IsVisible = false;
    }

    private static void DisposeBar(PlateBar bar)
    {
        if (bar.Back is { Gone: false })
            bar.Back.Dispose();
        if (bar.Fill is { Gone: false })
            bar.Fill.Dispose();
        if (bar.Icon is { Gone: false })
            bar.Icon.Dispose();
        if (bar.Name is { Gone: false })
            bar.Name.Dispose();
        if (bar.Level is { Gone: false })
            bar.Level.Dispose();
        bar.Back = bar.Fill = null;
        bar.Icon = null;
        bar.Name = bar.Level = null;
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
                             bars.TryGetValue((nint)plate, out var bar) && bar.SimpleShown && bar.Back is { Gone: false, IsVisible: true };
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
                             bars.TryGetValue((nint)plate, out var bar) && bar.SimpleShown && bar.Back is { Gone: false, IsVisible: true };
                if (simple && bars[(nint)plate].Style.FixedSize)
                    FixDrawnSize(bars[(nint)plate], (AtkResNode*)plate->RootComponentNode);
                FitOrRestoreZone((AtkResNode*)plate->NameplateCollision, (AtkResNode*)plate->RootComponentNode, simple ? bars[(nint)plate] : null);
                if (simple)
                    NoDistanceFade(bars[(nint)plate], bars[(nint)plate].Style.AlwaysInFront);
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

        var kNow = 1f / MathF.Max(NormalMinScale, root->ScaleX);
        var kOld = bar.K;
        if (MathF.Abs(kNow - kOld) < 0.0001f)
            return;

        if (bar.Back is { Gone: false }) Redraw((AtkResNode*)bar.Back.Node, root, bar.Center, kOld, kNow);
        if (bar.Fill is { Gone: false }) Redraw((AtkResNode*)bar.Fill.Node, root, bar.Center, kOld, kNow);
        if (bar.Icon is { Gone: false }) Redraw((AtkResNode*)bar.Icon.Node, root, bar.Center, kOld, kNow);
        if (bar.Name is { Gone: false }) Redraw((AtkResNode*)bar.Name.Node, root, bar.Center, kOld, kNow);
        if (bar.Level is { Gone: false }) Redraw((AtkResNode*)bar.Level.Node, root, bar.Center, kOld, kNow);

        // The click zone (fitted right after this) uses the new value too.
        bar.K = kNow;
    }

    private static void Redraw(AtkResNode* node, AtkResNode* root, Vector2 c, float kOld, float kNow)
    {
        if (node == null)
            return;

        // Offset from the center as placed with the old k, then placed again with the new k (plate units).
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
        if (bar.Name is { Gone: false }) Unfade((AtkResNode*)bar.Name.Node, inFront);
        if (bar.Level is { Gone: false }) Unfade((AtkResNode*)bar.Level.Node, inFront);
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
            // Our rectangle as drawn: centered on fitTo.Center, size x k (k = our size correction, 1 when off).
            var w = Math.Max(1, fitTo.Style.Width) * fitTo.K;
            var h = Math.Max(1, fitTo.Style.Height) * fitTo.K;
            var ours = new SavedZone(fitTo.Center.X - w / 2f, fitTo.Center.Y - h / 2f,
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
