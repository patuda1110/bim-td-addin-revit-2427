using System;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class ClashSectionBox
    {
        readonly XYZ min, max, origin, right, up, depth;
        readonly XYZ[] corners;

        internal ClashSectionBox(BoundingBoxXYZ box)
        {
            min = box.Min;
            max = box.Max;
            using (var transform = box.Transform)
            {
                origin = transform.Origin;
                right = transform.BasisX;
                up = transform.BasisY;
                depth = transform.BasisZ;
            }
            corners = (from x in new[] { min.X, max.X }
                       from y in new[] { min.Y, max.Y }
                       from z in new[] { min.Z, max.Z }
                       select Point(x, y, z)).ToArray();
        }

        ClashSectionBox(double[] values)
            : this(Vector(values, 0), Vector(values, 3), Vector(values, 6), Vector(values, 9), Vector(values, 12), Vector(values, 15))
        {
        }

        ClashSectionBox(XYZ min, XYZ max, XYZ origin, XYZ right, XYZ up, XYZ depth)
        {
            this.min = min;
            this.max = max;
            this.origin = origin;
            this.right = right;
            this.up = up;
            this.depth = depth;
            corners = (from x in new[] { min.X, max.X }
                       from y in new[] { min.Y, max.Y }
                       from z in new[] { min.Z, max.Z }
                       select Point(x, y, z)).ToArray();
        }

        internal static ClashSectionBox Active(View3D view)
        {
            if (view == null || view.IsTemplate || !view.IsSectionBoxActive) return null;
            using (var box = view.GetSectionBox()) return new ClashSectionBox(box);
        }

        internal static bool IsScopeBox(Element element)
        {
            var category = element == null ? null : element.Category;
            return category != null && RevitDispatcher.Id(category.Id) == (long)BuiltInCategory.OST_VolumeOfInterest;
        }

        internal static ClashSectionBox FromScopeBox(Element scopeBox)
        {
            using (var options = new Options { IncludeNonVisibleObjects = true })
            using (var geometry = scopeBox.get_Geometry(options))
            {
                if (geometry == null) return null;
                var edges = geometry.OfType<Line>().Where(line => line.IsBound).ToArray();
                if (edges.Length != 12) return null;

                // Three incident edges define the size and orientation of the rectangular volume.
                const double tolerance = 1e-6;
                var corner = edges[0].GetEndPoint(0);
                var sides = edges.Select(edge =>
                {
                    var start = edge.GetEndPoint(0);
                    var end = edge.GetEndPoint(1);
                    if (start.DistanceTo(corner) <= tolerance) return end - corner;
                    if (end.DistanceTo(corner) <= tolerance) return start - corner;
                    return null;
                }).Where(side => side != null && side.GetLength() > tolerance).ToArray();
                if (sides.Length != 3) return null;
                var axes = sides.Select(side => side.Normalize()).ToArray();
                double handedness = axes[0].CrossProduct(axes[1]).DotProduct(axes[2]);
                if (Math.Abs(Math.Abs(handedness) - 1) > tolerance) return null;
                if (handedness < 0)
                {
                    Array.Reverse(sides);
                    Array.Reverse(axes);
                }
                return new ClashSectionBox(XYZ.Zero, new XYZ(sides[0].GetLength(), sides[1].GetLength(), sides[2].GetLength()),
                    corner, axes[0], axes[1], axes[2]);
            }
        }

        internal ClashBounds Bounds
        {
            get
            {
                return new ClashBounds(corners.Min(p => p.X), corners.Min(p => p.Y), corners.Min(p => p.Z),
                    corners.Max(p => p.X), corners.Max(p => p.Y), corners.Max(p => p.Z));
            }
        }

        internal static bool SameRegion(ClashSectionBox first, ClashSectionBox second)
        {
            if (first == null || second == null) return first == second;
            const double tolerance = 1e-6;
            return first.corners.All(point => second.corners.Any(other => point.DistanceTo(other) <= tolerance));
        }

        internal void Apply(View3D view)
        {
            using (var transform = Transform.Identity)
            {
                transform.Origin = origin;
                transform.BasisX = right;
                transform.BasisY = up;
                transform.BasisZ = depth;
                using (var box = new BoundingBoxXYZ { Min = min, Max = max, Transform = transform })
                    view.SetSectionBox(box);
            }
            view.IsSectionBoxActive = true;
        }

        internal Solid MakeSolid()
        {
            var outline = new[] { Point(min.X, min.Y, min.Z), Point(max.X, min.Y, min.Z),
                Point(max.X, max.Y, min.Z), Point(min.X, max.Y, min.Z) };
            using (var loop = new CurveLoop())
            {
                for (int index = 0; index < outline.Length; index++)
                    using (var edge = Line.CreateBound(outline[index], outline[(index + 1) % outline.Length]))
                        loop.Append(edge);
                return GeometryCreationUtilities.CreateExtrusionGeometry(new[] { loop }, depth, max.Z - min.Z);
            }
        }

        XYZ Point(double x, double y, double z) { return origin + right * x + up * y + depth * z; }

        internal string Encode()
        {
            return string.Join("|", new[] { min, max, origin, right, up, depth }
                .SelectMany(point => new[] { point.X, point.Y, point.Z })
                .Select(number => number.ToString("R", CultureInfo.InvariantCulture)));
        }

        internal static ClashSectionBox Decode(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var parts = text.Split('|');
            if (parts.Length != 18) throw new InvalidOperationException("The saved section box is invalid.");
            var values = parts.Select(value => double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
            return new ClashSectionBox(values);
        }

        static XYZ Vector(double[] values, int offset) { return new XYZ(values[offset], values[offset + 1], values[offset + 2]); }
    }
}
