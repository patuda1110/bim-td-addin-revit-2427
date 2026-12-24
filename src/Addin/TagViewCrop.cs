using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Point = System.Windows.Point;

namespace BimTd.Revit
{
    // Crop View is a model boundary. Annotation Crop and visibility settings are independent.
    internal sealed class TagViewCrop
    {
        readonly Dictionary<ElementId, Boundary> cache = new Dictionary<ElementId, Boundary>();

        internal string Classify(View view, Element tag)
        {
            if (view == null || view.IsTemplate) return "Unknown";
            try
            {
                Boundary crop;
                if (!cache.TryGetValue(view.Id, out crop))
                {
                    crop = view is ViewSheet || !view.CropBoxActive ? null : new Boundary(view);
                    cache.Add(view.Id, crop);
                }
                if (crop == null) return "Not cropped";
                return crop.Position(Head(tag));
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return "Unknown"; }
        }

        internal static XYZ Head(Element tag)
        {
            var independent = tag as IndependentTag;
            var spatial = tag as SpatialElementTag;
            return independent != null ? independent.TagHeadPosition : spatial != null ? spatial.TagHeadPosition : null;
        }

        sealed class Boundary
        {
            readonly Transform toView;
            readonly List<Point[]> loops = new List<Point[]>();

            public Boundary(View view)
            {
                var threeD = view as View3D;
                if (threeD != null && threeD.IsPerspective) return;
                using (var box = view.CropBox)
                {
                    if (box == null) return;
                    toView = box.Transform.Inverse;
                    if (threeD != null)
                    {
                        var a = box.Min;
                        var b = box.Max;
                        loops.Add(new[] { new Point(a.X, a.Y), new Point(a.X, b.Y),
                            new Point(b.X, b.Y), new Point(b.X, a.Y) });
                        return;
                    }
                }
                using (var manager = view.GetCropRegionShapeManager())
                {
                    if (manager == null) return;
                    var regions = manager.GetCropShape();
                    for (int i = 0; i < regions.Count; ++i)
                    {
                        // Revit returns straight boundary segments without split region offsets.
                        XYZ offset = regions.Count > 1 ? manager.GetSplitRegionOffset(i) : XYZ.Zero;
                        var vertices = new List<Point>();
                        using (var loop = regions[i])
                            foreach (Curve segment in loop)
                                vertices.Add(Project(segment.GetEndPoint(0) + offset));
                        if (vertices.Count >= 3) loops.Add(vertices.ToArray());
                    }
                }
            }

            Point Project(XYZ point)
            {
                var local = toView.OfPoint(point);
                return new Point(local.X, local.Y);
            }

            internal string Position(XYZ head)
            {
                if (head == null || loops.Count == 0) return "Unknown";
                Point point = Project(head);
                foreach (Point[] loop in loops)
                    if (TagCropPolygon.Contains(loop, point)) return "Inside";
                return "Outside";
            }
        }
    }

    internal static class TagCropPolygon
    {
        internal static bool Contains(Point[] loop, Point point)
        {
            const double tolerance = 1e-7;
            bool inside = false;
            for (int i = 0, j = loop.Length - 1; i < loop.Length; j = i++)
            {
                Point a = loop[j], b = loop[i];
                var edge = b - a;
                if (point.X >= Math.Min(a.X, b.X) - tolerance && point.X <= Math.Max(a.X, b.X) + tolerance &&
                    point.Y >= Math.Min(a.Y, b.Y) - tolerance && point.Y <= Math.Max(a.Y, b.Y) + tolerance &&
                    Math.Abs(System.Windows.Vector.CrossProduct(edge, point - a)) <= tolerance * edge.Length)
                    return true;
                if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < a.X + edge.X * (point.Y - a.Y) / edge.Y)
                    inside = !inside;
            }
            return inside;
        }
    }
}
