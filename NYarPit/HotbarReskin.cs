using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using Lumina.Data.Files;
using static NYarPit.OwnPieces;

namespace NYarPit;

// Reskin > Presets > Slots: one look for slots. The class keeps its first name: it is written in the saved settings.
[Serializable]
public class HotbarSkin
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New button style";
    // How much of the icon's 40 units is cut off on each side; the rest fills the same square.
    public int Zoom { get; set; } = 2;
    public bool Slots { get; set; } = true;
    public Vector4 BorderColor { get; set; } = DefaultColors.Border;
    public int BorderWidth { get; set; } = 1; // in screen pixels
    public Vector4 BackColor { get; set; } = DefaultColors.Back;
    public bool Brackets { get; set; } = true;
    public Vector4 BracketsColor { get; set; } = new(1f, 1f, 1f, 1f);
    public bool Glow { get; set; } = true;

    public HotbarSkin CopyAs(string id, string name)
    {
        var copy = (HotbarSkin)MemberwiseClone();
        copy.Id = id;
        copy.Name = name;
        return copy;
    }
}

// Reskin > Hotbar: which look a kind of hotbar has.
[Serializable]
public class SlotSkinChoice
{
    public bool Enabled { get; set; } = true;
    public string PresetId { get; set; } = "slots";
}

// Reskin > Hotbar: our own look for the slots of hotbars and cross hotbars (the same parts inside), without texture mods.
//
// - The slot: one own piece BEHIND the icon, the same on empty and busy slots: a dark background with a border just outside
//   the icon. Drawn for the exact size on screen and placed on whole pixels, so the border is always sharp.
// - The brackets (hovering or pressing) and the glow (the game's marching ants): drawn by
//   HotbarPicture. They copy what the game's piece does: alpha, picture, colors.
// - The small marks in the bottom left (out of range crosses, the round sign) are part of the game's frame picture: cut out
//   of the game's own file and shown on their own.
// - Zoom: our own copy of the icon, without its outer edge (some icons have rounded corners), dimmed like the game's.
//
// What it writes to game pieces: ONLY Alpha_2 (= what is really drawn) of the slot picture, the frame, the hover picture,
// the ants and the icon. Color.A is left alone: it keeps telling what the game wants to show. The game works Alpha_2 out from it, so
// putting it back is doing that same sum.
public sealed unsafe class HotbarReskin : IDisposable
{
    // Slot -> #3 (the drag and drop part) -> its picture #3 and the icon part #2 -> the rest.
    private const uint SlotPictureId = 3;
    private const uint FrameId = 18;
    private const uint AntsId = 13;
    private const uint HoverId = 11;
    private const uint IconId = 20;
    private const int MostSlotPictures = 64;
    private const int NewSlotsPerFrame = 24;
    private const int WaitFrames = 120;

    // The 40x40 icon, counted from the slot picture's corner (ui/uld/ActionBar.uld).
    private const float IconX = 2f, IconY = 3f, IconSide = 40f;

    // HotbarPicture: the ants (pictures 6 to 13 of the game's sheet) and the brackets (16).
    private const int AntsSide = HotbarPicture.AntsSide, BracketsSide = HotbarPicture.BracketsSide, BracketsLeft = HotbarPicture.BracketsLeft;

    private const int MarkSide = 40; // pixels of the game's file (2 per unit): the bottom left of a frame picture

    [Flags]
    private enum Ours { None = 0, Slot = 1, Brackets = 2, Glow = 4, Icon = 8 }

    private sealed class Entry
    {
        public nint Outer, Inner; // the two parts of the slot our pieces are in
        public OwnPiece? Slot, Brackets, Ants, Mark, Icon, Job;
        public JobPicture? JobShown;
        public (int, int) SlotPixels;
        public SlotLook? Look;
        public int AntsPicture = -1, MarkShown = -1;
        public (Vector2, Vector2) IconCut;
        public (uint, IconSubFolder) IconShown;
        public nint IconShared; // another plugin's picture that our icon shows, 0: a game icon
        // What the game showed when ours was last updated. Settled: nothing was still loading, so the same again needs no work.
        public Seen Last;
        public bool Settled;
        public bool JobRight; // our job icon is the wanted one, not an older one while the new one is being drawn
        public int Waited; // frames that nothing changed while something was still missing
        public Ours Ours;

        public bool AnyGone => Job is { Gone: true } || Icon is { Gone: true } || Slot is { Gone: true } || Brackets is { Gone: true } || Ants is { Gone: true } || Mark is { Gone: true };
    }

    // The same parts have other numbers in a bag slot (InventoryGrid.uld), and in the Armoury Chest (ArmouryBoard.uld), where there are no ants.
    // The Character window has the Armoury Chest's, except for the facewear.
    private static (uint Frame, uint Ants, uint Hover, uint Icon) IdsOf(int hotbar, uint slot)
    {
        if (!BagWindows.IsGrid(hotbar))
            return (FrameId, AntsId, HoverId, IconId);
        return BagWindows.WindowOf(hotbar) switch
        {
            BagWindows.Equipment when slot == BagWindows.Facewear => (4u, 0u, 0u, 5u),
            BagWindows.Armoury or BagWindows.Equipment or BagWindows.Signs => (10u, 0u, 8u, 12u),
            BagWindows.Waymarks => (6u, 0u, 4u, 8u),
            BagWindows.Mounts or BagWindows.Minions => (9u, 0u, 7u, 11u),
            BagWindows.Accessories => (11u, 0u, 9u, 13u),
            BagWindows.Companion when slot is not (7 or 22) => (6u, 0u, 4u, 8u), // those two are items: greens to summon and feed
            _ => (12u, 11u, 9u, 15u),
        };
    }

    // The saddlebag's slots have a container at #3, with the slot picture in it (#5).
    private static AtkImageNode* SlotPictureOf(AtkComponentBase* outer)
    {
        if (BagWindows.IsLine(outer))
            return ImageOf(outer, SlotPictureId + 1);
        var picture = ImageOf(outer, SlotPictureId);
        return picture != null ? picture : ImageOf(outer, SlotPictureId + 2);
    }

    // Every window with slots: the hotbars, then the bags (BagWindows). "hotbar" below can be any of these numbers.
    private static readonly int[] Places = [.. System.Linq.Enumerable.Range(1, HotbarSlots.All), .. BagWindows.GridNumbers];

    private static string WindowOf(int hotbar) => BagWindows.IsGrid(hotbar) ? BagWindows.WindowOf(hotbar) : HotbarSlots.WindowOf(hotbar);
    private static AtkUnitBase* Window(int hotbar) => BagWindows.IsGrid(hotbar) ? BagWindows.Window(BagWindows.WindowOf(hotbar)) : HotbarSlots.Window(hotbar);
    private static List<(uint Slot, nint Part)> SlotsOf(int hotbar, AtkUnitBase* addon) => BagWindows.IsGrid(hotbar) ? BagWindows.Slots(addon) : HotbarSlots.Of(hotbar, addon);

    // How the game shows one piece: what ours copies from it.
    public readonly record struct Tint(Vector3 Add, Vector3 Multiply, byte Alpha, bool Visible);

    public static Tint TintOf(AtkResNode* node) => node == null ? default
        : new(new(node->AddRed, node->AddGreen, node->AddBlue), new(node->MultiplyRed, node->MultiplyGreen, node->MultiplyBlue), node->Color.A, node->IsVisible());

    // Everything our pieces on a button depend on.
    private readonly record struct Seen(SlotLook Look, (bool, bool, bool) Parts, Vector4 Brackets, (Vector2, Vector2) Cut, Vector4 Screen, (bool, bool) SlotShown,
        (uint, IconSubFolder) IconNumber, nint IconShared, Tint Icon, Tint Ants, Tint Hover, (int Frame, bool Visible, int Ants) Pictures, JobPicture? Job);

    private readonly record struct SlotLook(Vector4 Border, Vector4 Back, int Width);

    private readonly Plugin plugin;
    private readonly Dictionary<(int Hotbar, uint Slot), Entry> entries = new();
    private readonly Dictionary<(int Hotbar, uint Slot), Ours> replaced = new();
    private readonly Dictionary<int, HashSet<nint>> hidden = new(); // per hotbar: the game's pieces we have hidden
    private readonly Dictionary<int, (long Frame, List<nint> Pieces)> toHide = new(); // per hotbar: found in this frame, see OnHotbar
    private long frameNumber;
    private readonly HashSet<(int, uint)> seenSlots = new(); // used again every frame
    private readonly Dictionary<(int W, int H, SlotLook Look), IDalamudTextureWrap> slotPictures = new();
    private readonly HashSet<string> loggedErrors = new();
    private IDalamudTextureWrap? skin, marks;

    public HotbarReskin(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += OnUpdate;
        foreach (var i in Places)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, WindowOf(i), OnHotbar);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, WindowOf(i), OnHotbar);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, WindowOf(i), OnClosing);
        }
    }

    // In screen pixels. 0: the game's own slots.
    public int BorderOf(int hotbar) => SkinOf(hotbar) is { } skin ? Math.Clamp(skin.BorderWidth, 1, 6) : 0;

    // The look of a hotbar now. Null: the game's own.
    private HotbarSkin? SkinOf(int hotbar)
    {
        var config = plugin.Configuration;
        if (BagWindows.IsGrid(hotbar) && (!config.ReskinBags.Enabled || BagSpeedTest.SlotsOff))
            return null;
        // Part of a window that the owner can leave the game's.
        if (BagWindows.IsGrid(hotbar) && BagWindows.WindowOf(hotbar) is var name && BagWindows.IsIconWindow(name)
            && (!config.ReskinWindows.Enabled || config.ReskinWindows.Skip.Contains(name) || (name == BagWindows.Companion && config.ReskinWindows.Skip.Contains("Buddy"))))
            return null;
        var choice = BagWindows.IsGrid(hotbar) ? config.ReskinBags.Slots : HotbarSlots.IsBar(hotbar) ? config.ReskinHotbars : config.ReskinCrossHotbars;
        if ((!BagWindows.IsGrid(hotbar) && !config.HotbarLooksEnabled) || !choice.Enabled || config.ReskinSlotPresets.Count == 0)
            return null;
        return config.ReskinSlotPresets.Find(p => p.Id == choice.PresetId) ?? config.ReskinSlotPresets[0];
    }

    // For HotbarCooldowns: its own copy of the icon is cut the same way.
    public (Vector2 Corner, Vector2 Size) CutOf(int hotbar)
        => CutOf(SkinOf(hotbar) is { } skinNow ? Math.Clamp(skinNow.Zoom, 0, 12) : 0, BagWindows.IsGrid(hotbar) ? Vector2.One : plugin.HotbarLayout.StretchOf(hotbar));

    // The part of an icon to show: without its edge (zoom), and on a stretched button only as much as keeps its shape.
    public static (Vector2 Corner, Vector2 Size) CutOf(int zoom, Vector2 stretch)
    {
        var size = new Vector2(IconSide - 2 * zoom) * stretch / MathF.Max(stretch.X, stretch.Y);
        size = new Vector2(MathF.Round(size.X / 2f) * 2f, MathF.Round(size.Y / 2f) * 2f); // whole numbers, also for the corner
        return ((new Vector2(IconSide) - size) / 2f, size);
    }

    // For HotbarCooldowns: its copy of the game's frame is not needed there.
    public bool ReplacesFrame(int hotbar, uint slot) => (replaced.GetValueOrDefault((hotbar, slot)) & Ours.Slot) != 0;

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnHotbar);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        replaced.Clear();
        try
        {
            foreach (var hotbar in Places)
            {
                var addon = HiddenOn(hotbar) == null ? null : Window(hotbar);
                if (addon != null)
                    HideGamePieces(hotbar, addon);
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "HotbarReskin: putting the game's pieces back failed.");
        }
        hidden.Clear();

        foreach (var key in new List<(int, uint)>(entries.Keys))
            Remove(key);
        ForgetSlotPictures();
        skin?.Dispose();
        marks?.Dispose();
    }

    // The game is about to take this window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        var place = PlaceOf(args.AddonName);
        foreach (var key in new List<(int Hotbar, uint Slot)>(entries.Keys))
            if (key.Hotbar == place)
                Remove(key);
        foreach (var key in new List<(int Hotbar, uint Slot)>(replaced.Keys))
            if (key.Hotbar == place)
                replaced.Remove(key);
        hidden.Remove(place);
        toHide.Remove(place);
    }

    private static int PlaceOf(string window) => HotbarSlots.HotbarOf(window) is var number and > 0 ? number : BagWindows.NumberOf(window);

    private HashSet<nint>? HiddenOn(int hotbar) => hidden.TryGetValue(hotbar, out var pieces) && pieces.Count > 0 ? pieces : null;

    // ---------- Our pieces ----------

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("HotbarReskin.OnUpdate");
        frameNumber++;
        if (BagSpeedTest.Paused)
        {
            foreach (var key in new List<(int Hotbar, uint Slot)>(replaced.Keys))
                if (!BagWindows.IsGrid(key.Hotbar))
                    replaced.Remove(key);
        }
        else
        {
            replaced.Clear();
        }
        var pit = plugin.PitAction.InUse; // our own button needs its picture, also without a look for hotbars
        var on = Plugin.KamiReady && (plugin.Configuration.HotbarLooksEnabled || plugin.Configuration.ReskinBags.Enabled || pit);
        if (!on && entries.Count == 0)
            return;

        var seen = seenSlots;
        seen.Clear();
        if (on)
        {
            try
            {
                // A changing color or an animated cross hotbar leaves old ones behind.
                if (slotPictures.Count > MostSlotPictures)
                    ForgetSlotPictures();

                var newLeft = NewSlotsPerFrame;
                foreach (var hotbar in Places)
                {
                    var settings = SkinOf(hotbar);
                    var bags = BagWindows.IsGrid(hotbar);
                    if (settings == null && (bags || !(pit || plugin.Configuration.ReskinIcons.Gearset.Enabled)))
                        continue;
                    var addon = Window(hotbar);
                    if (addon == null)
                        continue;
                    if (!addon->IsVisible || (bags && BagSpeedTest.Paused))
                    {
                        // Closed bags stay in memory: so do our pieces, and opening them again shows ours at once.
                        if (bags)
                            foreach (var (key, entry) in entries)
                                if (key.Hotbar == hotbar && !entry.AnyGone)
                                    seen.Add(key);
                        continue;
                    }
                    var started = BagSpeedTest.Start();
                    var cut = CutOf(hotbar);
                    var pieces = toHide.TryGetValue(hotbar, out var last) ? last.Pieces : [];
                    pieces.Clear();
                    if (bags)
                    {
                        foreach (var (id, part) in BagWindows.Slots(addon))
                        {
                            var outer = (AtkComponentBase*)part;
                            var inner = BagWindows.Inside(outer);
                            if (inner == null)
                                continue;
                            FindPieces(inner, IdsOf(hotbar, id), out var frame, out var ants, out var hover, out var icon);
                            One(id, new Pieces(outer, inner, SlotPictureOf(outer), frame, ants, hover, icon));
                        }
                    }
                    else
                    {
                        var set = SlotSet.Of(hotbar, addon);
                        for (var i = 0; i < set.Count; i++)
                            if (set.Inside(i) != null)
                                One(set.Id(i), new Pieces(set.Part(i), set.Inside(i), set.Picture(i) != null ? set.Picture(i) : SlotPictureOf(set.Part(i)),
                                    set.Image(i, FrameId), set.Image(i, AntsId), set.Image(i, HoverId), set.Image(i, IconId)));
                    }

                    void One(uint id, in Pieces found)
                    {
                        var key = (hotbar, id);
                        if (settings == null && JobOn(found.Inner) == null)
                            return;
                        if (!entries.ContainsKey(key) && newLeft-- <= 0)
                            return;
                        if (UpdateSlot(key, found, settings, cut, pieces))
                            seen.Add(key);
                    }
                    toHide[hotbar] = (frameNumber, pieces);
                    if (!hidden.TryGetValue(hotbar, out var hiddenHere))
                        hidden[hotbar] = hiddenHere = [];
                    hiddenHere.UnionWith(pieces);
                    BagSpeedTest.Stop(bags ? "bag slots, update" : "hotbar slots, update", started);
                }
            }
            catch (Exception ex)
            {
                LogOnce(ex, "HotbarReskin: update failed.");
            }
        }

        // Every slot seen has an entry: as many of both = nothing to remove.
        if (entries.Count == seen.Count)
            return;
        foreach (var key in new List<(int, uint)>(entries.Keys))
        {
            if (!seen.Contains(key))
                Remove(key);
        }
    }

    // The game's parts and pieces of one slot, found in this frame.
    private readonly struct Pieces(AtkComponentBase* outer, AtkComponentBase* inner, AtkImageNode* picture, AtkImageNode* frame, AtkImageNode* ants, AtkImageNode* hover, AtkImageNode* icon)
    {
        public readonly AtkComponentBase* Outer = outer, Inner = inner;
        public readonly AtkImageNode* Picture = picture, Frame = frame, Ants = ants, Hover = hover, Icon = icon;
    }

    // False = something went wrong: the caller removes our pieces, and the game's stay.
    private bool UpdateSlot((int Hotbar, uint Slot) key, in Pieces found, HotbarSkin? settings, (Vector2 Corner, Vector2 Size) cut, List<nint> pieces)
    {
        try
        {
            AtkComponentBase* outer = found.Outer, inner = found.Inner;
            AtkImageNode* picture = found.Picture, frame = found.Frame, ants = found.Ants, hover = found.Hover, icon = found.Icon;
            if (entries.TryGetValue(key, out var entry) && (entry.AnyGone || entry.Outer != (nint)outer || entry.Inner != (nint)inner))
            {
                Remove(key);
                entry = null;
            }
            if (entry == null)
                entries[key] = entry = new Entry { Outer = (nint)outer, Inner = (nint)inner };


            var look = settings == null ? default : new SlotLook(settings.BorderColor, settings.BackColor, Math.Clamp(settings.BorderWidth, 1, 6));
            var jobHere = JobOn(inner);
            var component = (AtkComponentIcon*)inner;
            var now = new Seen(look, (settings is { Slots: true }, settings is { Brackets: true }, settings is { Glow: true }), settings?.BracketsColor ?? default, cut,
                picture == null ? default : new Vector4(picture->AtkResNode.ScreenX, picture->AtkResNode.ScreenY, picture->AtkResNode.Transform.M11, picture->AtkResNode.Transform.M22),
                (picture != null && picture->AtkResNode.IsVisible(), inner->OwnerNode != null && inner->OwnerNode->AtkResNode.IsVisible()),
                (component->IconId, component->IconSubFolder), icon == null ? 0 : PictureOfPlugin(icon),
                TintOf((AtkResNode*)icon), TintOf((AtkResNode*)ants), TintOf((AtkResNode*)hover),
                (frame == null ? -1 : frame->PartId, frame != null && frame->AtkResNode.IsVisible(), ants == null ? -1 : ants->PartId), jobHere?.Look.PictureOf(jobHere.Value.Job, 1, 1, border: false));
            // Still missing something after a while (an icon that does not exist, say): only look again now and then.
            var same = entry.Last == now;
            entry.Waited = same && !entry.Settled ? entry.Waited + 1 : 0;
            if (same && (entry.Settled || (entry.Waited > WaitFrames && (entry.Waited + key.Slot) % 30 != 0)))
            {
                // Nothing has changed: ours is still right.
                replaced[key] = entry.Ours;
                AddPieces(pieces, entry.Ours, picture, frame, ants, hover, icon);
                return true;
            }
            entry.Settled = false;
            if (BagSpeedTest.Measuring)
                BagSpeedTest.Count((BagWindows.IsGrid(key.Hotbar) ? "bag slots redone, " : "hotbar slots redone, ") + (same ? jobHere != null ? "job icon not ready" : "still waiting" : "changed"));

            var ours = Ours.None;
            if (icon != null && jobHere is { } job && UpdateJob(entry, icon, job.Job, job.Look))
            {
                ours |= Ours.Icon;
                Hide(entry.Icon);
            }
            else
            {
                Hide(entry.Job);
                if (cut.Size != new Vector2(IconSide) && icon != null && UpdateIcon(entry, icon, inner, cut))
                    ours |= Ours.Icon;
                else
                    Hide(entry.Icon);
            }

            if (settings is { Slots: true } && picture != null && UpdateBack(entry, picture, inner, look))
            {
                ours |= Ours.Slot;
                UpdateMark(entry, frame, ants, BagWindows.IsGrid(key.Hotbar));
            }
            else
            {
                Hide(entry.Slot);
                Hide(entry.Mark);
            }

            if (settings is { Brackets: true } && hover != null)
            {
                UpdateBrackets(entry, hover, settings.BracketsColor);
                ours |= Ours.Brackets;
            }
            else
            {
                Hide(entry.Brackets);
            }

            if (settings is { Glow: true } && ants != null)
            {
                if (UpdateAnts(entry, ants))
                    ours |= Ours.Glow;
            }
            else
            {
                Hide(entry.Ants);
            }

            replaced[key] = ours;
            AddPieces(pieces, ours, picture, frame, ants, hover, icon);
            entry.Last = now;
            entry.Ours = ours;
            // An empty button has no icon: 0 or the highest number there is.
            var iconWaits = now.Icon.Visible && component->IconId is not (0 or uint.MaxValue) && (jobHere != null ? !entry.JobRight : cut.Size != new Vector2(IconSide) && (ours & Ours.Icon) == 0);
            var slotWaits = settings is { Slots: true } && (ours & Ours.Slot) == 0;
            entry.Settled = !iconWaits && !slotWaits;
            return true;
        }
        catch (Exception ex)
        {
            LogOnce(ex, $"HotbarReskin: failed on hotbar {key.Hotbar} slot node {key.Slot}.");
            return false;
        }
    }

    private static void AddPieces(List<nint> pieces, Ours ours, AtkImageNode* picture, AtkImageNode* frame, AtkImageNode* ants, AtkImageNode* hover, AtkImageNode* icon)
    {
        if ((ours & Ours.Slot) != 0)
        {
            Add(pieces, picture);
            Add(pieces, frame);
        }
        if ((ours & Ours.Brackets) != 0)
            Add(pieces, hover);
        if ((ours & Ours.Glow) != 0)
            Add(pieces, ants);
        if ((ours & Ours.Icon) != 0)
            Add(pieces, icon);
    }

    private static void Add(List<nint> pieces, AtkImageNode* piece)
    {
        if (piece != null)
            pieces.Add((nint)piece);
    }

    // Goes through the button once for all four.
    private static void FindPieces(AtkComponentBase* inner, (uint Frame, uint Ants, uint Hover, uint Icon) ids, out AtkImageNode* frame, out AtkImageNode* ants, out AtkImageNode* hover, out AtkImageNode* icon)
    {
        frame = ants = hover = icon = null;
        for (var i = 0; i < inner->UldManager.NodeListCount; i++)
        {
            var node = inner->UldManager.NodeList[i];
            if (node == null || node->Type != NodeType.Image)
                continue;
            if (node->NodeId == ids.Frame) frame = (AtkImageNode*)node;
            else if (node->NodeId == ids.Ants) ants = (AtkImageNode*)node;
            else if (node->NodeId == ids.Hover) hover = (AtkImageNode*)node;
            else if (node->NodeId == ids.Icon) icon = (AtkImageNode*)node;
        }
    }

    // False: the place on screen is not known yet.
    private bool UpdateBack(Entry entry, AtkImageNode* picture, AtkComponentBase* inner, SlotLook look)
    {
        // The game has worked out where its own picture is on screen, and how large.
        var scale = new Vector2(picture->AtkResNode.Transform.M11, picture->AtkResNode.Transform.M22);
        if (!(scale.X > 0.1f && scale.X < 20f && scale.Y > 0.1f && scale.Y < 20f))
            return false;
        var x = picture->AtkResNode.ScreenX;
        var y = picture->AtkResNode.ScreenY;

        // In a list the picture lies 2 lower than the icon's part, elsewhere both begin at the same place.
        var shift = BagWindows.IsLine((AtkComponentBase*)entry.Outer) ? 2f : 0f;
        var (left, top, pixels) = PixelsAround(x, y - shift * scale.Y, scale, look.Width);
        if (entry.Slot == null)
        {
            entry.Slot = NewPiece();
            // In front of the game's slot picture, so still behind the icon.
            entry.Slot.AttachNode(&picture->AtkResNode, NodePosition.AfterTarget);
        }
        if (entry.SlotPixels != pixels || entry.Look != look)
        {
            entry.Slot.LoadTexture(SlotPicture(pixels, look).CreateWrapSharingLowLevelResource());
            entry.Slot.TextureSize = new Vector2(pixels.W, pixels.H);
            entry.SlotPixels = pixels;
            entry.Look = look;
        }
        Fit(entry.Slot, new Vector2(picture->AtkResNode.X, picture->AtkResNode.Y) + new Vector2(left - x, top - y) / scale, new Vector2(pixels.W, pixels.H) / scale, pixels.W, pixels.H);
        entry.Slot.IsVisible = picture->AtkResNode.IsVisible() || (inner->OwnerNode != null && inner->OwnerNode->AtkResNode.IsVisible());
        return true;
    }

    // Whole screen pixels around the icon, with the border outside of those. x and y: the slot picture's corner on screen.
    public static (float Left, float Top, (int W, int H) Size) PixelsAround(float x, float y, Vector2 scale, int border)
    {
        var left = MathF.Floor(x + IconX * scale.X + 0.02f);
        var top = MathF.Floor(y + IconY * scale.Y + 0.02f);
        var right = MathF.Ceiling(x + (IconX + IconSide) * scale.X - 0.02f);
        var bottom = MathF.Ceiling(y + (IconY + IconSide) * scale.Y - 0.02f);
        return (left - border, top - border, ((int)(right - left) + 2 * border, (int)(bottom - top) + 2 * border));
    }

    // Our copy of the icon, in front of the game's and behind everything else. False: no such picture, the game's stays.
    private static bool UpdateIcon(Entry entry, AtkImageNode* icon, AtkComponentBase* inner, (Vector2 Corner, Vector2 Size) cut)
        => PutIcon(ref entry.Icon, ref entry.IconShown, ref entry.IconCut, ref entry.IconShared, icon, inner, cut);

    // The same for icons elsewhere (ButtonSkin). piece and the three after it: what the caller keeps per icon.
    public static bool PutIcon(ref OwnPiece? piece, ref (uint, IconSubFolder) known, ref (Vector2, Vector2) knownCut, ref nint knownShared,
        AtkImageNode* icon, AtkComponentBase* inner, (Vector2 Corner, Vector2 Size) cut)
    {
        var component = (AtkComponentIcon*)inner;
        (uint IconId, IconSubFolder IconSubFolder) shown = (component->IconId, component->IconSubFolder);
        if (shown.IconId == 0 || !icon->AtkResNode.IsVisible())
            return false;
        // Some plugins (Wrath Combo) put their own picture into the game's icon: its number then says nothing.
        var shared = PictureOfPlugin(icon);
        if (piece != null && knownShared != shared)
        {
            piece.Dispose();
            piece = null;
        }
        if (piece == null)
        {
            known = default;
            knownCut = default;
            knownShared = shared;
            piece = new OwnPiece { IsVisible = false, WrapMode = WrapMode.Stretch, Size = new Vector2(IconSide), Position = new Vector2(IconX, IconY) };
            piece.AttachNode(&icon->AtkResNode, NodePosition.AfterTarget);
        }
        if (shared != 0)
        {
            if (!Share(piece, (Texture*)shared))
                return false;
            // The game stretches the whole picture over the button, whatever its size (Wrath Combo: 197 to 500 pixels).
            var unit = new Vector2(((Texture*)shared)->ActualWidth, ((Texture*)shared)->ActualHeight) / IconSide;
            cut = (cut.Corner * unit, cut.Size * unit);
        }
        else if (known != shown)
        {
            // High quality items: their own folder, or 1 million added to the number.
            var lookup = new GameIconLookup(shown.IconId % 1_000_000, shown.IconSubFolder == IconSubFolder.HighQuality || shown.IconId >= 1_000_000, false);
            if (!Plugin.TextureProvider.TryGetIconPath(lookup, out var path))
                return false;
            piece.TexturePath = path;
            known = shown;
            knownCut = default;
        }
        if (knownCut != cut)
        {
            piece.TextureCoordinates = cut.Corner;
            piece.TextureSize = cut.Size;
            knownCut = cut;
        }
        // Still loading: the game's own icon stays until ours is there.
        var parts = ((AtkImageNode*)piece.Node)->PartsList;
        if (parts == null || parts->Parts == null || parts->Parts[0].UldAsset == null || !parts->Parts[0].UldAsset->AtkTexture.IsTextureReady())
            return false;
        CopyColors(&icon->AtkResNode, piece);
        piece.IsVisible = true;
        return true;
    }

    // The picture another plugin has put into a game icon, 0: none. The game's own are files, never a bare texture.
    // Only the pointer is read here, the texture itself is not touched.
    public static nint PictureOfPlugin(AtkImageNode* icon)
    {
        var list = icon->PartsList;
        if (list == null || list->Parts == null || icon->PartId >= list->PartCount || list->Parts[icon->PartId].UldAsset == null)
            return 0;
        ref var texture = ref list->Parts[icon->PartId].UldAsset->AtkTexture;
        return texture.TextureType == TextureType.KernelTexture ? (nint)texture.KernelTexture : 0;
    }

    // Our piece shows it too. Counted as one more user of it, so it stays until our piece lets go (which the game's own
    // ReleaseTexture does, also when the piece is disposed).
    private static bool Share(OwnPiece piece, Texture* picture)
    {
        var parts = ((AtkImageNode*)piece.Node)->PartsList;
        if (parts == null || parts->Parts == null || parts->Parts[0].UldAsset == null)
            return false;
        ref var texture = ref parts->Parts[0].UldAsset->AtkTexture;
        if (texture.TextureType == TextureType.KernelTexture && texture.KernelTexture == picture)
            return true;
        if (texture.TextureType != 0)
            return false; // a new piece has none
        picture->IncRef();
        texture.KernelTexture = picture;
        texture.TextureType = TextureType.KernelTexture;
        return true;
    }

    // Reskin > Icons: the job a button's icon stands for (gearsets). Null: none, or not replaced.
    private (uint Job, JobIconLook Look)? JobOn(AtkComponentBase* inner)
        => inner == null ? null : plugin.JobIcons.Replacing(plugin.Configuration, ((AtkComponentIcon*)inner)->IconId);

    // Our own job icon, drawn for the exact size (no zoom, so the sign keeps its place). False: the game's stays.
    private bool UpdateJob(Entry entry, AtkImageNode* icon, uint job, JobIconLook look)
    {
        entry.JobRight = false;
        if (!icon->AtkResNode.IsVisible() || JobIcons.PixelsOf(&icon->AtkResNode, new Vector2(IconSide)) is not { } place)
            return false;
        if (entry.Job == null)
        {
            entry.Job = NewPiece();
            entry.Job.IsVisible = false;
            entry.Job.AttachNode(&icon->AtkResNode, NodePosition.AfterTarget);
        }
        var wanted = look.PictureOf(job, place.Width, place.Height, border: false);
        if (!plugin.JobIcons.Put(entry.Job, ref entry.JobShown, wanted))
            return false;
        entry.JobRight = entry.JobShown == wanted;
        Fit(entry.Job, new Vector2(icon->AtkResNode.X, icon->AtkResNode.Y) + place.Corner, place.Size, place.Width, place.Height);
        CopyColors(&icon->AtkResNode, entry.Job);
        entry.Job.IsVisible = true;
        return true;
    }

    public static void CopyColors(AtkResNode* from, OwnPiece piece)
    {
        var to = (AtkResNode*)piece.Node;
        to->MultiplyRed = from->MultiplyRed;
        to->MultiplyGreen = from->MultiplyGreen;
        to->MultiplyBlue = from->MultiplyBlue;
        to->AddRed = from->AddRed;
        to->AddGreen = from->AddGreen;
        to->AddBlue = from->AddBlue;
        piece.Alpha = from->Color.A / 255f;
    }

    // Shown exactly as much as the game shows its own hover picture.
    private void UpdateBrackets(Entry entry, AtkImageNode* hover, Vector4 color)
    {
        var alpha = hover->AtkResNode.IsVisible() ? hover->AtkResNode.Color.A / 255f : 0f;
        if (alpha <= 0f)
        {
            Hide(entry.Brackets);
            return;
        }
        if (entry.Brackets == null)
        {
            entry.Brackets = new OwnPiece { IsVisible = false, WrapMode = WrapMode.Stretch };
            entry.Brackets.LoadTexture(Skin().CreateWrapSharingLowLevelResource());
            entry.Brackets.TextureSize = new Vector2(BracketsSide);
            entry.Brackets.TextureCoordinates = new Vector2(BracketsLeft, 0);
            entry.Brackets.Size = new Vector2(BracketsSide / 2f);
            entry.Brackets.Position = new Vector2(-12f);
            // The game's own place for it: in front of the ants.
            entry.Brackets.AttachNode(&hover->AtkResNode, NodePosition.AfterTarget);
        }
        entry.Brackets.MultiplyColor = new Vector3(color.X, color.Y, color.Z);
        entry.Brackets.Alpha = alpha * Math.Clamp(color.W, 0f, 1f);
        entry.Brackets.IsVisible = true;
    }

    // The same picture number and colors as the game's ants, which may be tinted by a glow rule (NativeTint).
    // False: a picture we do not have, so the game's stays.
    private bool UpdateAnts(Entry entry, AtkImageNode* ants)
    {
        if (!ants->AtkResNode.IsVisible())
        {
            Hide(entry.Ants);
            return true;
        }
        var picture = ants->PartId - 6;
        if (picture is < 0 or > 7)
        {
            Hide(entry.Ants);
            return false;
        }
        if (entry.Ants == null)
        {
            entry.Ants = new OwnPiece { IsVisible = false, WrapMode = WrapMode.Stretch };
            entry.Ants.LoadTexture(Skin().CreateWrapSharingLowLevelResource());
            entry.Ants.TextureSize = new Vector2(AntsSide);
            entry.Ants.Size = new Vector2(AntsSide / 2f);
            entry.Ants.Position = Vector2.Zero;
            entry.Ants.AttachNode(&ants->AtkResNode, NodePosition.AfterTarget);
        }
        if (entry.AntsPicture != picture)
        {
            var (u, v) = AntsPlace(picture);
            entry.Ants.TextureCoordinates = new Vector2(u, v);
            entry.AntsPicture = picture;
        }
        CopyColors(&ants->AtkResNode, entry.Ants);
        entry.Ants.IsVisible = true;
        return true;
    }

    // The game's order: three, three, two.
    public static (int U, int V) AntsPlace(int picture) => (picture % 3 * AntsSide, picture / 3 * AntsSide);

    private void UpdateMark(Entry entry, AtkImageNode* frame, AtkImageNode* ants, bool bags)
    {
        // The crosses only while the game shows its frame; the round sign also while a cooldown hides it.
        var shows = frame != null && frame->AtkResNode.IsVisible();
        var mark = frame == null ? -1 : (int)frame->PartId switch
        {
            2 when shows => 0,
            3 when shows => 1,
            18 or 19 or 20 when !bags => 2,
            _ => -1,
        };
        if (mark < 0)
        {
            Hide(entry.Mark);
            return;
        }
        if (entry.Mark == null)
        {
            entry.Mark = new OwnPiece { IsVisible = false, WrapMode = WrapMode.Stretch };
            entry.Mark.LoadTexture(Marks().CreateWrapSharingLowLevelResource());
            entry.Mark.TextureSize = new Vector2(MarkSide);
            entry.Mark.Size = new Vector2(MarkSide / 2f);
            entry.Mark.Position = new Vector2(0f, 48f - MarkSide / 2f);
            entry.Mark.AttachNode(ants != null ? &ants->AtkResNode : &frame->AtkResNode, NodePosition.AfterTarget);
        }
        if (entry.MarkShown != mark)
        {
            entry.Mark.TextureCoordinates = new Vector2(mark * MarkSide, 0);
            entry.MarkShown = mark;
        }
        entry.Mark.IsVisible = true;
    }

    private static void Hide(OwnPiece? piece)
    {
        if (piece is { Gone: false })
            piece.IsVisible = false;
    }

    private void Remove((int Hotbar, uint Slot) key)
    {
        if (!entries.Remove(key, out var entry))
            return;
        try
        {
            foreach (var piece in new[] { entry.Mark, entry.Ants, entry.Brackets, entry.Job, entry.Icon, entry.Slot })
                if (piece is { Gone: false })
                    piece.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "HotbarReskin: removing pieces failed.");
        }
    }

    // ---------- Pictures ----------

    private IDalamudTextureWrap SlotPicture((int W, int H) pixels, SlotLook look)
    {
        var key = (pixels.W, pixels.H, look);
        if (!slotPictures.TryGetValue(key, out var picture))
            slotPictures[key] = picture = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(pixels.W, pixels.H), DrawSlot(pixels.W, pixels.H, look.Width, look.Border, look.Back), "N'yar'pit slot");
        return picture;
    }

    // Each piece holds its own share of a picture, so this never takes one away from a piece that still shows it.
    private void ForgetSlotPictures()
    {
        foreach (var picture in slotPictures.Values)
            picture.Dispose();
        slotPictures.Clear();
    }

    // 4 bytes per pixel (red, green, blue, alpha): a filled square with a border.
    public static byte[] DrawSlot(int w, int h, int width, Vector4 border, Vector4 back)
    {
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var edge = x < width || y < width || x >= w - width || y >= h - width;
                var color = Vector4.Clamp(edge ? border : back, Vector4.Zero, Vector4.One) * 255f;
                var at = (y * w + x) * 4;
                pixels[at] = (byte)MathF.Round(color.X);
                pixels[at + 1] = (byte)MathF.Round(color.Y);
                pixels[at + 2] = (byte)MathF.Round(color.Z);
                pixels[at + 3] = (byte)MathF.Round(color.W);
            }
        }
        return pixels;
    }

    private IDalamudTextureWrap Skin()
    {
        if (skin != null)
            return skin;
        return skin = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(HotbarPicture.Width, HotbarPicture.Height), HotbarPicture.Draw(), "N'yar'pit hotbar skin");
    }

    private IDalamudTextureWrap Marks()
    {
        if (marks != null)
            return marks;
        var file = Plugin.DataManager.GetFile<TexFile>("ui/uld/IconA_Frame_hr1.tex") ?? throw new InvalidOperationException("The game's frame picture was not found.");
        return marks = Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Bgra32(MarkSide * 3, MarkSide), CutMarks(file.ImageData, file.Header.Width), "N'yar'pit slot marks");
    }

    // The bottom left of three frame pictures (blue cross, red cross, the round sign), without the frame itself:
    // only what differs from the plain frame (the first picture). sheet: 4 bytes per pixel.
    public static byte[] CutMarks(byte[] sheet, int sheetWidth)
    {
        var result = new byte[MarkSide * 3 * MarkSide * 4];
        (int X, int Y)[] places = [(0, 96), (96, 96), (624, 0)];
        for (var i = 0; i < places.Length; i++)
        {
            for (var y = 0; y < MarkSide; y++)
            {
                for (var x = 0; x < MarkSide; x++)
                {
                    var plain = ((96 - MarkSide + y) * sheetWidth + x) * 4;
                    var from = ((places[i].Y + 96 - MarkSide + y) * sheetWidth + places[i].X + x) * 4;
                    var difference = 0;
                    for (var c = 0; c < 4; c++)
                        difference = Math.Max(difference, Math.Abs(sheet[from + c] - sheet[plain + c]));
                    if (difference > 24)
                        Array.Copy(sheet, from, result, (y * MarkSide * 3 + i * MarkSide + x) * 4, 4);
                }
            }
        }
        return result;
    }

    // ---------- The game's pieces ----------

    // After the game's update (which works out Alpha_2 again) and right before drawing.
    private void OnHotbar(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("HotbarReskin.OnHotbar");
        var hotbar = PlaceOf(args.AddonName);
        if (HiddenOn(hotbar) is not { } hiddenHere)
            return;
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (!FadingWindows.MayBeDrawn(addon))
                return; // not drawn: put back or hidden again when it shows
            var started = BagSpeedTest.Start();
            // Found earlier in this same frame, and nothing to put back: no need to look them up again.
            if (toHide.TryGetValue(hotbar, out var found) && found.Frame == frameNumber && hiddenHere.Count == found.Pieces.Count)
            {
                foreach (var piece in found.Pieces)
                    ((AtkResNode*)piece)->Alpha_2 = 0;
            }
            else
            {
                HideGamePieces(hotbar, addon);
            }
            BagSpeedTest.Stop(BagWindows.IsGrid(hotbar) ? "bag slots, hide the game's" : "hotbar slots, hide the game's", started);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "HotbarReskin: hiding the game's pieces failed.");
        }
    }

    // Hides or puts back, whichever each slot needs now. Looks up every piece; none is ever kept for a next frame.
    private void HideGamePieces(int hotbar, AtkUnitBase* addon)
    {
        if (!hidden.TryGetValue(hotbar, out var hiddenHere))
            hidden[hotbar] = hiddenHere = [];
        var seen = new HashSet<nint>();
        foreach (var (id, part) in SlotsOf(hotbar, addon))
        {
            var ids = IdsOf(hotbar, id);
            var outer = (AtkComponentBase*)part;
            var inner = BagWindows.Inside(outer);
            var ours = replaced.GetValueOrDefault((hotbar, id));
            HideOrRestore(SlotPictureOf(outer), hiddenHere, (ours & Ours.Slot) != 0, seen);
            if (inner == null)
                continue;
            HideOrRestore(ImageOf(inner, ids.Frame), hiddenHere, (ours & Ours.Slot) != 0, seen);
            HideOrRestore(ImageOf(inner, ids.Hover), hiddenHere, (ours & Ours.Brackets) != 0, seen);
            HideOrRestore(ImageOf(inner, ids.Ants), hiddenHere, (ours & Ours.Glow) != 0, seen);
            HideOrRestore(ImageOf(inner, ids.Icon), hiddenHere, (ours & Ours.Icon) != 0, seen);
        }

        // Pieces that no longer exist (hotbar rebuilt): forget them, never write to their old address.
        hiddenHere.IntersectWith(seen);
    }

    private static void HideOrRestore(AtkImageNode* image, HashSet<nint> hidden, bool hide, HashSet<nint> seen)
    {
        if (image == null)
            return;
        var node = &image->AtkResNode;
        seen.Add((nint)node);
        if (hide)
        {
            hidden.Add((nint)node);
            node->Alpha_2 = 0;
        }
        else if (hidden.Remove((nint)node) && node->Alpha_2 == 0)
        {
            var around = node->ParentNode == null ? 255 : node->ParentNode->Alpha_2;
            node->Alpha_2 = (byte)(node->Color.A * around / 255);
        }
    }

    private static AtkImageNode* ImageOf(AtkComponentBase* component, uint id)
    {
        var node = NodeLab.FindNode(&component->UldManager, id);
        return node == null || node->Type != NodeType.Image ? null : (AtkImageNode*)node;
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
