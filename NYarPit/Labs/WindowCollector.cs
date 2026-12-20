using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace NYarPit;

// Inspector > "Windows found while playing": writes down every game window that opens and whose inside is not ours yet, once each,
// in a file of its own (pluginConfigs\NYarPit\windows). The list of what is left to reskin. Only reads. Only in the development copy.
public sealed unsafe class WindowCollector : IDisposable
{
    private const int LookEveryMs = 500;
    private const int OpenForMs = 1000; // so that its texts and pictures are there
    private const int LoginMs = 200;    // both, before you are logged in: those messages are gone quickly
    private const string Extension = ".txt";

    // Those without a frame are mostly pages of another window, or menus and messages.
    private const string NoFrame = "no frame";

    // Windows that other parts of the plugin draw already. Those of ButtonSkin and the bags are added to these.
    private static readonly HashSet<string> Ours =
    [
        .. ButtonSkin.Names, .. BagWindows.All, BagWindows.Armoury,
        "ContextMenu", "AddonContextSub", "AddonContextMenuTitle", "ItemDetail", "ActionDetail", "NYarPitScenario", "NYarPitLoot",
        "CursorAddon", "ScreenLog", // the mouse cursor and the flying numbers: no windows
    ];

    // Reskinned from their layout files only, never seen: written down too, once.
    private static readonly HashSet<string> NeverSeen =
    [
        "HousingEditInterior", "GSInfoChocoboParam", "GSInfoChocoboPedigree", "GSInfoChocoboAppearance", "GSInfoCardList", "GSInfoCardDeck", "GSInfoMinionBattle", "GSInfoEmj",
        "PvpProfileColosseum", "PvpProfileFrontline", "PvpProfileManeuvers", "PvpProfileAction", "PvpProfileAdditional",
        "JournalDetail", "ContentsFinder", "Journal", // their recordings are gone, needed for DutyDetailFit
    ];

    private readonly Configuration configuration;
    private readonly SortedDictionary<string, bool> known = new(StringComparer.Ordinal); // name, has a frame
    private readonly Dictionary<string, long> openSince = [];
    private readonly HashSet<string> openNow = [], failed = [];
    private long nextLook;
    private bool loggedError;

    private static string Folder => Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "windows");
    private static string FileOf(string name) => Path.Combine(Folder, name + Extension);

    public WindowCollector(Configuration configuration)
    {
        this.configuration = configuration;
        try
        {
            Directory.CreateDirectory(Folder);
            foreach (var file in Directory.GetFiles(Folder, "*" + Extension))
                known[Path.GetFileNameWithoutExtension(file)] = !(File.ReadLines(file).FirstOrDefault() ?? "").Contains(NoFrame, StringComparison.Ordinal);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "Window collector: the files could not be read.");
        }
        Plugin.Framework.Update += OnUpdate;
    }

    public void Dispose() => Plugin.Framework.Update -= OnUpdate;

    private void OnUpdate(IFramework framework)
    {
        var now = Environment.TickCount64;
        if (!configuration.CollectWindows || now < nextLook)
            return;
        var login = !Plugin.ClientState.IsLoggedIn;
        nextLook = now + (login ? LoginMs : LookEveryMs);
        try
        {
            if (Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.Condition[ConditionFlag.BetweenAreas51])
            {
                openSince.Clear();
                return;
            }
            Look(now, login);
        }
        catch (Exception ex)
        {
            if (!loggedError)
                Plugin.Log.Error(ex, "Window collector: looking for windows failed.");
            loggedError = true;
        }
    }

    // login: at the title screen or choosing a character. Only windows and messages: the screen itself ("_...") names your characters.
    private void Look(long now, bool login)
    {
        var manager = RaptureAtkUnitManager.Instance();
        if (manager == null)
            return;
        openNow.Clear();
        var written = false;
        var units = &manager->AllLoadedUnitsList;
        for (var i = 0; i < units->Count; i++)
        {
            var addon = units->Entries[i].Value;
            if (addon == null || !addon->IsReady || !addon->IsVisible)
                continue;
            var name = addon->NameString;
            if (name == "" || known.ContainsKey(name) || failed.Contains(name) || (Ours.Contains(name) && !NeverSeen.Contains(name)) || name.StartsWith("JobHud", StringComparison.Ordinal) || WindowRecorder.AlwaysThere(name))
                continue;
            if (login && name.StartsWith('_'))
                continue;
            openNow.Add(name);
            if (openSince.TryAdd(name, now) || written || now - openSince[name] < (login ? LoginMs : OpenForMs))
                continue;
            Write(addon, name);
            written = true; // one at a time: a big window takes a moment
        }
        foreach (var name in openSince.Keys.Where(name => !openNow.Contains(name)).ToList())
            openSince.Remove(name);
    }

    private void Write(AtkUnitBase* addon, string name)
    {
        try
        {
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidOperationException("The name cannot be a file name.");
            var frame = addon->WindowNode != null;
            var sb = new StringBuilder();
            sb.AppendLine($"{name} | {(frame ? "frame" : NoFrame)} | {DateTime.Now:yyyy-MM-dd HH:mm}");
            sb.AppendLine($"layout file ui/uld/{name}.uld: {(Plugin.DataManager.FileExists($"ui/uld/{name}.uld") ? "there" : "not found (another name, or a plugin's window)")}");
            // Who was talked to. Never the name of another player.
            if (Plugin.TargetManager.Target is { ObjectKind: not ObjectKind.Pc } target)
                sb.AppendLine($"target: {target.Name.TextValue}");
            sb.AppendLine($"area: {Plugin.ClientState.TerritoryType}");
            sb.AppendLine($"open too: {string.Join(", ", openNow.Where(other => other != name))}");
            WindowRecorder.Describe(addon, sb);

            var text = sb.ToString();
            var path = FileOf(name);
            known[name] = frame;
            Task.Run(() =>
            {
                try
                {
                    File.WriteAllText(path, text);
                }
                catch (Exception ex)
                {
                    Plugin.Log.Error(ex, $"Window collector: the file of {name} could not be written.");
                }
            });
        }
        catch (Exception ex)
        {
            failed.Add(name);
            Plugin.Log.Error(ex, $"Window collector: {name} could not be written down.");
        }
    }

    public void Draw()
    {
        ImGui.TextWrapped("While you play, every window that N'yar'pit does not draw the inside of yet is written down once, after it was open for a second. It changes nothing in the game.");
        var on = configuration.CollectWindows;
        if (ImGui.Checkbox("Write down new windows", ref on))
        {
            configuration.CollectWindows = on;
            configuration.Save();
        }

        var framed = known.Count(window => window.Value);
        ImGui.Text($"Windows: {framed}. Pages, menus and messages without a frame: {known.Count - framed}.");
        string? remove = null;
        DrawList("Windows", true, ref remove);
        DrawList("Without a frame", false, ref remove);
        if (remove == null)
            return;
        try
        {
            File.Delete(FileOf(remove));
            known.Remove(remove);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, $"Window collector: the file of {remove} could not be removed.");
        }
    }

    private void DrawList(string title, bool frame, ref string? remove)
    {
        if (!ImGui.TreeNode($"{title}##collected"))
            return;
        foreach (var (name, hasFrame) in known)
        {
            if (hasFrame != frame)
                continue;
            ImGui.PushStyleColor(ImGuiCol.Text, 0xFF7070FF);
            if (ImGui.SmallButton($"Remove##collected{name}"))
                remove = name;
            ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("It is written down again the next time it is open.");
            ImGui.SameLine();
            ImGui.TextUnformatted(name);
        }
        ImGui.TreePop();
    }
}
