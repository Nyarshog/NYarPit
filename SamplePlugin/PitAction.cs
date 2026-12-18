using System;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace SamplePlugin;

// Our own button on a hotbar: an action that does not exist in the game, with a number of its own. Pressing it does nothing for
// now (owner, 2026-12-17: kept for something later, see Use). It is put on a hotbar by dragging our button from the minimap (PitButton).
//
// Five hooks, on while the Misc. module is on. Each only answers for our own number, everything else goes to the game unchanged:
// the action's data, its description, its name, "can this button be used", and using an action. Using ours never reaches the game,
// so nothing is ever sent to the server. The way it works was learned from Wrath Combo's buttons; its numbers start at 1'000'000.
//
// The game saves the number with the hotbar. While the plugin is off it does not know the action: read in its program file
// (2026-12-17), the icon, the name, the cooldown and using it all check for that, so the button is just empty then.
public sealed unsafe class PitAction : IDisposable
{
    public const uint Id = 7_700_077;
    // A game icon that no player action, macro or command uses. Ours is drawn over it (JobIcons.Replacing).
    public const uint IconId = 1693;
    private const string Name = "N'yar'pit";
    private const string Description = "Soon™";
    private const int ScanMs = 500;

    private delegate void* RowOf(uint id);
    private delegate byte* NameOf(int kind, uint id, uint detail, uint parameter);

    private readonly Plugin plugin;
    private readonly Hook<RowOf>? row, description;
    private readonly Hook<NameOf>? name;
    private readonly Hook<RaptureHotbarModule.HotbarSlot.Delegates.IsSlotUsable>? usable;
    private readonly Hook<ActionManager.Delegates.UseAction>? use;
    private readonly byte* rowData, nameData, descriptionData;
    private bool on, logged;
    private long nextScan;

    public bool Failed { get; private set; }
    // On at least one button, of any hotbar.
    public bool InUse { get; private set; }

    public PitAction(Plugin plugin)
    {
        this.plugin = plugin;
        try
        {
            // As the game has them in memory: the place of the text, counted from the start, then the text at the end.
            // Never given back: the game may still look at them after our hooks are gone. About 100 bytes.
            const int size = 0x40; // a row of the Action sheet is 0x3F
            var text = Encoding.UTF8.GetBytes(Name);
            rowData = (byte*)NativeMemory.AllocZeroed((nuint)(size + text.Length + 1));
            nameData = rowData + size;
            text.CopyTo(new Span<byte>(nameData, text.Length));
            *(uint*)rowData = size;
            *(ushort*)(rowData + 0x08) = (ushort)IconId;
            rowData[0x22] = 13;   // category: Special
            rowData[0x28] = 1;    // shape: one target
            rowData[0x30] = 1;    // charges
            rowData[0x33] = 1;    // all classes
            rowData[0x37] = 0xFF; // no class of its own
            rowData[0x3B] = 0x08; // can be used on yourself

            text = Encoding.UTF8.GetBytes(Description);
            descriptionData = (byte*)NativeMemory.AllocZeroed((nuint)(4 + text.Length + 1));
            *(uint*)descriptionData = 4;
            text.CopyTo(new Span<byte>(descriptionData + 4, text.Length));

            row = Plugin.GameInterop.HookFromSignature<RowOf>("48 83 EC 28 48 8B 05 ?? ?? ?? ?? 44 8B C1 BA 04 00 00 00", id => id == Id ? rowData : row!.Original(id));
            description = Plugin.GameInterop.HookFromSignature<RowOf>("E8 ?? ?? ?? ?? 4C 8B E0 48 85 FF 0F 84", id => id == Id ? descriptionData : description!.Original(id));
            name = Plugin.GameInterop.HookFromSignature<NameOf>("48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 48 89 7C 24 ?? 41 56 48 83 EC ?? 8B D9 41 8B E9",
                (kind, id, detail, parameter) => id == Id ? nameData : name!.Original(kind, id, detail, parameter));
            usable = Plugin.GameInterop.HookFromAddress<RaptureHotbarModule.HotbarSlot.Delegates.IsSlotUsable>((nint)RaptureHotbarModule.HotbarSlot.MemberFunctionPointers.IsSlotUsable,
                (slot, type, id) => (type == RaptureHotbarModule.HotbarSlotType.Action && id == Id) || usable!.Original(slot, type, id));
            use = Plugin.GameInterop.HookFromAddress<ActionManager.Delegates.UseAction>((nint)ActionManager.MemberFunctionPointers.UseAction, Use);
        }
        catch (Exception ex)
        {
            Failed = true;
            Plugin.Log.Error(ex, "PitAction: could not make the hooks. Our button cannot be put on a hotbar.");
        }
        Plugin.Framework.Update += OnUpdate;
    }

    // Must run on the game's main thread.
    public void Dispose()
    {
        Plugin.Framework.Update -= OnUpdate;
        Switch(false);
        row?.Dispose();
        description?.Dispose();
        name?.Dispose();
        usable?.Dispose();
        use?.Dispose();
    }

    private bool Use(ActionManager* manager, ActionType type, uint id, ulong target, uint extra, ActionManager.UseActionMode mode, uint combo, bool* area)
    {
        if (type != ActionType.Action || id != Id)
            return use!.Original(manager, type, id, target, extra, mode, combo, area);
        // Pressed, by mouse or key. Nothing yet. Whatever comes here later must wait for OnUpdate: the game is still busy now.
        return true;
    }

    private void OnUpdate(IFramework framework)
    {
        using var measured = SpeedTest.Of("PitAction.OnUpdate");
        try
        {
            var wanted = !Failed && plugin.Configuration.MiscEnabled;
            if (on != wanted)
                Switch(wanted);
            if (on && Environment.TickCount64 >= nextScan)
                ReadSlots();
        }
        catch (Exception ex)
        {
            if (!logged)
                Plugin.Log.Error(ex, "PitAction failed.");
            logged = true;
            Failed = true; // switched off at the next frame
        }
    }

    private void Switch(bool wanted)
    {
        if (on == wanted)
            return;
        on = wanted;
        try
        {
            if (wanted)
            {
                row!.Enable();
                description!.Enable();
                name!.Enable();
                usable!.Enable();
                use!.Enable();
            }
            else
            {
                CloseTooltip();
                use!.Disable();
                usable!.Disable();
                name!.Disable();
                description!.Disable();
                row!.Disable();
            }
            ReadSlots();
        }
        catch (Exception ex)
        {
            Failed = true;
            Plugin.Log.Error(ex, "PitAction: switching failed.");
        }
    }

    // The game looks up a button's icon only when something is put on it. So buttons that have ours from before get it again when
    // the plugin starts, and lose it when it stops. What is saved does not change.
    private void ReadSlots()
    {
        nextScan = Environment.TickCount64 + ScanMs;
        InUse = false;
        var module = RaptureHotbarModule.Instance();
        if (module == null || !module->ModuleReady)
            return;
        for (var hotbar = 0u; hotbar < 18; hotbar++)
        {
            for (var i = 0u; i < (hotbar < 10 ? 12u : 16u); i++)
            {
                var slot = module->GetSlotById(hotbar, i);
                if (slot == null || slot->CommandType != RaptureHotbarModule.HotbarSlotType.Action || slot->CommandId != Id)
                    continue;
                InUse |= on;
                if (slot->IconId == IconId != on)
                    slot->Set(RaptureHotbarModule.HotbarSlotType.Action, Id);
            }
        }
    }

    // Puts ours on a button, like dragging an action there. False: that button is not one of the saved hotbars.
    public bool PutOn(RaptureHotbarModule.HotbarSlot* target)
    {
        var module = RaptureHotbarModule.Instance();
        if (!on || Failed || module == null || target == null)
            return false;
        for (var hotbar = 0u; hotbar < 18; hotbar++)
        {
            for (var i = 0u; i < (hotbar < 10 ? 12u : 16u); i++)
            {
                if (module->GetSlotById(hotbar, i) != target)
                    continue;
                // The last value must be whether you are in a PvP area now (read in the game's program file): if it differs, the
                // game leaves the button alone and only saves it in the other set (seen 2026-12-17).
                module->SetAndSaveSlot(hotbar, i, RaptureHotbarModule.HotbarSlotType.Action, Id, false, GameMain.IsInPvPArea());
                nextScan = 0;
                return true;
            }
        }
        return false;
    }

    // The game must not ask for our action any more.
    private static void CloseTooltip()
    {
        var agent = AgentActionDetail.Instance();
        if (agent == null || agent->ActionId != Id)
            return;
        agent->Hide();
        agent->ActionKind = DetailKind.None;
        (agent->ActionId, agent->OriginalId, agent->AdjustedId) = (0, 0, 0);
    }
}
