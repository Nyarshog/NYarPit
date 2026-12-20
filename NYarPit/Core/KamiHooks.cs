using System;
using System.Diagnostics;
using System.Reflection;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using KamiToolKit;

namespace NYarPit;

// KamiToolKit makes a hook of its own when it starts. Does that one fail, then none of our native pieces show. So what it asks Dalamud for goes
// by way of Hooks.Make, which tries again with a signpost when there is no room. All the rest is passed on as it is.
// Only for the KamiToolKit in our own folder: other plugins have theirs.
internal sealed unsafe class KamiHooks(IGameInteropProvider dalamud) : IGameInteropProvider
{
    // Before KamiToolKit starts. It remembers each of Dalamud's services in a field: ours goes in there first (looked up in 3.0.59).
    // With another version that has no such field: as before, without signposts.
    public static void PutIn()
    {
        try
        {
            var services = typeof(KamiToolKitLibrary).Assembly.GetType("KamiToolKit.Internal.Classes.DalamudServices");
            var remembered = services?.GetNestedType("ServiceInstance`1", BindingFlags.NonPublic | BindingFlags.Public)?.MakeGenericType(typeof(IGameInteropProvider));
            var field = remembered?.GetField("<Instance>k__BackingField", BindingFlags.NonPublic | BindingFlags.Static);
            if (field == null || field.IsInitOnly)
            {
                Plugin.Log.Warning("KamiHooks: KamiToolKit is made differently now, its hook gets no signpost.");
                return;
            }
            field.SetValue(null, new KamiHooks(Plugin.GameInterop));
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "KamiHooks: KamiToolKit's hook gets no signpost.");
        }
    }

    public Hook<T> HookFromAddress<T>(nint procAddress, T detour, IGameInteropProvider.HookBackend backend) where T : Delegate => Hooks.Make(procAddress, detour);

    public Hook<T> HookFromAddress<T>(nuint procAddress, T detour, IGameInteropProvider.HookBackend backend) where T : Delegate => Hooks.Make((nint)procAddress, detour);

    public Hook<T> HookFromAddress<T>(void* procAddress, T detour, IGameInteropProvider.HookBackend backend) where T : Delegate => Hooks.Make((nint)procAddress, detour);

    public void InitializeFromAttributes(object self) => dalamud.InitializeFromAttributes(self);

    public Hook<T> HookFromFunctionPointerVariable<T>(nint address, T detour) where T : Delegate => dalamud.HookFromFunctionPointerVariable(address, detour);

    public Hook<T> HookFromImport<T>(ProcessModule? module, string moduleName, string functionName, uint hintOrOrdinal, T detour) where T : Delegate
        => dalamud.HookFromImport(module, moduleName, functionName, hintOrOrdinal, detour);

    public Hook<T> HookFromSymbol<T>(string moduleName, string exportName, T detour, IGameInteropProvider.HookBackend backend) where T : Delegate
        => dalamud.HookFromSymbol(moduleName, exportName, detour);

    public Hook<T> HookFromSignature<T>(string signature, T detour, IGameInteropProvider.HookBackend backend) where T : Delegate
        => dalamud.HookFromSignature(signature, detour);
}
