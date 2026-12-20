using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using KamiToolKit.UI.Nodes;
using static NYarPit.OwnPieces;
using BattleNpcSubKind = Dalamud.Game.ClientState.Objects.Enums.BattleNpcSubKind;

namespace NYarPit;

// What a unit frame shows. Shield: what absorbs damage, in percent of the maximum HP (the game knows no more).
public readonly record struct UnitValues(string Name, int Level, uint Job, uint Hp, uint MaxHp, uint Mana, uint MaxMana, bool IsPlayer = true, bool Hostile = false, int Shield = 0);

// Unit Frames tab: the player, the target, its target and the focus, made of our own native pieces, each with a castbar
// (UnitCastbar), and the party, alliance and enemy list (GroupReader). Hiding the game's bars is GameFramesHider.
// Everything runs on the game's main thread (Framework.Update).
public sealed unsafe class UnitFrames : IDisposable
{
    private static readonly string[] WindowNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private const int PicturesPerFrame = 4;
    private const int NewPerFrame = 4;
    private const float FarAwayAlpha = 0.4f;
    private const int DebuffsReadEveryMs = 100;
    private const int LetterSlot = 10_000; // + the block: a piece of its own, not a member
    private const uint FirstJobIcon = 62100; // + the job's row (checked for all 23 jobs, 2026-12-15)
    private static readonly UnitKind[] Groups = [UnitKind.Party, UnitKind.Alliance, UnitKind.Enemies];

    private sealed class Entry
    {
        public required TrackerNode Node;
        public bool Made;
        public CollisionNode? ClickZone;
        public bool Hovered;
        public uint EntityId; // groups only: who it shows now
        public UnitCastbar? Castbar;
        public CornerPieces? Corners; // enemy list only
        // Back to front.
        public OwnPiece? Border, HealthBack, Health, ManaBack, Mana, Shield, Enmity;
        public (int Height, int Percent) HealthShade, ManaShade;
        public (int Size, int Border, int Rounding) EnmityDrawn;
        public OwnIcon? Icon; // the job, or the letter of an alliance
        public OwnPiece? Job; // our own job icon, right in front of Icon
        public JobPicture? JobShown;
        public readonly List<OwnText> Texts = [];
        public readonly DebuffList Debuffs = [];
        public readonly List<ShownDebuff> ShownDebuffs = [];
        public uint DebuffsOf;
        public long DebuffsReadAt;

        public IEnumerable<OwnPiece> Pieces => new[] { Border, HealthBack, Health, ManaBack, Mana, Shield, Enmity }.OfType<OwnPiece>();
        public bool AnyGone => Pieces.Any(p => p.Gone) || Texts.Exists(t => t.AnyGone) || Debuffs.Exists(d => d.AnyGone) || Castbar is { AnyGone: true } || Corners is { AnyGone: true } || Icon is { Gone: true } || Job is { Gone: true };
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly AuraIcons auraIcons;
    private readonly HashSet<string> loggedErrors = [];
    private readonly Dictionary<(UnitKind Kind, int Slot), Entry> entries = [];
    private readonly HashSet<UnitKind> broken = [];
    private bool running;

    // Not settings. Unlocked: all show, and TrackerMover lets them be dragged. TestCasts: made-up casts, to set up the look.
    public bool Unlocked;
    public readonly HashSet<UnitKind> TestCasts = [];
    public readonly HashSet<UnitKind> TestGroups = []; // made-up members
    private int newLeft;
    // When the player was last seen casting (GameFramesHider).
    public long PlayerCastSeen { get; private set; } = -100_000;

    // Ours takes the place of the game's, also while there is no target. Never while ours has a problem.
    public bool Replaces(UnitKind kind) => Works(kind) && plugin.Configuration.UnitFrameOf(kind).HideGameFrame;
    public bool ReplacesCastbar(UnitKind kind) => Works(kind) && plugin.Configuration.UnitFrameOf(kind) is { HideGameCastbar: true, ActiveCastbar.Show: true };
    private bool Works(UnitKind kind) => running && !broken.Contains(kind) && plugin.Configuration.UnitFrameOf(kind).Enabled;

    public bool IsShown(UnitKind kind) => entries.TryGetValue((kind, 0), out var entry) && entry.Node.IsVisible;

    // Whose frame is under the mouse: MouseoverCast then uses that one.
    public IGameObject? Hovered
    {
        get
        {
            foreach (var (key, entry) in entries)
                if (entry.Hovered && entry.Node.IsVisible)
                    return WhoOf(key.Kind, entry);
            return null;
        }
    }

    private static IGameObject? WhoOf(UnitKind kind, Entry entry)
        => !Groups.Contains(kind) ? CharacterOf(kind) : entry.EntityId == 0 ? null : Plugin.ObjectTable.SearchByEntityId(entry.EntityId);

    public static IGameObject? CharacterOf(UnitKind kind)
    {
        var targets = Plugin.TargetManager;
        var target = targets.SoftTarget ?? targets.Target;
        return kind switch
        {
            UnitKind.Target => target,
            // On yourself: the game empties your own target mark a moment later, so take what you have targeted.
            UnitKind.TargetOfTarget => target != null && target.GameObjectId == Plugin.ObjectTable.LocalPlayer?.GameObjectId ? targets.Target : target?.TargetObject,
            UnitKind.Focus => targets.FocusTarget,
            _ => Plugin.ObjectTable.LocalPlayer,
        };
    }

    public UnitFrames(Plugin plugin)
    {
        this.plugin = plugin;
        auraIcons = new AuraIcons(texts);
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
        RemoveAll();
        auraIcons.Dispose();
        texts.Dispose();
    }

    private void OnWindowsClosing(AddonEvent type, AddonArgs args) => RemoveAll();

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("UnitFrames.OnUpdate");
        var config = plugin.Configuration;
        if (!config.UnitFramesEnabled || plugin.OverlayWindows.Failed || !Plugin.KamiReady || Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            RemoveAll();
            return;
        }

        running = true;
        texts.NewFrame(PicturesPerFrame);
        newLeft = NewPerFrame;
        foreach (var kind in Enum.GetValues<UnitKind>())
        {
            try
            {
                if (config.UnitFrameOf(kind) is GroupFrame group)
                    UpdateGroup(kind, group, me);
                else
                    Update(kind, config.UnitFrameOf(kind), me);
                broken.Remove(kind);
            }
            catch (Exception ex)
            {
                LogOnce(ex, $"Unit frames: {kind} failed.");
                broken.Add(kind);
                RemoveKind(kind);
            }
        }
    }

    private void Update(UnitKind kind, UnitFrame frame, IPlayerCharacter me)
    {
        if (entries.TryGetValue((kind, 0), out var entry) && IsOutdated(0, entry, frame))
            Remove((kind, 0));
        if (!frame.Enabled)
            return;

        // While being placed, an empty frame shows the player.
        var who = CharacterOf(kind) ?? (Unlocked ? me : null);
        if (who == null)
        {
            if (entries.TryGetValue((kind, 0), out entry))
                Hide(entry);
            return;
        }

        ShownCast? cast = who is IBattleChara fighter ? CastReader.Read(fighter) : null;
        if (kind == UnitKind.Player && cast != null)
            PlayerCastSeen = Environment.TickCount64;
        if (TestCasts.Contains(kind) || (Unlocked && cast == null))
            cast = CastReader.ReadTest();
        Show((kind, 0), frame, Vector2.Zero, ValuesOf(who, me), cast);
    }

    private static bool IsOutdated(int slot, Entry entry, UnitFrame frame)
        => !frame.Enabled || entry.AnyGone || (slot < LetterSlot && (entry.ClickZone != null) != frame.Clickable);

    private void UpdateGroup(UnitKind kind, GroupFrame frame, IPlayerCharacter me)
    {
        foreach (var (key, entry) in entries.ToList())
            if (key.Kind == kind && IsOutdated(key.Slot, entry, frame))
                Remove(key);
        if (!frame.Enabled)
            return;

        var test = Unlocked || TestGroups.Contains(kind);
        var members = kind switch
        {
            UnitKind.Enemies => test ? GroupReader.TestEnemies(frame) : GroupReader.Enemies(frame, me),
            _ when test => GroupReader.Test(frame, kind == UnitKind.Alliance),
            UnitKind.Party => GroupReader.Party(frame, me),
            _ => GroupReader.Alliance(frame, me),
        };
        var used = new HashSet<int>();
        foreach (var member in members)
        {
            var slot = member.Block * 1000 + member.Line * 100 + member.Index;
            used.Add(slot);
            ShownCast? cast = null;
            if (kind == UnitKind.Enemies)
                cast = Unlocked || TestCasts.Contains(kind) ? CastReader.ReadTest()
                    : member.Near && Plugin.ObjectTable.SearchByEntityId(member.EntityId) is IBattleChara fighter ? CastReader.Read(fighter) : null;
            Show((kind, slot), frame, frame.BlockPlace(member.Block) + frame.PlaceOf(member.Line, member.Index), member.Values, cast, member.EntityId, member.Near, member.Enmity);
        }
        if (kind == UnitKind.Alliance && frame.LetterIcon.Show)
            foreach (var block in members.GroupBy(m => m.Block))
            {
                var icon = GroupReader.LetterIcon(block.Key, test);
                if (icon == 0)
                    continue;
                used.Add(LetterSlot + block.Key);
                var (corner, size) = frame.BoxOf(block.Max(m => m.Line) + 1, block.Max(m => m.Index) + 1);
                ShowLetter((kind, LetterSlot + block.Key), CornerOf(frame) + frame.BlockPlace(block.Key) + corner + frame.LetterIcon.PlaceOn(size), frame.LetterIcon.Size, icon);
            }
        foreach (var (key, entry) in entries)
            if (key.Kind == kind && !used.Contains(key.Slot))
                Hide(entry);
    }

    private void ShowLetter((UnitKind Kind, int Slot) key, Vector2 fromMiddle, int size, uint icon)
    {
        if (!entries.TryGetValue(key, out var entry))
        {
            if (newLeft-- <= 0)
                return; // the next frame
            entry = entries[key] = new Entry { Node = new TrackerNode(OverlayLayer.BehindUserInterface) { Size = new Vector2(size) } };
            plugin.OverlayWindows.Add(entry.Node);
        }
        entry.Node.IsVisible = true;
        var corner = Trackers.ScreenMiddle + fromMiddle;
        if (entry.Node.Position != corner)
            entry.Node.Position = corner;
        if (entry.Node.Size != new Vector2(size))
            entry.Node.Size = new Vector2(size);
        ShowIcon(entry, icon, Vector2.Zero, size);
    }

    // Ours (Reskin > Icons > Unit Frames), or the game's. 0: none.
    private void ShowJob(Entry entry, uint job, Vector2 place, int size)
    {
        ShowIcon(entry, job == 0 ? 0 : FirstJobIcon + job, place, size);
        var look = plugin.Configuration.ReskinIcons.Units;
        var ours = job != 0 && plugin.Configuration.ReskinIcons.Enabled && look.Enabled && entry.Icon != null;
        if (ours && entry.Job == null)
        {
            entry.Job = NewPiece(); // first, so it is cleaned up if attaching fails
            entry.Job.IsVisible = false;
            entry.Job.AttachNode((AtkResNode*)entry.Icon!.Node, NodePosition.AfterTarget);
        }
        ours = ours && plugin.JobIcons.Put(entry.Job!, ref entry.JobShown, look.PictureOf(job, size, size));
        if (entry.Job != null)
        {
            entry.Job.Position = place;
            entry.Job.Size = new Vector2(size);
            entry.Job.IsVisible = ours;
        }
        if (ours)
            entry.Icon!.IsVisible = false;
    }

    private static void ShowIcon(Entry entry, uint icon, Vector2 place, int size)
    {
        var native = (AtkResNode*)entry.Node.Node;
        if (native == null || native->ParentNode == null)
            return;
        if (entry.Icon == null)
        {
            if (icon == 0)
                return;
            entry.Icon = new OwnIcon { IsVisible = false }; // first, so it is cleaned up if attaching fails
            entry.Icon.AttachNode(entry.Node);
        }
        NameplateBars.UpdateIcon(entry.Icon, (int)icon, place, size, 1f);
    }

    // The party, or one alliance, while it is being placed (GroupReader.Test: 8 members).
    public static (Vector2 Corner, Vector2 Size) BlockBox(GroupFrame frame)
    {
        var perLine = Math.Clamp(frame.PerLine, 1, 8);
        return frame.BoxOf((8 + perLine - 1) / perLine, perLine);
    }

    public static UnitValues ValuesOf(IGameObject who, IPlayerCharacter me)
    {
        // Something without HP (a town NPC, a chest): a full bar with its name.
        if (who is not ICharacter character)
            return new UnitValues(who.Name.TextValue, 0, 0, 0, 0, 0, 0, false);

        if (who is not IPlayerCharacter)
        {
            var hostile = who is IBattleNpc npc && npc.BattleNpcKind is not (BattleNpcSubKind.Pet or BattleNpcSubKind.Buddy or BattleNpcSubKind.NpcPartyMember);
            return new UnitValues(who.Name.TextValue, character.Level, 0, character.CurrentHp, character.MaxHp, 0, 0, false, hostile, character.ShieldPercentage);
        }

        // Gatherers have GP and crafters CP instead of MP, only known for yourself. ClassJobCategory: 32 Disciple of the Land, 33 of the Hand.
        var isMe = who.GameObjectId == me.GameObjectId;
        var (mana, maxMana) = (character.ClassJob.ValueNullable?.ClassJobCategory.RowId ?? 0) switch
        {
            32 => isMe ? (me.CurrentGp, me.MaxGp) : (0u, 0u),
            33 => isMe ? (me.CurrentCp, me.MaxCp) : (0u, 0u),
            _ => (character.CurrentMp, character.MaxMp),
        };
        return new UnitValues(who.Name.TextValue, character.Level, character.ClassJob.RowId, character.CurrentHp, character.MaxHp, mana, maxMana, true, character.StatusFlags.HasFlag(StatusFlags.Hostile), character.ShieldPercentage);
    }

    // ---------- Our pieces ----------

    private void Show((UnitKind Kind, int Slot) key, UnitFrame frame, Vector2 offset, UnitValues values, ShownCast? cast, uint entityId = 0, bool near = true, int enmity = -1)
    {
        var size = new Vector2(Math.Max(10, frame.Width), Math.Max(8, frame.Height));
        if (!entries.TryGetValue(key, out var entry))
        {
            if (newLeft-- <= 0)
                return; // the next frame
            var made = entry = entries[key] = new Entry { Node = new TrackerNode(OverlayLayer.BehindUserInterface) { Size = size } };
            if (frame.Clickable)
            {
                // Before the window gets our node: it then knows about the click zone.
                var zone = entry.ClickZone = new CollisionNode { Size = size, IsVisible = true, ShowClickableCursor = true };
                zone.AddEvent(AtkEventType.MouseOver, () => made.Hovered = true);
                zone.AddEvent(AtkEventType.MouseOut, () => made.Hovered = false);
                zone.AddEvent(AtkEventType.MouseClick, (_, _, _, _, data) => OnClicked(key.Kind, made, data));
                zone.AttachNode(entry.Node);
            }
            plugin.OverlayWindows.Add(entry.Node);
        }

        entry.EntityId = entityId;
        entry.Node.Alpha = near ? 1f : FarAwayAlpha;
        entry.Node.IsVisible = true;
        if (entry.ClickZone is { IsVisible: false })
            entry.ClickZone.IsVisible = true;
        var fromMiddle = CornerOf(frame) + offset;
        var corner = Trackers.ScreenMiddle + fromMiddle;
        if (entry.Node.Position != corner)
            entry.Node.Position = corner;
        if (entry.Node.Size != size)
            entry.Node.Size = size;
        if (entry.ClickZone != null && entry.ClickZone.Size != size)
            entry.ClickZone.Size = size;

        // Attached as soon as KamiToolKit's window is ready.
        var native = (AtkResNode*)entry.Node.Node;
        if (native == null || native->ParentNode == null)
            return;
        if (!entry.Made)
        {
            entry.Border = Attached(entry);
            entry.HealthBack = Attached(entry);
            entry.Health = Attached(entry);
            entry.ManaBack = Attached(entry);
            entry.Mana = Attached(entry);
            if (key.Kind == UnitKind.Party)
                entry.Shield = Attached(entry); // in front of the health, behind the job icon and the texts
            if (key.Kind == UnitKind.Enemies)
                entry.Enmity = Attached(entry);
            entry.Made = true;
        }

        var group = frame as GroupFrame;
        var places = PlacesOf(frame, size, values.MaxMana > 0 && (group is not { HealerManaOnly: true } || JobColors.IsHealer(values.Job)));
        Look(entry.Border!, Vector2.Zero, size, 1f, frame.BorderColor);
        entry.Border!.IsVisible = true;

        var healthColor = values.Hostile ? frame.HostileColor : frame.HealthColor;
        if (values.IsPlayer && frame.UseJobColor)
            healthColor = JobColors.Of(values.Job, frame.JobColorMode) ?? healthColor;
        entry.HealthShade = Bar(entry.HealthBack!, entry.Health!, places.Health, values.MaxHp == 0 ? 1f : Part(values.Hp, values.MaxHp), healthColor, frame, true, entry.HealthShade);
        if (places.Mana is { } mana)
            entry.ManaShade = Bar(entry.ManaBack!, entry.Mana!, mana, Part(values.Mana, values.MaxMana), frame.ManaColor, frame, false, entry.ManaShade);
        else
            entry.ManaBack!.IsVisible = entry.Mana!.IsVisible = false;

        if (entry.Shield != null && group != null)
        {
            var bar = places.Health;
            var wide = group.ShowShield ? FillWidth(bar.Z, values.Shield / 100f) : 0f;
            if (wide > 0f)
                Look(entry.Shield, new Vector2(bar.X, bar.Y), new Vector2(wide, Math.Clamp(group.ShieldHeight, 1, Math.Max(1, (int)bar.W))), 1f, group.ShieldColor);
            entry.Shield.IsVisible = wide > 0f;
        }

        if (entry.Enmity != null && group != null)
        {
            var shown = enmity is >= 0 and <= 3 && group.EnmityIcon.Show;
            if (shown)
            {
                var sign = group.EnmityIcon;
                var wanted = (Math.Clamp(sign.Size, 4, 200), group.EnmityBorder, group.EnmityRounding);
                if (entry.EnmityDrawn != wanted)
                {
                    // A fresh texture: the piece takes it over, and frees the one it had.
                    var side = wanted.Item1 * EnmitySheet.Detail;
                    entry.Enmity.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(side, side), EnmitySheet.Draw(wanted.Item1, wanted.Item2, wanted.Item3), "N'yar'pit enmity"));
                    entry.Enmity.TextureSize = new Vector2(side);
                    entry.EnmityDrawn = wanted;
                }
                var color = group.EnmityColors[enmity];
                Look(entry.Enmity, sign.PlaceOn(size), new Vector2(wanted.Item1), 1f, color);
                // Multiply instead of Look's "add": the white part takes the color, the border stays black.
                entry.Enmity.AddColor = Vector3.Zero;
                entry.Enmity.MultiplyColor = new Vector3(color.X, color.Y, color.Z);
            }
            entry.Enmity.IsVisible = shown;
        }

        // Before the texts: they go on top of it.
        if (group != null)
            ShowJob(entry, group.JobIcon.Show ? values.Job : 0, group.JobIcon.PlaceOn(size), group.JobIcon.Size);
        LayoutTexts(entry, frame, values, places.Health);
        if (key.Kind == UnitKind.Enemies && group != null)
            LayoutDebuffs(entry, group, size, near);

        if (cast is { } casting && frame.ActiveCastbar.Show)
        {
            if (entry.Castbar == null)
            {
                entry.Castbar = new UnitCastbar(); // first, so it is cleaned up if attaching fails
                entry.Castbar.Attach((AtkResNode*)entry.Node.Node);
                // The brackets stick out over the castbar: made again below, in front of it.
                entry.Corners?.DisposeAll();
                entry.Corners = null;
            }
            entry.Castbar.Layout(casting, frame.ActiveCastbar, UnitCastbar.PlaceOf(frame, fromMiddle), frame.ShadePercent, texts);
        }
        else
        {
            entry.Castbar?.Hide();
        }
        if (key.Kind == UnitKind.Enemies && group != null)
            LayoutCorners(entry, group, size, key.Slot, AnyEnemyFrameHovered());
    }

    // The mouse is on one of our enemy frames: the game's own "under the mouse" is then only what is behind it in the world.
    private bool AnyEnemyFrameHovered()
    {
        foreach (var (key, entry) in entries)
            if (key.Kind == UnitKind.Enemies && entry.Hovered && entry.Node.IsVisible)
                return true;
        return false;
    }

    // Enemy list: brackets on your target and on the enemy under the mouse, like on the nameplates. Targeted wins over hovered.
    // Made-up enemies (no ID): the first one is the target, the second one is under the mouse.
    private static void LayoutCorners(Entry entry, GroupFrame group, Vector2 size, int slot, bool onFrame)
    {
        var targets = Plugin.TargetManager;
        var test = entry.EntityId == 0;
        var targeted = test ? slot == 0 : IsShownHere(targets.Target);
        var hovered = entry.Hovered || (test ? slot == 1 : !onFrame && (IsShownHere(targets.MouseOverNameplateTarget) || IsShownHere(targets.MouseOverTarget)));
        var style = targeted && group.TargetedCorners.Show ? group.TargetedCorners
            : hovered && group.HoveredCorners.Show ? group.HoveredCorners
            : null;
        if (style == null)
        {
            entry.Corners?.Hide();
            return;
        }
        entry.Corners ??= new CornerPieces((AtkResNode*)entry.Border!.Node);
        entry.Corners.Layout(Vector2.Zero, 1f, Vector2.Zero, size, style == group.TargetedCorners, style);

        bool IsShownHere(IGameObject? who) => who != null && who.EntityId == entry.EntityId;
    }

    // Enemy list: around the frame. Made-up enemies (no ID) have made-up debuffs.
    private void LayoutDebuffs(Entry entry, GroupFrame group, Vector2 size, bool near)
    {
        var style = group.Debuffs;
        var now = Environment.TickCount64;
        if (!style.Show || !near)
        {
            entry.ShownDebuffs.Clear();
            entry.DebuffsReadAt = 0;
        }
        else if (entry.DebuffsOf != entry.EntityId || now - entry.DebuffsReadAt >= DebuffsReadEveryMs)
        {
            // At once when the frame shows another enemy.
            entry.DebuffsOf = entry.EntityId;
            entry.DebuffsReadAt = now;
            if (entry.EntityId == 0)
                DebuffReader.ReadTest(style.Max, entry.ShownDebuffs);
            else if (Plugin.ObjectTable.SearchByEntityId(entry.EntityId) is IBattleChara fighter)
                DebuffReader.Read(fighter, style.OnlyMine, style.Max, entry.ShownDebuffs);
            else
                entry.ShownDebuffs.Clear();
        }

        var (min, max) = group.DebuffRoom(size);
        auraIcons.LayoutList(entry.Debuffs, entry.ShownDebuffs, style, false, min, max, size.X / 2f, Vector2.Zero, Vector2.Zero, 1f, (AtkResNode*)entry.Node.Node, NodePosition.AsLastChild);
    }

    // Only what the player does with the mouse: the same as clicking a name in the game's party list.

    private static void OnClicked(UnitKind kind, Entry entry, AtkEventData* data)
    {
        if (data == null || WhoOf(kind, entry) is not { } who)
            return;
        switch (data->MouseData.ButtonId)
        {
            case 0:
                Plugin.TargetManager.Target = who;
                break;
            case 1 when who is ICharacter:
                var hud = AgentHUD.Instance();
                if (hud != null)
                    hud->OpenContextMenuFromTarget((GameObject*)who.Address);
                break;
        }
    }

    // Top left corner of the frame, from the middle of the screen. Whole pixels.
    public static Vector2 CornerOf(UnitFrame frame)
        => new(MathF.Floor(frame.X - frame.Width / 2f), MathF.Floor(frame.Y - frame.Height / 2f));

    private static OwnPiece Attached(Entry entry)
    {
        var piece = NewPiece();
        piece.IsVisible = false;
        piece.AttachNode(entry.Node);
        return piece;
    }

    // Left, top, width and height of the bars inside the border.
    public static (Vector4 Health, Vector4? Mana) PlacesOf(UnitFrame frame, Vector2 size, bool hasMana = true)
    {
        var border = Math.Clamp(frame.Border, 0, (int)(MathF.Min(size.X, size.Y) / 3f) - 1);
        var wide = size.X - 2 * border;
        var tall = size.Y - 2 * border;
        var mana = frame.ShowMana && hasMana ? Math.Clamp(frame.ManaHeight, 1, Math.Max(1, (int)tall - border - 1)) : 0;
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

        return Fill(fill, place, part, color, frame.ShadePercent, lightLine, shaded);
    }

    // A filled part with our shading. Returns what its texture shows now, to pass in again the next time.
    public static (int, int) Fill(OwnPiece fill, Vector4 place, float part, Vector4 color, int shadePercent, bool lightLine, (int Height, int Percent) shaded)
    {
        var wanted = (Math.Max(1, (int)place.W), Math.Clamp(shadePercent, 0, 100));
        if (shaded != wanted)
        {
            // A fresh texture: the piece takes it over, and frees the one it had.
            fill.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(ShadeWidth, wanted.Item1), Shade(wanted.Item1, wanted.Item2, lightLine), "N'yar'pit shade"));
            fill.TextureSize = new Vector2(ShadeWidth, wanted.Item1);
        }

        var wide = FillWidth(place.Z, part);
        Look(fill, new Vector2(place.X, place.Y), new Vector2(MathF.Max(wide, 0.1f), place.W), 1f, color);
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
            if (text?.Content == UnitTextContent.Name)
                shown = NameplateBars.ShortName(shown, text.Look.ShortenNames, text.Look.ShortenOver);
            if (shown == "")
            {
                if (i < entry.Texts.Count)
                    entry.Texts[i].Hide();
                continue;
            }

            while (entry.Texts.Count <= i)
            {
                var node = NewText();
                entry.Texts.Add(node); // first, so it is cleaned up if attaching fails
                node.AttachNode(entry.Node);
            }
            var look = text!.Look;
            entry.Texts[i].KeepsOld = text.Content != UnitTextContent.Name; // never another character's name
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
        UnitTextContent.Level => v.Level == 0 ? "" : $"Lv{v.Level}",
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

    private static void Hide(Entry entry)
    {
        entry.Hovered = false;
        entry.Node.IsVisible = false; // with everything in it
        if (entry.ClickZone is { IsVisible: true })
            entry.ClickZone.IsVisible = false;
        // Nothing of this one may show for a moment on the next one.
        foreach (var text in entry.Texts)
            text.Hide();
        foreach (var debuff in entry.Debuffs)
            debuff.Hide();
        entry.DebuffsReadAt = 0;
        entry.Castbar?.Hide();
        entry.Corners?.Hide();
    }

    private void RemoveAll()
    {
        running = false;
        foreach (var key in entries.Keys.ToList())
            Remove(key);
    }

    private void RemoveKind(UnitKind kind)
    {
        foreach (var key in entries.Keys.Where(k => k.Kind == kind).ToList())
            Remove(key);
    }

    private void Remove((UnitKind Kind, int Slot) key)
    {
        if (!entries.Remove(key, out var entry))
            return;
        try
        {
            // Front to back: our pieces first, then what holds them.
            entry.Corners?.DisposeAll();
            entry.Castbar?.DisposeAll();
            foreach (var debuff in entry.Debuffs)
                debuff.DisposeAll();
            foreach (var text in entry.Texts)
                text.DisposeAll();
            if (entry.Job is { Gone: false })
                entry.Job.Dispose();
            if (entry.Icon is { Gone: false })
                entry.Icon.Dispose();
            foreach (var piece in entry.Pieces.Reverse().Where(p => !p.Gone))
                piece.Dispose();
            entry.ClickZone?.Dispose();
            plugin.OverlayWindows.Remove(entry.Node);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "Unit frames: removing a frame failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
