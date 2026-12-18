using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using Lumina.Excel;
using BattleNpcSubKind = Dalamud.Game.ClientState.Objects.Enums.BattleNpcSubKind;
using NativeCharacter = FFXIVClientStructs.FFXIV.Client.Game.Character.Character;

namespace SamplePlugin;

// Misc. > Boss castbars.
[Serializable]
public class BossCastLook
{
    public bool Enabled { get; set; } = true;
    public bool Upward { get; set; } = false; // where the next ones go; the first one stays where it is
    public int Gap { get; set; } = 4;
    public int ShadePercent { get; set; } = 100;
    // X/Y: the middle of the first one, from the middle of the screen. Show is not used.
    public NameplateCastbar Castbar { get; set; } = new()
    {
        Width = 300,
        Height = 24,
        Y = -250,
        Padding = 1,
        BackColor = DefaultColors.Back,
        InterruptBackColor = DefaultColors.Back,
        NameText = new() { Size = 12, Font = NameplateFont.Overpass },
        TimeText = new() { Size = 12, Font = NameplateFont.Overpass },
    };

    // The middle of the bar with this number, from the middle of the screen.
    public Vector2 PlaceOf(int index)
        => new(Castbar.X, Castbar.Y + (Upward ? -1f : 1f) * index * (UnitCastbar.SizeOf(Castbar).Y + Math.Clamp(Gap, -1, 200)));
}

// One castbar for each boss that is casting, in the order they began, in KamiToolKit's overlay window like the unit frames.
// Only reads from the game.
//
// What a boss is: the same rule the game uses for its big castbars over enemies (read in its program file, OnUpdate_NameplateCastbars):
// the enemy's nameplate sign is number 2 or 6. It also leaves out actions with a certain mark in the Action sheet. Unlike the game's,
// ours also show while the boss is off screen.
public sealed unsafe class BossCastbars : IDisposable
{
    private static readonly string[] WindowNames = ["NamePlate", "KTK_Overlay_Back", "KTK_Overlay_Middle", "KTK_Overlay_Higher", "KTK_Overlay_Front"];
    private const int PicturesPerFrame = 4;
    private const int Most = 10; // like the game
    private const int TestBars = 3;
    // In a row of the Action sheet: the second mark of this byte, the one the game looks at. Not ReadBoolColumn: that one is true
    // if any of the byte's marks is set.
    private const nuint HiddenCastByte = 0x3E;
    private const byte HiddenCastBit = 1;

    private sealed class Entry
    {
        public required TrackerNode Node;
        public UnitCastbar? Bar;
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly List<(uint Boss, Entry Entry)> shown = []; // in the order they began
    private readonly Stack<Entry> spare = new(); // used again for the next cast
    private readonly Dictionary<uint, bool> hiddenCasts = [];
    private bool loggedError;

    // Not settings: off again after a reload. Unlocked: TrackerMover draws the handle.
    public bool Unlocked;
    public bool Test;

    public BossCastbars(Plugin plugin)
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
        RemoveAll();
        texts.Dispose();
    }

    private void OnWindowsClosing(AddonEvent type, AddonArgs args) => RemoveAll();

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("BossCastbars.OnUpdate");
        var config = plugin.Configuration;
        var look = config.MiscBossCasts;
        if (!config.MiscEnabled || !look.Enabled || plugin.OverlayWindows.Failed || !Plugin.KamiReady || Plugin.ObjectTable.LocalPlayer == null)
        {
            RemoveAll();
            return;
        }

        try
        {
            texts.NewFrame(PicturesPerFrame);
            if (shown.Exists(s => s.Entry.Bar is { AnyGone: true }) || spare.Any(e => e.Bar is { AnyGone: true }))
                RemoveAll();
            Show(Test || Unlocked ? TestCasts() : Casts(), look);
        }
        catch (Exception ex)
        {
            if (!loggedError)
                Plugin.Log.Error(ex, "Boss castbars failed.");
            loggedError = true;
            RemoveAll();
        }
    }

    private static Dictionary<uint, ShownCast> TestCasts()
        => Enumerable.Range(0, TestBars).ToDictionary(i => (uint)i + 1, i => CastReader.ReadTest(i * 3f));

    private Dictionary<uint, ShownCast> Casts()
    {
        var casts = new Dictionary<uint, ShownCast>();
        foreach (var who in Plugin.ObjectTable.CharacterManagerObjects)
        {
            if (casts.Count >= Most)
                break;
            // Fights have many helpers that cannot be targeted and cast along with the boss: not those.
            if (who is IBattleNpc { IsCasting: true, IsTargetable: true } npc && IsBoss(npc) && !IsHiddenCast(npc) && CastReader.Read(npc) is { } cast)
                casts[npc.EntityId] = cast;
        }
        return casts;
    }

    private static bool IsBoss(IBattleNpc npc)
        => npc.BattleNpcKind is not (BattleNpcSubKind.Pet or BattleNpcSubKind.Buddy or BattleNpcSubKind.NpcPartyMember)
           && ((NativeCharacter*)npc.Address)->CharacterData.Icon is 2 or 6;

    private bool IsHiddenCast(IBattleNpc npc)
    {
        if ((ActionType)npc.CastActionType != ActionType.Action)
            return false;
        if (!hiddenCasts.TryGetValue(npc.CastActionId, out var hidden))
            hiddenCasts[npc.CastActionId] = hidden = Plugin.DataManager.GetExcelSheet<RawRow>(null, "Action").GetRowOrDefault(npc.CastActionId)?.ReadPackedBool(HiddenCastByte, HiddenCastBit) ?? false;
        return hidden;
    }

    private void Show(Dictionary<uint, ShownCast> casts, BossCastLook look)
    {
        // Those that ended, so the others move up.
        for (var i = shown.Count - 1; i >= 0; i--)
        {
            if (casts.ContainsKey(shown[i].Boss))
                continue;
            var entry = shown[i].Entry;
            entry.Bar?.Hide();
            entry.Node.IsVisible = false;
            spare.Push(entry);
            shown.RemoveAt(i);
        }
        var size = UnitCastbar.SizeOf(look.Castbar);
        // Several at once: the one that began first goes first.
        foreach (var boss in casts.Keys.Where(b => !shown.Exists(s => s.Boss == b)).OrderByDescending(b => casts[b].Current).ToList())
        {
            if (!spare.TryPop(out var entry))
            {
                entry = new Entry { Node = new TrackerNode(OverlayLayer.BehindUserInterface) { Size = size } };
                plugin.OverlayWindows.Add(entry.Node);
            }
            shown.Add((boss, entry));
        }

        for (var i = 0; i < shown.Count; i++)
        {
            var (boss, entry) = shown[i];
            var corner = Trackers.ScreenMiddle + look.PlaceOf(i) - new Vector2(MathF.Floor(size.X / 2f), MathF.Floor(size.Y / 2f));
            if (entry.Node.Position != corner)
                entry.Node.Position = corner;
            if (entry.Node.Size != size)
                entry.Node.Size = size;
            entry.Node.IsVisible = true;

            // Attached as soon as KamiToolKit's window is ready.
            var native = (AtkResNode*)entry.Node.Node;
            if (native == null || native->ParentNode == null)
                continue;
            if (entry.Bar == null)
            {
                entry.Bar = new UnitCastbar(); // first, so it is cleaned up if attaching fails
                entry.Bar.Attach(native);
            }
            entry.Bar.Layout(casts[boss], look.Castbar, Vector2.Zero, look.ShadePercent, texts);
        }
    }

    private void RemoveAll()
    {
        foreach (var entry in shown.Select(s => s.Entry).Concat(spare).ToList())
        {
            try
            {
                entry.Bar?.DisposeAll();
                plugin.OverlayWindows.Remove(entry.Node);
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "Removing a boss castbar failed.");
            }
        }
        shown.Clear();
        spare.Clear();
    }
}
