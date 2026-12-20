using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace NYarPit.Windows;

// Sharing hotbar rules and trackers (RuleShare): the right click menu of both lists, Paste, and "Delete unused presets".
public partial class MainWindow
{
    private const int SaidMs = 8000;

    private RuleShare? ruleShare;
    private RuleShare Share => ruleShare ??= new RuleShare(plugin.Configuration, plugin.RuleEngine);

    private SharedRules? pasted; // read from the clipboard, waits for "Add"
    private List<string> pastedLines = [];
    private string shareSaid = "";
    private long shareSaidAt;
    private Action? afterList; // asked for in a menu: done once the list is drawn, it goes through the lists

    private void SayShared(string text)
    {
        shareSaid = text;
        shareSaidAt = Environment.TickCount64;
    }

    // Right after a row. Both deletes need Ctrl, like the buttons.
    private void RowMenu(string id, Func<SharedRules> copy, Action duplicate, string deleteLabel, Action delete, Action? deleteAll = null)
    {
        using var menu = ImRaii.ContextPopupItem($"menu{id}");
        if (!menu.Success)
            return;
        if (ImGui.MenuItem(Lang.Label("Copy code")))
            CopyCode(copy);
        Tip("Copies a text that you can send to others. They press Paste here to add it.");
        if (ImGui.MenuItem(Lang.Label("Duplicate")))
            afterList = duplicate;
        ImGui.Separator();
        var ctrl = ImGui.GetIO().KeyCtrl;
        using var color = ImRaii.PushColor(ImGuiCol.Text, new System.Numerics.Vector4(1f, 0.4f, 0.4f, 1f));
        if (ImGui.MenuItem(Lang.Label(deleteLabel), "", false, ctrl))
            afterList = delete;
        MenuTip();
        if (deleteAll == null)
            return;
        if (ImGui.MenuItem(Lang.Label("Delete group and all in it"), "", false, ctrl))
            afterList = deleteAll;
        MenuTip();

        static void MenuTip()
        {
            using var white = ImRaii.PushColor(ImGuiCol.Text, System.Numerics.Vector4.One);
            Tip("Hold Ctrl and click.");
        }
    }

    private void CopyCode(Func<SharedRules> copy)
    {
        try
        {
            var shared = copy();
            var code = RuleShare.ToCode(shared);
            ImGui.SetClipboardText(code);
            SayShared(Lang.With($"Code copied ({code.Length} letters).{(shared.LostPicture ? Lang.Of(" Your own picture cannot be shared: others get our glow instead.") : "")}"));
        }
        catch (Exception ex)
        {
            SayShared("Copying did not work, see /xllog.");
            Plugin.Log.Error(ex, "Sharing: copying failed.");
        }
    }

    // Below the buttons of a list.
    private void DrawSaid()
    {
        if (shareSaid != "" && Environment.TickCount64 - shareSaidAt < SaidMs)
            using (ImRaii.PushColor(ImGuiCol.Text, Cyan))
                ImGui.TextWrapped(Lang.Of(shareSaid));
    }

    // After the list is drawn.
    private void DoAfterList()
    {
        if (afterList is not { } todo)
            return;
        afterList = null;
        todo();
        plugin.Configuration.Save();
    }

    private void PasteButton()
    {
        if (AddButton("Paste"))
        {
            pasted = Share.Read(ImGui.GetClipboardText(), out var why);
            if (pasted == null)
                SayShared(why);
            else
            {
                pastedLines = Share.Describe(pasted);
                ImGui.OpenPopup("pasteRules");
            }
        }
        Tip("Adds rules or trackers from a code you copied. You see what is in it first.");

        ImGui.SetNextWindowSizeConstraints(System.Numerics.Vector2.Zero, new System.Numerics.Vector2(520f * ImGuiHelpers.GlobalScale, float.MaxValue));
        using var popup = ImRaii.Popup("pasteRules");
        if (!popup.Success || pasted is not { } shared)
            return;
        ImGui.Text(Lang.Of("In this code:"));
        ImGui.Separator();
        using (ImRaii.TextWrapPos(500f * ImGuiHelpers.GlobalScale))
            foreach (var line in pastedLines)
                ImGui.TextUnformatted(line);
        ImGui.TextDisabled(Lang.Of("It is added to what you have: nothing of yours is replaced."));
        ImGui.Separator();
        if (AddButton("Add"))
        {
            ImGui.CloseCurrentPopup();
            afterList = () => AddPasted(shared);
        }
        ImGui.SameLine();
        if (ImGui.Button(Lang.Label("Cancel")))
            ImGui.CloseCurrentPopup();
    }

    private void AddPasted(SharedRules shared)
    {
        pasted = null;
        var config = plugin.Configuration;
        var currentJob = RuleEngine.CurrentJob();
        var id = Share.Add(shared, ImGui.GetMainViewport().Size);
        if (shared.IsTrackers)
        {
            pickedTracker = id;
            // So you see it in the list.
            if (config.TrackerGroups.Find(g => g.Id == id) is { } group ? !InTrackerList(group, currentJob) : config.Trackers.Find(t => t.Id == id) is { } one && !InTrackerList(one, null, currentJob))
                trackerJob = "";
            SayShared("Added under Trackers.");
        }
        else
        {
            pickedRule = id;
            if (config.HotbarGroups.Find(g => g.Id == id) is { } group ? !InRuleList(group, currentJob) : HotbarRules.All(config).Find(r => r.Id == id) is { } one && !InRuleList(one, currentJob))
                ruleJob = "";
            SayShared("Added under Hotbar Rules.");
        }
    }

    // ---------- Presets ----------

    private void DeleteUnused<T>(string what, List<T> all, List<T> unused, Func<T, string> name)
    {
        ImGui.SameLine();
        using (ImRaii.Disabled(!ImGui.GetIO().KeyCtrl || unused.Count == 0))
            if (RemoveButton(Lang.With($"Delete unused {Lang.Of(what)}")))
            {
                all.RemoveAll(unused.Contains);
                plugin.Configuration.Save();
            }
        Tip(unused.Count == 0 ? "All of them are in use." : Lang.With($"Hold Ctrl and click to delete those that nothing uses:\n{string.Join("\n", unused.Select(name))}"));
    }
}
