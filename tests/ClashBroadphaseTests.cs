using System;
using System.Linq;
using BimTd.Revit;

internal static class ClashBroadphaseTests
{
    static int Main()
    {
        var boxes = new[] {
            new ClashBounds(0, 0, 0, 2, 2, 2),
            new ClashBounds(1, 1, 1, 3, 3, 3),
            new ClashBounds(2, 0, 0, 3, 1, 1),
            new ClashBounds(0, 0, 3, 1, 1, 4),
            new ClashBounds(-20, -20, -20, -19, -19, -19),
            new ClashBounds(0.25, 0.25, 0.25, 1, 1, 1),
            new ClashBounds(0.5, 0.5, 0.5, 0.5, 1, 1)
        };
        var pairs = ClashBroadphase.Pairs(Enumerable.Range(0, boxes.Length), index => boxes[index])
            .Select(p => Math.Min(p.Item1, p.Item2) + "/" + Math.Max(p.Item1, p.Item2))
            .OrderBy(x => x).ToArray();
        if (!pairs.SequenceEqual(new[] { "0/1", "0/5" }))
        {
            Console.Error.WriteLine("Expected only positive box overlaps, one row per pair. Found " + string.Join(", ", pairs));
            return 1;
        }
        Console.WriteLine("PASS: separated, face-touching, contained and overlapping boxes");
        return 0;
    }
}
