using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Dalamud.Hooking;

namespace NYarPit;

// Every hook of ours is made here, on the game's main thread. Dalamud switches a new hook on and off again while making it. Our plugin
// starts beside the running game: if the game calls the function right then, our code runs before the hook is stored in its field, has
// no original to call, and the game crashes (2026-12-18, seen in the crash dump: PitAction's "can this button be used").
// On the main thread the game cannot call anything in between. The hook comes back switched off, Enable is for after it is stored.
public static class Hooks
{
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(10);

    // In a development build every hook gets a signpost, so that they are tested all the time. A release only uses them when there is no room.
#if DEBUG
    private static readonly bool AlwaysSignposts = true;
#else
    private static readonly bool AlwaysSignposts = false;
#endif

    // The game had no room left for a hook, not even with a signpost (HookSignposts, notes/speed.md). Only a game restart helps.
    public static bool NoRoom { get; private set; }

    // By name: the exception is of a library of Dalamud's that we do not use ourselves.
    private static bool IsNoRoom(Exception ex)
    {
        for (Exception? one = ex; one != null; one = one.InnerException)
            if (one.GetType().Name == "BufferAllocationException")
                return true;
        return false;
    }

    // file: filled in by itself, for the patch check.
    public static Hook<T> At<T>(nint address, T detour, [CallerFilePath] string file = "") where T : Delegate
    {
        var name = Dependencies.Name(file, typeof(T).Name);
        try
        {
            var hook = MakeSoon(address, detour);
            Dependencies.Add(name, null, null);
            return hook;
        }
        catch (Exception ex)
        {
            Dependencies.Add(name, null, ex.Message);
            throw;
        }
    }

    private static Hook<T> MakeSoon<T>(nint address, T detour) where T : Delegate
    {
        if (address == 0)
            throw new InvalidOperationException($"No address for {typeof(T).Name}.");
        var making = Plugin.Framework.RunOnFrameworkThread(() => Make(address, detour));
        if (making.Wait(LongestWait))
            return making.Result;
        // Made later after all: nobody has it, so it goes away again.
        making.ContinueWith(late => late.Result.Dispose(), TaskContinuationOptions.OnlyOnRanToCompletion);
        throw new TimeoutException($"The game did not answer while making the hook for {typeof(T).Name}.");
    }

    // Only on the game's main thread. Also for KamiToolKit (KamiHooks).
    internal static Hook<T> Make<T>(nint address, T detour) where T : Delegate
    {
        if (!AlwaysSignposts)
        {
            try
            {
                return Plugin.GameInterop.HookFromAddress(address, detour);
            }
            catch (Exception ex) when (IsNoRoom(ex)) // before anything of the game was changed
            {
                Plugin.Log.Warning($"Hooks: no room for {typeof(T).Name}, trying again with a signpost.");
            }
        }
        try
        {
            var hook = Plugin.GameInterop.HookFromAddress(address, HookSignposts.To(detour));
            Plugin.Log.Information($"Hooks: {typeof(T).Name} made with a signpost.");
            return hook;
        }
        catch
        {
            NoRoom = true;
            throw;
        }
    }

    // Looking for the function takes longest, and can be done beside the game.
    public static Hook<T> Find<T>(string signature, T detour, [CallerFilePath] string file = "") where T : Delegate
        => At(Dependencies.Find(signature, typeof(T).Name + " by its bytes", file), detour, file);
}
