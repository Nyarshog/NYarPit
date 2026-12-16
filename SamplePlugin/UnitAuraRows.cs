using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;

namespace SamplePlugin;

// Auras tab: rows of buffs and debuffs of the player, the target, its target and the focus, made of our own native pieces in
// KamiToolKit's overlay windows. Hiding the game's is GameFramesHider. Everything runs on the game's main thread.
public sealed unsafe class UnitAuraRows : IDisposable
{
    public static readonly UnitKind[] Kinds = [UnitKind.Player, UnitKind.Target, UnitKind.TargetOfTarget, UnitKind.Focus];
    private static readonly string[] WindowNames = ["KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private const int PicturesPerFrame = 4;
    private const int NewPerFrame = 4; // icons per row
    private const int ReadEveryMs = 100;
    private const int MinimapRoom = 20; // pixels between the minimap and the player's rows

    private sealed class Entry
    {
        public required TrackerNode Node;
        public readonly DebuffList Icons = [];
        public readonly List<ShownDebuff> Shown = [];
        public ulong Of;
        public long ReadAt;
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly AuraIcons icons;
    private readonly Dictionary<(UnitKind Kind, bool Debuffs), Entry> entries = [];
    private readonly List<ShownDebuff> second = [];
    private readonly HashSet<string> loggedErrors = [];
    private bool running;

    // Not settings: off again after a reload. Unlocked: TrackerMover draws the handles.
    public bool Unlocked;
    public readonly HashSet<UnitKind> Tests = [];

    public bool ReplacesGame(UnitKind kind) => running && plugin.Configuration.AurasOf(kind) is { Enabled: true, HideGame: true };

    public UnitAuraRows(Plugin plugin)
    {
        this.plugin = plugin;
        icons = new AuraIcons(texts);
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
        icons.Dispose();
        texts.Dispose();
    }

    private void OnWindowsClosing(AddonEvent type, AddonArgs args) => RemoveAll();

    private void OnUpdate(IFramework framework)
    {
        var config = plugin.Configuration;
        if (!config.AurasEnabled || plugin.OverlayWindows.Failed || !Plugin.KamiReady || Plugin.ObjectTable.LocalPlayer is not { } me)
        {
            RemoveAll();
            return;
        }

        try
        {
            texts.NewFrame(PicturesPerFrame);
            if (entries.Values.Any(e => e.Icons.Exists(i => i.AnyGone)))
                RemoveAll();
            PlaceAtMinimap(config.AuraPlayer);
            foreach (var kind in Kinds)
            {
                Update(kind, config.AurasOf(kind), false, me);
                Update(kind, config.AurasOf(kind), true, me);
            }
            running = true;
        }
        catch (Exception ex)
        {
            if (loggedErrors.Add(ex.Message))
                Plugin.Log.Error(ex, "Auras failed.");
            RemoveAll();
        }
    }

    // Is there a row of its own? Merged: everything is in the row of the buffs.
    public static bool HasRow(UnitAuras auras, bool debuffs)
        => auras.Enabled && (debuffs ? auras.Debuffs.Show && !auras.Merge : auras.Buffs.Show || (auras.Merge && auras.Debuffs.Show));

    private void Update(UnitKind kind, UnitAuras auras, bool debuffs, IPlayerCharacter me)
    {
        var key = (kind, debuffs);
        var test = Unlocked || Tests.Contains(kind);
        var who = UnitFrames.CharacterOf(kind) as IBattleChara;
        entries.TryGetValue(key, out var entry);
        if (!HasRow(auras, debuffs) || (who == null && !test))
        {
            if (entry != null)
                Hide(entry);
            return;
        }

        if (entry == null)
        {
            entry = entries[key] = new Entry { Node = new TrackerNode(OverlayLayer.BehindUserInterface) { Size = new Vector2(10f) } };
            plugin.OverlayWindows.Add(entry.Node);
        }

        var now = Environment.TickCount64;
        var of = test ? 0 : who!.GameObjectId;
        if (entry.Of != of || now - entry.ReadAt >= ReadEveryMs)
        {
            entry.Of = of;
            entry.ReadAt = now;
            Read(auras, debuffs, test ? null : who, entry.Shown);
        }

        var row = debuffs ? auras.Debuffs : auras.Buffs;
        var frame = plugin.Configuration.UnitFrameOf(kind);
        var corner = Trackers.ScreenMiddle + (row.Attached ? UnitFrames.CornerOf(frame) : Vector2.Zero);
        if (entry.Node.Position != corner)
            entry.Node.Position = corner;
        entry.Node.IsVisible = true;

        // Attached as soon as KamiToolKit's window is ready.
        var native = (AtkResNode*)entry.Node.Node;
        if (native == null || native->ParentNode == null)
            return;
        var size = row.Attached ? new Vector2(frame.Width, frame.Height) : Vector2.Zero;
        // Not on enemies: the game marks some of our own debuffs (Dia, Higanbana) as dispellable too.
        var mark = test || !UnitFrames.ValuesOf(who!, me).Hostile;
        icons.LayoutList(entry.Icons, entry.Shown, row.Active, mark, Vector2.Zero, size, size.X / 2f, Vector2.Zero, Vector2.Zero, 1f, native, NodePosition.AsLastChild, !row.Attached, NewPerFrame);
    }

    // who: null = made-up ones.
    private void Read(UnitAuras auras, bool debuffs, IBattleChara? who, List<ShownDebuff> result)
    {
        result.Clear();
        if (debuffs || auras.Buffs.Show)
            ReadOne(who, !debuffs, debuffs ? auras.Debuffs.Active : auras.Buffs.Active, result);
        if (debuffs || !auras.Merge || !auras.Debuffs.Show)
            return;
        ReadOne(who, false, auras.Debuffs.Active, second);
        result.AddRange(second);
    }

    private static void ReadOne(IBattleChara? who, bool buffs, AuraLook look, List<ShownDebuff> result)
    {
        if (who == null)
            DebuffReader.ReadTest(TestCount(look), result, buffs);
        else
            DebuffReader.Read(who, look.OnlyMine, look.Max, result, buffs, look.HideNoTimer, look.Sort);
    }

    // Enough to see where the next line goes.
    private static int TestCount(AuraLook look) => Math.Min(look.Max, look.PerLine + Math.Max(1, look.PerLine / 2));

    // While unlocked: the row with its made-up icons, from the middle of the screen.
    public (Vector2 From, Vector2 To) BoxOf(UnitKind kind, bool debuffs)
    {
        var auras = plugin.Configuration.AurasOf(kind);
        var row = debuffs ? auras.Debuffs : auras.Buffs;
        var count = debuffs || auras.Buffs.Show ? TestCount(row.Active) : 0;
        if (!debuffs && auras.Merge && auras.Debuffs.Show)
            count += TestCount(auras.Debuffs.Active);
        var frame = plugin.Configuration.UnitFrameOf(kind);
        var size = row.Attached ? new Vector2(frame.Width, frame.Height) : Vector2.Zero;
        var (cell, _) = AuraIcons.CellOf(row.Active);
        var places = AuraIcons.PlacesOf(Vector2.Zero, size, size.X / 2f, Vector2.Zero, row.Active, cell, count, !row.Attached);
        var corner = row.Attached ? UnitFrames.CornerOf(frame) : Vector2.Zero;
        return places.Count == 0 ? (corner, corner) : (corner + places.Aggregate(Vector2.Min), corner + places.Aggregate(Vector2.Max) + cell);
    }

    // The player's free rows start left of the minimap, the debuffs under the buffs. Once.
    private void PlaceAtMinimap(UnitAuras auras)
    {
        if (auras.PlaceFilled || auras.Buffs.FreeLook is not { } buffs || auras.Debuffs.FreeLook is not { } debuffs)
            return;
        var found = plugin.MinimapSkin.MapCorner();
        // Not on screen (yet): roughly there for now.
        var corner = found ?? new Vector2(Trackers.ScreenMiddle.X - 300f, 40f - Trackers.ScreenMiddle.Y);
        buffs.X = (int)MathF.Round(corner.X) - MinimapRoom - buffs.Size / 2;
        buffs.Y = (int)MathF.Round(corner.Y) + buffs.Size / 2;
        var lines = (buffs.Max + buffs.PerLine - 1) / Math.Max(1, buffs.PerLine);
        debuffs.X = buffs.X;
        debuffs.Y = buffs.Y + lines * (buffs.Size + buffs.LineGap) + 8;
        if (found == null)
            return;
        auras.PlaceFilled = true;
        plugin.Configuration.Save();
    }

    private static void Hide(Entry entry)
    {
        entry.Node.IsVisible = false; // with everything in it
        entry.ReadAt = 0;
        // Nothing of this one may show for a moment on the next one.
        foreach (var icon in entry.Icons)
            icon.Hide();
    }

    private void RemoveAll()
    {
        running = false;
        foreach (var entry in entries.Values)
        {
            try
            {
                foreach (var icon in entry.Icons)
                    icon.DisposeAll();
                plugin.OverlayWindows.Remove(entry.Node);
            }
            catch (Exception ex)
            {
                if (loggedErrors.Add("remove" + ex.Message))
                    Plugin.Log.Error(ex, "Auras: removing a row failed.");
            }
        }
        entries.Clear();
    }
}
