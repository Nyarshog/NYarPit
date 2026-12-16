namespace SamplePlugin;

// Only calculations, no game needed (so it can be tested outside of it).
public static unsafe class CopyOrder
{
    // list: pieces, count of them. The group: "copies" pieces, one behind the other in memory from "first" on, "size" bytes each.
    // Puts the group together in that order, at the place of the one that comes first now. All others keep their order.
    // True: something was changed. Null: not exactly this group in the list, so nothing was touched.
    public static bool? Gather(nint* list, int count, nint first, int copies, int size)
    {
        if (list == null || first == 0 || copies < 1 || size < 1 || copies > count)
            return null;
        var end = first + (nint)copies * size;
        var (start, found, right) = (-1, 0, true);
        for (var i = 0; i < count; i++)
        {
            var node = list[i];
            if (node < first || node >= end)
                continue;
            if ((node - first) % size != 0)
                return null;
            if (start < 0)
                start = i;
            right &= i == start + found && node == first + (nint)found * size;
            found++;
        }
        if (found != copies)
            return null;
        if (right)
            return false;
        var seen = new bool[copies]; // each of them once
        for (var i = start; i < count; i++)
        {
            var node = list[i];
            if (node < first || node >= end)
                continue;
            var number = (int)((node - first) / size);
            if (seen[number])
                return null;
            seen[number] = true;
        }

        // The others move to the back, from the end on, so nothing is overwritten before it is read.
        var to = count - 1;
        for (var i = count - 1; i >= start; i--)
            if (list[i] < first || list[i] >= end)
                list[to--] = list[i];
        for (var i = 0; i < copies; i++)
            list[start + i] = first + (nint)i * size;
        return true;
    }
}
