using System;
using System.Collections.Generic;
using System.Linq;

namespace BimTd.Revit
{
    internal struct ClashBounds
    {
        internal readonly double MinX, MinY, MinZ, MaxX, MaxY, MaxZ;

        internal ClashBounds(double minX, double minY, double minZ, double maxX, double maxY, double maxZ)
        {
            MinX = minX;
            MinY = minY;
            MinZ = minZ;
            MaxX = maxX;
            MaxY = maxY;
            MaxZ = maxZ;
        }

        internal bool Intersects(ClashBounds other)
        {
            return Math.Max(MinX, other.MinX) < Math.Min(MaxX, other.MaxX)
                && Math.Max(MinY, other.MinY) < Math.Min(MaxY, other.MaxY)
                && Math.Max(MinZ, other.MinZ) < Math.Min(MaxZ, other.MaxZ);
        }
    }

    internal static class ClashBroadphase
    {
        internal static IEnumerable<Tuple<T, T>> Pairs<T>(IEnumerable<T> items, Func<T, ClashBounds> bounds)
        {
            var entries = items.Select(item => Tuple.Create(item, bounds(item))).ToArray();
            if (entries.Length < 2) yield break;

            // Sweep along the model's longest dimension to reduce work for tall and linear models.
            var x = entries.Max(entry => entry.Item2.MaxX) - entries.Min(entry => entry.Item2.MinX);
            var y = entries.Max(entry => entry.Item2.MaxY) - entries.Min(entry => entry.Item2.MinY);
            var z = entries.Max(entry => entry.Item2.MaxZ) - entries.Min(entry => entry.Item2.MinZ);
            Func<ClashBounds, double> lower = box => box.MinX;
            Func<ClashBounds, double> upper = box => box.MaxX;
            if (y > x && y >= z) { lower = box => box.MinY; upper = box => box.MaxY; }
            if (z > x && z > y) { lower = box => box.MinZ; upper = box => box.MaxZ; }
            var sorted = entries.OrderBy(entry => lower(entry.Item2)).ToArray();

            for (int i = 0; i < sorted.Length; i++)
            {
                var first = sorted[i];
                var limit = upper(first.Item2);
                for (int j = i + 1; j < sorted.Length && lower(sorted[j].Item2) < limit; j++)
                {
                    var second = sorted[j];
                    if (first.Item2.Intersects(second.Item2))
                        yield return Tuple.Create(first.Item1, second.Item1);
                }
            }
        }
    }
}
