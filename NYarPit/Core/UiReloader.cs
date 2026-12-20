using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace NYarPit;

// Misc. "Reload the game's UI" and /nyprl: what a visit to the Aesthetician does to the interface, without the visit.
// The game's own steps (read in its program file, and seen in the owner's recording of 2026-12-16): drop the current interface,
// ask for the title screen one, wait until it is ready, then the same again for the normal one.
// The plugins picked in the options are off meanwhile, so they let go of the game's old pictures and load the new ones after.
// One step per frame, only while the character is free. Once the normal interface is gone, getting it back goes before everything.
public sealed unsafe class UiReloader : IDisposable
{
    private enum Step { Idle, StoppingPlugins, Away, Back }

    private const int DropSceneIndex = 0x258 / 8;
    private const int PluginsStopMs = 8000;  // longest wait for the plugins to stop
    private const int PluginsSettleMs = 1500; // "not loaded" already counts while a plugin is still cleaning up
    private const int SceneReadyMs = 10000;  // normally about 0.15 seconds

    // The start of the "drop the current interface" function (index 75, not in the library): a game update can move it. -1 = any byte.
    private static readonly int[] DropSceneStart =
        [0x40, 0x53, 0x48, 0x83, 0xEC, 0x20, 0x48, 0x8B, 0xD9, 0xE8, -1, -1, -1, -1, 0xB8, 2, 0, 0, 0, 0x66, 0x89, 0x83, 0x10, 0x83, 0, 0];

    // Being in one of these is fine. Anything else (combat, duty, cutscene, crafting, trading...) = no reload.
    private static readonly HashSet<ConditionFlag> Harmless =
    [
        ConditionFlag.NormalConditions, ConditionFlag.Mounted, ConditionFlag.Emoting, ConditionFlag.InThatPosition, ConditionFlag.OnFreeTrial,
        ConditionFlag.ParticipatingInCrossWorldPartyOrAlliance, ConditionFlag.RecruitingWorldOnly, ConditionFlag.UsingFashionAccessory,
    ];

    private static nint gameStart, gameEnd; // where the game's program is in memory (slow to ask for, so once)

    private readonly Plugin plugin;
    private readonly List<string> stopped = []; // internal names of the plugins we asked to stop
    private Step step = Step.Idle;
    private long stepSince;
    private long allStoppedSince;

    public bool Busy => step != Step.Idle;
    public string Last { get; private set; } = "";

    public UiReloader(Plugin plugin)
    {
        this.plugin = plugin;
        Plugin.Framework.Update += OnUpdate;
    }

    // Not on the main thread if possible: then a running reload can still finish. Never leave the player without an interface.
    // NOT on the main thread. Comes before Dispose: a reload that is running must finish.
    public void WaitUntilDone()
    {
        var until = Environment.TickCount64 + SceneReadyMs + 2000;
        while (Busy && Environment.TickCount64 < until)
            System.Threading.Thread.Sleep(20);
    }

    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        if (!Busy)
            return;
        Plugin.Log.Warning($"UiReloader: unloaded in the middle of a reload ({step}).");
        if (step == Step.Away)
            TrySwitch(GameUIScene.GameMain);
        StartPlugins();
        step = Step.Idle;
    }

    // Plugins that can be picked. Not ourselves (we do the work), and not Penumbra: without it the game would load its own pictures.
    public static bool CanPick(string internalName) =>
        internalName != Plugin.PluginInterface.InternalName && internalName != "Penumbra";

    // Why it cannot be done now, or null.
    public string? Blocked()
    {
        if (Busy)
            return Lang.Of("a reload is already running");
        if (plugin.QolBarSkin.Busy)
            return Lang.Of("QoL Bar is being restarted, try again in a few seconds");
        return GameBlocked();
    }

    internal static string? GameBlocked()
    {
        try
        {
            if (!Plugin.ClientState.IsLoggedIn || Plugin.ObjectTable.LocalPlayer == null)
                return Lang.Of("no character is logged in");
            foreach (var flag in Plugin.Condition.AsReadOnlySet())
                if (!Harmless.Contains(flag))
                    return Lang.With($"your character is busy ({flag})");
            var module = RaptureAtkModule.Instance();
            if (module == null || module->UIScene != GameUIScene.GameMain || !module->IsUIReady(true))
                return Lang.Of("the game's interface is not ready");
            if (DropScene(module) == null || RaptureAtkModule.MemberFunctionPointers.ChangeUIScene == null)
                return Lang.Of("the game was updated and this has to be looked at again");
            return null;
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, "UiReloader: checking failed.");
            return Lang.Of("checking failed, see /xllog");
        }
    }

    // Called from the button and from /nyprl. Only starts it: the work is done in OnUpdate.
    public void Start()
    {
        if (Blocked() is { } why)
        {
            Say(Lang.With($"The UI was not reloaded: {why}."));
            return;
        }
        Last = Lang.Of("Reloading...");
        stopped.Clear();
        allStoppedSince = 0;
        Go(Step.StoppingPlugins);
        var picked = plugin.Configuration.MiscReloadPlugins;
        foreach (var other in Plugin.PluginInterface.InstalledPlugins.Where(p => p.IsLoaded && CanPick(p.InternalName) && picked.Contains(p.InternalName)).ToList())
        {
            // "temp": if anything goes wrong, the plugin is simply on again at the next game start.
            if (stopped.Contains(other.InternalName) || !Plugin.CommandManager.ProcessCommand($"/xldisableplugintemp \"{other.InternalName}\""))
                continue;
            stopped.Add(other.InternalName);
        }
        Plugin.Log.Information($"UiReloader: started, plugins: {(stopped.Count == 0 ? "none" : string.Join(", ", stopped))}.");
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("UiReloader.OnUpdate");
        if (step == Step.Idle)
            return;
        try
        {
            var waited = Environment.TickCount64 - stepSince;
            switch (step)
            {
                case Step.StoppingPlugins:
                    if (!PluginsStopped(waited))
                        return;
                    // Stopping plugins takes a moment: a fight or a cutscene can have started.
                    if (GameBlocked() is { } why)
                    {
                        Finish(Lang.With($"The UI was not reloaded: {why}."));
                        return;
                    }
                    // Also on when only half of it worked: then the interface is gone and has to come back.
                    if (TrySwitch(GameUIScene.LobbyMain) || RaptureAtkModule.Instance()->UIScene != GameUIScene.GameMain)
                        Go(Step.Away);
                    else
                        Finish(Lang.Of("The UI was not reloaded, see /xllog."));
                    return;

                case Step.Away:
                    var module = RaptureAtkModule.Instance();
                    if (module == null)
                        return;
                    // The game brought its own interface back (logging out, for example): nothing left for us to do.
                    if (module->UIScene == GameUIScene.GameMain)
                    {
                        Go(Step.Back);
                        return;
                    }
                    if (!module->IsUIReady(true) && waited < SceneReadyMs)
                        return;
                    if (waited >= SceneReadyMs)
                        Plugin.Log.Warning("UiReloader: the empty interface never got ready, going back anyway.");
                    if (TrySwitch(GameUIScene.GameMain))
                        Go(Step.Back);
                    else
                        stepSince = Environment.TickCount64 - SceneReadyMs + 1000; // once more in a second
                    return;

                case Step.Back:
                    var back = RaptureAtkModule.Instance();
                    var ready = back != null && back->UIScene == GameUIScene.GameMain && back->IsUIReady(true) && back->AtkModule.IsHudInitialized;
                    if (!ready && waited < SceneReadyMs)
                        return;
                    Finish(ready ? Lang.Of("The UI was reloaded.") : Lang.Of("The UI came back, but the game does not call it ready. See /xllog."));
                    return;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, $"UiReloader: failed while {step}.");
            // With the interface gone, keep trying to get it back. Otherwise stop here.
            if (step == Step.Away)
                stepSince = Environment.TickCount64 - SceneReadyMs + 1000;
            else
                Finish(Lang.Of("Reloading the UI failed, see /xllog."));
        }
    }

    private bool PluginsStopped(long waited)
    {
        if (stopped.Count == 0)
            return true;
        var running = Plugin.PluginInterface.InstalledPlugins.Where(p => p.IsLoaded && stopped.Contains(p.InternalName)).Select(p => p.Name).ToList();
        if (running.Count > 0)
        {
            allStoppedSince = 0;
            if (waited < PluginsStopMs)
                return false;
            Say(Lang.With($"Could not stop: {string.Join(", ", running)}. Reloading the UI without it."));
            return true;
        }
        if (allStoppedSince == 0)
            allStoppedSince = Environment.TickCount64;
        return Environment.TickCount64 - allStoppedSince >= PluginsSettleMs;
    }

    private void StartPlugins()
    {
        foreach (var name in stopped)
        {
            try
            {
                Plugin.CommandManager.ProcessCommand($"/xlenableplugintemp \"{name}\"");
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, $"UiReloader: could not start {name} again.");
            }
        }
        stopped.Clear();
    }

    private void Go(Step next)
    {
        step = next;
        stepSince = Environment.TickCount64;
        Plugin.Log.Debug($"UiReloader: {next}.");
    }

    private void Finish(string result)
    {
        step = Step.Idle;
        StartPlugins();
        Say(result);
    }

    private void Say(string text)
    {
        Last = text;
        Plugin.Log.Information($"UiReloader: {text}");
        Plugin.ChatGui.Print($"N'yar'pit: {text}");
    }

    // The two calls the game makes for every switch, in its order. False = nothing was switched.
    private static bool TrySwitch(GameUIScene scene)
    {
        try
        {
            var module = RaptureAtkModule.Instance();
            var drop = DropScene(module);
            if (module == null || drop == null)
            {
                Plugin.Log.Error("UiReloader: the game's function was not recognized.");
                return false;
            }
            drop(module, 1);
            return module->ChangeUIScene(scene);
        }
        catch (Exception ex)
        {
            Plugin.Log.Error(ex, $"UiReloader: switching to {scene} failed.");
            return false;
        }
    }

    // Null when the function at that place does not start as it did when this was written.
    private static delegate* unmanaged<RaptureAtkModule*, byte, void> DropScene(RaptureAtkModule* module)
    {
        if (module == null)
            return null;
        var address = (*(nint**)module)[DropSceneIndex];
        if (gameEnd == 0 && Process.GetCurrentProcess().MainModule is { } game)
            (gameStart, gameEnd) = (game.BaseAddress, game.BaseAddress + game.ModuleMemorySize);
        if (address < gameStart || address > gameEnd - DropSceneStart.Length)
            return null;
        for (var i = 0; i < DropSceneStart.Length; i++)
            if (DropSceneStart[i] >= 0 && Marshal.ReadByte(address, i) != DropSceneStart[i])
                return null;
        return (delegate* unmanaged<RaptureAtkModule*, byte, void>)address;
    }
}
