using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Data.Files;
using Lumina.Data.Parsing.Uld;
using Lumina.Excel.Sheets;
using Newtonsoft.Json;

namespace NYarPit;

// Inspector > "Patch check": after a game update, is everything of the game that we use still as it was? Compares with what was remembered
// (pluginConfigs\NYarPit\patch-check.json) in the last game version that worked. Only reads, and never opens a window: how a window is
// made up comes from the game's layout files. Only in the development copy. What to do with it: notes/patch-day.md.
public sealed unsafe class PatchCheck : IDisposable
{
    private enum Kind { Fine, Look, Broken }
    private sealed record Line(Kind Kind, string Part, string Text);

    private sealed class Window
    {
        public string File = "", Hash = "";
        public Dictionary<string, string> Pieces = []; // the window itself is "", its parts are "part 5": "1:1 2:1003" = number:kind
    }

    private sealed class Known
    {
        public string GameVersion = "";
        public DateTime Written;
        public Dictionary<string, int> Functions = [];    // how often the bytes are in the game
        public Dictionary<string, string> Places = [];    // sizes and places in memory
        public Dictionary<string, string> Texts = [];     // numbers in the game's lists, in English
        public Dictionary<string, Window> Windows = [];
    }

    // Windows whose layout file has another name. Most matched by the pieces of recordings (2026-12-20). A leading _ is left out by itself.
    private static readonly Dictionary<string, string> FileNames = new()
    {
        ["_TofuEditObjectCanvas"] = "TofuBoardEdit", ["_TofuEditObjectLayer"] = "TofuBoardEditObjectLayer", ["_TofuEditObjectEdit"] = "TofuBoardEditObjectEdit",
        ["TofuList"] = "TofuBoardList", ["TofuPreview"] = "TofuBoardPreview", ["AddonContextMenuTitle"] = "ContextMenuTitle", ["AddonContextSub"] = "ContextMenu",
        ["BannerParty"] = "BannerContents", ["CFMenuJournalDetail"] = "JournalDetail", ["CharaCard"] = "CharacterCard",
        ["CharaCardDesignSetting"] = "CharacterCardDesignSetting", ["ColorantColoring"] = "ColorantColoringSelector", ["ColorPicker"] = "ListColorChooser",
        ["ConfigShareMain"] = "ConfignGameShare", ["ContentsNote"] = "ContentsNoteBook", ["FishGuide2"] = "FishGuide", ["FishingNote"] = "FishingNoteBook",
        ["FreeCompanyCreditShop"] = "FreeCompanyExchange", ["FriendList"] = "SocialList", ["GatheringNote"] = "GatheringNoteBook", ["GoldSaucerInfo"] = "GoldSaucer",
        ["GSInfoCardList"] = "GoldSaucerCardList", ["GSInfoCardDeck"] = "GoldSaucerCardDeck", ["GSInfoGeneral"] = "GoldSaucerGeneral", ["GSInfoEmj"] = "GoldSaucerEmj",
        ["GSInfoMinionBattle"] = "GoldSaucerVerminion", ["GSInfoChocoboParam"] = "GoldSaucerRaceParameter", ["GSInfoChocoboPedigree"] = "GoldSaucerRacePedigree",
        ["GSInfoChocoboAppearance"] = "GoldSaucerRaceAppearance", ["HousingCatalogPreview"] = "HousingFurnitureCatalog", ["HousingGoodsStain"] = "HousingGoods",
        ["LicenseViewer"] = "TitleLicenseViewer", ["LookingForGroup"] = "LFG", ["LookingForGroupDetail"] = "LFGDetail", ["Marker"] = "ListIcon",
        ["McGuffin"] = "Invaluable", ["MiragePrismMiragePlate"] = "MiragePrismPlate", ["MiragePrismMiragePlateConfirm"] = "MiragePrismPlateDialogue",
        ["MonsterNote"] = "MonsterNoteBook", ["MountSpeed"] = "Mount_speed", ["PlayGuide"] = "WebLink", ["PurifyItemSelector"] = "Purify",
        ["SalvageItemSelector"] = "Salvage", ["RecipeNote"] = "RecipeNoteBook", ["PvpProfile"] = "PVP", ["PvpProfileColosseum"] = "PvpColosseum",
        ["PvpProfileFrontline"] = "PvpFrontLine", ["PvpProfileQuickChat"] = "PvpActionQuickChat", ["PvpProfileAction"] = "PvpActionJob",
        ["PvpProfileAdditional"] = "PvpActionAdditional", ["TelepotTown"] = "TeleportTown", ["Tooltip"] = "ToolTipS", ["Tryon"] = "FittingRoom",
        ["SystemMenu"] = "SelectString", ["HousingMenu"] = "SelectString", ["SelectYesno"] = "SelectYesNoDialogue", ["_CharaSelectListMenu"] = "CharaSelect_ListMenu",
        ["_CharaSelectWorldServer"] = "CharaSelect_WorldServer", ["_TitleMenu"] = "Title_Menu", ["TitleDCWorldMap"] = "Title_Worldmap",
        ["_ParameterWidget"] = "parameter", ["_HudLayoutWindow"] = "HudLayout",
        ["InventoryRetainer"] = "RetainerInventory", ["InventoryRetainerLarge"] = "RetainerInventoryLarge", ["InventoryBuddy"] = "BuddyInventory",
        ["InventoryBuddy2"] = "BuddyInventory", ["RetainerCrystalGrid"] = "RetainerInventoryGridCrystal", ["RetainerGridCrystal"] = "RetainerInventoryGridCrystal",
        ["InventoryCrystalGrid"] = "InventoryGridCrystal",
        ["ConfigCharaChatLogDetail"] = "ConfigCharacterChatLogDetail", ["ConfigCharaChatLogGen"] = "ConfigCharacterChatLogGeneral", ["ConfigCharaChatLogRing"] = "ConfigCharacterChatLogRingTone",
        ["ConfigCharaHotbarCommon"] = "ConfigCharacterHotBarCommon", ["ConfigCharaHotbarDisplay"] = "ConfigCharacterHotBarDisplay", ["ConfigCharaHotbarXHB"] = "ConfigCharacterHotBarXHB",
        ["ConfigCharaHotbarXHBCustom"] = "ConfigCharacterHotBarXHBCustom", ["ConfigCharaItem"] = "ConfigCharacterItem", ["ConfigCharaNamePlateGen"] = "ConfigCharacterNamePlateGeneral",
        ["ConfigCharaNamePlateMyself"] = "ConfigCharacterNamePlateMyself", ["ConfigCharaNamePlateNpc"] = "ConfigCharacterNamePlateNpc", ["ConfigCharaNamePlateOthers"] = "ConfigCharacterNamePlateOthers",
        ["ConfigCharaNamePlatePvP"] = "ConfigCharacterNamePlatePVP", ["ConfigCharaOpeChara"] = "ConfigCharacterOperationCharacter", ["ConfigCharaOpeCircle"] = "ConfigCharacterOperationCircle",
        ["ConfigCharaOpeGeneral"] = "ConfigCharacterOperationGeneral", ["ConfigCharaOpeMouse"] = "ConfigCharacterOperationMouse", ["ConfigCharaOpeTarget"] = "ConfigCharacterOperationTarget",
        ["AetherCurrent"] = "FlyingPermission", ["JobHudNIN1v70"] = "JobHudNIN1", ["PvpProfileManeuvers"] = "PvpSimulation",
        ["TofuExport"] = "TofuCodeExport", ["TofuImport"] = "TofuCodeImport", ["TofuPreset"] = "TofuPresetList",
        ["TofuSaveDialog"] = "TofuBoardSaveConfirm", ["_ActionDoubleCrossL"] = "ActionDoubleCrossLeft", ["_ActionDoubleCrossR"] = "ActionDoubleCrossRight",
    };

    // The same for a whole family of windows.
    private static readonly (string Start, string File)[] Families =
    [
        ("RetainerGrid", "RetainerInventoryGrid"), ("InventoryGrid", "InventoryGrid"), ("ChatLogPanel_", "ChatLogPanel"), ("_StatusCustom", "StatusCustom"),
        ("_AllianceList", "Alliance"), ("_ActionBar", "ActionBar"),
    ];

    private readonly CancellationTokenSource stop = new();
    private Task? running;
    private List<Line> lines = [];
    private Known? found; // of the last check
    private string comparedWith = "";
    private string? error;

    private static string FilePath => Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "patch-check.json");

    // Make it last, when all functions and windows were asked for. Starts by itself for a new game version, and the first time of all.
    public PatchCheck()
    {
        try
        {
            if (Load() is { } known && known.GameVersion == Version())
                return;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "PatchCheck: what was remembered could not be read.");
            return; // never write over it by itself
        }
        Start();
    }

    // The check needs nothing of the game's main thread, so waiting for it here cannot get stuck.
    public void Dispose()
    {
        stop.Cancel();
        try
        {
            running?.Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException)
        {
            // Already in the log, or stopped by us.
        }
    }

    private void Start()
    {
        if (running is { IsCompleted: false })
            return;
        error = null;
        running = Task.Run(Run);
    }

    private static string Version()
        => File.ReadAllText(Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "ffxivgame.ver")).Trim();

    private static Known? Load() => File.Exists(FilePath) ? JsonConvert.DeserializeObject<Known>(File.ReadAllText(FilePath)) : null;

    private static void Save(Known known)
    {
        var next = FilePath + ".new";
        File.WriteAllText(next, JsonConvert.SerializeObject(known, Formatting.Indented));
        File.Move(next, FilePath, true);
    }

    private void Run()
    {
        try
        {
            // KamiToolKit's own hook is part of it.
            if (Plugin.KamiInit is { IsCompleted: false } kami)
                Task.WaitAny([kami], 10_000, stop.Token);
            var result = new List<Line>();
            var before = Load();
            var now = new Known { GameVersion = Version(), Written = DateTime.Now };
            if (!Plugin.KamiReady)
                result.Add(new Line(Kind.Broken, "KamiToolKit", "did not start: none of our own pieces show."));
            CheckFunctions(now, before, result);
            CheckPlaces(now, before, result);
            CheckTexts(now, before, result);
            CheckWindows(now, before, result);
            stop.Token.ThrowIfCancellationRequested();

            if (before == null)
                Save(now); // the first time of all: nothing to compare with
            else if (before.GameVersion == now.GameVersion)
                AddNew(before, now);
            comparedWith = before == null ? "nothing (the first check, remembered now)" : $"{before.GameVersion}, remembered {before.Written:yyyy-MM-dd HH:mm}";
            (found, lines) = (now, [.. result.OrderByDescending(l => l.Kind)]);
            Plugin.Log.Information(Report());
        }
        catch (OperationCanceledException)
        {
            // The plugin stops.
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Plugin.Log.Error(ex, "PatchCheck: the check itself went wrong.");
        }
    }

    // The same game version: what features added since then is remembered too. What was there already stays.
    private static void AddNew(Known before, Known now)
    {
        var count = Add(before.Functions, now.Functions) + Add(before.Places, now.Places) + Add(before.Texts, now.Texts) + Add(before.Windows, now.Windows);
        if (count > 0)
            Save(before);

        static int Add<T>(Dictionary<string, T> to, Dictionary<string, T> from) => from.Count(pair => to.TryAdd(pair.Key, pair.Value));
    }

    private void CheckFunctions(Known now, Known? before, List<Line> result)
    {
        var all = Dependencies.Functions;
        var fine = 0;
        foreach (var function in all)
        {
            stop.Token.ThrowIfCancellationRequested();
            if (function.Error is { } problem)
            {
                result.Add(new Line(Kind.Broken, "Function", $"{function.Name}: not found or no hook, this feature is off. {problem}"));
                continue;
            }
            if (function.Signature == null)
            {
                fine++;
                continue;
            }
            // More or fewer places with the same bytes than before: the first one may be another function now.
            var count = Plugin.SigScanner.ScanAllText(function.Signature, stop.Token).Count();
            now.Functions[function.Name] = count;
            if (before != null && before.Functions.TryGetValue(function.Name, out var was) && was != count)
                result.Add(new Line(Kind.Look, "Function", $"{function.Name}: its bytes are in the game {count}x, were {was}x. Is it still the right one?"));
            else
                fine++;
        }
        result.Add(new Line(Kind.Fine, "Function", $"{fine} of {all.Length} fine"));
    }

    private static void CheckPlaces(Known now, Known? before, List<Line> result)
    {
        var start = result.Count;
        // These two have a name in ClientStructs: it must be where our number says.
        // Measured on empty memory of our own: a pointer to nothing is an error in C#, also when nothing is read.
        var empty = (byte*)NativeMemory.AllocZeroed((nuint)Math.Max(sizeof(AddonNaviMap), Math.Max(sizeof(AddonAreaMap), Math.Max(sizeof(AddonTeleportTown), sizeof(AtkUldManager)))));
        try
        {
            MustBe("CopiedLines: the list of copied lines", At(&((AtkUldManager*)empty)->DuplicateObjectsList), 0x58);
            MustBe("MinimapSkin: the size of an area around an icon", At(&((NaviMapMarker*)empty)->Unknown1C), 0x1C);

            // The others have no name. When the things around them moved, they most likely did too.
            now.Places["MapWindow (0x768, 0x7BD): the big map"] = $"size {sizeof(AddonAreaMap)}, map at {At(&((AddonAreaMap*)empty)->AreaMap)}, mouse at {At(&((AddonAreaMap*)empty)->MouseXInteger)}";
            now.Places["TownZoom, TownIcons (0x5A8, 0x5A9, 0x5B1): the Aethernet map"] = $"size {sizeof(AddonTeleportTown)}, map at {At(&((AddonTeleportTown*)empty)->AreaMap)}";
            now.Places["MinimapSkin: the arrows at the edge"] = $"size {sizeof(AddonNaviMap)}, picture at {At(&((AddonNaviMap*)empty)->RenderTexture)}, {sizeof(NaviMapMarker)} per icon";
        }
        finally
        {
            NativeMemory.Free(empty);
        }
        now.Places["MapIcons (0x70): the piece of an icon"] = $"size {sizeof(MapMarkerNodeContainer)}";
        now.Places["MapWindow (0x32): what a click on an icon does"] = $"size {sizeof(Atk2DAreaMap.AreaMapMarker)}, map {sizeof(Atk2DAreaMap)}";
        var columns = Plugin.DataManager.GetExcelSheet<Lumina.Excel.RawRow>(null, "Action").Columns;
        now.Places["PitAction, BossCastbars: how the game's list of actions is made up"]
            = $"{columns.Count} columns, {Short(Encoding.ASCII.GetBytes(string.Join(" ", columns.Select(c => $"{c.Type}@{c.Offset}"))))}";
        foreach (var (name, value) in now.Places)
            if (before != null && before.Places.TryGetValue(name, out var was) && was != value)
                result.Add(new Line(Kind.Look, "Place in memory", $"{name}: {value}. Was: {was}. Check our numbers BEFORE using it, a wrong one can crash the game."));
        if (result.Count == start)
            result.Add(new Line(Kind.Fine, "Place in memory", $"all {now.Places.Count + 2} fine"));

        long At(void* place) => (byte*)place - empty;

        void MustBe(string name, long place, int ours)
        {
            if (place != ours)
                result.Add(new Line(Kind.Broken, "Place in memory", $"{name}: is at 0x{place:X} now, we use 0x{ours:X}. This can crash the game."));
        }
    }

    private static void CheckTexts(Known now, Known? before, List<Line> result)
    {
        var start = result.Count;
        var texts = Plugin.DataManager.GetExcelSheet<Addon>(ClientLanguage.English);
        uint[] rows = [LogInQuestion.LogOutQuestion, LootButtons.HeadingText, TeleportShortcuts.ApartmentText, 2500, 2832, 10023, 10024, .. LootWindow.MenuTexts, .. DutyFinderBar.Texts];
        foreach (var row in rows)
            now.Texts[$"Addon {row}"] = texts.GetRowOrDefault(row)?.Text.ExtractText() ?? "";
        now.Texts[$"MainCommand {CharacterSwitcher.LogOutCommand}"]
            = Plugin.DataManager.GetExcelSheet<MainCommand>(ClientLanguage.English).GetRowOrDefault(CharacterSwitcher.LogOutCommand)?.Name.ExtractText() ?? "";
        now.Texts[$"Lobby {CharacterSwitcher.AccountQuestion}"]
            = Plugin.DataManager.GetExcelSheet<Lobby>(ClientLanguage.English).GetRowOrDefault(CharacterSwitcher.AccountQuestion)?.Text.ExtractText() ?? "";
        now.Texts[$"GeneralAction {TeleportShortcuts.ReturnAction}"]
            = Plugin.DataManager.GetExcelSheet<GeneralAction>(ClientLanguage.English).GetRowOrDefault(TeleportShortcuts.ReturnAction)?.Name.ExtractText() ?? "";
        foreach (var icon in DutyFinderBar.Icons)
            now.Texts[$"Sign {icon}"] = Plugin.DataManager.FileExists($"ui/icon/{icon / 1000 * 1000:D6}/{icon:D6}_hr1.tex") ? "there" : "";

        foreach (var (name, text) in now.Texts)
        {
            if (text == "")
                result.Add(new Line(Kind.Broken, "Number in a list", $"{name} is empty now. Was: \"{before?.Texts.GetValueOrDefault(name) ?? "?"}\"."));
            else if (before != null && before.Texts.TryGetValue(name, out var was) && was != text)
                result.Add(new Line(Kind.Look, "Number in a list", $"{name} is \"{text}\" now. Was: \"{was}\"."));
        }
        if (result.Count == start)
            result.Add(new Line(Kind.Fine, "Number in a list", $"all {now.Texts.Count} fine"));
    }

    private void CheckWindows(Known now, Known? before, List<Line> result)
    {
        var start = result.Count;
        var unknown = new List<string>();
        foreach (var name in Dependencies.Windows)
        {
            stop.Token.ThrowIfCancellationRequested();
            if (name.StartsWith("KTK_", StringComparison.Ordinal) || name.StartsWith("NYarPit", StringComparison.Ordinal))
                continue; // our own
            var was = before?.Windows.GetValueOrDefault(name);
            if (FileOf(name) is not { } file)
            {
                if (was != null)
                    result.Add(new Line(Kind.Broken, "Window", $"{name}: its layout file {was.File} is gone, or has another name."));
                else
                    unknown.Add(name);
                continue;
            }
            var window = now.Windows[name] = Read(file);
            if (was == null || was.Hash == window.Hash)
                continue;
            var changes = Changes(was, window);
            result.Add(new Line(Kind.Look, "Window", changes.Count == 0
                ? $"{name}: the same pieces, only places, sizes or pictures differ."
                : $"{name}: {string.Join("; ", changes.Take(6))}{(changes.Count > 6 ? $"; and {changes.Count - 6} more" : "")}. Look at our numbers for it."));
        }
        if (result.Count == start)
            result.Add(new Line(Kind.Fine, "Window", $"all {now.Windows.Count} layouts fine"));
        if (unknown.Count > 0)
            result.Add(new Line(Kind.Fine, "Window", $"not checked, their layout file is not known: {string.Join(", ", unknown)}"));
    }

    private static string? FileOf(string name)
    {
        var family = Array.Find(Families, f => name.StartsWith(f.Start, StringComparison.Ordinal)).File;
        foreach (var one in new[] { FileNames.GetValueOrDefault(name), name.TrimStart('_'), family })
            if (one != null && Plugin.DataManager.FileExists($"ui/uld/{one}.uld"))
                return $"ui/uld/{one}.uld";
        return null;
    }

    private static Window Read(string file)
    {
        var layout = Plugin.DataManager.GetFile<UldFile>(file) ?? throw new FileNotFoundException(file);
        var window = new Window { File = file, Hash = Short(layout.Data), Pieces = { [""] = Pieces(layout.WidgetData.Nodes) } };
        foreach (var part in layout.Components)
            window.Pieces[$"part {part.Id}"] = Pieces(part.Nodes);
        return window;

        static string Pieces(UldRoot.NodeData[]? nodes) => string.Join(" ", (nodes ?? []).Select(n => $"{n.NodeId}:{n.NodeType}"));
    }

    private static List<string> Changes(Window was, Window now)
    {
        var changes = new List<string>();
        foreach (var group in was.Pieces.Keys.Union(now.Pieces.Keys))
        {
            var where = group == "" ? "" : $" in {group}";
            if (!was.Pieces.TryGetValue(group, out var old))
                changes.Add($"{group} is new");
            else if (!now.Pieces.TryGetValue(group, out var current))
                changes.Add($"{group} is gone");
            else if (old != current)
            {
                var (a, b) = (Split(old), Split(current));
                if (a.Keys.Except(b.Keys).ToArray() is { Length: > 0 } gone)
                    changes.Add($"gone{where}: #{string.Join(" #", gone)}");
                if (b.Keys.Except(a.Keys).ToArray() is { Length: > 0 } added)
                    changes.Add($"new{where}: #{string.Join(" #", added)}");
                if (a.Keys.Where(id => b.TryGetValue(id, out var kind) && kind != a[id]).ToArray() is { Length: > 0 } other)
                    changes.Add($"another kind{where}: #{string.Join(" #", other)}");
                if (a.Count == b.Count && !a.Except(b).Any())
                    changes.Add($"another order{where}");
            }
        }
        return changes;

        static Dictionary<string, string> Split(string pieces)
        {
            var all = new Dictionary<string, string>();
            foreach (var piece in pieces.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                all[piece[..piece.IndexOf(':')]] = piece[(piece.IndexOf(':') + 1)..];
            return all;
        }
    }

    private static string Short(byte[] data) => Convert.ToHexString(SHA256.HashData(data))[..16];

    private int Count(Kind kind) => lines.Count(l => l.Kind == kind);

    private string Report()
    {
        var text = new StringBuilder($"Patch check, game version {found?.GameVersion}, compared with {comparedWith}\n");
        text.AppendLine($"{Count(Kind.Broken)} broken, {Count(Kind.Look)} to look at");
        foreach (var line in lines)
            text.AppendLine($"{line.Kind switch { Kind.Broken => "BROKEN", Kind.Look => "LOOK", _ => "fine" }} | {line.Part} | {line.Text}");
        return text.ToString();
    }

    public void Draw()
    {
        ImGui.TextWrapped("After a game update: is everything of the game that N'yar'pit uses still as it was? It only reads and takes a few seconds. " +
                          "It starts by itself the first time with a new game version. It cannot see everything: play a little after it too.");
        if (running is { IsCompleted: false })
        {
            ImGui.Text("Checking...");
            return;
        }
        if (ImGui.Button("Start the patch check"))
            Start();
        if (error is { } problem)
            ImGui.TextWrapped($"The check itself went wrong: {problem}");
        if (found is not { } now)
            return;

        ImGui.SameLine();
        if (ImGui.Button("Copy the result##patchcheck"))
            ImGui.SetClipboardText(Report());
        var (broken, look) = (Count(Kind.Broken), Count(Kind.Look));
        ImGui.TextWrapped($"Game version {now.GameVersion}, compared with {comparedWith}.");
        ImGui.TextColored(ColorOf(broken > 0 ? Kind.Broken : look > 0 ? Kind.Look : Kind.Fine), broken + look == 0 ? "Nothing to look at." : $"{broken} broken, {look} to look at");
        foreach (var line in lines)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, ColorOf(line.Kind));
            ImGui.PushTextWrapPos(0f);
            ImGui.TextUnformatted($"{line.Part}: {line.Text}");
            ImGui.PopTextWrapPos();
            ImGui.PopStyleColor();
        }
        if (broken + look == 0)
            return;
        ImGui.Spacing();
        ImGui.TextWrapped("Only when all of it is looked at and works: from then on the checks compare with this version.");
        if (!ImGui.Button("Remember this version as good"))
            return;
        try
        {
            Save(now);
            Start();
        }
        catch (Exception ex)
        {
            error = ex.Message;
            Plugin.Log.Error(ex, "PatchCheck: could not remember this version.");
        }
    }

    private static Vector4 ColorOf(Kind kind) => kind switch
    {
        Kind.Broken => new Vector4(1f, 0.35f, 0.35f, 1f),
        Kind.Look => new Vector4(1f, 0.75f, 0.3f, 1f),
        _ => new Vector4(0.55f, 0.85f, 0.55f, 1f),
    };
}
