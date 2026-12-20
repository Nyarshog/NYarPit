using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NYarPit;

// For when there is no room for a hook (notes/speed.md). Dalamud's library needs free memory within 2 GB of the function that takes over,
// and .NET sometimes puts ours in a stretch that the game has filled. Then the hook gets a signpost instead: a jump to our function, in a piece of
// memory of our own next to the game's program, where there is room. Nothing of the game's own memory is written here.
// Only on the game's main thread (Hooks.At).
internal static unsafe class HookSignposts
{
    private const int PageSize = 0x1000, PieceSize = 0x10000; // Windows gives out memory in pieces of 64 KB; every signpost has a page of its own
    private const long Farthest = 1L << 30; // from the end of the game's program: still enough room within 2 GB on all sides
    private const int Reserve = 0x2000, Commit = 0x1000, Free = 0x10000;
    private const int ReadWrite = 0x04, ExecuteRead = 0x20, NoAccess = 0x01;

    // Our functions: .NET would clean them up, as only the signpost knows them.
    private static readonly List<Delegate> Kept = [];
    private static nint piece;
    private static int used;

    // The same function by way of a signpost. The memory is never given back (64 KB for every 16 hooks): the game could just be passing through.
    public static T To<T>(T detour) where T : Delegate
    {
        if (piece == 0 || used == PieceSize / PageSize)
        {
            piece = FindPiece();
            used = 0;
        }
        var at = piece + used * PageSize;
        if (VirtualAlloc(at, PageSize, Commit, ReadWrite) == 0)
            throw new InvalidOperationException($"No memory for a signpost, error {Marshal.GetLastPInvokeError()}.");
        used++;

        // jmp [the 8 bytes right behind it]
        ReadOnlySpan<byte> jump = [0xFF, 0x25, 0, 0, 0, 0];
        jump.CopyTo(new Span<byte>((void*)at, jump.Length));
        *(long*)(at + jump.Length) = Marshal.GetFunctionPointerForDelegate(detour);
        if (!VirtualProtect(at, PageSize, ExecuteRead, out _))
            throw new InvalidOperationException($"The signpost cannot be used, error {Marshal.GetLastPInvokeError()}.");
        FlushInstructionCache(-1, at, PageSize);
        Kept.Add(detour);
        return Marshal.GetDelegateForFunctionPointer<T>(at);
    }

    // The first free piece behind the game's program.
    private static nint FindPiece()
    {
        using var game = Process.GetCurrentProcess();
        var program = game.MainModule ?? throw new InvalidOperationException("The game's program was not found.");
        long at = program.BaseAddress + program.ModuleMemorySize;
        var end = at + Farthest;
        while (at < end && VirtualQuery((nint)at, out var region, sizeof(Region)) != 0)
        {
            var next = region.Start + region.Size;
            if (region.State == Free)
            {
                var start = (at + PieceSize - 1) & ~(PieceSize - 1L);
                if (start + PieceSize <= next && VirtualAlloc((nint)start, PieceSize, Reserve, NoAccess) is var found and not 0)
                    return found;
            }
            at = next;
        }
        throw new InvalidOperationException("No room for signposts near the game's program.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Region
    {
        public long Start, WholeStart;
        public int FirstProtection, Partition;
        public long Size;
        public int State, Protection, Kind, Rest;
    }

    [DllImport("kernel32", SetLastError = true)]
    private static extern nint VirtualAlloc(nint at, nint size, int kind, int protection);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool VirtualProtect(nint at, nint size, int protection, out int old);

    [DllImport("kernel32")]
    private static extern nint VirtualQuery(nint at, out Region region, nint size);

    [DllImport("kernel32")]
    private static extern bool FlushInstructionCache(nint process, nint at, nint size);
}
