using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Keys;

using Dalamud.Memory;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace NYarPit;

// Logs in with another character: only after a click in the System menu (CharacterMenu), and only after the player's own "Yes" to the
// game's question whether to log out, or after a click on a card on the title screen (TitleCards). Then the way a player goes: title screen, data center, service account, world, character, "Log in with".
//
// What it does to the game: presses its buttons, one at a time, each only when its window is ready. No hooks, nothing sent by
// ourselves: every check the game has stays. Escape stops it, and so does anything it does not expect (each step has a time limit).
// Which buttons: what the game's windows are called and the numbers they send were looked up in public sources (2026-12-19).
public sealed unsafe class CharacterSwitcher : IDisposable
{
    private enum Step { None, Leaving, Title, Centers, Account, Characters, Login, Entering }

    // For SwitchProgress. Step: 1 to Steps.
    public readonly record struct State(string Who, string Server, int Step, int Steps, string Words, bool Failed);

    internal const uint LogOutCommand = 23; // sheet MainCommand, "Log Out"
    internal const uint AccountQuestion = 11; // sheet Lobby, "Select a service account."
    private const int CenterEvent = 17, WorldEvent = 25, FirstCharacterEvent = 5;
    private const uint CentersButton = 5; // "Data Center" on the title screen
    private const int QuietMs = 600;    // a window has to be there this long before we press something
    private const int NotAskedMs = 4000; // no question and no logging out: the player said no, or the game refused
    private const int WorldMs = 2500;   // how long a world gets to show its characters
    private const int StepMs = 90_000, FailedMs = 12_000, EscapeMs = 4000; // the box with the reason: longer when there is something to read
    private const string Escaped = "you pressed Escape.";
    private const int MapMs = 10_000; // how long the data center map gets to open
    private const int BackMs = 5000;  // the title screen's menu is there again this long: the game did not connect
    private const int ClickMs = 4000, MostClicks = 5; // how long a click on a character gets to bring up the question

    private readonly HashSet<int> triedWorlds = [];
    private (string Who, string Why, long Until)? failed;
    private KnownCharacter? target;
    private int clicks;
    private bool noted;
    private bool stopWanted;         // Escape while the game connects: we stop once it is done
    private long pressedAt, writeAt; // "Data Center" was pressed; write down the title screen then
    private Step step;
    private long stepAt, aliveAt, readyAt, worldAt, titleAt;

    public CharacterSwitcher() => Plugin.Framework.Update += OnUpdate;

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Finish();
    }

    // Before the player's answer another character can still be picked.
    public bool Busy => step > Step.Leaving || (step == Step.Leaving && Plugin.Condition[ConditionFlag.LoggingOut]);

    // The game is asking (or about to ask) whether to log out for this one. Null: not now.
    public KnownCharacter? Asking => step == Step.Leaving ? target : null;

    // Null: nothing to show.
    public State? Progress
    {
        get
        {
            const int steps = (int)Step.Entering;
            if (failed is { } last)
                return Environment.TickCount64 < last.Until ? new State(last.Who, "", 0, steps, last.Why, true) : null;
            if (target is not { } who || !Busy)
                return null;
            var words = step switch
            {
                Step.Leaving => Lang.Of("Logging out"),
                Step.Title => Lang.Of("Title screen"),
                Step.Centers => Lang.Of("Choosing the data center"),
                Step.Account when stopWanted => Lang.Of("Stopping as soon as the game is connected"),
                Step.Account => who.Account < 0 ? Lang.Of("Connecting. If the game asks, pick the service account.") : Lang.Of("Connecting to the data center"),
                Step.Characters => Lang.Of("Looking for the character"),
                Step.Login => Lang.Of("Confirming"),
                _ => Lang.Of("Entering the game"),
            };
            return new State(who.Name, CharacterList.WorldOf(who.Home).Name, (int)step, steps, step is Step.Title or Step.Characters or Step.Login ? words + (words.EndsWith('.') ? " " : ".  ") + Lang.Of("Escape stops it.") : words, false);
        }
    }

    // Not from inside a click of the game: in an update.
    public void Start(KnownCharacter character)
    {
        if (Busy || !Plugin.ClientState.IsLoggedIn || character.Id == CharacterList.Current)
            return;
        var condition = Plugin.Condition;
        if (condition[ConditionFlag.BoundByDuty] || condition[ConditionFlag.BoundByDuty56] || condition[ConditionFlag.BoundByDuty95] || condition[ConditionFlag.InCombat])
        {
            Plugin.ChatGui.PrintError(Lang.Of("You cannot switch characters in a duty or in combat."), "N'yar'pit");
            return;
        }
        Aim(character);
        Go(Step.Leaving);
        UIModule.Instance()->ExecuteMainCommand(LogOutCommand);
    }

    public void StartFromTitle(KnownCharacter character)
    {
        if (step != Step.None || !OnTitleScreen)
            return;
        Aim(character);
        Go(Step.Title);
    }

    private void Aim(KnownCharacter character)
    {
        target = character;
        failed = null;
        clicks = 0;
        noted = stopWanted = false;
        pressedAt = 0;
    }

    // With its menu there and nothing going on.
    public static bool OnTitleScreen => !Plugin.ClientState.IsLoggedIn && TitleMenu() != null && Window("TitleDCWorldMap") == null && !OtherWindow();

    // Options, movies, the version: with one of them open the title screen must not be told to do something else.
    private static bool OtherWindow()
    {
        ref var units = ref RaptureAtkUnitManager.Instance()->AtkUnitManager.AllLoadedUnitsList;
        for (var i = 0; i < units.Count; i++)
        {
            var addon = units.Entries[i].Value;
            if (addon != null && addon->IsVisible && addon->WindowNode != null && addon->NameString != "TalkSubtitle") // the subtitles: always there, empty
                return true;
        }
        return false;
    }

    // For the log when the title screen does not do what we expect. Only reads.
    private static void WriteDown(string when)
    {
        try
        {
            var windows = new List<string>();
            ref var units = ref RaptureAtkUnitManager.Instance()->AtkUnitManager.AllLoadedUnitsList;
            for (var i = 0; i < units.Count; i++)
            {
                var addon = units.Entries[i].Value;
                if (addon != null && (addon->IsVisible || addon->NameString.Contains("Title", StringComparison.Ordinal)))
                    windows.Add($"{addon->NameString}(shown {addon->IsVisible}, ready {addon->IsReady}, alpha {(addon->RootNode == null ? -1 : addon->RootNode->Color.A)})");
            }
            var state = new List<string>();
            var agent = AgentLobby.Instance();
            if (agent != null)
            {
                object lobby = *agent;
                foreach (var field in typeof(AgentLobby).GetFields())
                    if (!field.IsStatic && (field.FieldType.IsPrimitive || field.FieldType.IsEnum))
                        state.Add($"{field.Name} {field.GetValue(lobby)}");
            }
            Plugin.Log.Information($"CharacterSwitcher, {when}: windows: {string.Join(", ", windows)}. Lobby: {string.Join(", ", state)}.");
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "CharacterSwitcher: could not write down the title screen.");
        }
    }

    // Null: not there, still fading in, or connecting already.
    private static AtkUnitBase* TitleMenu()
    {
        var title = Window("_TitleMenu");
        var menu = title == null ? null : NodeLab.FindNode(&title->UldManager, 3);
        return menu != null && menu->Color.A == 255 && Window("TitleConnect") == null ? title : null;
    }

    private void Go(Step next)
    {
        Plugin.Log.Information($"CharacterSwitcher: {step} -> {next}.");
        step = next;
        stepAt = aliveAt = Environment.TickCount64;
        readyAt = worldAt = 0;
        titleAt = stepAt;
        triedWorlds.Clear();
    }

    private void Finish()
    {
        step = Step.None;
        target = null;
    }

    private void Stop(string why)
    {
        var showMs = why == Escaped ? EscapeMs : FailedMs;
        Plugin.Log.Warning($"CharacterSwitcher: stopped in {step}: {why}");
        why = Lang.Of(why);
        failed = (target?.Name ?? "", char.ToUpperInvariant(why[0]) + why[1..], Environment.TickCount64 + showMs);
        Finish();
    }

    private void OnUpdate(IFramework framework)
    {
        if (writeAt != 0 && Environment.TickCount64 >= writeAt)
        {
            writeAt = 0;
            WriteDown("a moment after Escape");
        }
        if (step == Step.None || target == null)
            return;
        using var measured = SpeedTest.Of("CharacterSwitcher.OnUpdate");
        try
        {
            var now = Environment.TickCount64;
            if (step == Step.Leaving)
            {
                Leave(now);
                return;
            }
            if (step == Step.Entering)
            {
                // From here on it is the game's: a queue or an error is in the middle of the screen.
                if (Window("SelectOk") != null || now - stepAt > StepMs || (Plugin.ObjectTable.LocalPlayer != null && !Plugin.Condition[ConditionFlag.BetweenAreas]))
                    Finish();
                return;
            }
            if (Plugin.ClientState.IsLoggedIn)
                Finish(); // the player was faster
            else if (Plugin.KeyState[VirtualKey.ESCAPE] && step == Step.Account)
            {
                // Not in the middle of connecting: after that the title screen no longer opened its data center map (seen in game, 2026-12-19).
                if (!stopWanted)
                {
                    WriteDown("Escape while connecting");
                    writeAt = now + 3000;
                }
                stopWanted = true;
                PickAccount(now);
            }
            else if (Plugin.KeyState[VirtualKey.ESCAPE] || (stopWanted && step == Step.Characters))
                Stop(Escaped);
            else if (now - stepAt > StepMs)
                Stop("the game took too long, or asked something else. Go on from here yourself.");
            else if (step == Step.Title)
                PickCenters(now);
            else if (step == Step.Centers)
                PickCenter(now);
            else if (step == Step.Account)
                PickAccount(now);
            else if (step == Step.Characters)
                PickCharacter(now);
            else
                Confirm(now);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "CharacterSwitcher failed.");
            Stop("something went wrong, see /xllog.");
        }
    }

    // The game asks, the player answers. "No": nothing happens for a moment, and we forget about it.
    private void Leave(long now)
    {
        if (!Plugin.ClientState.IsLoggedIn)
        {
            Go(Step.Title);
            return;
        }
        var agent = AgentLobby.Instance();
        if (Window("SelectYesno") != null || Plugin.Condition[ConditionFlag.LoggingOut] || Plugin.Condition[ConditionFlag.BetweenAreas] || Plugin.ObjectTable.LocalPlayer == null
            || (agent != null && agent->FramesUntilLogout > 0))
            aliveAt = now;
        if (now - aliveAt > NotAskedMs)
        {
            Plugin.Log.Information("CharacterSwitcher: not logging out.");
            Finish();
        }
    }

    private void PickCenters(long now)
    {
        if (Window("TitleDCWorldMap") != null)
        {
            Go(Step.Centers);
            return;
        }
        if (pressedAt != 0 && now - pressedAt > MapMs)
        {
            WriteDown("the data center map does not open");
            Stop("the title screen does not react. If its menu does not come back, restart the game.");
            return;
        }
        var title = TitleMenu();
        if (!Quiet(now, title != null && !OtherWindow()) || pressedAt != 0)
            return;
        var button = title->GetComponentButtonById(CentersButton);
        if (button == null || !button->IsEnabled)
            return;
        pressedAt = now; // once: not again while it opens
        Press(title, button);
    }

    private void PickCenter(long now)
    {
        var map = Window("TitleDCWorldMap");
        if (!Quiet(now, map != null))
            return;
        var center = CharacterList.WorldOf(target!.World).CenterId;
        if (center == 0)
        {
            Stop("its data center is not known.");
            return;
        }
        Plugin.Log.Information($"CharacterSwitcher: data center {center}, service account {target.Account}.");
        Send(map, CenterEvent, (int)center);
        Go(Step.Account);
    }

    // With more than one service account the game asks which.
    private void PickAccount(long now)
    {
        if (Window("_CharaSelectListMenu") != null)
        {
            Go(Step.Characters);
            return;
        }
        // Back on the title screen: the game did not connect, or the player went back.
        // Only after a while: between connecting and the question for the account it looks the same for a moment (seen in game, 2026-12-19).
        if (!OnTitleScreen)
            titleAt = now;
        if (now - titleAt > BackMs)
        {
            Stop(stopWanted ? Escaped : "the game went back to the title screen.");
            return;
        }
        var question = Window("SelectString");
        if (!Quiet(now, question != null))
            return;
        if (stopWanted)
        {
            Stop(Escaped);
            return;
        }
        var words = NodeLab.FindNode(&question->UldManager, 2);
        var list = ((AddonSelectString*)question)->PopupMenu.PopupMenu.List;
        var account = target!.Account;
        if (words == null || words->Type != NodeType.Text || list == null || account < 0 || account >= list->ListLength
            || Plain(((AtkTextNode*)words)->NodeText.AsSpan()) != Plain(Plugin.DataManager.GetExcelSheet<Lobby>().GetRow(AccountQuestion).Text.ExtractText()))
            return; // not known: the player picks, then we go on
        question->FireCallbackInt(account);
    }

    private void PickCharacter(long now)
    {
        if (Window("SelectYesno") != null)
        {
            Go(Step.Login); // looks at what it asks
            return;
        }
        var screen = Window("_CharaSelectListMenu");
        var agent = AgentLobby.Instance();
        // Not asked: the agent's "TemporaryLocked", and whether the world list shows (stuck here in game, 2026-12-19). Written down instead.
        if (!Quiet(now, screen != null && agent != null))
            return;
        var worldList = (AtkUnitBase*)Plugin.GameGui.GetAddonByName("_CharaSelectWorldServer").Address;
        if (!noted)
            Plugin.Log.Information($"CharacterSwitcher: {agent->LobbyData.CharaSelectEntries.Count} characters here, world list there {worldList != null}, shown {worldList != null && worldList->IsVisible}, locked {agent->TemporaryLocked}.");
        noted = true;

        var entries = agent->LobbyData.CharaSelectEntries.AsSpan();
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = entries[i].Value;
            if (entry == null || entry->ContentId != target!.Id)
                continue;
            const CharaSelectCharacterEntryLoginFlags away = CharaSelectCharacterEntryLoginFlags.Unk32;
            const CharaSelectCharacterEntryLoginFlags blocked = CharaSelectCharacterEntryLoginFlags.Locked | CharaSelectCharacterEntryLoginFlags.NameChangeRequired | CharaSelectCharacterEntryLoginFlags.MissingExVersionForLogin;
            if ((entry->LoginFlags & away) != 0)
                Stop("it is visiting another data center. We know where now: try again.");
            else if ((entry->LoginFlags & blocked) != 0)
                Stop("the game does not let this character log in as it is.");
            else if (clicks++ >= MostClicks)
                Stop("the game does not react to the click on it.");
            else
            {
                Plugin.Log.Information($"CharacterSwitcher: clicking character {i + 1} of {entries.Length}, marks {entry->LoginFlags}.");
                ClickCharacter(screen, i);
                Go(Step.Login);
            }
            return;
        }

        // Not on this world: the one it was on last, its own, then all others.
        if (now - worldAt < WorldMs || worldList == null || !worldList->IsReady)
            return;
        var worlds = Worlds();
        if (worlds.Count == 0)
            return;
        var next = worlds.IndexOf(CharacterList.WorldOf(target!.World).Name);
        if (next < 0 || triedWorlds.Contains(next))
            next = worlds.IndexOf(CharacterList.WorldOf(target.Home).Name);
        if (next < 0 || triedWorlds.Contains(next))
            next = worlds.FindIndex(w => !triedWorlds.Contains(worlds.IndexOf(w)));
        if (next < 0)
        {
            Stop("it is not on this service account and data center. Open the selection screen it is on once, then we know.");
            return;
        }
        triedWorlds.Add(next);
        worldAt = now;
        Plugin.Log.Information($"CharacterSwitcher: looking on {worlds[next]}.");
        Send(worldList, WorldEvent, 0, next);
    }

    // Only a question with the right name in it: "Log in with ...?"
    private void Confirm(long now)
    {
        var question = Window("SelectYesno");
        if (!Quiet(now, question != null))
        {
            if (question == null && now - stepAt > ClickMs)
                Go(Step.Characters); // the click came too early: again
            return;
        }
        var words = ((AddonSelectYesno*)question)->PromptText;
        if (words == null || !Plain(words->NodeText.AsSpan()).Contains(Plain(target!.Name), StringComparison.Ordinal))
        {
            Stop("the game asks something else.");
            return;
        }
        question->FireCallbackInt(0);
        Plugin.Log.Information("CharacterSwitcher: logging in.");
        Go(Step.Entering);
    }

    // ---------- The game's windows ----------

    // Null: not there, or not shown.
    private static AtkUnitBase* Window(string name)
    {
        var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(name).Address;
        return addon != null && addon->IsReady && addon->IsVisible ? addon : null;
    }

    // True once something was ready for a moment. Then it starts to count again, so nothing is pressed twice in a row.
    private bool Quiet(long now, bool ready)
    {
        if (!ready)
            readyAt = 0;
        else if (readyAt == 0)
            readyAt = now;
        if (!ready || now - readyAt < QuietMs)
            return false;
        readyAt = now;
        return true;
    }

    // The texts as the world list shows them, in its order.
    private static List<string> Worlds()
    {
        var names = new List<string>();
        var texts = AtkStage.Instance()->GetStringArrayData()[1];
        for (var i = 0; texts != null && i < texts->Size && i < 60; i++)
        {
            var name = texts->StringArray[i].Value == null ? "" : MemoryHelper.ReadStringNullTerminated((nint)texts->StringArray[i].Value).Trim();
            if (name == "")
                break;
            names.Add(name);
        }
        return names;
    }

    private static void Send(AtkUnitBase* addon, params int[] numbers)
    {
        if (addon == null)
            return;
        var values = stackalloc AtkValue[numbers.Length];
        for (var i = 0; i < numbers.Length; i++)
        {
            values[i] = default;
            values[i].SetInt(numbers[i]);
        }
        addon->FireCallback((uint)numbers.Length, values, true);
    }

    // With the button's own event, as if it was clicked.
    private static void Press(AtkUnitBase* addon, AtkComponentButton* button)
    {
        var owner = button->AtkComponentBase.OwnerNode;
        for (var found = owner == null ? null : owner->AtkResNode.AtkEventManager.Event; found != null; found = found->NextEvent)
        {
            if (found->State.EventType != AtkEventType.ButtonClick)
                continue;
            var data = new AtkEventData();
            addon->ReceiveEvent(AtkEventType.ButtonClick, (int)found->Param, found, &data);
            return;
        }
        throw new InvalidOperationException("The game's button has no click.");
    }

    private static void ClickCharacter(AtkUnitBase* addon, int index)
    {
        var click = new AtkEvent { Listener = (AtkEventListener*)addon, Target = &AtkStage.Instance()->AtkEventTarget };
        var data = new AtkEventData(); // all 0: the left mouse button
        addon->ReceiveEvent(AtkEventType.MouseClick, FirstCharacterEvent + index, &click, &data);
    }

    private static string Plain(ReadOnlySpan<byte> text) => Plain(Dalamud.Game.Text.SeStringHandling.SeString.Parse(text).TextValue);

    // Line breaks and spaces differ between the sheet and the window.
    private static string Plain(string text) => string.Concat(text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
