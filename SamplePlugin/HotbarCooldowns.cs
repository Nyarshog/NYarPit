using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using static SamplePlugin.OwnPieces;
using LuminaAction = Lumina.Excel.Sheets.Action;

namespace SamplePlugin;

// Hotbars > Misc.: our own cooldown swipe, cooldown text and charges text instead of the game's.
//
// Our pieces go in the same holder as glows and bars. The swipe is its FIRST child (under ants, glows and bars),
// the texts are last (in front of them).
//
// With the swipe come two more pieces of ours (owner's screenshots and dumps, 2026-12-15):
// - the frame: the game switches its own (#18) off while its sweep shows, because the sweep's pictures contain a border;
// - the icon: the game dims the real one (#20) to half on a cooldown of actions that also use the GCD, which made those
//   much darker under our swipe than others. Ours is bright, between the game's icon and our swipe.
//
// What it writes to game pieces: ONLY the alpha (Color.A, and Alpha_2 = what is really drawn) of the cooldown sweep
// (#17), the charge ring (#15) and the charges number (#10). Originals are remembered and written back when an option
// is switched off and in Dispose. The countdown text (#8) shares its piece with the resource cost: CostHider hides it.
// The same for the shortcut text (#2 of the whole button, hotbars 1 to 10 only: cross hotbars have none).
// A piece is only hidden on buttons where ours works; everywhere else the game's stays.
public sealed unsafe class HotbarCooldowns : IDisposable
{
    // Pieces inside a button: slot -> #3 -> #2 -> these.
    private const uint IconId = 20;
    private const uint FrameId = 18;
    private const uint SweepId = 17;
    private const uint RingId = 15;
    private const uint HolderId = 12;
    private const uint ChargesId = 10; // an image: picture 0 to 9 = the number (ActionBar.uld)
    private const uint CountdownId = 8;
    private const uint ShortcutId = 2; // in the whole button, not in the icon part
    private static readonly Vector2 HolderInButton = new(12f, 14f); // the icon is at 4, 3 in the holder and at 16, 17 in the button
    private const string FrameTexture = "ui/uld/IconA_Frame.tex"; // by its game path, so Penumbra mods apply
    private const float FrameSize = 48f;
    private const int PicturesPerFrame = 2;

    private sealed class Entry
    {
        public nint Holder;
        public OwnPiece? Swipe;
        public OwnPiece? Edge;
        public OwnPiece? Frame;
        public OwnIcon? Icon;
        public OwnPiece? Range;
        public OwnText? Countdown;
        public OwnText? Charges;
        public OwnText? Shortcut;
        // The newest glow and bar below our texts.
        public long GlowStamp;
        public long BarStamp;
        // What the pieces show now.
        public int SwipeSheetShown = -1;
        public int SwipeFrame = -1;
        public int EdgeWidth;
        public int EdgeFrame = -1;
        public int FramePicture = -1;
        public (Vector2, Vector2) IconCut;
        public readonly ReadText ShortcutRead = new(), CountdownRead = new();

        public bool AnyGone => Swipe is { Gone: true } || Edge is { Gone: true } || Frame is { Gone: true } || Icon is { Gone: true } || Range is { Gone: true } || Countdown is { AnyGone: true } || Charges is { AnyGone: true } || Shortcut is { AnyGone: true };
    }

    // A text of the game, only made into a new string when it changed.
    private sealed class ReadText
    {
        private byte[] bytes = [];
        private string text = "";

        public string Of(ref Utf8String source)
        {
            var now = source.AsSpan();
            if (!now.SequenceEqual(bytes))
            {
                bytes = now.ToArray();
                text = source.ToString().Trim();
            }
            return text;
        }
    }

    [Flags]
    private enum Ours { None = 0, Swipe = 1, Countdown = 2, Charges = 4, Shortcut = 8 }

    // A running timer: seconds left, and how much of it is done (0 to 1).
    private readonly record struct Timer(float Left, float Done);

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly Dictionary<(int Hotbar, uint Slot), Entry> entries = new();
    // What we replace on each button right now.
    private readonly Dictionary<(int Hotbar, uint Slot), Ours> replaced = new();
    private readonly Dictionary<nint, (byte Alpha, byte Drawn)>[] hidden = new Dictionary<nint, (byte, byte)>[HotbarSlots.All + 1]; // per hotbar
    // Used again all the time, so that no new ones are made.
    private readonly HashSet<nint> seenPieces = new();
    private readonly HashSet<(int, uint)> seenButtons = new();
    private readonly IDalamudTextureWrap?[] swipeSheets = new IDalamudTextureWrap?[2]; // 0: grows clockwise, 1: the other way
    private readonly Dictionary<int, IDalamudTextureWrap> edgeSheets = new();          // per thickness
    private readonly HashSet<string> loggedErrors = new();

    public HotbarCooldowns(Plugin plugin)
    {
        this.plugin = plugin;
        for (var i = 0; i < hidden.Length; i++)
            hidden[i] = new();
        Plugin.Framework.Update += OnUpdate;
        for (var i = 1; i <= HotbarSlots.All; i++)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, HotbarSlots.WindowOf(i), OnHotbar);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, HotbarSlots.WindowOf(i), OnHotbar);
        }
    }

    // For CostHider.
    public bool ReplacesCountdown(int hotbar, uint slot) => (replaced.GetValueOrDefault((hotbar, slot)) & Ours.Countdown) != 0;

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnHotbar);
        replaced.Clear();
        try
        {
            for (var hotbar = 1; hotbar <= HotbarSlots.All; hotbar++)
            {
                var addon = hidden[hotbar].Count == 0 ? null : HotbarSlots.Window(hotbar);
                if (addon != null)
                    HideGamePieces(hotbar, addon);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "HotbarCooldowns: putting the game's pieces back failed.");
        }
        foreach (var pieces in hidden)
            pieces.Clear();

        foreach (var key in new List<(int, uint)>(entries.Keys))
            Remove(key);
        texts.Dispose();
        foreach (var sheet in swipeSheets)
            sheet?.Dispose();
        foreach (var sheet in edgeSheets.Values)
            sheet.Dispose();
    }

    // ---------- Our pieces ----------

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("HotbarCooldowns.OnUpdate");
        replaced.Clear();
        var config = plugin.Configuration;
        var on = Plugin.KamiReady && config.HotbarsEnabled && (config.CooldownSwipe.Enabled || config.CooldownText.Enabled || config.ChargesText.Enabled || config.OutOfRangeOverlay || config.HideShortcutText || config.ShortcutText.Enabled);
        if (!on && entries.Count == 0)
            return;

        var seen = seenButtons;
        seen.Clear();
        try
        {
            if (on)
            {
                texts.NewFrame(PicturesPerFrame);
                for (var hotbar = 1; hotbar <= HotbarSlots.All; hotbar++)
                {
                    var addon = HotbarSlots.Window(hotbar);
                    if (addon == null || !addon->IsVisible)
                        continue;
                    var buttons = HotbarSlots.Of(hotbar, addon);
                    for (var i = 0; i < buttons.Count; i++)
                    {
                        var slot = HotbarSlots.Content(hotbar, addon, hotbar <= HotbarSlots.Normal ? i : (int)buttons[i].Slot - 1);
                        var component = HotbarSlots.Inside((AtkComponentBase*)buttons[i].Part);
                        if (slot == null || component == null)
                            continue;
                        var holder = NodeLab.FindNode(&component->UldManager, HolderId);
                        if (holder == null)
                            continue;
                        var key = (hotbar, buttons[i].Slot);
                        if (UpdateButton(key, slot, component, holder, ShortcutOf(hotbar, addon, buttons[i].Slot), config))
                            seen.Add(key);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogOnce(ex, "HotbarCooldowns: update failed.");
        }

        // Every button seen has an entry: as many of both = nothing to remove.
        if (entries.Count != seen.Count)
        {
            foreach (var key in new List<(int, uint)>(entries.Keys))
            {
                if (!seen.Contains(key))
                    Remove(key);
            }
        }
    }

    // False = something went wrong: the caller removes our pieces, and the game's stay.
    private bool UpdateButton((int Hotbar, uint Slot) key, RaptureHotbarModule.HotbarSlot* slot, AtkComponentBase* component, AtkResNode* holder, AtkTextNode* shortcut, Configuration config)
    {
        try
        {
            if (entries.TryGetValue(key, out var entry) && (entry.AnyGone || entry.Holder != (nint)holder))
            {
                Remove(key);
                entry = null;
            }
            if (entry == null)
                entries[key] = entry = new Entry { Holder = (nint)holder };

            // A glow or a bar added after our texts would cover them: make the texts again.
            var glow = plugin.GlowPieces.StampOf(key.Hotbar, key.Slot);
            var bar = plugin.HotbarBars.StampOf(key.Hotbar, key.Slot);
            if (glow > entry.GlowStamp || bar > entry.BarStamp)
            {
                RemoveText(ref entry.Countdown);
                RemoveText(ref entry.Charges);
                entry.GlowStamp = glow;
                entry.BarStamp = bar;
            }

            var ours = Ours.None;
            if (UpdateSwipe(entry, slot, component, holder, config.CooldownSwipe, plugin.HotbarReskin.ReplacesFrame(key.Hotbar, key.Slot), plugin.HotbarReskin.CutOf(key.Hotbar)))
                ours |= Ours.Swipe;

            UpdateRange(entry, slot, component, holder, config);

            var fix = plugin.HotbarLayout.TextFix(key.Hotbar);
            if (config.CooldownText.Enabled)
            {
                UpdateText(ref entry.Countdown, holder, CountdownOf(component, entry), config.CooldownText, config.CooldownText.Color, fix);
                ours |= Ours.Countdown;
            }
            else
            {
                RemoveText(ref entry.Countdown);
            }

            if (config.ChargesText.Enabled)
            {
                var charges = ChargesOf(component, hidden[key.Hotbar]);
                UpdateText(ref entry.Charges, holder, charges, config.ChargesText, charges == "0" ? config.ChargesText.EmptyColor : config.ChargesText.Color, fix);
                ours |= Ours.Charges;
            }
            else
            {
                RemoveText(ref entry.Charges);
            }

            if (shortcut != null && (config.HideShortcutText || config.ShortcutText.Enabled))
            {
                var keys = config.HideShortcutText || !shortcut->AtkResNode.IsVisible() ? "" : entry.ShortcutRead.Of(ref shortcut->NodeText);
                // Signs for Ctrl, Alt... that our fonts may not have: in the game's font.
                var font = IsPlain(keys) ? config.ShortcutText.Font : NameplateFont.Axis;
                UpdateText(ref entry.Shortcut, holder, keys, config.ShortcutText, config.ShortcutText.Color, fix, &shortcut->AtkResNode, font);
                ours |= Ours.Shortcut;
            }
            else
            {
                RemoveText(ref entry.Shortcut);
            }

            replaced[key] = ours;
            return true;
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"HotbarCooldowns: failed on hotbar {key.Hotbar} slot node {key.Slot}.");
            return false;
        }
    }

    // True = the game's sweep and ring are replaced on this button.
    // ownFrame: the slot has the border of our reskin, so the copy of the game's frame stays off. cut: the part of the icon to show.
    private bool UpdateSwipe(Entry entry, RaptureHotbarModule.HotbarSlot* slot, AtkComponentBase* component, AtkResNode* holder, CooldownSwipeLook look, bool ownFrame, (Vector2 Corner, Vector2 Size) cut)
    {
        Timer? blocking = null, recharge = null;
        var spent = false;
        var known = look.Enabled && ReadTimers(slot, out blocking, out recharge, out spent);
        if (!known || (blocking == null && recharge == null))
        {
            if (entry.Swipe != null)
                entry.Swipe.IsVisible = false;
            if (entry.Edge != null)
                entry.Edge.IsVisible = false;
            if (entry.Icon != null)
                entry.Icon.IsVisible = false;
            // Actions: we know there is no cooldown. Anything else: we may just not be able to read it, so the game's stays.
            var ours = known && slot->ApparentSlotType == RaptureHotbarModule.HotbarSlotType.Action;
            // The game's sweep can last a moment longer than the timer: keep the border until the game's is back.
            UpdateFrame(entry, component, ours && !ownFrame, false);
            return ours;
        }

        if (entry.Icon == null || entry.Swipe == null || entry.Edge == null || entry.Frame == null)
        {
            // Each goes under everything that is there, so from front to back: frame, edge, swipe, icon.
            entry.Frame = new OwnPiece { IsVisible = false, WrapMode = WrapMode.Stretch, Size = new Vector2(FrameSize), Position = Vector2.Zero };
            entry.Frame.TexturePath = FrameTexture;
            entry.Frame.TextureSize = new Vector2(FrameSize);
            entry.Frame.AttachNode(holder, NodePosition.AsFirstChild);
            entry.Edge = NewPiece();
            entry.Edge.AttachNode(holder, NodePosition.AsFirstChild);
            entry.Swipe = NewPiece();
            entry.Swipe.AttachNode(holder, NodePosition.AsFirstChild);
            entry.Icon = new OwnIcon { IsVisible = false, WrapMode = WrapMode.Stretch };
            entry.Icon.AttachNode(holder, NodePosition.AsFirstChild);
        }

        var corner = HotbarBars.IconMiddle - new Vector2(HotbarBars.IconSize / 2f);
        var size = new Vector2(HotbarBars.IconSize);

        // Only for the cooldown itself: an icon dimmed for another reason (not enough Soul) stays dim, also during a cooldown.
        var icon = NodeLab.FindNode(&component->UldManager, IconId);
        var bright = spent && slot->IconId != 0 && icon != null && icon->MultiplyRed < 100 && CanPay(slot)
            && (icon->Type != NodeType.Image || HotbarReskin.PictureOfPlugin((AtkImageNode*)icon) == 0);
        if (bright)
        {
            if (entry.Icon.IconId != slot->IconId)
                entry.Icon.IconId = slot->IconId;
            if (entry.IconCut != cut)
            {
                entry.Icon.TextureCoordinates = cut.Corner;
                entry.Icon.TextureSize = cut.Size;
                entry.IconCut = cut;
            }
            if (entry.Icon.Position != corner)
                entry.Icon.Position = corner;
            if (entry.Icon.Size != size)
                entry.Icon.Size = size;
        }
        entry.Icon.IsVisible = bright;
        UpdateFrame(entry, component, !ownFrame, blocking != null);

        // With charges left, only the edge shows the next charge (and the GCD, if it runs, covers without an edge).
        if (blocking is { } covered)
        {
            // Not filling up = the part still LEFT is covered. It lies on the other side of the edge: the sheet that
            // grows the other way, played backwards (same as the debuffs).
            var sheet = look.CounterClockwise == look.FillUp ? 1 : 0;
            if (entry.SwipeSheetShown != sheet)
            {
                var shared = swipeSheets[sheet] ??= Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(SwipeSheet.Width, SwipeSheet.Height), SwipeSheet.Draw(sheet == 0), "N'yar'pit swipe");
                entry.Swipe.LoadTexture(shared.CreateWrapSharingLowLevelResource());
                entry.Swipe.TextureSize = new Vector2(SwipeSheet.Side, SwipeSheet.Side);
                entry.SwipeSheetShown = sheet;
                entry.SwipeFrame = -1;
            }
            var frame = SwipeSheet.FrameOf(look.FillUp ? covered.Done : 1f - covered.Done);
            if (entry.SwipeFrame != frame)
            {
                var (u, v) = SwipeSheet.Place(frame);
                entry.Swipe.TextureCoordinates = new Vector2(u, v);
                entry.SwipeFrame = frame;
            }
            Look(entry.Swipe, corner, size, 1f, look.Color);
        }
        entry.Swipe.IsVisible = blocking != null;

        if (look.Edge && (recharge ?? blocking) is { } moving)
        {
            var width = Math.Clamp(look.EdgeWidth, 1, 8);
            if (entry.EdgeWidth != width)
            {
                if (!edgeSheets.TryGetValue(width, out var shared))
                    edgeSheets[width] = shared = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(EdgeSheet.Width, EdgeSheet.Height), EdgeSheet.Draw(width), "N'yar'pit swipe edge");
                entry.Edge.LoadTexture(shared.CreateWrapSharingLowLevelResource());
                entry.Edge.TextureSize = new Vector2(EdgeSheet.Side, EdgeSheet.Side);
                entry.EdgeWidth = width;
                entry.EdgeFrame = -1;
            }
            var frame = SwipeSheet.FrameOf(look.CounterClockwise ? 1f - moving.Done : moving.Done);
            if (entry.EdgeFrame != frame)
            {
                var (u, v) = EdgeSheet.Place(frame);
                entry.Edge.TextureCoordinates = new Vector2(u, v);
                entry.EdgeFrame = frame;
            }
            Look(entry.Edge, corner, size, 1f, look.EdgeColor);
            entry.Edge.IsVisible = true;
        }
        else
        {
            entry.Edge.IsVisible = false;
        }
        return true;
    }

    // Enough MP, gauge and so on. The game's own check, which does not look at cooldowns or the target. Only for actions.
    private static bool CanPay(RaptureHotbarModule.HotbarSlot* slot)
    {
        var manager = ActionManager.Instance();
        return manager == null || slot->ApparentSlotType != RaptureHotbarModule.HotbarSlotType.Action || manager->CheckActionResources(ActionType.Action, slot->ApparentActionId) == 0;
    }

    // Out of range: a see-through color over the icon. The game's own check for its cross, which also works during cooldowns.
    private static void UpdateRange(Entry entry, RaptureHotbarModule.HotbarSlot* slot, AtkComponentBase* component, AtkResNode* holder, Configuration config)
    {
        var icon = NodeLab.FindNode(&component->UldManager, IconId);
        var show = config.OutOfRangeOverlay && slot->ApparentActionId != 0 && icon != null && icon->IsVisible() && !slot->IsSlotActionTargetInRange();
        if (!show)
        {
            if (entry.Range != null)
                entry.Range.IsVisible = false;
            return;
        }
        if (entry.Range == null)
        {
            entry.Range = NewPiece();
            // Above our bright icon, and under the swipe. Without that icon: the lowest (the icon goes under it later).
            if (entry.Icon != null)
                entry.Range.AttachNode(entry.Icon, NodePosition.AfterTarget);
            else
                entry.Range.AttachNode(holder, NodePosition.AsFirstChild);
        }
        Look(entry.Range, HotbarBars.IconMiddle - new Vector2(HotbarBars.IconSize / 2f), new Vector2(HotbarBars.IconSize), 1f, config.OutOfRangeColor);
        entry.Range.IsVisible = true;
    }

    // Shown where our swipe covers the game's frame, or where the game has switched its frame off for its sweep.
    private static void UpdateFrame(Entry entry, AtkComponentBase* component, bool ours, bool covered)
    {
        if (entry.Frame == null)
            return;
        var game = NodeLab.FindNode(&component->UldManager, FrameId);
        var isImage = game != null && game->Type == NodeType.Image;
        var gameShows = isImage && game->IsVisible();
        entry.Frame.IsVisible = ours && isImage && (covered || !gameShows);
        if (!entry.Frame.IsVisible)
            return;

        // The same picture as the game's, but never the dark-filled ones. The out of range marks only while the game shows them.
        var picture = (int)((AtkImageNode*)game)->PartId switch
        {
            2 when gameShows => 2,
            3 when gameShows => 3,
            4 => 4,
            18 or 19 => 18,
            20 => 20,
            _ => 0,
        };
        if (entry.FramePicture == picture)
            return;
        // Places in the sheet, from ui/uld/ActionBar.uld.
        entry.Frame.TextureCoordinates = picture switch
        {
            2 => new Vector2(0, 48),
            3 => new Vector2(48, 48),
            4 => new Vector2(0, 96),
            18 => new Vector2(312, 0),
            20 => new Vector2(312, 96),
            _ => Vector2.Zero,
        };
        entry.FramePicture = picture;
    }

    // beside: right in front of that piece of the button, instead of in the holder.
    private void UpdateText(ref OwnText? node, AtkResNode* holder, string text, SlotTextLook look, Vector4 color, Vector2 fix, AtkResNode* beside = null, NameplateFont? font = null)
    {
        if (text == "")
        {
            node?.Hide();
            return;
        }
        if (node == null)
        {
            node = NewText();
            node.KeepsOld = true; // a timer: better the last number for a moment than nothing
            if (beside != null)
                node.AttachNode(beside, NodePosition.AfterTarget);
            else
                node.AttachNode(holder);
        }

        node.Unstretch = fix;
        var h = MathF.Round(Math.Clamp(look.Size, 6, 64) * 1.2f);
        var corner = new Vector2(HotbarBars.IconMiddle.X - HotbarBars.IconSize / 2f + look.X, MathF.Round(HotbarBars.TopOf(look.Anchor, h) + look.Y));
        if (beside != null)
            corner += HolderInButton;
        texts.Update(node, corner, new Vector2(HotbarBars.IconSize, h), 1f, HotbarBars.AlignmentOf(look.Place), text, look.Size, font ?? look.Font, look.Bold, color, look.OutlineColor);
    }

    private static void RemoveText(ref OwnText? node)
    {
        var old = node;
        node = null;
        old?.DisposeAll();
    }

    private void Remove((int Hotbar, uint Slot) key)
    {
        if (!entries.Remove(key, out var entry))
            return;
        try
        {
            RemoveText(ref entry.Countdown);
            RemoveText(ref entry.Charges);
            RemoveText(ref entry.Shortcut);
            if (entry.Frame is { Gone: false }) entry.Frame.Dispose();
            if (entry.Range is { Gone: false }) entry.Range.Dispose();
            if (entry.Icon is { Gone: false }) entry.Icon.Dispose();
            if (entry.Edge is { Gone: false }) entry.Edge.Dispose();
            if (entry.Swipe is { Gone: false }) entry.Swipe.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "HotbarCooldowns: removing pieces failed.");
        }
    }

    // ---------- Reading ----------

    // blocking: the button cannot be used until it is over. recharge: the next charge, while some are left.
    // spent: its own cooldown runs and nothing is left (not just the GCD).
    // False = a kind of button we cannot read.
    private static bool ReadTimers(RaptureHotbarModule.HotbarSlot* slot, out Timer? blocking, out Timer? recharge, out bool spent)
    {
        blocking = recharge = null;
        spent = false;
        ActionType? kind = slot->ApparentSlotType switch
        {
            RaptureHotbarModule.HotbarSlotType.Action => ActionType.Action,
            RaptureHotbarModule.HotbarSlotType.Item => ActionType.Item,
            RaptureHotbarModule.HotbarSlotType.GeneralAction => ActionType.GeneralAction,
            RaptureHotbarModule.HotbarSlotType.PetAction => ActionType.PetAction,
            _ => null,
        };
        var id = slot->ApparentActionId;
        var manager = ActionManager.Instance();
        if (kind is not { } type || id == 0 || manager == null)
            return false;

        var isAction = type == ActionType.Action;
        var row = isAction ? Plugin.DataManager.GetExcelSheet<LuminaAction>().GetRowOrDefault(id) : null;
        var onlyGcd = row is { CooldownGroup: RuleEngine.GlobalCooldownGroup };

        var total = manager->GetRecastTime(type, id); // all charges together
        var elapsed = manager->GetRecastTimeElapsed(type, id);
        if (total > 0f && elapsed < total)
        {
            var max = isAction && !onlyGcd ? Math.Max(1, (int)ActionManager.GetMaxCharges(id, 0)) : 1;
            var each = total / max;
            var done = elapsed % each;
            var timer = new Timer(each - done, done / each);
            if (max > 1 && manager->GetCurrentCharges(id) > 0)
                recharge = timer;
            else
                blocking = timer;
            spent = blocking != null && !onlyGcd;
        }

        // A cooldown of its own AND the GCD (Soul Slice, Drill): whichever takes longer.
        if (row is { AdditionalCooldownGroup: RuleEngine.GlobalCooldownGroup })
        {
            var group = manager->GetAdditionalRecastGroup(type, id);
            var gcd = group >= 0 ? manager->GetRecastGroupDetail(group) : null;
            if (gcd != null && gcd->IsActive && gcd->Total > 0f && gcd->Elapsed < gcd->Total)
            {
                var left = gcd->Total - gcd->Elapsed;
                if (blocking == null || left > blocking.Value.Left)
                    blocking = new Timer(left, gcd->Elapsed / gcd->Total);
            }
        }
        return true;
    }

    // Null: none (cross hotbars).
    private static AtkTextNode* ShortcutOf(int hotbar, AtkUnitBase* addon, uint slot)
    {
        var whole = hotbar > HotbarSlots.Normal ? null : NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, slot));
        var node = whole == null ? null : NodeLab.FindNode(&whole->UldManager, ShortcutId);
        return node == null || node->Type != NodeType.Text ? null : (AtkTextNode*)node;
    }

    // Only normal letters, digits and signs.
    private static bool IsPlain(string text)
    {
        foreach (var c in text)
            if (c is not ((>= ' ' and < '\u007F') or (>= '\u00C0' and <= '\u017F')))
                return false;
        return true;
    }

    // The game's own countdown, with 90 as 1:30. "" = none. The same piece shows the resource cost in a smaller form.
    private static string CountdownOf(AtkComponentBase* component, Entry entry)
    {
        var node = NodeLab.FindNode(&component->UldManager, CountdownId);
        if (node == null || node->Type != NodeType.Text || !node->IsVisible() || CostHider.IsCostLine(node))
            return "";
        var shown = entry.CountdownRead.Of(ref ((AtkTextNode*)node)->NodeText);
        return int.TryParse(shown, out var seconds) && seconds >= 60 ? DebuffReader.TimeText(seconds) : shown;
    }

    private static readonly string[] Digits = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9"];

    private static string ChargesOf(AtkComponentBase* component, Dictionary<nint, (byte Alpha, byte Drawn)> hidden)
    {
        var node = NodeLab.FindNode(&component->UldManager, ChargesId);
        if (node == null || node->Type != NodeType.Image || !node->IsVisible())
            return "";
        // Alpha 0: hidden by us, or by the game itself?
        if (node->Color.A == 0 && (!hidden.TryGetValue((nint)node, out var before) || before.Alpha == 0))
            return "";
        var picture = ((AtkImageNode*)node)->PartId;
        return picture <= 9 ? Digits[picture] : "";
    }

    // ---------- The game's pieces ----------

    // After the game's update and again right before drawing: the game may rewrite the alpha in between.
    private void OnHotbar(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("HotbarCooldowns.OnHotbar");
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            var hotbar = HotbarSlots.HotbarOf(args.AddonName);
            // Not drawn: put back or hidden again when it shows.
            if (addon == null || hotbar == 0 || !addon->IsVisible || (replaced.Count == 0 && hidden[hotbar].Count == 0))
                return;
            HideGamePieces(hotbar, addon);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "HotbarCooldowns: hiding the game's pieces failed.");
        }
    }

    // Hides or puts back, whichever each button needs now.
    private void HideGamePieces(int hotbar, AtkUnitBase* addon)
    {
        var pieces = hidden[hotbar];
        var seen = seenPieces;
        seen.Clear();
        foreach (var (id, part) in HotbarSlots.Of(hotbar, addon))
        {
            var component = HotbarSlots.Inside((AtkComponentBase*)part);
            if (component == null)
                continue;
            var ours = replaced.GetValueOrDefault((hotbar, id));
            HideOrRestore((AtkResNode*)ShortcutOf(hotbar, addon, id), NodeType.Text, pieces, (ours & Ours.Shortcut) != 0, seen);
            // One go through the button for all three.
            for (var i = 0; i < component->UldManager.NodeListCount; i++)
            {
                var node = component->UldManager.NodeList[i];
                if (node == null)
                    continue;
                if (node->NodeId is SweepId or RingId)
                    HideOrRestore(node, NodeType.Image, pieces, (ours & Ours.Swipe) != 0, seen);
                else if (node->NodeId == ChargesId)
                    HideOrRestore(node, NodeType.Image, pieces, (ours & Ours.Charges) != 0, seen);
            }
        }

        // Pieces that no longer exist (hotbar rebuilt): forget them, never write to their old address. (Removing while looping is allowed.)
        foreach (var address in pieces.Keys)
            if (!seen.Contains(address))
                pieces.Remove(address);
    }

    private static void HideOrRestore(AtkResNode* node, NodeType type, Dictionary<nint, (byte Alpha, byte Drawn)> hidden, bool hide, HashSet<nint> seen)
    {
        if (node == null || node->Type != type)
            return;

        var address = (nint)node;
        seen.Add(address);
        var known = hidden.TryGetValue(address, out var before);
        if (hide)
        {
            // Not 0: the first time, or the game wrote a new value. Remember it, then hide.
            if (!known || node->Color.A != 0 || node->Alpha_2 != 0)
            {
                hidden[address] = (
                    !known || node->Color.A != 0 ? node->Color.A : before.Alpha,
                    !known || node->Alpha_2 != 0 ? node->Alpha_2 : before.Drawn);
            }
            node->Color.A = 0;
            node->Alpha_2 = 0;
        }
        else if (known)
        {
            hidden.Remove(address);
            if (node->Color.A == 0)
                node->Color.A = before.Alpha;
            if (node->Alpha_2 == 0)
                node->Alpha_2 = before.Drawn;
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
