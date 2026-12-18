using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace SamplePlugin;

// .NET translates a method to machine code the first time it runs. All our parts run for the first time in the same few
// frames, so the game stood still for about half a second at loading. Here it is done beforehand, while the plugin loads:
// that is not on the game's main thread, so the game keeps running. Nothing is run, only translated.
public static class WarmUp
{
    private const BindingFlags Every = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    public static void Run()
    {
        if (Plugin.Framework.IsInFrameworkUpdateThread)
            return; // it would be the freeze itself
        var watch = Stopwatch.StartNew();
        var (ours, theirs) = (0, 0);
        try
        {
            ours = Prepare(typeof(WarmUp).Assembly);
            theirs = Prepare(typeof(KamiToolKit.KamiToolKitLibrary).Assembly);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "WarmUp: stopped early. Only means a short freeze at loading.");
        }
        Plugin.Log.Information($"WarmUp: {ours} methods of ours and {theirs} of KamiToolKit in {watch.ElapsedMilliseconds} ms.");
    }

    private static int Prepare(Assembly assembly)
    {
        Type?[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types;
        }

        // At most a quarter of the processor: the game, other clients and other plugins need the rest.
        var count = 0;
        Parallel.ForEach(types, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 6) }, type =>
        {
            if (type == null || type.ContainsGenericParameters)
                return;
            var here = 0;
            try
            {
                foreach (var method in type.GetMethods(Every))
                    here += Prepare(method);
                foreach (var method in type.GetConstructors(Every))
                    if (!method.IsStatic)
                        here += Prepare(method);
            }
            catch (Exception)
            {
                // Something in it cannot be found: translated when it runs, as before.
            }
            Interlocked.Add(ref count, here);
        });
        return count;
    }

    private static int Prepare(MethodBase method)
    {
        if (method.IsAbstract || method.ContainsGenericParameters || method.GetMethodBody() == null)
            return 0;
        try
        {
            RuntimeHelpers.PrepareMethod(method.MethodHandle);
            return 1;
        }
        catch (Exception)
        {
            return 0; // it is translated when it runs, as before
        }
    }
}
