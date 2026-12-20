using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;
using KamiToolKit.Core.Enums;
using static NYarPit.OwnPieces;

namespace NYarPit;

// Reskin > Windows > Buttons: what is inside the windows. Borders in screen pixels.
[Serializable]
public class WindowButtonLook
{
    public bool Tabs { get; set; } = true;
    public bool Buttons { get; set; } = true;
    public bool Checks { get; set; } = true;
    public bool Menus { get; set; } = true;
    public bool Labels { get; set; } = true; // texts of the window, its tabs, buttons and menus
    public bool Lines { get; set; } = true;  // texts in lists

    public int Border { get; set; } = 1;
    public Vector4 Color { get; set; } = new(0.15f, 0.15f, 0.15f, 1f);
    public Vector4 BorderColor { get; set; } = new(0f, 0f, 0f, 1f);
    public Vector4 LineColor { get; set; } = new(0.3f, 0.3f, 0.3f, 1f); // the line of a list under the mouse, or picked
    public Vector4 SignColor { get; set; } = new(0.88f, 0.88f, 0.88f, 1f);
    public Vector4 CheckColor { get; set; } = new(1f, 0.7f, 0.2f, 1f);
    public NameplateCorners SelectedCorners { get; set; } = new() { Size = 8 };
    public NameplateCorners HoverCorners { get; set; } = new() { Size = 8 };

    public NameplateFont Font { get; set; } = NameplateFont.Overpass;
    public bool Bold { get; set; } = false;
    public int SizePercent { get; set; } = 100;
}

// Tabs, buttons, check boxes, drop down menus, amounts and texts inside some of the game's windows (Names). It goes
// by the kind of part, not by window: another window with the same kinds is one more name there.
//
// Every piece of ours sits right beside the one it replaces, in the same part of the window: it moves, scrolls, is cut off and
// hides with it. What it writes to game pieces: ONLY Alpha_2 (what is really drawn) of those ours replace, like BagSkin.
public sealed unsafe class ButtonSkin : IDisposable
{
    // The pages of a window are windows of their own: they follow the choice made for the one they are in.
    private static readonly Dictionary<string, string> PageOf = new()
    {
        ["FreeCompanyStatus"] = "FreeCompany", ["FreeCompanyActivity"] = "FreeCompany", ["FreeCompanyAction"] = "FreeCompany",
        ["FreeCompanyRank"] = "FreeCompany", ["FreeCompanyRights"] = "FreeCompany", ["FreeCompanyMember"] = "FreeCompany", ["FreeCompanyTopics"] = "FreeCompany",
        ["PartyMemberList"] = "Social", ["FriendList"] = "Social", ["SocialList"] = "Social",
        ["BuddyAction"] = "Buddy", ["BuddySkill"] = "Buddy", ["BuddyAppearance"] = "Buddy",
        ["CharacterRepute"] = "Character", ["CharacterStatus"] = "Character", ["CharacterProfile"] = "Character", ["CharacterClass"] = "Character",
        // Only the first one was seen; the other names are from the game's program file.
        ["ConfigCharaOpeGeneral"] = "ConfigCharacter", ["ConfigCharaOpeChara"] = "ConfigCharacter", ["ConfigCharaOpeCircle"] = "ConfigCharacter",
        ["ConfigCharaOpeMouse"] = "ConfigCharacter", ["ConfigCharaOpeTarget"] = "ConfigCharacter", ["ConfigCharaItem"] = "ConfigCharacter",
        ["ConfigCharaHotbarCommon"] = "ConfigCharacter", ["ConfigCharaHotbarDisplay"] = "ConfigCharacter", ["ConfigCharaHotbarXHB"] = "ConfigCharacter",
        ["ConfigCharaHotbarXHBCustom"] = "ConfigCharacter", ["ConfigCharaChatLogGen"] = "ConfigCharacter", ["ConfigCharaChatLogDetail"] = "ConfigCharacter",
        ["ConfigCharaChatLogRing"] = "ConfigCharacter", ["ConfigCharaNamePlateGen"] = "ConfigCharacter", ["ConfigCharaNamePlateMyself"] = "ConfigCharacter",
        ["ConfigCharaNamePlateNpc"] = "ConfigCharacter", ["ConfigCharaNamePlateOthers"] = "ConfigCharacter", ["ConfigCharaNamePlatePvP"] = "ConfigCharacter",
        ["ConfigCharacterHudGeneral"] = "ConfigCharacter", ["ConfigCharacterHudHud"] = "ConfigCharacter", ["ConfigCharacterHudPartyList"] = "ConfigCharacter",
        // Seen: GSInfoGeneral and PvpProfileQuickChat, the others are from the program file too.
        ["GSInfoGeneral"] = "GoldSaucerInfo", ["GSInfoChocoboParam"] = "GoldSaucerInfo", ["GSInfoChocoboPedigree"] = "GoldSaucerInfo", ["GSInfoChocoboAppearance"] = "GoldSaucerInfo",
        ["GSInfoCardList"] = "GoldSaucerInfo", ["GSInfoCardDeck"] = "GoldSaucerInfo", ["GSInfoMinionBattle"] = "GoldSaucerInfo", ["GSInfoEmj"] = "GoldSaucerInfo",
        ["PvpProfileColosseum"] = "PvpProfile", ["PvpProfileFrontline"] = "PvpProfile", ["PvpProfileManeuvers"] = "PvpProfile",
        ["PvpProfileAction"] = "PvpProfile", ["PvpProfileAdditional"] = "PvpProfile", ["PvpProfileQuickChat"] = "PvpProfile",
    };

    // The Duty Finder's tabs: the game's icon numbers of its eight pictures, in the order of its layout file (read there,
    // 2026-12-17).
    private static readonly uint[] DutyIcons = [61801, 61802, 61803, 61804, 61806, 61807, 61820, 61832];
    // The nine of the Raid Finder (read in its layout file, 2026-12-18).
    private static readonly uint[] RaidIcons = [61801, 61802, 61803, 61804, 61806, 61807, 61820, 61832, 61850];
    // The same for the Party Finder's sixteen.
    private static readonly uint[] PartyIcons = [61807, 61801, 61802, 61803, 61804, 61806, 61820, 61809, 61808, 61819, 61815, 61824, 61832, 61833, 61837, 61846];

    public static readonly string[] Names =
    [
        "ShopExchangeCurrency", "ShopExchangeItem", "ShopExchangeCoin", "InclusionShop", "Shop", "SkyIslandExchange2",
        "Repair", "MateriaAttach", "SalvageItemSelector", "CharacterTitle", "FreeCompany", .. PageOf.Keys,
        "Journal", "ContentsFinder", "ContentsFinderSetting", "GatheringNote", "RecipeNote", "CollectablesShop",
        "Character", "JournalDetail", "LookingForGroup", "MonsterNote", "ItemSearch", "ItemSearchResult", "RetainerList", "RetainerSellList",
        "RetainerSell", "MiragePrism", "HousingSignBoard", "FreeCompanyProfile", "ConfigCharacter",
        "_HudLayoutWindow",
        "ItemDetailCompare", "ItemFinder", "InputNumeric", "SelectYesno",
        "SelectOk", WindowSkin.Connecting, // messages while logging in: the queue, and connecting to a data center
        "FreeCompanyChest", "Bank", "FreeCompanyExchange", "FreeCompanyCreditShop", "GrandCompanyExchange", "GrandCompanySupplyList", "SelectString", "SelectIconString",
        "LookingForGroupDetail",
        // The social window, with its pages in PageOf, and what opens from there.
        "Social", "ContactList", "BlackList", "MuteList", "NgWordFilterList", "CrossWorldLinkshell", "CircleFinder",
        "LinkShell", "PcSearchDetail", "CircleList", "InputString", "WebGuidance",
        // Everyday windows. ContentsFinderMenu: the menu inside a duty. ContentsInfo: the timers. Buddy: the chocobo.
        "ContentsFinderMenu", "Teleport", "Emote", "Marker", "FieldMarker", "CountDownSettingDialog", "Materialize", "PurifyItemSelector",
        "ContentsInfo", "Currency", "RaidFinder", "Buddy",
        // Collections. FishingNote: the fishing log. BannerList: portraits. BuddyEquipList: the gear to choose for the chocobo.
        "MountNoteBook", "MinionNoteBook", "OrnamentNoteBook", "FishGuide2", "FishingNote", "BannerList",
        "MiragePrismMiragePlate", "MiragePrismMiragePlateConfirm", "BuddyEquipList",
        // Settings and help. HowToList: active help.
        "SystemMenu", "ConfigSystem", "ConfigKeybind", "ConfigShareMain", "SupportDesk", "HowToList", "LicenseViewer", "PlayGuide",
        // Actions and challenges. ContentsNote: the challenge log. FateProgress: shared FATEs. McGuffin: the collection.
        "ActionMenu", "ContentsNote", "FateProgress", "AetherCurrent", "RecommendList", "MountSpeed", "McGuffin",
        // Housing, dyeing, the Gold Saucer, PvP. CharaCardEditMenu: the menu of the adventurer plate, not the plate.
        "HousingMenu", "HousingGoods", "HousingGoodsStain", Fixtures, "HousingEditInterior", Dyeing, "GoldSaucerInfo", PvpProfile, "CharaCardEditMenu",
        "HousingInteriorPattern", // the style of a room, opened from HousingEditInterior
        DutyReadySkin.Name, TalkSkin.Name, .. TofuSkin.Windows, TofuSkin.Import, TofuSkin.Export,
        MapSkin.Name, TownSkin.Name,
    ];

    private const string Fixtures = "HousingEditExterior", Dyeing = "ColorantColoring", PvpProfile = "PvpProfile";
    public const string BoardSigns = "ui/uld/TofuButtons_hr1.tex"; // strategy boards: square buttons, folders and pages
    private const uint MostNodeId = 1_000_000; // higher ones are other plugins' pieces, and ours
    private const uint MostOuterNodeId = 100_000; // the same for what is in no part: the game's lists count on from 1000, inside them
    // A window that opens for the first time has up to a hundred new texts.
    private const int NewTextsPerFrame = 4, NewTextsMs = 10;
    private const int DeepestLevel = 5;
    private const int NewIconsPerFrame = 10; // the Fish Guide has a hundred

    // Field: the box of an amount to type in. Step: its + and -.
    // Frame: a tab with a class icon, which stays in front of ours. Picture: a tab that is one colored picture. Half: one side of
    // a button that switches between two or three things.
    // Section: the bar behind a heading in a list.
    // Icon: an icon that keeps its place and gets our border around it, behind it.
    // Heading: one that folds a list open, like those of our main scenario window. Preview: only a border around a character.
    // Square: an icon with a slot behind it, which ours replaces (System Configuration's pages). Key: the box of a key binding.
    // Track: the bar of a slider, colored up to its knob (Goal). Knob: the knob. Turn: the large arrows between pages.
    // Page: a page number of a guide. Picked: the glow around the chosen icon of a grid, brackets instead.
    // Plate: the background behind a line or a group of texts. Rim: an icon that gets only our border, in front of it (Goal: what the
    // mouse is on then). Shape: the dark picture of an empty slot, ours is light.
    // Tool: a square button with a sign (strategy boards), drawn from the game's picture in one piece.
    // Lit: the glow in front of an icon in a grid (objects for a strategy board), brackets instead.
    // Toggle: a square that stays on (a language): the game's letter stays in front of ours, brackets while it is on.
    // Cell: a small icon that gets a plate BEHIND it (the Market Board's categories). Dot: one of several choices.
    private enum Kind { Tab, Button, Round, Check, Head, MenuBack, Highlight, Text, Field, Step, Frame, Picture, Half, Cell, Dot, Section, Icon, Page, Picked, Heading, Preview, Square, Key, Track, Knob, Turn, Plate, Rim, Shape, Toggle, Tool, Lit }

    // Middle: the height a text is centered on, in the units of the group it is in.
    // ToLeft: a text that may stick out that much to the left; it ends where its place ends.
    // ToRight: the same to the right, where it begins stays the same.
    // Slot: a text on an item, with the font of the bags.
    // AnyFont: where our font has no such letter (arrows), the game's font in our color.
    // Front: ours goes behind this one in the list instead, see CollectMenu and KeepCount. Covered: our plate lies over this text,
    // so what our fonts cannot show needs a copy. Plain: only that copy, in the game's font (our letters are switched off here).
    // Node: the piece ours goes in front of. Part: the component it is in. Others: pieces that go with it, like the
    // check box's check.
    private readonly record struct Found(Kind Kind, nint Node, nint Part, bool Line = false, nint Other = 0, nint Other2 = 0, nint Other3 = 0, nint Other4 = 0, TabPicture Picture = default, int ToLeft = 0, LevelSign Sign = default, Vector4? Color = null, MapSign Map = MapSign.None, AlignmentType? Align = null, float? Middle = null, bool Slot = false, uint Glow = 0, int ToRight = 0, bool AnyFont = false, nint Goal = 0, nint Front = 0, bool Covered = false, bool Plain = false);

    // The buttons of the map: dark signs on gold, in a sheet of their own; + and - are drawn.
    private enum MapSign { None, Sheet, ZoomIn, ZoomOut }

    // The sign of an item level, shown again right in front of our text: where it is in its file. Such a text also loses its zeros
    // in front ("0790").
    private readonly record struct LevelSign(string File, int U, int V, int Side);

    private sealed class Entry
    {
        public nint Part;
        public Kind Kind;
        public bool Used;
        public OwnPiece? Plate, Sign;
        public OwnPiece? Icon;      // of an action: the game's, without its round corners
        public (uint, IconSubFolder) IconShown;
        public (Vector2, Vector2) IconCut;
        public nint IconShared;
        public object? PlateShown, SignShown;
        public CornerPieces? Corners;
        public OwnText? Text;
        public OwnText? Copy;       // in the game's font, see UpdateCopy
        public byte[]? CopyShown;
        public readonly List<OwnText> MoreTexts = []; // the second line and on
        public List<string>? Rows;
        public (float Width, int Size, NameplateFont Font, bool Bold) RowsFor; // the place and letters they were cut for
        public byte[]? Raw;
        public string Words = "";
        public Vector4? WordColor;  // a color inside the text
        public bool Counts;
        public int EmptyIcons;      // at the start of the text: TextJobIcons shows ours there
        public float IconRoom;
        public (string Words, float Most, string Shown)? Cut;

        public bool AnyGone => Icon is { Gone: true } || Plate is { Gone: true } || Sign is { Gone: true } || Corners is { AnyGone: true } || Text is { AnyGone: true } || Copy is { AnyGone: true } || MoreTexts.Exists(t => t.AnyGone);
    }

    private sealed class State
    {
        public readonly Dictionary<nint, Entry> Entries = [];
        public readonly HashSet<nint> Replaced = [], Hidden = [];
    }

    private readonly Plugin plugin;
    private readonly OwnTexts texts = new();
    private readonly Dictionary<string, State> windows = Names.ToDictionary(n => n, _ => new State());
    private readonly Dictionary<(int U, int V, int Side, string? Sheet), Task<JobSigns>> signs = [], mapSigns = [];
    private readonly List<Found> found = []; // filled anew at every use
    private readonly HashSet<string> loggedErrors = [];

    // Here the game's signs for gil, high quality and the numbers in a box are written out, like in the tooltips. Only where there is room for it.
    private static readonly string[] SignsWritten = ["FreeCompanyChest", "Bank", "GrandCompanySupplyList"];
    private bool writeSigns; // the window being updated is one of those
    private bool boards;     // strategy boards: the list, the editor, a shared one
    private uint board;      // the group with the drawing in it
    private bool slotTexts;  // it has items with a number on them
    private bool deepLines;  // its lines have more backgrounds behind the two highlights than elsewhere
    private bool manyGroups; // the game numbers its lines up to 600000, in no list
    private bool iconButtons; // its buttons are icons with a frame
    private int newIcons;
    private bool darkWindow; // its art was light, our frame is dark: dark texts become light
    private bool brightBars;  // headings on a bright bar (Journal_Separator), with dark letters
    private bool singleLights; // its lines have one highlight instead of two
    private bool keyBoxes;    // its lines have two boxes with keys
    private bool iconPages;   // its pages are icons in slots
    private bool menuMarks;   // a letter in a box in front of what plugins added
    private bool plates;      // flat backgrounds of its own behind lines and groups
    private bool framedIcons; // actions in its lines, with a frame
    private bool manyLines;   // texts of two or three lines in its lists
    private bool dyeing;      // the dye window
    private bool furniture;   // pictures of furniture as tabs
    private bool fixtures;    // slots with a picture of what belongs there behind them
    private readonly List<nint> actionIcons = []; // the game's, with ours in front

    public ButtonSkin(Plugin plugin)
    {
        this.plugin = plugin;
        foreach (var name in Names)
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PostUpdate, name, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, name, OnWindow);
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, name, OnClosing);
        }
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread, before KamiToolKit shuts down (Plugin.Dispose takes care of that).
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Plugin.AddonLifecycle.UnregisterListener(OnWindow);
        Plugin.AddonLifecycle.UnregisterListener(OnClosing);
        foreach (var (name, state) in windows)
            PutBack(name, state);
        texts.Dispose();
    }

    private static AtkUnitBase* Window(string name) => (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("ButtonSkin.OnUpdate");
        texts.NewFrame(NewTextsPerFrame, NewTextsMs);
        newIcons = NewIconsPerFrame;
        var windowLook = plugin.Configuration.ReskinWindows;
        var on = Plugin.KamiReady && plugin.Configuration.ReskinEnabled && windowLook.Enabled;
        foreach (var (name, state) in windows)
        {
            var addon = Window(name);
            if (addon == null)
                continue; // everything went in OnClosing
            if (!on || windowLook.Skip.Contains(name) || (PageOf.TryGetValue(name, out var whole) && windowLook.Skip.Contains(whole)) || CopiedLines.Unsafe(addon)
                || (name == TalkSkin.Name && !plugin.TalkSkin.Shown) // a bubble of the game: its letters too
                || (name == MapSkin.Name && !windowLook.Map.Enabled) || (name == TownSkin.Name && windowLook.Town is not { Enabled: true, Texts: true }))
            {
                PutBack(name, state);
                continue;
            }
            if (!addon->IsVisible || !addon->IsReady)
                continue;
            try
            {
                Update(addon, state, windowLook.Inside);
            }
            catch (Exception ex)
            {
                LogOnce(ex, $"ButtonSkin: {name} failed.");
                PutBack(name, state);
            }
        }
    }

    private void Update(AtkUnitBase* addon, State state, WindowButtonLook look)
    {
        // All found before anything of ours is added: each new piece goes into the list we would be walking through.
        found.Clear();
        writeSigns = Array.IndexOf(SignsWritten, addon->NameString) >= 0;
        slotTexts = addon->NameString == BagWindows.CompanyChest;
        deepLines = addon->NameString is "ContactList" or "CircleFinder";
        manyGroups = addon->NameString is "Currency" or "ActionMenu" || addon->NameString.StartsWith(PvpProfile, StringComparison.Ordinal);
        iconButtons = addon->NameString is "BuddySkill" or "BuddyAppearance" or "FishGuide2" or "FishingNote" or "MiragePrismMiragePlate";
        var dutyReady = addon->NameString == DutyReadySkin.Name && plugin.DutyReadySkin.Shown;
        var talk = addon->NameString == TalkSkin.Name;
        darkWindow = dutyReady || talk || (addon->NameString == WindowSkin.Plates && plugin.Configuration.ReskinWindows.Frame);
        brightBars = addon->NameString is "SupportDesk" or "HowToList" or "MountSpeed" or "HousingGoods" or "HousingGoodsStain"
            or "Journal" or "ContentsFinder" or "RaidFinder" or "GatheringNote" or "RecipeNote" or "Emote" or "Currency" or "Teleport";
        singleLights = addon->NameString == "SupportDesk";
        keyBoxes = addon->NameString == "ConfigKeybind";
        iconPages = addon->NameString == "ConfigSystem";
        menuMarks = addon->NameString == "SystemMenu";
        var name = addon->NameString;
        var pvp = name.StartsWith(PvpProfile, StringComparison.Ordinal); // its pages of actions look like those in ActionMenu
        boards = Array.IndexOf(TofuSkin.Windows, name) >= 0;
        board = TofuSkin.BoardIn(name);
        darkWindow |= boards && plugin.Configuration.ReskinWindows.Frame; // gold and gray letters, made for a light frame
        dyeing = name == Dyeing;
        furniture = name is "HousingGoods" or "HousingGoodsStain";
        fixtures = name is Fixtures or "HousingEditInterior";
        plates = pvp || name is "ActionMenu" or "ContentsNote";
        framedIcons = pvp || dyeing || fixtures || name is "ActionMenu" or "McGuffin";
        manyLines = pvp || dutyReady || talk || name is "ActionMenu" or "ContentsNote" or "FateProgress" or "AetherCurrent";
        Collect(&addon->UldManager, (nint)addon, look, false, 0);
        if (addon->NameString is "ContentsFinder" or "RaidFinder") // two windows that look like one, with the same numbers
            AdjustDutyFinder(addon);
        else if (addon->NameString == "Character")
        {
            AddLevelSign(71, ImageIn(&addon->UldManager, 70, 24), new LevelSign("ui/uld/Character.tex", 176, 136, 24), addon);
            ColorJobName(addon);
        }
        else if (addon->NameString == "PartyMemberList")
        {
            SetGlow(addon, 14, 36); // "Party Bonus"
            SetGlow(addon, 16, 65); // the stats that get it
            SetGlow(addon, 17, 65); // how much
            // The role names: the next one is only 122 further, the game uses 64 of that.
            for (var id = 18u; id <= 22; id++)
            {
                var role = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, id));
                var words = role == null ? 0 : (nint)NodeLab.FindNode(&role->UldManager, 4);
                for (var i = 0; i < found.Count; i++)
                    if (words != 0 && found[i].Node == words)
                        found[i] = found[i] with { ToRight = 36 };
            }
        }
        else if (addon->NameString == "BuddySkill")
        {
            // "Defender" and "Attacker": 64 wide, the icons begin 28 further.
            for (var id = 6u; id <= 8; id++)
            {
                var role = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, id));
                var words = role == null ? 0 : (nint)NodeLab.FindNode(&role->UldManager, 3);
                for (var i = 0; i < found.Count; i++)
                    if (words != 0 && found[i].Node == words)
                        found[i] = found[i] with { ToRight = 26 };
            }
        }
        else if (addon->NameString is "MountNoteBook" or "MinionNoteBook" or "OrnamentNoteBook")
            AddPicked(addon, 27, look);
        else if (addon->NameString == "FishGuide2")
            AddPicked(addon, 20, look);
        else if (addon->NameString == "FreeCompanyChest")
        {
            AddMoneyButton(addon, look);
        }
        else if (addon->NameString == "GrandCompanyExchange")
        {
            KeepCount(addon);
        }
        else if (addon->NameString == TofuSkin.Export)
        {
            // The share code (#6): a button with a text that scrolls. Only its background (#6 in it), the text stays the game's.
            var code = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, 6));
            if (code != null)
            {
                found.RemoveAll(f => f.Kind == Kind.Text && f.Part == (nint)code);
                if (look.Buttons && Grids(code) is [var behind] && IsShownInPart((AtkResNode*)behind))
                    found.Add(new Found(Kind.Plate, behind, (nint)code));
            }
        }
        else if (addon->NameString == MapSkin.Name)
        {
            AdjustMap(addon, plugin.Configuration.ReskinWindows.Map);
        }
        else if (addon->NameString == TownSkin.Name)
        {
            AdjustTown(addon, look);
        }
        else if (iconPages)
        {
            AddPicked(addon, 5, look);
        }
        if (brightBars)
            ColorBarTexts(look);
        if (TooltipSkin.HasRichTexts(addon->NameString))
            found.RemoveAll(f => f.Kind == Kind.Text && !f.Line && f.Color == null && (f.Part == (nint)addon || ((AtkComponentBase*)f.Part)->GetComponentType() == ComponentType.Base));
        actionIcons.Clear();
        state.Replaced.Clear();
        foreach (var entry in state.Entries.Values)
            entry.Used = false;

        foreach (var item in found)
        {
            if (state.Entries.TryGetValue(item.Node, out var entry) && (entry.AnyGone || entry.Part != item.Part || entry.Kind != item.Kind))
            {
                Remove(entry);
                state.Entries.Remove(item.Node);
                entry = null;
            }
            if (entry == null)
                state.Entries[item.Node] = entry = new Entry { Part = item.Part, Kind = item.Kind };

            var node = (AtkResNode*)item.Node;
            var ours = item.Kind switch
            {
                Kind.Text => UpdateCopy(entry, (AtkTextNode*)node, look, item, !item.Plain && UpdateText(entry, (AtkTextNode*)node, look, item)),
                Kind.Highlight => UpdateHighlight(entry, node, look),
                _ => UpdatePlate(entry, item, look),
            };
            if (!ours)
                continue; // the game's stays
            entry.Used = true;
            if (item.Kind is not (Kind.Picture or Kind.Cell or Kind.Icon or Kind.Key)) // there it is the group around the picture, or an icon that stays
                state.Replaced.Add(item.Node);
            foreach (var other in (ReadOnlySpan<nint>)[item.Other, item.Other2, item.Other3, item.Other4])
                if (other != 0)
                    state.Replaced.Add(other);
        }
        state.Replaced.UnionWith(actionIcons);
        foreach (var entry in state.Entries.Values)
            if (!entry.Used)
                Hide(entry);
    }

    // AutoRetainer takes your seals (#8) as piece number 52 of this window. Our headings of the list (in #49) would come before it
    // in the game's list, so they go to its end, next to #2.
    private void KeepCount(AtkUnitBase* addon)
    {
        var group = NodeLab.FindNode(&addon->UldManager, 49);
        var last = NodeLab.FindNode(&addon->UldManager, 2);
        if (group == null || last == null || last->ParentNode != group->ParentNode)
            return;
        for (var i = 0; i < found.Count; i++)
            if (found[i].Kind == Kind.Text && ((AtkResNode*)found[i].Node)->ParentNode == group)
                found[i] = found[i] with { Front = (nint)last };
    }

    // A text whose glow we draw black. usual: the color of the glow in the window's layout file (row of the game's UIColor).
    private void SetGlow(AtkUnitBase* addon, uint id, uint usual)
    {
        var node = (nint)NodeLab.FindNode(&addon->UldManager, id);
        for (var i = 0; i < found.Count; i++)
            if (node != 0 && found[i].Node == node)
                found[i] = found[i] with { Glow = usual };
    }

    private readonly Dictionary<uint, bool> usualGlows = []; // per color on screen and row: is it that one

    // The game may color the glow of the party bonus when there is one (the owner remembers changing colors, not seen yet).
    private bool IsUsualGlow(AtkTextNode* text, uint row)
    {
        var edge = (uint)(text->EdgeColor.R << 24 | text->EdgeColor.G << 16 | text->EdgeColor.B << 8);
        var key = edge | row;
        if (usualGlows.TryGetValue(key, out var usual))
            return usual;
        // One color per theme of the game, as RRGGBBAA.
        usual = !Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.UIColor>().TryGetRow(row, out var colors)
            || Array.Exists([colors.Dark, colors.Light, colors.ClassicFF, colors.ClearBlue], c => (c & 0xFFFFFF00) == edge);
        if (!usual)
            Plugin.Log.Information($"ButtonSkin: party bonus text {text->AtkResNode.NodeId} has another glow now: {edge >> 8:X6}");
        return usualGlows[key] = usual;
    }

    // The glow (72x72) around the chosen icon of a guide: 14 and 12 further out than the icon's slot.
    private void AddPicked(AtkUnitBase* addon, uint id, WindowButtonLook look)
    {
        var glow = ImageIn(&addon->UldManager, id, 72);
        if (look.Buttons && look.SelectedCorners.Show && glow != null && IsShownInPart(glow) && PartOf(glow) is { U: 240, V: 0 })
            found.Add(new Found(Kind.Picked, (nint)glow, (nint)addon));
    }

    // The gil of the company chest (#18): a button with a lower background than all others.
    private void AddMoneyButton(AtkUnitBase* addon, WindowButtonLook look)
    {
        var node = NodeLab.FindNode(&addon->UldManager, 18);
        var part = NodeLab.ComponentOf(node);
        if (!look.Buttons || part == null || !IsShownInPart(node) || part->GetComponentType() != ComponentType.Button)
            return;
        var back = NodeLab.FindNode(&part->UldManager, 3);
        if (back != null && back->Type == NodeType.NineGrid && back->Height == 24)
            found.Add(new Found(Kind.Button, (nint)back, (nint)part));
    }

    // "Role:" has no room for our wider letters, but there is nothing left of it. The little person (#2) is the sign of the
    // item level (#3) and goes along with that text.
    private void AdjustDutyFinder(AtkUnitBase* addon)
    {
        var role = (nint)NodeLab.FindNode(&addon->UldManager, 24);
        AddLevelSign(3, ImageIn(&addon->UldManager, 2, 14), new LevelSign("ui/uld/ContentsFinder.tex", 217, 97, 14), addon);
        for (var i = 0; i < found.Count; i++)
        {
            if (found[i].Kind != Kind.Text || found[i].Node == 0)
                continue;
            if (found[i].Node == role)
                found[i] = found[i] with { ToLeft = 40 };
        }
    }

    // Its buttons are not like those of other windows, so nothing but texts, menus and choices comes from Collect.
    private void AdjustMap(AtkUnitBase* addon, MapLook map)
    {
        found.RemoveAll(f => !map.Texts || f.Kind is not (Kind.Text or Kind.Dot or Kind.Head or Kind.MenuBack or Kind.Highlight));
        // The place of the mouse: no room for our wider letters, but the title strip is empty to the left of it.
        AdjustCoordinates(addon, MapSkin.MouseText, MapSkin.Frame, map.Frame, MapSkin.CoordinatesText, map.Coordinates);
        if (map.Texts)
            AddListBack(addon, 6);
        if (!map.Buttons)
            return;
        foreach (var id in MapSkin.Buttons)
        {
            var node = NodeLab.FindNode(&addon->UldManager, id);
            var part = NodeLab.ComponentOf(node);
            if (part == null || !IsShownInPart(node))
                continue;
            // Check boxes: the ring of one that is on (#2), the sign (#3), a shine (#4). Buttons: the sign (#2), the shine (#3).
            var type = part->GetComponentType();
            var first = type == ComponentType.CheckBox ? 3u : 2u;
            var sign = ImageIn(part, first, 28);
            var shine = ImageIn(part, first + 1, 28);
            var ring = type == ComponentType.CheckBox ? ImageIn(part, 2, 28) : null;
            var kind = id switch { MapSkin.ZoomIn => MapSign.ZoomIn, MapSkin.ZoomOut => MapSign.ZoomOut, _ => MapSign.Sheet };
            if (type is not (ComponentType.CheckBox or ComponentType.Button) || sign == null || (kind == MapSign.Sheet && PartOf(sign).Count != MapSkin.SheetParts))
                continue;
            found.Add(new Found(Kind.Round, (nint)sign, (nint)part, false, (nint)ring, (nint)shine, Map: kind));
        }
    }

    // strip: our top strip is there, with the place of the mouse in the middle of its height.
    private void AdjustCoordinates(AtkUnitBase* addon, uint mouseText, uint frame, bool strip, uint ownText, MapCoordinates look)
    {
        var mouse = NodeLab.FindNode(&addon->UldManager, mouseText);
        var around = NodeLab.FindNode(&addon->UldManager, frame);
        float? middle = null;
        if (strip && mouse != null && around != null && PixelSpace.Of(mouse->ParentNode) is { } there && PixelSpace.Of(around->ParentNode) is { } at)
            middle = there.In(0f, at.Screen.Y + (around->Y + MapSkin.StripMiddle) * at.Scale.Y).Y;
        // Your own: against the side they are anchored to, the game has them in the middle of their place.
        var own = NodeLab.FindNode(&addon->UldManager, ownText);
        var side = ((int)look.Anchor % 3) switch { 0 => AlignmentType.Left, 1 => AlignmentType.Center, _ => AlignmentType.Right };
        for (var i = 0; i < found.Count; i++)
        {
            if (found[i].Kind != Kind.Text || found[i].Node == 0)
                continue;
            if (found[i].Node == (nint)mouse)
                found[i] = found[i] with { ToLeft = 80, Middle = middle };
            else if (look.Own && found[i].Node == (nint)own)
                found[i] = found[i] with { Align = side };
        }
    }

    // The small list that opens on a map, where icons lie on top of each other.
    private void AddListBack(AtkUnitBase* addon, uint id)
    {
        var node = NodeLab.FindNode(&addon->UldManager, id);
        var list = NodeLab.ComponentOf(node);
        if (list != null && IsShownInPart(node) && Grids(list) is [var behind])
            found.Add(new Found(Kind.MenuBack, behind, (nint)list));
    }

    // The Aethernet window. Its list has headings: a light bar (#3) with a text (#2).
    private void AdjustTown(AtkUnitBase* addon, WindowButtonLook look)
    {
        var town = plugin.Configuration.ReskinWindows.Town;
        AdjustCoordinates(addon, TownSkin.MouseText, TownSkin.Frame, town.Frame, TownSkin.CoordinatesText, town.Coordinates);
        if (look.Menus)
            AddListBack(addon, TownSkin.SmallList);
        var list = NodeLab.ComponentOf(NodeLab.FindNode(&addon->UldManager, TownSkin.List));
        if (list == null || !look.Menus)
            return;
        for (var i = 0; i < list->UldManager.NodeListCount; i++)
        {
            var node = list->UldManager.NodeList[i];
            var line = node == null || node->NodeId >= MostNodeId || !IsShownInPart(node) ? null : NodeLab.ComponentOf(node);
            if (line == null || line->GetComponentType() != ComponentType.ListItemRenderer)
                continue;
            var bar = NodeLab.FindNode(&line->UldManager, 3);
            var words = (nint)NodeLab.FindNode(&line->UldManager, 2);
            if (bar == null || bar->Type != NodeType.Image || bar->Width < 100 || !bar->IsVisible())
                continue;
            found.Add(new Found(Kind.Section, (nint)bar, (nint)line, true));
            for (var j = 0; j < found.Count; j++)
                if (found[j].Kind == Kind.Text && found[j].Node == words && words != 0)
                    found[j] = found[j] with { Color = look.SignColor }; // the game's is made for a light bar
        }
    }

    // The name of your class (#65), in the color of its icon.
    private void ColorJobName(AtkUnitBase* addon)
    {
        var icons = plugin.Configuration.ReskinIcons;
        var job = Plugin.ObjectTable.LocalPlayer?.ClassJob.RowId ?? 0;
        if (!icons.CharacterName || job == 0)
            return;
        var name = (nint)NodeLab.FindNode(&addon->UldManager, 65);
        for (var i = 0; i < found.Count; i++)
            if (found[i].Kind == Kind.Text && found[i].Node == name && name != 0)
                found[i] = found[i] with { Color = icons.Character.ColorOf(job) };
    }

    // image: the game's sign, only if it shows the picture we know.
    private void AddLevelSign(uint text, AtkResNode* image, LevelSign sign, AtkUnitBase* addon)
    {
        if (image == null || !image->IsVisible() || PartOf(image) is var shown && (shown.U != sign.U || shown.V != sign.V))
            return;
        var node = (nint)NodeLab.FindNode(&addon->UldManager, text);
        for (var i = 0; i < found.Count; i++)
            if (found[i].Kind == Kind.Text && found[i].Node == node && node != 0)
                found[i] = found[i] with { Other = (nint)image, Sign = sign };
    }

    // The game's own picture again, right in front of our text. textWidth: as drawn.
    private static void UpdateLevelSign(Entry entry, AtkResNode* image, LevelSign sign, Vector2 position, Vector2 box, float textWidth)
    {
        if (entry.Sign == null)
        {
            entry.Sign = new OwnPiece { IsVisible = false, WrapMode = WrapMode.Stretch, Size = new Vector2(sign.Side) };
            entry.Sign.TexturePath = sign.File;
            entry.Sign.TextureCoordinates = new Vector2(sign.U, sign.V);
            entry.Sign.TextureSize = new Vector2(sign.Side);
            Attach(entry.Sign, (AtkResNode*)entry.Text!.Node);
        }
        entry.Sign.Position = new Vector2(MathF.Round(position.X + box.X - textWidth - sign.Side - (sign.Side > 20 ? 0f : 3f)), image->Y); // the larger one has room around it in its picture
        HotbarReskin.CopyColors(image, entry.Sign);
        entry.Sign.IsVisible = true;
    }

    // ---------- What is in a window ----------

    private void Collect(AtkUldManager* manager, nint owner, WindowButtonLook look, bool inList, int depth)
    {
        if (depth > DeepestLevel)
            return;
        for (var i = 0; i < manager->NodeListCount; i++)
        {
            var node = manager->NodeList[i];
            if (node == null || node->NodeId >= (depth == 0 && !(manyGroups && (ushort)node->Type >= 1000) ? MostOuterNodeId : MostNodeId) || !IsShownInPart(node))
                continue;
            if (boards && depth == 0 && node->NodeId == board)
                continue;
            // Signs of folders and pages, in the lists and in the window where you save (there only these two pictures).
            if (boards && (inList ? look.Lines : look.Labels) && node->Type == NodeType.Image && node->Width == 20 && node->Height == 20 && PartOf(node) is { V: 88, Count: var signsThere } folder
                && signsThere == (inList ? 26 : 2))
            {
                found.Add(new Found(Kind.Shape, (nint)node, owner, inList, Picture: new TabPicture(BoardSigns, folder.U * 2, folder.V * 2, 40, 0)));
                continue;
            }
            if (node->Type == NodeType.Text)
            {
                if (inList ? look.Lines : look.Labels)
                    found.Add(new Found(Kind.Text, (nint)node, owner, inList));
                continue;
            }
            if (brightBars && IsBrightBar(node))
            {
                // Without our letters the game's dark ones need the bright bar.
                if (look.Menus && look.Font != NameplateFont.Axis && (inList ? look.Lines : look.Labels))
                    found.Add(new Found(Kind.Section, (nint)node, owner, inList));
                continue;
            }
            if (plates && IsPlate(node))
            {
                if (look.Menus)
                    found.Add(new Found(Kind.Plate, (nint)node, owner, true));
                continue;
            }
            if (fixtures && look.Buttons && node->Type == NodeType.Image && node->Width == 32 && node->Height == 32 && PartOf(node) is { Width: 32, Count: 2 or 9, V: 128 or 216 } fixture)
            {
                found.Add(new Found(Kind.Shape, (nint)node, owner, inList, Picture: new TabPicture("ui/uld/Housing_hr1.tex", fixture.U * 2, fixture.V * 2, 64, 0)));
                continue;
            }
            if (inList && depth > 0 && IsZoneFrame(node))
            {
                if (look.Menus)
                    found.Add(new Found(Kind.Preview, (nint)node, owner, true));
                continue;
            }
            var part = NodeLab.ComponentOf(node);
            if (part == null)
                continue;
            switch (part->GetComponentType())
            {
                case ComponentType.RadioButton:
                    // Ours goes in front of the one behind, unless that is in a group of its own, hidden while picked (HUD Layout).
                    if (CollectLinkshell(part, look))
                    {
                    }
                    else if (look.Tabs && Grids(part) is [var front, var back])
                    {
                        found.Add(((AtkResNode*)front)->ParentNode == ((AtkResNode*)back)->ParentNode
                            ? new Found(Kind.Tab, back, (nint)part, false, front)
                            : new Found(Kind.Tab, front, (nint)part, false, back));
                    }
                    else if (ImageIn(part, 4, 16) is var ring && ring != null && ImageIn(part, 3, 16) is var dot && dot != null)
                    {
                        if (look.Checks)
                            found.Add(new Found(Kind.Dot, (nint)ring, (nint)part, false, (nint)dot));
                    }
                    else if (look.Tabs)
                    {
                        CollectIconTab(part);
                    }
                    var first = found.Count;
                    var isPage = first > 0 && found[first - 1] is { Kind: Kind.Page } last && last.Part == (nint)part;
                    Collect(&part->UldManager, (nint)part, look, false, depth + 1);
                    for (var j = first; isPage && j < found.Count; j++) // the game's number is 3 left of the middle of its plate
                        if (found[j].Kind == Kind.Text)
                            found[j] = (IsRoundPage((AtkResNode*)found[first - 1].Node) ? found[j] with { Align = AlignmentType.Center, Middle = 12f } : found[j] with { Align = AlignmentType.Center, ToRight = 6 });
                    break;
                case ComponentType.Button:
                    CollectButton(part, look);
                    Collect(&part->UldManager, (nint)part, look, inList, depth + 1);
                    break;
                case ComponentType.CheckBox:
                    if (!CollectLinkshell(part, look) && look.Checks)
                        CollectCheck(part);
                    Collect(&part->UldManager, (nint)part, look, inList, depth + 1);
                    break;
                case ComponentType.DropDownList:
                    CollectMenu(part, look, depth);
                    break;
                case ComponentType.List or ComponentType.TreeList:
                    Collect(&part->UldManager, (nint)part, look, true, depth + 1);
                    break;
                case ComponentType.ListItemRenderer:
                    CollectLine(part, look);
                    var from = found.Count;
                    var isHeading = look.Menus && CollectHeading(part);
                    Collect(&part->UldManager, (nint)part, look, true, depth + 1);
                    for (var j = from; isHeading && j < found.Count; j++)
                        if (found[j].Kind == Kind.Text)
                            found[j] = found[j] with { Color = plugin.Configuration.ReskinScenario.TextColor };
                    if (keyBoxes)
                        CollectKeys(part, look, from);
                    break;
                case ComponentType.TextInput:
                    // Only its box (#19): what you type and the golden line around it (#18) stay the game's.
                    if (look.Buttons && NodeLab.FindNode(&part->UldManager, 19) is var field && field != null && field->Type == NodeType.NineGrid)
                        found.Add(new Found(Kind.Field, (nint)field, (nint)part));
                    break;
                case ComponentType.NumericInput:
                    CollectAmount(part, look, inList);
                    break;
                case ComponentType.DragDrop:
                    if (slotTexts)
                        CollectSlotTexts(part, look);
                    if (iconPages && look.Buttons)
                        CollectIconPage(part);
                    if (fixtures && look.Buttons && ImageIn(part, 3, 44) is var empty && empty != null)
                        found.Add(new Found(Kind.Rim, (nint)empty, (nint)part));
                    if (framedIcons && look.Buttons && HotbarSlots.Inside(part) is var action && action != null && action->OwnerNode != null && IsShownInPart((AtkResNode*)action->OwnerNode))
                        CollectIcon(action, (nint)part->OwnerNode);
                    break;
                case ComponentType.Icon:
                    if (framedIcons && look.Buttons)
                        CollectIcon(part, depth > 0 ? (nint)((AtkComponentBase*)owner)->OwnerNode : 0);
                    break;
                case ComponentType.Preview:
                    if (look.Buttons && (darkWindow || dyeing) && NodeLab.FindNode(&part->UldManager, 3) is var around && around != null && around->Type == NodeType.NineGrid && around->Width == (dyeing ? 200 : 300))
                        found.Add(new Found(Kind.Preview, (nint)around, (nint)part));
                    break;
                case ComponentType.Slider:
                    if (look.Buttons)
                        CollectSlider(part);
                    break;
                case ComponentType.Base:
                    // A question mark that explains a setting when the mouse is on it.
                    if (look.Buttons && ImageIn(part, 2, 28) is var help && help != null && PartOf(help) is (112, 84, 28, 26))
                        found.Add(new Found(Kind.Round, (nint)help, (nint)part));
                    Collect(&part->UldManager, (nint)part, look, inList, depth + 1); // only a group
                    break;
                // Everything else (the frame, scroll bars, icons) stays as it is.
            }
        }
    }

    // The picture a background shows. Only numbers are read.
    private static (int U, int V, int Width) GridPartOf(AtkResNode* node)
    {
        var grid = (AtkNineGridNode*)node;
        if (grid->PartsList == null || grid->PartsList->Parts == null || grid->PartId >= grid->PartsList->PartCount)
            return default;
        var shown = grid->PartsList->Parts[grid->PartId];
        return (shown.U, shown.V, shown.Width);
    }

    // The name of a challenge; a heading and a job in the list of PvP actions; an action there.
    private static bool IsPlate(AtkResNode* node)
        => node->Type == NodeType.NineGrid && node->Width >= 200 && node->Height >= 32 && GridPartOf(node) is (105, 1, 36) or (1, 65, 32) or (0, 0, 28);

    // The glass in front of the picture of an area (336x112): shared FATEs and aether currents.
    private static bool IsZoneFrame(AtkResNode* node)
        => node->Type == NodeType.NineGrid && node->Width == 344 && node->Height == 120 && GridPartOf(node) is (1008, 0, 60);

    // The plate of a page number there, in a sheet of its own.
    private static bool IsRoundPage(AtkResNode* node) => PartOf(node) is (0, 0, 24, 1);

    private static AtkResNode* IconIn(AtkComponentBase* part)
    {
        foreach (var id in (ReadOnlySpan<uint>)[8, 5, 12, 9])
            if (ImageIn(part, id, 40) is var icon && icon != null)
                return icon;
        return null;
    }

    // An action or a trait: the icon (40x40 at 2, 3), the frame, and two lights. over: the piece the mouse is on then.
    private void CollectIcon(AtkComponentBase* part, nint over)
    {
        foreach (var (iconId, frameId, lightId, light2Id, frames) in (ReadOnlySpan<(uint, uint, uint, uint, int)>)[(8, 6, 4, 3, 21), (5, 4, 4, 3, 23), (12, 10, 8, 8, 27), (9, 8, 6, 6, 3)])
        {
            var icon = ImageIn(part, iconId, 40);
            var frame = ImageIn(part, frameId, 48);
            if (icon == null || frame == null || !IsShownInPart(icon) || PartOf(frame).Count != frames)
                continue;
            found.Add(new Found(Kind.Rim, (nint)frame, (nint)part, true, (nint)ImageIn(part, lightId, 72), (nint)ImageIn(part, light2Id, 64), Goal: over));
            return;
        }
    }

    // Support desk and active help: a bright bar with a small pattern at its left end.
    private static bool IsBrightBar(AtkResNode* node)
    {
        if (node == null || node->Height != 24)
            return false;
        if (node->Type == NodeType.Image) // the Journal's
            return PartOf(node) is (0, 0, 424, _);
        if (node->Type != NodeType.NineGrid)
            return false;
        var grid = (AtkNineGridNode*)node;
        if (grid->PartsList == null || grid->PartsList->Parts == null || grid->PartId >= grid->PartsList->PartCount)
            return false;
        var shown = grid->PartsList->Parts[grid->PartId];
        return shown is { U: 0, V: 0, Width: 424, Height: 24 };
    }

    // The text of such a heading in the window itself: the bar is the next piece. TooltipSkin leaves those to this class.
    public static bool IsOnBrightBar(AtkUldManager* manager, AtkResNode* text)
        => NodeLab.FindNode(manager, text->NodeId + 1) is var bar && IsBrightBar(bar) && bar->ParentNode == text->ParentNode;

    // Dark letters, made for the bright bar.
    private void ColorBarTexts(WindowButtonLook look)
    {
        for (var i = 0; i < found.Count; i++)
        {
            if (found[i].Kind != Kind.Section)
                continue;
            var group = ((AtkResNode*)found[i].Node)->ParentNode;
            for (var j = 0; j < found.Count; j++)
                if (found[j].Kind == Kind.Text && ((AtkResNode*)found[j].Node)->ParentNode == group)
                    found[j] = found[j] with { Color = look.SignColor };
        }
    }

    // Keybind: a bright box (#8) behind two buttons (#6, #5), a dot between them (#7). In each button: the key (#5), where it can be
    // clicked (#6), and two glows (#4, #2). from: where the texts of this line begin in found.
    private void CollectKeys(AtkComponentBase* line, WindowButtonLook look, int from)
    {
        var back = NodeLab.FindNode(&line->UldManager, 8);
        var dot = ImageIn(line, 7, 12);
        if (!look.Buttons || !look.Lines || look.Font == NameplateFont.Axis || back == null || back->Type != NodeType.NineGrid || back->Height != 32)
            return;
        var buttons = stackalloc AtkComponentBase*[2];
        for (var i = 0; i < 2; i++)
        {
            var part = buttons[i] = NodeLab.ComponentOf(NodeLab.FindNode(&line->UldManager, (uint)(6 - i)));
            var key = part == null ? null : NodeLab.FindNode(&part->UldManager, 5);
            var zone = part == null ? null : NodeLab.FindNode(&part->UldManager, 6);
            if (key == null || zone == null || key->Type != NodeType.Text || zone->Type != NodeType.Collision)
                return;
            // A sign of the game's own: dark, it needs the bright box.
            if (key->IsVisible() && ((AtkTextNode*)key)->NodeText.AsSpan().IndexOfAny((byte)0x02, (byte)0xEE, (byte)0xEF) >= 0)
                return;
        }
        for (var i = 0; i < 2; i++)
        {
            var part = buttons[i];
            var key = (nint)NodeLab.FindNode(&part->UldManager, 5);
            for (var j = from; j < found.Count; j++)
                if (found[j].Kind == Kind.Text && found[j].Node == key)
                    found[j] = found[j] with { Color = look.SignColor, AnyFont = true };
            found.Add(new Found(Kind.Key, (nint)NodeLab.FindNode(&part->UldManager, 6), (nint)part, true, i == 0 ? (nint)back : (nint)dot,
                (nint)NodeLab.FindNode(&part->UldManager, 4), (nint)NodeLab.FindNode(&part->UldManager, 2)));
        }
    }

    // The game lights a key up while the mouse is on it, and while it waits for a new one.
    private static bool IsLit(Found key)
    {
        foreach (var glow in (ReadOnlySpan<nint>)[key.Other2, key.Other3])
            if (glow != 0 && ((AtkResNode*)glow)->Color.A > 0 && IsShownInPart((AtkResNode*)glow))
                return true;
        return false;
    }

    // System Configuration: an icon (40x40 at 2, 3) in a frame (#6), in front of a slot (#3).
    private void CollectIconPage(AtkComponentBase* part)
    {
        var slot = ImageIn(part, 3, 44);
        var inside = HotbarSlots.Inside(part);
        var frame = ImageIn(inside, 6, 48);
        if (slot != null && frame != null)
            found.Add(new Found(Kind.Square, (nint)slot, (nint)part, false, (nint)frame, (nint)ImageIn(inside, 4, 72), (nint)ImageIn(inside, 3, 64)));
    }

    // #5 = the bar (a button with one background), #4 = its colored part (the game makes it as long as the value), #3 = the knob (a button with one picture).
    private void CollectSlider(AtkComponentBase* part)
    {
        // Without a number in it (objects of a strategy board) everything is one lower.
        var last = boards && NodeLab.FindNode(&part->UldManager, 5) == null ? 4u : 5u;
        var bar = NodeLab.ComponentOf(NodeLab.FindNode(&part->UldManager, last));
        var color = NodeLab.FindNode(&part->UldManager, last - 1);
        var knob = NodeLab.FindNode(&part->UldManager, last - 2);
        var inside = NodeLab.ComponentOf(knob);
        if (bar == null || inside == null || color == null || color->Type != NodeType.NineGrid || color->Height != 7)
            return;
        var back = NodeLab.FindNode(&bar->UldManager, 2);
        var picture = NodeLab.FindNode(&inside->UldManager, 2);
        if (back == null || back->Type != NodeType.NineGrid || back->Width < 40 || picture == null || picture->Type != NodeType.Image || picture->Width != 14)
            return;
        found.Add(new Found(Kind.Track, (nint)color, (nint)part, false, (nint)back, Goal: (nint)knob));
        found.Add(new Found(Kind.Knob, (nint)picture, (nint)inside));
    }

    // One of the linkshells in their list (38 high, its backgrounds only under the name): highlights like those of a line. False:
    // something else.
    private bool CollectLinkshell(AtkComponentBase* part, WindowButtonLook look)
    {
        if (part->OwnerNode == null || part->OwnerNode->AtkResNode.Height != 38 || Grids(part) is not [var picked, var over] || ((AtkResNode*)picked)->Height != 22)
            return false;
        foreach (var light in (ReadOnlySpan<nint>)[picked, over])
            if (look.Menus && ((AtkResNode*)light)->IsVisible())
                found.Add(new Found(Kind.Highlight, light, (nint)part, true));
        return true;
    }

    // The company chest: how many of an item there are (#8 in the icon), or of a crystal (#3).
    private void CollectSlotTexts(AtkComponentBase* part, WindowButtonLook look)
    {
        var inside = HotbarSlots.Inside(part);
        var owner = inside != null ? inside : part;
        var text = NodeLab.FindNode(&owner->UldManager, inside != null ? 8u : 3u);
        if (look.Labels && text != null && text->Type == NodeType.Text && IsShownInPart(text))
            found.Add(new Found(Kind.Text, (nint)text, (nint)owner, Slot: true));
    }

    // Visible, and so are the groups around it in the same part: windows keep whole pages hidden that way.
    private static bool IsShownInPart(AtkResNode* node)
    {
        for (var depth = 0; node != null && depth < 8; depth++, node = node->ParentNode)
        {
            if (!node->IsVisible())
                return false;
            if (depth > 0 && node->Type != NodeType.Res)
                return true; // out of this part
        }
        return true;
    }

    // #8 = the box, #5 = the amount, #6 and #7 = less and more, #4 = the golden line around it while you type.
    private void CollectAmount(AtkComponentBase* part, WindowButtonLook look, bool inList)
    {
        var box = NodeLab.FindNode(&part->UldManager, 8);
        var amount = NodeLab.FindNode(&part->UldManager, 5);
        var typing = NodeLab.FindNode(&part->UldManager, 4);
        if (box == null || amount == null || typing == null || box->Type != NodeType.NineGrid || amount->Type != NodeType.Text)
            return;
        if (look.Buttons)
        {
            found.Add(new Found(Kind.Field, (nint)box, (nint)part));
            for (var id = 6u; id <= 7; id++)
            {
                var button = NodeLab.ComponentOf(NodeLab.FindNode(&part->UldManager, id));
                var picture = button == null ? null : NodeLab.FindNode(&button->UldManager, 2);
                if (picture != null && picture->Type == NodeType.Image && picture->Width == 28)
                    found.Add(new Found(Kind.Step, (nint)picture, (nint)button));
            }
        }
        // While you type it stays the game's: its typing mark goes by the game's letters.
        if ((inList ? look.Lines : look.Labels) && !typing->IsVisible())
            found.Add(new Found(Kind.Text, (nint)amount, (nint)part, inList, Middle: box->Y + box->Height / 2f));
    }

    private static AtkResNode* ImageIn(AtkComponentBase* part, uint id, int side) => part == null ? null : ImageIn(&part->UldManager, id, side);

    private static AtkResNode* ImageIn(AtkUldManager* manager, uint id, int side)
    {
        var node = NodeLab.FindNode(manager, id);
        return node != null && node->Type == NodeType.Image && node->Width == side && node->Height == side ? node : null;
    }

    // Where the picture an image shows is in its file. Only numbers are read here, not the texture. Count: how many it has.
    private static (int U, int V, int Width, int Count) PartOf(AtkResNode* node)
    {
        var image = (AtkImageNode*)node;
        if (image->PartsList == null || image->PartsList->Parts == null || image->PartId >= image->PartsList->PartCount)
            return default;
        var shown = image->PartsList->Parts[image->PartId];
        return (shown.U, shown.V, shown.Width, (int)image->PartsList->PartCount);
    }

    // The picture of a round button, if it is one and there is nothing else in this part. Null: something else.
    private static AtkResNode* RoundIn(AtkComponentBase* part)
    {
        var second = NodeLab.FindNode(&part->UldManager, 2);
        var next = NodeLab.FindNode(&part->UldManager, 3);
        var cog = ImageIn(part, 5, 28);
        if (cog == null)
            cog = ImageIn(part, 4, 28);
        // The cog of the two logs and the Party Finder's filter: in front of it, hidden, how it looks while a filter is on.
        if (cog != null && second != null && second->Type == NodeType.Res && (PartOf(cog) is (0, 0, 28, 3) || PartOf(cog).Count >= 20))
            return cog;
        // The button that changes the guide's view: alone in a group, from a sheet of its own.
        var alone = ImageIn(part, 3, 28);
        if (alone != null && second != null && second->Type == NodeType.Res && SheetOf(PartOf(alone)) != null)
            return alone;
        if ((next != null && next->Type != NodeType.Collision) || NodeLab.FindNode(&part->UldManager, 4) != null)
            return null;
        var picture = ImageIn(part, 2, 28);
        if (picture != null && (PartOf(picture).Count >= 20 || SheetOf(PartOf(picture)) == BoardSigns || PartOf(picture) is (28 or 56 or 84, 0, 28, 3 or 4) || PartOf(picture) is { Count: 1, U: > 0 })) // one alone: the quest details' button
            return picture;
        picture = ImageIn(part, 2, 24);
        if (picture != null && (IsSmallSign(PartOf(picture)) || SheetOf(PartOf(picture)) != null))
            return picture;
        // The gear set buttons of the Character window: four pictures in a sheet of their own.
        picture = ImageIn(part, 2, 32);
        if (picture != null && PartOf(picture) is { Width: 32, Count: 4 } gear && gear.U % 32 == 0 && gear.V % 32 == 0)
            return picture;
        // The same sheet with only the inside of a picture: the arrows of the Crafting Log.
        picture = ImageIn(part, 2, 24);
        return picture != null && PartOf(picture) is { Width: 24, Count: 3 or 7, U: > 2, V: > 2 } arrow && (arrow.U - 2) % 28 == 0 && (arrow.V - 2) % 28 == 0 ? picture : null;
    }

    // The smaller round buttons, in the two lowest rows of the same sheet.
    private static bool IsSmallSign((int U, int V, int Width, int Count) shown) => (shown is { Width: 24, Count: 11, V: 112 or 136 } && shown.U % 24 == 0)
        || shown is (0, 112, 24, 1 or 2); // alone: the magnifier of the guides

    // Signs of the guides that are in other sheets: the arrows between pages and the buttons that change the view. Null: something else.
    private static string? SheetOf((int U, int V, int Width, int Count) shown) => shown switch
    {
        (26, 32, 24, 1) or (52 or 84, 34, 28, 10 or 12) => "ui/uld/MinionNoteBook_hr1.tex",
        (60 or 88 or 116, 0, 28, 6 or 8) => "ui/uld/FishingNoteBook_hr1.tex",
        (_, 0 or 108, 28, 13 or 17) => BoardSigns, // the editor and its layers
        _ => null,
    };

    // Which sign to lift for a round button: where it is, and how large there (32: the sheet of the gear set buttons).
    private static (int U, int V, int Side, string? Sheet) SignOf(AtkResNode* node)
    {
        var shown = PartOf(node);
        if (shown.Count == 0)
            return default;
        string? usual = null; // the sheet of round buttons
        return SheetOf(shown) is { } sheet ? (shown.U, shown.V, shown.Width, sheet)
            : shown.Width == 32 ? (shown.U, shown.V, 32, "ui/uld/CharacterGearSet_hr1.tex")
            : IsSmallSign(shown) ? (shown.U, shown.V, 24, usual)
            : shown.Width == 24 ? (shown.U - 2, shown.V - 2, 28, usual)
            : (shown.U, shown.V, 28, usual);
    }

    private void CollectIconTab(AtkComponentBase* part)
    {
        // Kinds of objects for a strategy board: a sign (#4) in a group, on a plate (#5), with a ring (#2) around the chosen one.
        if (boards && ImageIn(part, 4, 24) is var thing && thing != null && PartOf(thing) is { Width: 24, V: 64 } what
            && ImageIn(part, 5, 32) is var dark && dark != null && ImageIn(part, 2, 36) is var chosenRing && chosenRing != null && NodeLab.FindNode(&part->UldManager, 3) is var around3 && around3 != null)
        {
            // Cut below 0: the sign has 3 free around it, like on the game's plate.
            found.Add(new Found(Kind.Picture, (nint)around3, (nint)part, false, (nint)thing, (nint)chosenRing, (nint)dark, 0, new TabPicture(BoardSigns, what.U * 2, what.V * 2, 48, -6)));
            return;
        }

        // A page number of a guide (#4), or its star or "all" (#2): the plate of the chosen one is #5 or #3.
        foreach (var id in (ReadOnlySpan<uint>)[5, 3])
        {
            var page = NodeLab.FindNode(&part->UldManager, id);
            if (page == null || page->Type != NodeType.Image || page->Height != 24 || PartOf(page) is not (0, 32, 26, 1))
                continue;
            found.Add(new Found(Kind.Page, (nint)page, (nint)part));
            return;
        }

        // The same in the windows of shared FATEs and aether currents.
        if (ImageIn(part, 3, 24) is var round && round != null && IsRoundPage(round) && part->OwnerNode->AtkResNode.Width == 26 && NodeLab.FindNode(&part->UldManager, 2) is var digit && digit != null && digit->Type == NodeType.Text)
        {
            found.Add(new Found(Kind.Page, (nint)round, (nint)part));
            return;
        }

        // The Market Board's categories: an icon with nothing behind it.
        if (ImageIn(part, 3, 20) is var cell && cell != null && ImageIn(part, 2, 36) is var around && around != null && PartOf(around).Count == 19)
        {
            found.Add(new Found(Kind.Cell, (nint)cell, (nint)part, false, (nint)around));
            return;
        }

        // The Party Finder: a picture on top of a box with a number.
        var party = NodeLab.FindNode(&part->UldManager, 4);
        var shownParty = ImageIn(NodeLab.ComponentOf(party), 3, 32);
        if (shownParty != null && PartOf(shownParty).Count == PartyIcons.Length)
        {
            var box = NodeLab.FindNode(&part->UldManager, 6);
            if (box != null && box->Type == NodeType.NineGrid)
                found.Add(new Found(Kind.Field, (nint)box, (nint)part));
            var number = PartyIcons[((AtkImageNode*)shownParty)->PartId];
            found.Add(new Found(Kind.Picture, (nint)party, (nint)part, false, (nint)shownParty, (nint)ImageIn(part, 5, 36), (nint)ImageIn(part, 3, 36), 0,
                new TabPicture($"ui/icon/{number / 1000 * 1000:D6}/{number:D6}_hr1.tex", 0, 0, 64, 6)));
            return;
        }

        // A class icon (#3, or #5 in the Crafting Log) between a dark square and the golden frame of the selected one.
        var front = ImageIn(part, 2, 32);
        var back = ImageIn(part, 4, 32);
        if (back == null)
            back = ImageIn(part, 6, 32);
        if (front != null && back != null)
        {
            found.Add(new Found(Kind.Frame, (nint)back, (nint)part, false, (nint)front));
            return;
        }

        // The Journal: the picture is in a part of its own (#3), with the "1" or "2" of some.
        var group = NodeLab.FindNode(&part->UldManager, 3);
        var inside = NodeLab.ComponentOf(group);
        var picture = ImageIn(inside, 4, 36);
        if (picture != null && PartOf(picture) is { Width: 36, Count: 13 or 15 } journal) // 15: the Currency window
        {
            var number = NodeLab.FindNode(&inside->UldManager, 2);
            var small = number != null && number->Type == NodeType.Image && number->IsVisible() ? PartOf(number) : default;
            found.Add(new Found(Kind.Picture, (nint)group, (nint)part, false, (nint)picture, (nint)ImageIn(part, 4, 36), (nint)ImageIn(part, 2, 36), small.Width > 0 ? (nint)number : 0,
                new TabPicture("ui/uld/Journal_hr1.tex", journal.U * 2, journal.V * 2, 72, 10, small.Width > 0 ? (small.U * 2, small.V * 2, 32, 36) : default)));
            return;
        }

        // The Duty Finder: each picture is an icon of its own. Its "1" or "2" (#3) stays in front of ours.
        group = NodeLab.FindNode(&part->UldManager, 5);
        picture = ImageIn(NodeLab.ComponentOf(group), 3, 32);
        if (picture != null && PartOf(picture).Count is var many && (many == DutyIcons.Length || many == RaidIcons.Length))
        {
            var icon = (many == DutyIcons.Length ? DutyIcons : RaidIcons)[((AtkImageNode*)picture)->PartId];
            found.Add(new Found(Kind.Picture, (nint)group, (nint)part, false, (nint)picture, (nint)ImageIn(part, 6, 36), (nint)ImageIn(part, 4, 36), 0,
                new TabPicture($"ui/icon/{icon / 1000 * 1000:D6}/{icon:D6}_hr1.tex", 0, 0, 64, 6)));
            return;
        }

        // Teleport and Emotes: the picture #6 in a group #5, behind the frame #4 of the selected one.
        group = NodeLab.FindNode(&part->UldManager, 5);
        if (group != null && group->Type == NodeType.Res && ImageIn(part, 4, 36) is var golden && golden != null && PartOf(golden).Count == 11)
        {
            picture = ImageIn(part, 6, 32);
            TabPicture? shownHere = picture != null && PartOf(picture) is { Width: 32, Count: 23 } town ? new TabPicture("ui/uld/Teleport_hr1.tex", town.U * 2, town.V * 2, 64, 10) : null; // 6 cuts off the frame, 10 also its shine
            if (shownHere == null)
            {
                picture = ImageIn(part, 6, 36);
                shownHere = picture != null && PartOf(picture) is { Width: 36, Count: 5 } emote ? new TabPicture("ui/uld/EmoteCategory_hr1.tex", emote.U * 2, emote.V * 2, 72, 10) : null;
            }
            if (shownHere is { } known)
            {
                found.Add(new Found(Kind.Picture, (nint)group, (nint)part, false, (nint)picture, (nint)golden, 0, 0, known));
                return;
            }
        }

        // Mount speed: the same pictures (#4) as Teleport, in a group #3. Actions: pictures of their own, in a smaller tab.
        group = NodeLab.FindNode(&part->UldManager, 3);
        picture = ImageIn(part, 4, 32);
        var chosen = NodeLab.FindNode(&part->UldManager, 2);
        if (group != null && group->Type == NodeType.Res && picture != null && chosen != null)
        {
            TabPicture? shownHere = PartOf(picture) switch
            {
                { Width: 32, Count: 15 } area when ImageIn(part, 2, 36) != null && PartOf(chosen).Count == 11 => new TabPicture("ui/uld/Teleport_hr1.tex", area.U * 2, area.V * 2, 64, 10),
                { Width: 32, Count: 10 } kind when chosen->Type == NodeType.NineGrid => new TabPicture("ui/uld/MainCommandCategory_Icon_hr1.tex", kind.U * 2, kind.V * 2, 64, 10),
                _ => null,
            };
            if (shownHere is { } known)
            {
                found.Add(new Found(Kind.Picture, (nint)group, (nint)part, false, (nint)picture, (nint)chosen, 0, 0, known));
                return;
            }
        }

        // The classes of the PvP actions: an icon (#6) with a level beside it, on a dark square (#7).
        back = ImageIn(part, 7, 32);
        if (plates && back != null && NodeLab.FindNode(&part->UldManager, 5) is var gold && gold != null && gold->Type == NodeType.NineGrid)
        {
            found.Add(new Found(Kind.Frame, (nint)back, (nint)part, false, (nint)gold));
            return;
        }

        // Furniture: one sheet of its own. Before the next one: the same numbers.
        if (furniture && group != null && group->Type == NodeType.Res && ImageIn(part, 4, 36) is var kindOf && kindOf != null && PartOf(kindOf) is { Width: 36, Count: 8 } piece)
        {
            found.Add(new Found(Kind.Picture, (nint)group, (nint)part, false, (nint)kindOf, (nint)ImageIn(part, 2, 36), 0, 0,
                new TabPicture("ui/uld/HousingGoods_hr1.tex", piece.U * 2, piece.V * 2, 72, 10)));
            return;
        }

        // The rights of a Free Company's rank.
        picture = ImageIn(part, 4, 36);
        if (picture != null && PartOf(picture) is { Width: 36, Count: 8 } company)
            found.Add(new Found(Kind.Picture, (nint)picture, (nint)part, false, (nint)picture, (nint)ImageIn(part, 2, 36), 0, 0,
                new TabPicture("ui/uld/FreeCompany_hr1.tex", company.U * 2, company.V * 2, 72, 10)));
    }

    // The backgrounds of a part, front to back: the lowest number is in front.
    private static List<nint> Grids(AtkComponentBase* part)
    {
        var grids = new List<(uint Id, nint Node)>();
        for (var i = 0; i < part->UldManager.NodeListCount; i++)
        {
            var node = part->UldManager.NodeList[i];
            if (node != null && node->NodeId < MostNodeId && node->Type == NodeType.NineGrid)
                grids.Add((node->NodeId, (nint)node));
        }
        return grids.OrderBy(g => g.Id).Select(g => g.Node).ToList();
    }

    // The visible part of a square button of the strategy boards. The first five of the upper row are larger.
    private static TabPicture ToolAt(int u, int v) => v == 28 && u <= 176 ? new TabPicture(BoardSigns, u * 2 + 6, v * 2 + 6, 60, 0) : new TabPicture(BoardSigns, u * 2 + 10, v * 2 + 10, 52, 0);

    private void CollectButton(AtkComponentBase* part, WindowButtonLook look)
    {
        if (!look.Buttons)
            return;
        var second = NodeLab.FindNode(&part->UldManager, 2);
        var back = NodeLab.FindNode(&part->UldManager, 3);
        if (second == null)
            return;
        if (iconButtons && CollectIconButton(part))
            return;
        if (boards && ImageIn(part, 2, 36) is var tool && tool != null && PartOf(tool) is { Width: 36, V: 28 or 64, Count: >= 20 } sign)
        {
            found.Add(new Found(Kind.Tool, (nint)tool, (nint)part, Picture: ToolAt(sign.U, sign.V)));
            return;
        }
        // Saving a shared board: a colored sign (#2, stays the game's) on a plate of its own (#3). Side 0: our plate without a sign.
        if (boards && ImageIn(part, 3, 36) is var under && under != null && ImageIn(part, 2, 28) != null)
        {
            found.Add(new Found(Kind.Tool, (nint)under, (nint)part, Picture: new TabPicture(BoardSigns, 0, 0, 0, 0)));
            return;
        }
        if (singleLights && back != null && back->Type == NodeType.NineGrid && back->Height == 20)
        {
            if (look.Menus && back->IsVisible())
                found.Add(new Found(Kind.Highlight, (nint)back, (nint)part, true)); // a button that is a line of text
            return;
        }
        // The two of Configuration Sharing: three backgrounds on top of each other.
        if (second->Type == NodeType.Text && back != null && back->Type == NodeType.NineGrid && back->Height == 56 && Grids(part) is [var glow, var middle, var last])
        {
            found.Add(new Found(Kind.Button, last, (nint)part, false, glow, middle));
            return;
        }
        if (second->Type == NodeType.Image && IsPageArrow(second))
        {
            found.Add(new Found(Kind.Turn, (nint)second, (nint)part));
            return;
        }
        // PvP actions: the sign and the text are in front of #5.
        if (plates && second->Type == NodeType.Res && NodeLab.FindNode(&part->UldManager, 5) is var wide && wide != null && wide->Type == NodeType.NineGrid && wide->Height == 28)
        {
            found.Add(new Found(Kind.Button, (nint)wide, (nint)part));
            return;
        }
        // Duty Finder Settings: a row with an icon (#4), its name (#5) and on or off (#3), in front of three backgrounds. Those stay.
        if (second->Type == NodeType.Res && back != null && back->Type == NodeType.Image && back->Width == 28 && back->Height == 24
            && Grids(part) is [var shine, var nearer, var furthest] && ((AtkResNode*)furthest)->Height == 32 && ((AtkResNode*)furthest)->ParentNode == second)
        {
            found.Add(new Found(Kind.Button, furthest, (nint)part, false, shine, nearer));
            return;
        }
        // A long one: a background and a text or picture. A round one: one picture out of the sheet of 24 and more.
        if (second->Type is NodeType.Text or NodeType.Image && back != null && back->Type == NodeType.NineGrid && back->Height is 28 or 36)
            found.Add(new Found(Kind.Button, (nint)back, (nint)part));
        else if (RoundIn(part) is var round && round != null)
            found.Add(new Found(Kind.Round, (nint)round, (nint)part));
        // The golden globe in title bars: only the plate behind it.
        else if (second->Type == NodeType.Image && NodeLab.FindNode(&part->UldManager, 4) is var plate && plate != null && plate->Type == NodeType.Image && plate->Width == 64 && plate->Height == 28)
            found.Add(new Found(Kind.Button, (nint)plate, (nint)part));
        else if (second->Type == NodeType.NineGrid && second->Height is >= 28 and <= 35 && Grids(part) is var grids && (grids.Count is 3 or 4 || (dyeing && grids.Count == 2)))
            for (var i = 1; i < grids.Count; i++)
                found.Add(new Found(Kind.Half, grids[i], (nint)part, false, (nint)second)); // #2 = the frame around both
        // The Fish Guide's: the same in a group, with a small mark (#5) on it.
        else if (second->Type == NodeType.Res && NodeLab.FindNode(&part->UldManager, 6) is var rim && rim != null && rim->Type == NodeType.NineGrid && rim->Height == 35
            && Grids(part) is { Count: 3 } sides && sides[0] == (nint)rim)
            for (var i = 1; i < sides.Count; i++)
                found.Add(new Found(Kind.Half, sides[i], (nint)part, false, (nint)rim));
    }

    // The same light triangle to the left in three sheets: active help, Crafting Log, Party Finder and fellowships.
    private static bool IsPageArrow(AtkResNode* node)
        => node->Width == 36 && node->Height == 26 && PartOf(node) is { Width: 36 } shown && (shown.U, shown.V) is (152, 65) or (0, 36);

    // Buttons that are an icon (40x40 at 2, 3) with a frame around it and a light under the mouse. Behind: what our plate goes behind.
    // The chocobo's skills and what it wears, fish in the guide, fish in the log, glamour plates.
    private static readonly (uint Behind, uint Frame, uint Light, int Frames)[] IconButtons = [(8, 7, 3, 4), (8, 6, 3, 4), (8, 7, 6, 2), (7, 3, 2, 2), (9, 8, 6, 3)];

    private bool CollectIconButton(AtkComponentBase* part)
    {
        foreach (var (behindId, frameId, lightId, frames) in IconButtons)
        {
            var behind = NodeLab.FindNode(&part->UldManager, behindId);
            var frame = ImageIn(part, frameId, 48);
            if (behind == null || behind->Type == NodeType.Collision || frame == null || PartOf(frame).Count != frames)
                continue;
            found.Add(new Found(Kind.Icon, (nint)behind, (nint)part, false, (nint)frame, (nint)ImageIn(part, lightId, 72)));
            return true;
        }
        return false;
    }

    // The box #4 and the golden square #3 that fills it.
    private void CollectCheck(AtkComponentBase* part)
    {
        var box = NodeLab.FindNode(&part->UldManager, 4);
        var check = NodeLab.FindNode(&part->UldManager, 3);
        if (box != null && check != null && box->Type == NodeType.Image && check->Type == NodeType.Image && box->Width == 16 && check->Width == 16)
            found.Add(new Found(Kind.Check, (nint)box, (nint)part, false, (nint)check));
        // Without a text, in the lines of the Duty Finder: #3 and #2.
        else if ((box == null || box->Type == NodeType.Collision) && ImageIn(part, 3, 16) is var bare && bare != null && ImageIn(part, 2, 16) is var mark && mark != null)
            found.Add(new Found(Kind.Check, (nint)bare, (nint)part, false, (nint)mark));
        // Round ones that stay on: a golden ring around them (Character window).
        else if (ImageIn(part, 3, 24) is var sign && sign != null && IsSmallSign(PartOf(sign)) && ImageIn(part, 2, 28) is var ring && ring != null)
            found.Add(new Found(Kind.Round, (nint)sign, (nint)part, false, (nint)ring));
        // Mirror an object of a strategy board: a glow (#2) while it is on.
        else if (boards && ImageIn(part, 3, 36) is var flip && flip != null && PartOf(flip) is { Width: 36, V: 28 or 64 } side2 && NodeLab.FindNode(&part->UldManager, 2) is var glow2 && glow2 != null && glow2->Type == NodeType.NineGrid)
            found.Add(new Found(Kind.Tool, (nint)flip, (nint)part, false, (nint)glow2, Picture: ToolAt(side2.U, side2.V)));
        // The editor of strategy boards: the grid and the like, with a ring (#2) while it is on. In its layers: the eye.
        else if (boards && ImageIn(part, 3, 28) is var way && way != null && SheetOf(PartOf(way)) != null && ImageIn(part, 2, 32) is var ring3 && ring3 != null)
            found.Add(new Found(Kind.Round, (nint)way, (nint)part, false, (nint)ring3));
        else if (boards && ImageIn(part, 2, 28) is var eye && eye != null && PartOf(eye) is { Width: 28, Count: 4 } seen && seen.U % 28 == 0 && seen.V % 28 == 0)
            found.Add(new Found(Kind.Round, (nint)eye, (nint)part));
        // Languages: a letter (#3) on a square (#4), with a golden ring (#2) while it is on.
        else if (ImageIn(part, 4, 32) is var square && square != null && ImageIn(part, 2, 36) is var golden && golden != null
            && check != null && check->Type == NodeType.Image && check->Width == 16 && check->Height == 20)
            found.Add(new Found(Kind.Toggle, (nint)square, (nint)part, false, (nint)golden));
        // The same with a small number (#2) on it: the dye window's.
        else if (dyeing && ImageIn(part, 4, 24) is var numbered && numbered != null && IsSmallSign(PartOf(numbered)) && ImageIn(part, 3, 28) is var ring2 && ring2 != null)
            found.Add(new Found(Kind.Round, (nint)numbered, (nint)part, false, (nint)ring2));
        else if (RoundIn(part) is var round && round != null)
            found.Add(new Found(Kind.Round, (nint)round, (nint)part));
    }

    // #2 = the closed menu, #3 = the list that opens.
    private void CollectMenu(AtkComponentBase* part, WindowButtonLook look, int depth)
    {
        var head = NodeLab.ComponentOf(NodeLab.FindNode(&part->UldManager, 2));
        if (head != null)
        {
            // The game's list here: click area, background, text, arrow. AutoRetainer takes the third for the text (expert delivery), so
            // our plate comes after the text and lies over it.
            var words = look.Menus && Grids(head) is [var only] ? TextAfter(head, only) : null;
            if (look.Menus && Grids(head) is [var back])
                found.Add(new Found(Kind.Head, back, (nint)head, Front: (nint)words));
            else if (look.Menus && RoundIn(head) is var round && round != null) // the small sort menu of the titles
                found.Add(new Found(Kind.Round, (nint)round, (nint)head));
            Collect(&head->UldManager, (nint)head, look, false, depth + 1);
            if (words != null)
            {
                var at = found.FindLastIndex(f => f.Node == (nint)words);
                if (at >= 0)
                    found[at] = found[at] with { Covered = true };
                else if (IsShownInPart(words))
                    found.Add(new Found(Kind.Text, (nint)words, (nint)head, Covered: true, Plain: true));
            }
        }
        var listNode = NodeLab.FindNode(&part->UldManager, 3);
        var list = NodeLab.ComponentOf(listNode);
        if (list == null || !listNode->IsVisible())
            return;
        if (look.Menus && Grids(list) is [var behind])
            found.Add(new Found(Kind.MenuBack, behind, (nint)list));
        Collect(&list->UldManager, (nint)list, look, true, depth + 1);
    }

    // The text right after this piece in the list of a part. Null: something else is there.
    private static AtkResNode* TextAfter(AtkComponentBase* part, nint piece)
    {
        for (var i = 0; i < part->UldManager.NodeListCount - 1; i++)
        {
            if ((nint)part->UldManager.NodeList[i] != piece)
                continue;
            var next = part->UldManager.NodeList[i + 1];
            return next != null && next->Type == NodeType.Text && next->NodeId < MostNodeId && next->ParentNode == ((AtkResNode*)piece)->ParentNode ? next : null;
        }
        return null;
    }

    // A line has two highlights (picked, under the mouse); the lines of a shop also a background of their own behind those,
    // which stays the game's.
    private void CollectLine(AtkComponentBase* part, WindowButtonLook look)
    {
        if (!look.Menus)
            return;
        var grids = Grids(part);
        // Emotes: the frame around the icon, higher than the line itself.
        grids.RemoveAll(g => ((AtkResNode*)g)->Height > part->OwnerNode->AtkResNode.Height && ((AtkResNode*)g)->Width < part->OwnerNode->AtkResNode.Width / 2);
        if (plates)
            grids.RemoveAll(g => IsPlate((AtkResNode*)g));
        if (boards) // the branches between a folder and what is in it
            grids.RemoveAll(g => ((AtkResNode*)g)->Width < 100);
        if (deepLines) // not the plate around an activity, which is in front of them
            grids.RemoveAll(g => ((AtkResNode*)g)->Width < part->OwnerNode->AtkResNode.Width);
        if (boards && grids.Count == 1 && ((AtkResNode*)grids[0])->Width == 52 && ImageIn(part, 3, 44) != null)
        {
            if (((AtkResNode*)grids[0])->IsVisible() && look.SelectedCorners.Show && look.HoverCorners.Show)
                found.Add(new Found(Kind.Lit, grids[0], (nint)part, true));
            return;
        }
        for (var i = 0; i < Math.Min(2, grids.Count); i++)
            if ((grids.Count is 2 or 3 || deepLines || (singleLights && !IsBrightBar((AtkResNode*)grids[i]))) && ((AtkResNode*)grids[i])->IsVisible() && ((AtkResNode*)grids[i])->Height >= 16) // lower: a bar (Reputation)
                found.Add(new Found(Kind.Highlight, grids[i], (nint)part, true));
    }

    // The gray bar with a round arrow (ListItemB): the logs, the Journal, the Duty Finder.
    private bool CollectHeading(AtkComponentBase* part)
    {
        var arrow = ImageIn(part, 2, 24);
        if (arrow == null || PartOf(arrow) is not (0 or 24, 0, 24, 3) || Grids(part) is not [var bar] || ((AtkResNode*)bar)->Height != 28)
            return false;
        found.Add(new Found(Kind.Heading, bar, (nint)part, true, (nint)arrow));
        return true;
    }

    // ---------- Buttons ----------

    private static void Attach(OwnPiece piece, AtkResNode* target)
    {
        piece.IsVisible = false;
        piece.AttachNode(target, NodePosition.AfterTarget);
    }

    // In the window itself: then Part is the window.
    private static bool IsInNoPart(Found item) => item.Kind == Kind.Picked || item is { Kind: Kind.Section or Kind.Shape, Line: false };

    // The place of each kind inside the game's piece (some of those have a shadow or overlap), in its own units.
    private static (Vector2 Corner, Vector2 Size) PlaceOf(Found item, AtkResNode* node)
    {
        var part = IsInNoPart(item) ? null : ((AtkComponentBase*)item.Part)->OwnerNode;
        var whole = part == null ? new Vector2(node->Width, node->Height) : new Vector2(part->AtkResNode.Width, part->AtkResNode.Height);
        var corner = new Vector2(node->ScaleX < 0f ? node->X - node->Width : node->X, node->Y); // mirrored: to the left of its place
        return item.Kind switch
        {
            Kind.Tab when whole.Y >= 28f => (new Vector2(2f, 3f), whole - new Vector2(4f, 6f)),     // Free Company: on top of each other, 25 apart
            Kind.Tab => (new Vector2(6f, 1f), whole - new Vector2(12f, 2f)),                       // like the bags' tabs: room for the brackets
            Kind.Field => (corner + new Vector2(1f), new Vector2(node->Width - 2f, node->Height - 2f)),
            Kind.Step => (corner + new Vector2(4f, 2f), new Vector2(20f, 22f)),
            Kind.Button when node->Height == 36 => (new Vector2(3f, 4f), new Vector2(whole.X - 6f, 28f)),
            Kind.Button when node->Height == 32 => (new Vector2(3f), whole - new Vector2(6f)),
            Kind.Toggle => (corner + new Vector2(2f), new Vector2(28f)), // they are 34 apart
            Kind.Button when node->Height == 56 => (new Vector2(4f, 4f), whole - new Vector2(8f, 8f)),
            Kind.Key => (new Vector2(8f, 5f), new Vector2(196f, 22f)), // the visible part of the game's box, cut in two
            Kind.Track => (corner, new Vector2(((AtkResNode*)item.Other)->Width, 8f)), // the bar's length, not that of its colored part
            Kind.Knob => (corner + new Vector2(2f, 0f), new Vector2(10f, 14f)),
            Kind.Turn => (corner + new Vector2(7f, 2f), new Vector2(22f)),
            Kind.Button => (new Vector2(3f, 2f), new Vector2(whole.X - 6f, 22f)),
            Kind.Page => (PageCorner((AtkComponentBase*)item.Part), new Vector2(20f, 22f)), // they are 22 apart
            Kind.Heading => (corner + new Vector2(3f, 1f), new Vector2(node->Width - 6f, 26f)),
            Kind.Preview => (corner + new Vector2(4f, 3f), new Vector2(node->Width - 8f, node->Height - 8f)), // the picture in it
            Kind.Frame when whole.X == 52f => (new Vector2(2f, 2f), new Vector2(28f)),
            Kind.Frame => (new Vector2(2f, 4f), new Vector2(28f)),                                  // where the class icon is
            Kind.Picture when whole.X == 32f => (new Vector2(3f, 1f), new Vector2(26f)),           // the tabs of the actions are 28 apart
            Kind.Plate => (corner + new Vector2(2f), new Vector2(node->Width - 4f, node->Height - 4f)),
            Kind.Picture => (new Vector2(3f), new Vector2(30f)),
            Kind.Half => (corner + new Vector2(1f, 0f), new Vector2(node->Width - 2f, node->Height - 1f)),
            Kind.Tool when item.Picture.Side == 60 => (corner + new Vector2(3f), new Vector2(30f)),
            Kind.Tool => (corner + new Vector2(5f), new Vector2(26f)),
            Kind.Lit => (corner + new Vector2(4f), new Vector2(node->Width - 8f, node->Height - 8f)), // the icon behind it
            Kind.Round when node->Width == 32 => (corner + new Vector2(3f), new Vector2(26f)),
            Kind.Round => (corner + new Vector2((node->Width - 22f) / 2f), new Vector2(22f)),
            Kind.Section => (corner + new Vector2(0f, 2f), new Vector2(node->Width - 4f, node->Height - 4f)),
            Kind.Cell => (corner + new Vector2(-2f), new Vector2(24f)), // they are 27 and 25 apart
            Kind.Check or Kind.Dot => (corner + new Vector2(1f), new Vector2(14f)),
            Kind.Head => (corner + new Vector2(2f, 1f), new Vector2(node->Width - 4f, node->Height - 2f)),
            Kind.MenuBack => (corner + new Vector2(5f, 2f), new Vector2(node->Width - 10f, node->Height - 10f)), // ListB, as in ClickMenuSkin
            _ => (corner, new Vector2(node->Width, node->Height)),
        };
    }

    // Around the middle of the sign of the star and "all" (#2, 22 wide), or of the place of a number.
    private static Vector2 PageCorner(AtkComponentBase* part)
    {
        var sign = NodeLab.FindNode(&part->UldManager, 2);
        return new Vector2(sign != null && sign->Type == NodeType.Image && sign->Width == 22 ? sign->X + 1f : 3f, 1f);
    }

    // False: the place on screen is not known yet, or the sign is not ready.
    private bool UpdatePlate(Entry entry, Found item, WindowButtonLook look)
    {
        var node = (AtkResNode*)item.Node;
        var parent = node->ParentNode;
        if (parent == null)
            return false;
        var scale = new Vector2(parent->Transform.M11, parent->Transform.M22);
        var (corner, size) = PlaceOf(item, node);
        if (!(scale.X > 0.1f && scale.X < 20f && scale.Y > 0.1f && scale.Y < 20f) || size.X < 6f || size.Y < 6f)
            return false;
        var screen = new Vector2(parent->ScreenX, parent->ScreenY);
        var (position, box, w, h) = BagSkin.Pixels(screen, scale, corner, size);

        JobSigns? round = null;
        var place = (U: 0, V: 0, Side: 0, Sheet: (string?)null);
        if (item.Kind is Kind.Icon or Kind.Picked or Kind.Square or Kind.Rim) // whole pixels around the icon, like the slots of the bags
        {
            var width = Math.Clamp(look.Border, 0, 6);
            var slot = item.Kind == Kind.Picked ? screen + new Vector2(node->X + 14f, node->Y + 12f) * scale : screen;
            if (item.Kind == Kind.Rim && IconIn((AtkComponentBase*)item.Part) is var picture && picture != null) // the frame is in a group 2 further left
                slot = new Vector2(picture->ParentNode->ScreenX, picture->ParentNode->ScreenY);
            var (left, top, pixels) = HotbarReskin.PixelsAround(slot.X, slot.Y, scale, width);
            (position, box, w, h) = (new Vector2(left - screen.X, top - screen.Y) / scale, new Vector2(pixels.W, pixels.H) / scale, pixels.W, pixels.H);
        }

        if (item.Kind == Kind.Round && item.Map is not (MapSign.ZoomIn or MapSign.ZoomOut))
        {
            place = item.Map == MapSign.Sheet ? (PartOf(node).U, PartOf(node).V, 28, null) : SignOf(node);
            if (place.Side == 0)
                return false;
            var known = item.Map == MapSign.Sheet ? mapSigns : signs;
            if (!known.TryGetValue(place, out var task))
                known[place] = task = Task.Run(() => item.Map == MapSign.Sheet ? MapSkin.ReadSign(place.U, place.V) : place.Sheet != null ? ChatSkin.ReadSign((place.U, place.V), place.Side, place.Sheet) : ChatSkin.ReadSign((place.U, place.V), place.Side));
            if (!task.IsCompletedSuccessfully)
            {
                if (task.IsFaulted)
                    LogOnce(task.Exception!, "ButtonSkin: a button's sign could not be made.");
                return false;
            }
            round = task.Result;
        }

        if (entry.Plate == null)
        {
            if (item.Kind is Kind.Icon or Kind.Rim && newIcons-- <= 0)
                return false; // the game's a little longer
            AtkResNode* behind = null;
            if (item.Kind is Kind.Cell or Kind.Icon && !FindBehind((AtkComponentBase*)item.Part, node, out behind))
                return false;
            entry.Plate = NewPiece(); // first, so it is cleaned up if attaching fails
            if (item.Kind is Kind.Cell or Kind.Icon)
            {
                entry.Plate.IsVisible = false;
                if (behind != null)
                    entry.Plate.AttachNode(behind, NodePosition.AfterTarget);
                else
                    entry.Plate.AttachNode(node, NodePosition.BeforeTarget); // nothing is behind it
            }
            else
            {
                Attach(entry.Plate, item.Front != 0 ? (AtkResNode*)item.Front : node);
            }
        }
        var border = Math.Clamp(look.Border, 0, 6);
        if (item.Kind is Kind.Picked or Kind.Lit)
            border = 0;
        var edge = look.BorderColor;
        var fill = item.Kind is Kind.Picked or Kind.Lit or Kind.Preview or Kind.Rim ? Vector4.Zero : look.Color; // only its brackets or border are seen
        if (item.Kind == Kind.Heading)
        {
            var scenario = plugin.Configuration.ReskinScenario;
            var line = ((AtkComponentBase*)item.Part)->OwnerNode;
            border = Math.Clamp(scenario.Border, 0, 4);
            edge = scenario.LineColor;
            fill = line != null && SkinBoxes.IsOver((AtkResNode*)line) ? scenario.HoverColor : scenario.TitleColor;
        }
        else if (item.Kind == Kind.Knob)
        {
            fill = look.SignColor;
        }
        else if (item.Kind == Kind.Preview)
        {
            border = Math.Clamp(plugin.Configuration.ReskinWindows.Border, 1, item.Line ? 3 : 10); // in a list: 4 to the next one
            edge = plugin.Configuration.ReskinWindows.BorderColor;
            (position, box, w, h) = (position - new Vector2(border) / scale, box + new Vector2(2f * border) / scale, w + 2 * border, h + 2 * border);
        }
        var wanted = (w, h, border, fill, edge, item.Picture, look.SignColor);
        if (!wanted.Equals(entry.PlateShown))
        {
            var drawn = item.Kind == Kind.Tool || (item.Kind == Kind.Picture && item.Picture.File == BoardSigns) ? PictureTabs.DrawTool(item.Picture, w, h, border, look.BorderColor, look.Color, look.SignColor) : item.Kind == Kind.Shape ? PictureTabs.DrawShape(item.Picture, w, h) : item.Kind == Kind.Picture ? DrawPicture(item.Picture, w, h, border, look) : HotbarReskin.DrawSlot(w, h, border, edge, fill);
            if (drawn == null)
            {
                entry.Plate.IsVisible = false;
                return false;
            }
            entry.Plate.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(w, h), drawn, "N'yar'pit button"));
            entry.Plate.TextureSize = new Vector2(w, h);
            entry.PlateShown = wanted;
        }
        Fit(entry.Plate, position, box, w, h);
        if (item.Kind is Kind.Tab or Kind.Button or Kind.Round or Kind.Check or Kind.Step or Kind.Frame or Kind.Picture or Kind.Cell or Kind.Dot or Kind.Page or Kind.Square or Kind.Track or Kind.Knob or Kind.Turn or Kind.Plate or Kind.Shape or Kind.Toggle or Kind.Tool)
            HotbarReskin.CopyColors(node, entry.Plate); // darker while it cannot be used
        entry.Plate.Alpha = 1f;
        entry.Plate.IsVisible = true;

        if (item.Kind == Kind.Rim)
            UpdateActionIcon(entry, (AtkComponentBase*)item.Part);
        if (item.Kind == Kind.Icon)
            UpdateShade(entry, (AtkResNode*)item.Other);
        if (item.Kind == Kind.Heading)
            UpdateArrow(entry, (AtkResNode*)item.Other, position, scale, border, h);
        if (item.Kind == Kind.Turn)
            UpdateTurn(entry, node, look, position, scale, w, h);
        if (item.Kind == Kind.Track)
            UpdateTrack(entry, item, look, position, box, scale, border);
        if (item.Kind is Kind.Round or Kind.Check or Kind.Step or Kind.Dot)
            UpdateSign(entry, item, look, round, place, node, position, scale, w, h);

        var lit = item.Kind == Kind.Key && IsLit(item) && !SkinBoxes.IsOver((AtkResNode*)((AtkComponentBase*)item.Part)->OwnerNode);
        var selected = item.Kind == Kind.Picked || lit || (item.Kind is Kind.Tab or Kind.Page or Kind.Frame or Kind.Picture or Kind.Cell ? ((AtkComponentRadioButton*)item.Part)->IsSelected
            : item.Kind == Kind.Half ? IsLightHalf((AtkNineGridNode*)node)
            : item.Kind is Kind.Round or Kind.Toggle or Kind.Tool && item.Other != 0 && ((AtkComponentCheckBox*)item.Part)->IsChecked);
        var owner = IsInNoPart(item) ? null : item.Kind == Kind.Rim && item.Goal != 0 ? (AtkComponentNode*)item.Goal : ((AtkComponentBase*)item.Part)->OwnerNode;
        var hovered = item.Kind is Kind.Tab or Kind.Button or Kind.Round or Kind.Check or Kind.Step or Kind.Head or Kind.Frame or Kind.Picture or Kind.Cell or Kind.Dot or Kind.Page or Kind.Icon or Kind.Square or Kind.Key or Kind.Turn or Kind.Rim or Kind.Toggle or Kind.Tool or Kind.Lit && owner != null && SkinBoxes.IsOver((AtkResNode*)owner);
        selected |= item.Kind == Kind.Lit && !hovered; // the game shows its glow: one of the two
        var corners = selected ? look.SelectedCorners : look.HoverCorners;
        if (corners.Show && (selected || hovered))
        {
            entry.Corners ??= new CornerPieces((AtkResNode*)entry.Plate.Node); // not the game's piece: if that is a part, they would go inside it
            entry.Corners.Layout(position, box.X / w, Vector2.Zero, new Vector2(w, h), selected, corners);
        }
        else
        {
            entry.Corners?.Hide();
        }
        return true;
    }

    // The piece right behind this one in the same group. Null: there is none. False: the links are not right, add nothing.
    // NextSiblingNode cannot be trusted: for some groups the game's layout files name the group's own child there. Putting a piece
    // between those two made a circle, and the game crashed counting its pieces (the chocobo's gear page, 2026-12-18).
    private static bool FindBehind(AtkComponentBase* part, AtkResNode* node, out AtkResNode* behind)
    {
        behind = null;
        for (var i = 0; i < part->UldManager.NodeListCount; i++)
        {
            var other = part->UldManager.NodeList[i];
            if (other != null && other != node && other->ParentNode == node->ParentNode && other->PrevSiblingNode == node)
            {
                behind = other;
                return true;
            }
        }
        return node->NextSiblingNode == null && node->ParentNode != null && node->ParentNode->ChildNode == node;
    }

    // The picture of an action, square like in the bags and with their zoom. Until it is loaded the game's is seen.
    private void UpdateActionIcon(Entry entry, AtkComponentBase* part)
    {
        var icon = IconIn(part);
        var cut = plugin.HotbarReskin.CutOf(BagWindows.NumberOf(BagWindows.Signs));
        if (icon != null && cut.Size != new Vector2(40f)
            && HotbarReskin.PutIcon(ref entry.Icon, ref entry.IconShown, ref entry.IconCut, ref entry.IconShared, (AtkImageNode*)icon, part, cut))
            actionIcons.Add((nint)icon);
        else if (entry.Icon is { Gone: false })
            entry.Icon.IsVisible = false;
    }

    // The frame of a skill that is not learned yet also makes it darker (picture at 360, 0): so do we.
    private static void UpdateShade(Entry entry, AtkResNode* frame)
    {
        var shows = frame != null && frame->IsVisible() && PartOf(frame) is (360, 0, 48, 4);
        if (entry.Sign == null)
        {
            if (!shows)
                return;
            entry.Sign = NewPiece();
            Attach(entry.Sign, frame);
        }
        if (shows)
            Look(entry.Sign, new Vector2(2f, 3f), new Vector2(40f), 1f, new Vector4(0f, 0f, 0f, 0.5f * frame->Color.A / 255f));
        entry.Sign.IsVisible = shows;
    }

    // The game's picture points to the left; mirrored for the next page.
    private static void UpdateTurn(Entry entry, AtkResNode* node, WindowButtonLook look, Vector2 position, Vector2 scale, int w, int h)
    {
        if (entry.Sign == null)
        {
            entry.Sign = NewPiece();
            Attach(entry.Sign, (AtkResNode*)entry.Plate!.Node);
        }
        var side = Math.Max(6, (int)MathF.Round(h * 0.6f));
        if (side % 2 != h % 2)
            side++;
        var wanted = (side, Left: (((AtkImageNode*)node)->Flags & ImageNodeFlags.FlipH) == 0, look.SignColor);
        if (!wanted.Equals(entry.SignShown))
        {
            var drawn = ScenarioWindow.DrawArrow(side, false, look.SignColor);
            if (wanted.Left)
            {
                var dots = MemoryMarshal.Cast<byte, uint>(drawn.AsSpan());
                for (var row = 0; row < side; row++)
                    dots.Slice(row * side, side).Reverse();
            }
            entry.Sign.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(side, side), drawn, "N'yar'pit arrow"));
            entry.Sign.TextureSize = new Vector2(side, side);
            entry.SignShown = wanted;
        }
        Fit(entry.Sign, position + new Vector2((w - side) / 2, (h - side) / 2) / scale, new Vector2(side, side) / scale, side, side);
        HotbarReskin.CopyColors(node, entry.Sign);
        entry.Sign.Alpha = 1f;
        entry.Sign.IsVisible = true;
    }

    // The part of a slider's bar on the left of its knob.
    private static void UpdateTrack(Entry entry, Found item, WindowButtonLook look, Vector2 position, Vector2 box, Vector2 scale, int border)
    {
        if (entry.Sign == null)
        {
            entry.Sign = NewPiece();
            Attach(entry.Sign, (AtkResNode*)entry.Plate!.Node);
        }
        var knob = (AtkResNode*)item.Goal;
        var inset = new Vector2(border) / scale;
        var length = Math.Min(knob->X + knob->Width / 2f - position.X, box.X) - 2f * inset.X;
        var height = box.Y - 2f * inset.Y;
        entry.Sign.IsVisible = length > 0f && height > 0f;
        if (entry.Sign.IsVisible)
            Look(entry.Sign, position + inset, new Vector2(length, height), 1f, look.CheckColor);
    }

    // The same arrow as in our main scenario window. The game's picture at 24, 0 points down: open.
    private void UpdateArrow(Entry entry, AtkResNode* arrow, Vector2 position, Vector2 scale, int border, int h)
    {
        if (entry.Sign == null)
        {
            entry.Sign = NewPiece();
            Attach(entry.Sign, (AtkResNode*)entry.Plate!.Node);
        }
        var side = Math.Max(6, (int)MathF.Round(10f * scale.Y));
        var wanted = (side, PartOf(arrow).U == 24, plugin.Configuration.ReskinScenario.SignColor);
        if (!wanted.Equals(entry.SignShown))
        {
            var drawn = ScenarioWindow.DrawArrow(wanted.side, wanted.Item2, wanted.SignColor);
            entry.Sign.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(side, side), drawn, "N'yar'pit arrow"));
            entry.Sign.TextureSize = new Vector2(side, side);
            entry.SignShown = wanted;
        }
        Fit(entry.Sign, position + new Vector2(border + side / 2 + 2, (h - side) / 2) / scale, new Vector2(side, side) / scale, side, side);
        entry.Sign.Alpha = 1f;
        entry.Sign.IsVisible = true;
    }

    // The light pictures of a button that switches: left and right are in the second row of the sheet, the middle one beside them.
    private static bool IsLightHalf(AtkNineGridNode* node)
    {
        if (node->PartsList == null || node->PartsList->Parts == null || node->PartId >= node->PartsList->PartCount)
            return false;
        var shown = node->PartsList->Parts[node->PartId];
        return shown.V == 32 || shown is { U: 150, V: 40 };
    }

    // Null: not ready yet, or it cannot be made (then the game's stays).
    private byte[]? DrawPicture(TabPicture picture, int w, int h, int border, WindowButtonLook look)
    {
        try
        {
            return PictureTabs.Draw(picture, w, h, border, look.BorderColor, look.Color);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ButtonSkin: a tab's picture could not be made.");
            return null;
        }
    }

    // The sign of a round button, + or -, or the check in a box.
    private static void UpdateSign(Entry entry, Found item, WindowButtonLook look, JobSigns? round, (int U, int V, int Side, string? Sheet) place, AtkResNode* node, Vector2 position, Vector2 scale, int w, int h)
    {
        if (entry.Sign == null)
        {
            entry.Sign = NewPiece();
            Attach(entry.Sign, (AtkResNode*)entry.Plate!.Node);
        }
        if ((item.Kind == Kind.Check && !((AtkComponentCheckBox*)item.Part)->IsChecked) || (item.Kind == Kind.Dot && !((AtkComponentRadioButton*)item.Part)->IsSelected))
        {
            entry.Sign.IsVisible = false;
            return;
        }
        var side = Math.Max(6, (int)MathF.Round(Math.Min(w, h) * (item.Kind == Kind.Dot ? 0.5f : 0.8f)));
        if (side % 2 != h % 2)
            side++; // exactly in the middle
        var color = item.Kind is Kind.Check or Kind.Dot ? look.CheckColor : look.SignColor;
        var image = (AtkImageNode*)node;
        var mirrored = item.Kind == Kind.Round && (image->Flags & ImageNodeFlags.FlipH) != 0 != node->ScaleX < 0f; // the arrow to the left is the one to the right
        var isStep = item.Kind == Kind.Step || item.Map is MapSign.ZoomIn or MapSign.ZoomOut;
        var step = item.Map == MapSign.ZoomIn || (item.Map != MapSign.ZoomOut && image->PartId == 1) ? MinimapButton.ZoomIn : MinimapButton.ZoomOut; // picture 1 of the game's two is +
        var wanted = (place, side, color, mirrored, isStep ? step : default);
        if (!wanted.Equals(entry.SignShown))
        {
            var drawn = isStep ? MinimapIcons.DrawButton(step, side, 0, 0, color, Vector4.Zero, Vector4.Zero)
                : item.Kind == Kind.Dot ? HotbarReskin.DrawSlot(side, side, 0, color, color) // a filled square
                : round == null ? MenuSigns.Draw(MenuSigns.Check, side, color) : round.Draw(JobIconStyle.Sign, side, side, 0, color);
            if (mirrored)
            {
                var dots = MemoryMarshal.Cast<byte, uint>(drawn.AsSpan());
                for (var row = 0; row < side; row++)
                    dots.Slice(row * side, side).Reverse();
            }
            entry.Sign.LoadTexture(Plugin.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(side, side), drawn, "N'yar'pit sign"));
            entry.Sign.TextureSize = new Vector2(side, side);
            entry.SignShown = wanted;
        }
        Fit(entry.Sign, position + new Vector2((w - side) / 2, (h - side) / 2) / scale, new Vector2(side, side) / scale, side, side);
        HotbarReskin.CopyColors(node, entry.Sign);
        entry.Sign.Alpha = 1f;
        entry.Sign.IsVisible = true;
    }

    // A flat line, shown exactly as much as the game shows its own.
    private static bool UpdateHighlight(Entry entry, AtkResNode* node, WindowButtonLook look)
    {
        if (entry.Plate == null)
        {
            entry.Plate = NewPiece();
            Attach(entry.Plate, node);
        }
        Look(entry.Plate, new Vector2(node->X, node->Y), new Vector2(node->Width, node->Height), 1f, look.LineColor with { W = look.LineColor.W * node->Color.A / 255f });
        entry.Plate.IsVisible = true;
        return true;
    }

    // ---------- Texts ----------

    // A dark text our fonts cannot show (several colors, signs) would be lost on our dark background: the same again in the game's
    // font, in our light color. done: ours is there already. Returns whether the game's text is replaced.
    private bool UpdateCopy(Entry entry, AtkTextNode* text, WindowButtonLook look, Found item, bool done)
    {
        var node = &text->AtkResNode;
        var raw = text->NodeText.AsSpan();
        var isDark = IsDark(SkinBoxes.ColorOf(text));
        if (done || raw.Length == 0 || (!item.Covered && (!darkWindow || item.Color != null || !isDark)))
        {
            entry.Copy?.Hide();
            return done;
        }
        entry.Text?.Hide();
        foreach (var more in entry.MoreTexts)
            more.Hide();
        if (entry.Copy == null)
        {
            entry.Copy = NewText(); // first, so it is cleaned up if attaching fails
            entry.Copy.AttachNode(node, item.Covered ? NodePosition.AfterAllSiblings : NodePosition.AfterTarget);
        }
        if (entry.CopyShown == null || !raw.SequenceEqual(entry.CopyShown))
        {
            entry.CopyShown = raw.ToArray();
            entry.Copy.String = new Lumina.Text.ReadOnly.ReadOnlySeString(entry.CopyShown);
        }
        entry.Copy.FontType = text->FontType;
        entry.Copy.FontSize = text->FontSize;
        entry.Copy.LineSpacing = text->LineSpacing;
        entry.Copy.AlignmentType = text->AlignmentType;
        entry.Copy.TextFlags = (text->TextFlags & (TextFlags.MultiLine | TextFlags.WordWrap)) | TextFlags.Edge;
        entry.Copy.TextColor = isDark ? look.SignColor : SkinBoxes.ColorOf(text);
        entry.Copy.TextOutlineColor = new Vector4(0f, 0f, 0f, 1f);
        entry.Copy.Position = new Vector2(node->X, node->Y);
        entry.Copy.Size = new Vector2(node->Width, node->Height);
        entry.Copy.IsVisible = true;
        return true;
    }

    private static bool IsDark(Vector4 color) => 0.3f * color.X + 0.59f * color.Y + 0.11f * color.Z < 0.55f;

    // False: the game's text stays.
    private bool UpdateText(Entry entry, AtkTextNode* text, WindowButtonLook look, Found item)
    {
        var node = &text->AtkResNode;
        var raw = text->NodeText.AsSpan();
        if (entry.Raw == null || !raw.SequenceEqual(entry.Raw))
        {
            entry.Raw = raw.ToArray();
            var before = entry.Words;
            (entry.Words, entry.WordColor, entry.EmptyIcons) = Read(entry.Raw, writeSigns, menuMarks, manyLines);
            entry.Rows = null;
            // Numbers that count (coordinates under the mouse) keep their old picture until the new one is drawn: no blinking.
            entry.Counts = before != "" && SkinBoxes.WithoutDigits(before) == SkinBoxes.WithoutDigits(entry.Words);
            entry.Cut = null;
            entry.IconRoom = entry.EmptyIcons > 0 ? entry.EmptyIcons * TextJobIcons.StepOf(text) + (menuMarks ? 5f : 0f) : 0f; // System menu: a space after our eye
        }
        var bags = plugin.Configuration.ReskinBags;
        var (font, bold, percent) = item.Slot && bags is { Enabled: true, Texts: true } ? (bags.Font, bags.Bold, bags.SizePercent) : (look.Font, look.Bold, look.SizePercent);
        if (entry.Words == "" || font == NameplateFont.Axis || node->ScaleX != 1f || node->ScaleY != 1f)
            return false;

        if (entry.Text == null)
        {
            entry.Text = NewText(); // first, so it is cleaned up if attaching fails
            // Behind all others in the list, like its picture: other plugins count the game's pieces (AutoRetainer).
            entry.Text.AttachNode(item.Front != 0 ? (AtkResNode*)item.Front : node, NodePosition.AfterAllSiblings);
        }
        entry.Text.KeepsOld = entry.Counts;
        var size = BagSkin.SizeOf(text->FontSize, text->FontType is FontType.TrumpGothic or FontType.Jupiter or FontType.JupiterLarge, percent);
        var (position, box, alignment) = BagSkin.BoxOf(new Vector2(node->X, node->Y), new Vector2(node->Width, node->Height), (int)text->AlignmentType, text->FontSize);
        alignment = item.Align ?? alignment;
        if (item.Front != 0 && node->ParentNode != null)
            position += new Vector2(node->ParentNode->X, node->ParentNode->Y);
        position.X += entry.IconRoom;
        box.X -= entry.IconRoom;
        box.X += item.ToRight;
        if (item.ToLeft > 0)
        {
            position.X -= item.ToLeft;
            box.X += item.ToLeft;
            alignment = AlignmentType.Right;
        }
        if (item.Middle is { } middle)
            position.Y = middle - box.Y / 2f;
        var outlined = (text->TextFlags & (TextFlags.Edge | TextFlags.Emboss | TextFlags.Glare)) != 0;
        // Glare: the orange glow of amounts like "10/50". Black, like in the bags (the owner's choice).
        var outline = (text->TextFlags & TextFlags.Glare) != 0 ? new Vector4(0f, 0f, 0f, 1f) : outlined ? new Vector4(text->EdgeColor.R, text->EdgeColor.G, text->EdgeColor.B, text->EdgeColor.A) / 255f : Vector4.Zero;
        var color = item.Color ?? entry.WordColor ?? SkinBoxes.ColorOf(text);
        if (darkWindow && item.Color == null && IsDark(color))
        {
            color = look.SignColor with { W = color.W };
            outline.X = outline.Y = outline.Z = 0f;
        }
        if (item.Glow != 0 && outlined)
        {
            // Another glow than usual means something: then the letters get that color.
            if (!IsUsualGlow(text, item.Glow))
                color = outline with { W = 1f };
            outline = new Vector4(0f, 0f, 0f, 1f);
        }
        // The amount in a box to type in: white around white letters, the game only draws that as a faint shade.
        if (outlined && Vector3.Distance(new Vector3(outline.X, outline.Y, outline.Z), new Vector3(color.X, color.Y, color.Z)) < 0.1f)
            outline = new Vector4(0f, 0f, 0f, outline.W);
        // The same in another pale shade (the menu of loot rules): letters and outline would run into each other.
        if (outlined && !IsDark(outline) && !IsDark(color) && Math.Max(outline.X, Math.Max(outline.Y, outline.Z)) - Math.Min(outline.X, Math.Min(outline.Y, outline.Z)) < 0.35f)
            outline = new Vector4(0f, 0f, 0f, outline.W);
        if (manyLines && entry.EmptyIcons == 0 && (entry.Words.Contains('\n') || (text->TextFlags & (TextFlags.MultiLine | TextFlags.WordWrap)) != 0))
            return UpdateLines(entry, text, size, font, bold, color, outline);
        var shown = entry.Cut is { } cut && cut.Words == entry.Words && cut.Most == box.X ? cut.Shown : entry.Words;
        if (item.Sign.Side > 0 && shown.TrimStart('0') is { Length: > 0 } level)
            shown = level;
        var width = texts.Update(entry.Text, position, box, 1f, alignment, shown, size, font, bold, color, outline);
        // Nothing for a few frames instead of the game's text: that seemed to grow when ours took its place (owner, 2026-12-18).
        if (entry.Text.IsWaiting)
            return true;
        // Not in our font, or it waits too long.
        if (width <= 0f || entry.Text.Picture is not { Gone: false, IsVisible: true } picture)
            return item.AnyFont && width > 0f;
        if (width > box.X + 2f)
        {
            // The game breaks some into several lines: those stay its own. Others are cut off, like the game does.
            // A number is never cut off: it may stick out a little (your HP in the Character window), or else it stays the game's.
            var number = IsNumber(writeSigns ? shown.Replace("gil", "").Replace("HQ", "") : shown);
            if ((text->TextFlags & (TextFlags.MultiLine | TextFlags.WordWrap)) != 0 || shown.Length <= 4 || box.X < 20f || (number && width > box.X * 1.3f))
            {
                entry.Text.Hide();
                return false;
            }
            if (!number)
                entry.Cut = (entry.Words, box.X, shown[..Math.Max(3, (int)(shown.Length * box.X / width) - 2)].TrimEnd('.', ' ') + "...");
        }
        HotbarReskin.CopyColors(node, picture);
        if (item.Other != 0)
            UpdateLevelSign(entry, (AtkResNode*)item.Other, item.Sign, position, box, width);
        return true;
    }

    // Several lines, each a text of its own. One that is too long goes on in the next. False: the game's text stays.
    private bool UpdateLines(Entry entry, AtkTextNode* text, int size, NameplateFont font, bool bold, Vector4 color, Vector4 outline)
    {
        var node = &text->AtkResNode;
        float width = node->Width, height = node->Height;
        if (entry.Rows == null || entry.RowsFor != (width, size, font, bold))
        {
            entry.Rows = entry.Words.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
            entry.RowsFor = (width, size, font, bold);
        }
        var rows = entry.Rows;
        var step = text->LineSpacing > 0 ? text->LineSpacing : MathF.Round(text->FontSize * 1.2f);
        var place = (int)text->AlignmentType;
        var alignment = (place % 3) switch { 0 => AlignmentType.Left, 1 => AlignmentType.Center, _ => AlignmentType.Right };
        var top = node->Y + (height - rows.Count * step) * (place / 3) / 2f;
        while (entry.MoreTexts.Count < rows.Count - 1)
        {
            var more = NewText();
            entry.MoreTexts.Add(more); // first, so it is cleaned up if attaching fails
            more.AttachNode(node, NodePosition.AfterAllSiblings);
        }
        for (var i = rows.Count; i <= entry.MoreTexts.Count; i++)
            TextOf(i).Hide();
        for (var i = 0; i < rows.Count; i++)
        {
            var own = TextOf(i);
            own.KeepsOld = false;
            var length = texts.Update(own, new Vector2(node->X, top + i * step), new Vector2(width, step), 1f, alignment, rows[i], size, font, bold, color, outline);
            if (own.IsWaiting)
                continue;
            if (length <= 0f || own.Picture is not { Gone: false, IsVisible: true } picture)
                return Leave();
            if (length > width + 2f)
            {
                var cut = rows[i].LastIndexOf(' ', Math.Clamp((int)(rows[i].Length * width / length), 0, rows[i].Length - 1));
                if (cut <= 0 || (rows.Count + 1) * step > height + 4f)
                    return Leave();
                rows.Insert(i + 1, rows[i][(cut + 1)..]);
                rows[i] = rows[i][..cut];
                Leave();
                return true; // in the next frame
            }
            HotbarReskin.CopyColors(node, picture);
        }
        return true;

        OwnText TextOf(int row) => row == 0 ? entry.Text! : entry.MoreTexts[row - 1];

        bool Leave()
        {
            entry.Text!.Hide();
            foreach (var more in entry.MoreTexts)
                more.Hide();
            return false;
        }
    }

    private static bool IsNumber(string words)
    {
        foreach (var c in words)
            if (!char.IsAsciiDigit(c) && !char.IsWhiteSpace(c) && c is not (',' or '.' or '\'' or '/' or '%' or '+' or '-'))
                return false;
        return true;
    }

    // Nothing for what our fonts cannot show: icons and the game's own symbols, several colors or lines.
    private static (string Words, Vector4? Color, int EmptyIcons) Read(byte[] raw, bool signs, bool marks, bool lines)
    {
        var icons = 0;
        while (TextJobIcons.IsEmptyIcon(raw.AsSpan(icons * TextJobIcons.IconBytes)))
            icons++;
        var rest = raw[(icons * TextJobIcons.IconBytes)..];
        if (rest.Length == 0)
            return ("", null, 0);
        var text = SeString.Parse(GameLanguage.WithoutBreaks(rest));
        Vector4? color = null;
        var started = false;
        foreach (var payload in text.Payloads)
        {
            switch (payload)
            {
                case TextPayload words:
                    started |= !string.IsNullOrEmpty(words.Text);
                    break;
                case UIForegroundPayload { IsEnabled: true } fore:
                    if (started || color != null)
                        return ("", null, 0); // another color further on
                    var abgr = fore.ABGR;
                    color = new Vector4(abgr & 0xFF, abgr >> 8 & 0xFF, abgr >> 16 & 0xFF, 255f) / 255f;
                    break;
                case NewLinePayload when lines:
                case UIForegroundPayload or UIGlowPayload:
                    break;
                default:
                    return ("", null, 0);
            }
        }
        var all = MinimapSkin.PlainText(text.TextValue);
        if (lines) // also without the clock in front of the time left: there is one beside it already
            all = all.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\uE031", "");
        if (marks) // the letter in a box goes, its color stays and shows that a plugin added this line
            all = string.Concat(all.Where(c => c is < '\uE071' or > '\uE08A'));
        if (signs)
        {
            all = all.Replace("\uE049", " gil").Replace("  gil", " gil").Replace("\uE03C", "HQ");
            all = string.Concat(all.Select(c => c is >= '\uE090' and <= '\uE098' ? (char)('1' + (c - '\uE090')) : c)); // "1" to "9"
        }
        return all.All(c => c < '⺀' && (!char.IsControl(c) || (lines && c == '\n'))) ? (all.Trim(), color, icons) : ("", null, 0);
    }

    // ---------- The game's pieces ----------

    // After the game's update (which works out Alpha_2 again) and right before drawing.
    private void OnWindow(AddonEvent type, AddonArgs args)
    {
        using var measured = SpeedTest.Of("ButtonSkin.OnWindow");
        if (!windows.TryGetValue(args.AddonName, out var state) || (state.Replaced.Count == 0 && state.Hidden.Count == 0))
            return;
        try
        {
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (!FadingWindows.MayBeDrawn(addon))
                return;
            BagSkin.HideGamePieces(&addon->UldManager, state.Replaced, state.Hidden, 0);
            state.Hidden.IntersectWith(state.Replaced); // forget those that no longer exist
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ButtonSkin: hiding the game's pieces failed.");
        }
    }

    // The game is about to take the window apart.
    private void OnClosing(AddonEvent type, AddonArgs args)
    {
        if (!windows.TryGetValue(args.AddonName, out var state))
            return;
        state.Replaced.Clear();
        state.Hidden.Clear();
        RemoveAll(state);
    }

    private void PutBack(string name, State state)
    {
        state.Replaced.Clear();
        try
        {
            var addon = state.Hidden.Count == 0 ? null : Window(name);
            if (addon != null)
                BagSkin.HideGamePieces(&addon->UldManager, state.Replaced, state.Hidden, 0);
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ButtonSkin: putting the game's pieces back failed.");
        }
        state.Hidden.Clear();
        RemoveAll(state);
    }

    private static void Hide(Entry entry)
    {
        if (entry.Plate is { Gone: false })
            entry.Plate.IsVisible = false;
        if (entry.Icon is { Gone: false })
            entry.Icon.IsVisible = false;
        if (entry.Sign is { Gone: false })
            entry.Sign.IsVisible = false;
        entry.Corners?.Hide();
        entry.Text?.Hide();
        entry.Copy?.Hide();
        foreach (var more in entry.MoreTexts)
            more.Hide();
    }

    private void RemoveAll(State state)
    {
        foreach (var entry in state.Entries.Values)
            Remove(entry);
        state.Entries.Clear();
    }

    private void Remove(Entry entry)
    {
        try
        {
            entry.Corners?.DisposeAll();
            entry.Text?.DisposeAll();
            entry.Copy?.DisposeAll();
            foreach (var more in entry.MoreTexts)
                more.DisposeAll();
            if (entry.Icon is { Gone: false })
                entry.Icon.Dispose();
            if (entry.Sign is { Gone: false })
                entry.Sign.Dispose();
            if (entry.Plate is { Gone: false })
                entry.Plate.Dispose();
        }
        catch (Exception ex)
        {
            LogOnce(ex, "ButtonSkin: removing pieces failed.");
        }
    }

    private void LogOnce(Exception ex, string what)
    {
        if (loggedErrors.Add(what + ex.Message))
            Plugin.Log.Error(ex, what);
    }
}
