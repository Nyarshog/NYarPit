using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace SamplePlugin;

// READ-ONLY (Inspector tab): what the game does with its whole interface when it rebuilds it (visiting the Aesthetician).
// To find out whether we could start that ourselves ("reload the UI", owner 2026-12-16): the game has a function for it
// (RaptureAtkModule.ChangeUIScene), but nothing says in what order and state the game uses it.
// Only while recording: looks every frame, and writes a line when something changed.
public sealed unsafe class UiSceneRecorder : IDisposable
{
    private const int MostLines = 400;
    private static readonly string[] Windows = ["_ActionBar", "NamePlate", "_ParameterWidget", "ChatLog", "_CharaMakeFeature"];

    private readonly List<string> lines = [];
    private readonly Dictionary<string, string> last = [];
    private HashSet<ConditionFlag> flags = [];
    private bool recording;
    private long startedAt;
    private bool loggedError;

    public UiSceneRecorder() => Plugin.Framework.Update += OnUpdate;

    public void Dispose() => Plugin.Framework.Update -= OnUpdate;

    public void Draw()
    {
        ImGui.TextWrapped("Press Start, visit the Aesthetician, leave again without changing anything, then press Stop and Copy, and paste the result in the chat.");
        if (ImGui.Button(recording ? "Stop##uiscene" : "Start##uiscene"))
        {
            recording = !recording;
            if (recording)
            {
                lines.Clear();
                last.Clear();
                flags = [];
                startedAt = Environment.TickCount64;
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Copy##uiscene"))
            ImGui.SetClipboardText(string.Join("\n", lines));
        ImGui.SameLine();
        ImGui.TextDisabled($"{lines.Count} lines{(recording ? ", recording..." : "")}");
    }

    private void OnUpdate(IFramework framework)
    {
        if (!recording || lines.Count >= MostLines)
            return;
        try
        {
            var module = RaptureAtkModule.Instance();
            if (module == null)
            {
                Note("module", "none");
                return;
            }
            Note("module", "there");
            Note("scene", $"{module->UIScene} ({(int)module->UIScene})");
            Note("mode", $"{module->UIMode} ({(int)module->UIMode})");
            Note("current scene name", module->CurrentUISceneString);
            Note("loading scene name", module->LoadingUISceneString);
            Note("hud ready", module->AtkModule.IsHudInitialized.ToString());
            Note("ui ready", module->IsUIReady(false).ToString());
            Note("logged in", Plugin.ClientState.IsLoggedIn.ToString());
            Note("own character", (Plugin.ObjectTable.LocalPlayer != null).ToString());
            foreach (var window in Windows)
                Note("window " + window, Plugin.GameGui.GetAddonByName(window).Address.ToString("X"));

            var now = Plugin.Condition.AsReadOnlySet().ToHashSet();
            foreach (var flag in now.Except(flags))
                Add($"condition on: {flag}");
            foreach (var flag in flags.Except(now))
                Add($"condition off: {flag}");
            flags = now;
        }
        catch (Exception ex)
        {
            if (!loggedError)
                Plugin.Log.Error(ex, "UiSceneRecorder: reading failed.");
            loggedError = true;
        }
    }

    private void Note(string what, string value)
    {
        if (last.TryGetValue(what, out var before) && before == value)
            return;
        last[what] = value;
        Add($"{what}: {before ?? "(start)"} -> {value}");
    }

    private void Add(string text) => lines.Add($"{(Environment.TickCount64 - startedAt) / 1000.0:0.000}s  {text}");
}
