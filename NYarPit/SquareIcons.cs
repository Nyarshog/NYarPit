using System;
using System.Collections.Generic;

namespace SamplePlugin;

// Square debuff pictures without the game's frame, cut out of the game's own 48x64 icons. Measured on all debuff icons
// (2026-12-15): the frame's inside starts at x 4, y 12 and ends in a point at the bottom, so the largest square without
// any frame is the one below.
// Debuffs with stacks have one picture per stack, with the number painted over the top right corner (and sticking out of
// the frame). The number is found by comparing the pictures of all stacks and filled in: we write our own number instead.
public sealed class SquareIcons(Func<uint, byte[]?> load)
{
    public const int Side = 36;
    private const int Left = 6, Top = 15;
    private const int FileWidth = 48, FileHeight = 64;

    // The painted number is always right of and above this (in the square).
    private const int NumberLeft = 14, NumberBottom = 18;

    private readonly Dictionary<(uint, int), byte[]?> kept = [];

    // A square, 4 bytes per pixel (blue, green, red, alpha): Side x Side for statuses, larger for other square icons (actions). Null: no such picture.
    public byte[]? Get(uint icon, int maxStacks)
    {
        if (kept.TryGetValue((icon, maxStacks), out var found))
            return found;

        var first = Cut(icon) ?? CutSquare(icon);
        if (first is { Length: Side * Side * 4 } && maxStacks > 1)
            RemoveNumber(first, Others(first, icon, maxStacks));
        return kept[(icon, maxStacks)] = first;
    }

    // Icons that are square already (actions: 80x80, all checked): without the outer 5%, the rounded corners and edge.
    private byte[]? CutSquare(uint icon)
    {
        var file = load(icon);
        var side = file == null ? 0 : (int)MathF.Round(MathF.Sqrt(file.Length / 4f));
        if (file == null || side < 20 || side * side * 4 != file.Length)
            return null;
        var edge = side / 20;
        var inside = side - 2 * edge;
        var square = new byte[inside * inside * 4];
        for (var y = 0; y < inside; y++)
            Array.Copy(file, ((y + edge) * side + edge) * 4, square, y * inside * 4, inside * 4);
        for (var i = 3; i < square.Length; i += 4)
            square[i] = 255;
        return square;
    }

    private byte[]? Cut(uint icon)
    {
        var file = load(icon);
        if (file == null || file.Length != FileWidth * FileHeight * 4)
            return null;

        var square = new byte[Side * Side * 4];
        for (var y = 0; y < Side; y++)
            Array.Copy(file, ((y + Top) * FileWidth + Left) * 4, square, y * Side * 4, Side * 4);
        for (var i = 3; i < square.Length; i += 4)
            square[i] = 255;
        return square;
    }

    // The other stacks of the same picture (the part without number must be the same).
    private List<byte[]> Others(byte[] first, uint icon, int maxStacks)
    {
        var others = new List<byte[]>();
        for (var i = 1; i < Math.Min(maxStacks, 16); i++)
        {
            var other = Cut(icon + (uint)i);
            if (other == null)
                break;

            var difference = 0L;
            for (var y = NumberBottom; y < Side; y++)
                for (var x = 0; x < Side; x++)
                    difference += Difference(first, other, (y * Side + x) * 4);
            if (difference > Side * (Side - NumberBottom) * 24L)
                break;
            others.Add(other);
        }
        return others;
    }

    // The number is where the stacks differ. Each column of it is filled with the picture right below, mirrored.
    private static void RemoveNumber(byte[] square, List<byte[]> others)
    {
        var bottoms = new int[Side];
        Array.Fill(bottoms, -1);
        for (var x = NumberLeft; x < Side; x++)
            for (var y = 0; y < NumberBottom; y++)
                if (others.Exists(o => Difference(square, o, (y * Side + x) * 4) > 60))
                    bottoms[x] = y;

        for (var x = NumberLeft; x < Side; x++)
        {
            // One more pixel around it, for the number's soft shadow.
            var bottom = -1;
            for (var near = Math.Max(0, x - 1); near <= Math.Min(Side - 1, x + 1); near++)
                bottom = Math.Max(bottom, bottoms[near]);
            if (bottom < 0)
                continue;
            bottom = Math.Min(bottom + 1, Side / 2 - 1);
            for (var y = 0; y <= bottom; y++)
                Array.Copy(square, ((2 * bottom + 1 - y) * Side + x) * 4, square, (y * Side + x) * 4, 4);
        }
    }

    private static int Difference(byte[] a, byte[] b, int at)
        => Math.Abs(a[at] - b[at]) + Math.Abs(a[at + 1] - b[at + 1]) + Math.Abs(a[at + 2] - b[at + 2]);
}
