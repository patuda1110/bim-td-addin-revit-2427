using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal static partial class AutoElevationPlacement
    {
        private const double GeometryTolerance = 1e-7;

        private static IList<Reference> GetSurfaceReferences(HostObject host, bool floor)
        {
            return floor ? HostObjectUtils.GetTopFaces(host) : HostObjectUtils.GetBottomFaces(host);
        }

        private static List<ElevationTarget> CombineEqualElevations(List<ElevationTarget> surfaces)
        {
            var combined = new List<ElevationTarget>();
            foreach (var surface in surfaces.OrderByDescending(item => item.Floor).ThenByDescending(item => item.Height))
            {
                var previous = combined.LastOrDefault();
                if (previous != null && previous.Floor == surface.Floor && Math.Abs(previous.Height - surface.Height) <= HeightTolerance)
                    previous.Anchors.AddRange(surface.Anchors);
                else
                    combined.Add(new ElevationTarget(surface.Floor, surface.Height, new List<SpotAnchor>(surface.Anchors)));
            }
            return combined;
        }

        private static List<SpotAnchor> ReadAnchors(ViewFrame frame, Face face, string stableReference,
            Transform toHost, Transform fromHost, SurfaceBounds bounds, SurfaceBounds cutBounds, out List<SpotAnchor> cutAnchors)
        {
            var visible = new List<SurfaceSpan>();
            var cut = new List<SurfaceSpan>();
            using (var mesh = face.Triangulate())
                ReadSurfaceSpans(mesh, frame, toHost, visible, cut, bounds, cutBounds);

            var anchors = new List<SpotAnchor>();
            AddMidpoints(cut, face, frame, stableReference, toHost, fromHost, 0, anchors);
            cutAnchors = anchors;
            if (anchors.Count == 0)
            {
                anchors = new List<SpotAnchor>();
                AddMidpoints(visible, face, frame, stableReference, toHost, fromHost, 1, anchors);
            }
            foreach (var anchor in anchors) bounds.Include(anchor.Point.X, anchor.Point.X);
            foreach (var anchor in cutAnchors) cutBounds.Include(anchor.Point.X, anchor.Point.X);
            return anchors;
        }

        private static void ReadSurfaceSpans(Mesh mesh, ViewFrame frame, Transform toHost,
            List<SurfaceSpan> visible, List<SurfaceSpan> cut, SurfaceBounds bounds, SurfaceBounds cutBounds)
        {
            for (int i = 0; i < mesh.NumTriangles; i++)
            {
                var triangle = mesh.get_Triangle(i);
                var polygon = frame.ClipTriangle(triangle, toHost);
                if (polygon.Count < 2) continue;
                for (int j = 0; j < polygon.Count; j++)
                {
                    var a = polygon[j];
                    var b = polygon[(j + 1) % polygon.Count];
                    if (a.DistanceTo(b) <= GeometryTolerance) continue;
                    foreach (var span in frame.VisibleSpans(a, b))
                    {
                        var surface = new SurfaceSpan(span.Item1, span.Item2);
                        var onCut = frame.IsCut(surface.Left) && frame.IsCut(surface.Right) &&
                            surface.Right.X - surface.Left.X > GeometryTolerance;
                        bounds.Include(surface.Left.X, surface.Right.X);
                        visible.Add(surface);
                        if (!onCut) continue;
                        cutBounds.Include(surface.Left.X, surface.Right.X);
                        cut.Add(surface);
                    }
                }
            }
        }

        private static void AddMidpoints(List<SurfaceSpan> spans, Face face, ViewFrame frame, string stableReference,
            Transform toHost, Transform fromHost, int priority, List<SpotAnchor> anchors)
        {
            var ordered = spans.OrderBy(span => span.Left.X).ToArray();
            for (int start = 0; start < ordered.Length;)
            {
                double left = ordered[start].Left.X;
                double right = ordered[start].Right.X;
                int end = start + 1;
                // Triangulation splits a single cut edge into adjacent pieces. Keep gaps between visible pieces.
                while (end < ordered.Length && ordered[end].Left.X <= right + GeometryTolerance)
                {
                    right = Math.Max(right, ordered[end].Right.X);
                    end++;
                }
                double midpoint = (left + right) / 2;
                var points = new List<XYZ>();
                for (int i = start; i < end; i++)
                {
                    var span = ordered[i];
                    if (midpoint >= span.Left.X - GeometryTolerance && midpoint <= span.Right.X + GeometryTolerance)
                        points.Add(span.AtX(midpoint));
                }
                foreach (var point in points.OrderByDescending(item => item.Z))
                    AddAtFace(face, frame, stableReference, toHost, fromHost, point, priority, right - left, anchors);
                start = end;
            }
        }

        private static void AddAtFace(Face face, ViewFrame frame, string stableReference, Transform toHost, Transform fromHost,
            XYZ candidate, int priority, double spanWidth, List<SpotAnchor> anchors)
        {
            var modelPoint = frame.ToModel(candidate);
            var projection = face.Project(fromHost == null ? modelPoint : fromHost.OfPoint(modelPoint));
            if (projection == null) return;
            var point = frame.ToView(toHost == null ? projection.XYZPoint : toHost.OfPoint(projection.XYZPoint));
            if (!frame.Contains(point)) return;
            if (anchors.Any(anchor => anchor.Point.DistanceTo(point) <= GeometryTolerance)) return;
            anchors.Add(new SpotAnchor(stableReference, point, priority, spanWidth));
        }

        private sealed class SurfaceSpan
        {
            internal readonly XYZ Left;
            internal readonly XYZ Right;

            internal SurfaceSpan(XYZ first, XYZ second)
            {
                Left = first.X <= second.X ? first : second;
                Right = first.X <= second.X ? second : first;
            }

            internal XYZ AtX(double x)
            {
                double width = Right.X - Left.X;
                double ratio = width <= GeometryTolerance ? 0.5 : Math.Max(0, Math.Min(1, (x - Left.X) / width));
                return Left.Add(Right.Subtract(Left).Multiply(ratio));
            }
        }

        internal sealed class SurfaceBounds
        {
            internal double Min { get; private set; }
            internal double Max { get; private set; }

            internal SurfaceBounds()
            {
                Min = double.PositiveInfinity;
                Max = double.NegativeInfinity;
            }

            internal void Include(double min, double max)
            {
                Min = Math.Min(Min, min);
                Max = Math.Max(Max, max);
            }
        }

        internal sealed class ViewFrame
        {
            private readonly Transform toModel;
            private readonly Transform toView;
            private readonly List<Tuple<XYZ, double>> planes = new List<Tuple<XYZ, double>>();
            private readonly List<List<XYZ>> cropLoops = new List<List<XYZ>>();
            private readonly double? cutDepth;
            internal ViewFrame(View view)
            {
                var box = view.CropBox;
                if (box == null)
                {
                    toModel = Transform.Identity;
                    toModel.Origin = view.Origin;
                    toModel.BasisX = view.RightDirection;
                    toModel.BasisY = view.UpDirection;
                    toModel.BasisZ = view.ViewDirection;
                    toView = toModel.Inverse;
                    return;
                }

                toModel = box.Transform;
                toView = toModel.Inverse;
                cutDepth = box.Max.Z;
                AddPlane(XYZ.BasisZ, box.Max.Z);
                var far = view.get_Parameter(BuiltInParameter.VIEWER_BOUND_FAR_CLIPPING);
                if (far != null && far.AsInteger() != 0) AddPlane(XYZ.BasisZ.Negate(), -box.Min.Z);
                if (!view.CropBoxActive) return;

                AddPlane(XYZ.BasisX, box.Max.X);
                AddPlane(XYZ.BasisX.Negate(), -box.Min.X);
                AddPlane(XYZ.BasisY, box.Max.Y);
                AddPlane(XYZ.BasisY.Negate(), -box.Min.Y);

                using (var manager = view.GetCropRegionShapeManager())
                {
                    if (!manager.ShapeSet && !manager.Split) return;
                    var shapes = manager.GetCropShape();
                    for (int i = 0; i < shapes.Count; i++)
                    {
                        var offset = manager.Split ? manager.GetSplitRegionOffset(i) : XYZ.Zero;
                        cropLoops.Add(shapes[i].Select(curve => curve.GetEndPoint(0).Add(offset)).ToList());
                    }
                }
            }

            private void AddPlane(XYZ normal, double distance)
            {
                planes.Add(Tuple.Create(normal, distance));
            }

            internal XYZ ToModel(XYZ point) { return toModel.OfPoint(point); }
            internal XYZ ToView(XYZ point) { return toView.OfPoint(point); }
            internal bool IsCut(XYZ point) { return cutDepth.HasValue && Math.Abs(point.Z - cutDepth.Value) <= GeometryTolerance; }

            // An inexpensive bounding-box test can reject a candidate before triangulating its faces.
            internal bool MightIntersect(BoundingBoxXYZ box, Transform toHost)
            {
                if (box == null || planes.Count == 0) return true;
                var transform = toHost == null ? toView.Multiply(box.Transform)
                    : toView.Multiply(toHost).Multiply(box.Transform);
                var corners = new List<XYZ>(8);
                for (int mask = 0; mask < 8; mask++)
                    corners.Add(transform.OfPoint(new XYZ((mask & 1) == 0 ? box.Min.X : box.Max.X,
                        (mask & 2) == 0 ? box.Min.Y : box.Max.Y, (mask & 4) == 0 ? box.Min.Z : box.Max.Z)));
                return planes.All(plane => corners.Any(point => plane.Item1.DotProduct(point) <= plane.Item2 + GeometryTolerance));
            }

            internal List<XYZ> ClipTriangle(MeshTriangle triangle, Transform toHost)
            {
                var polygon = new List<XYZ>(3);
                for (int i = 0; i < 3; i++)
                {
                    var point = triangle.get_Vertex(i);
                    polygon.Add(ToView(toHost == null ? point : toHost.OfPoint(point)));
                }
                foreach (var plane in planes)
                {
                    if (polygon.Count == 0) break;
                    var clipped = new List<XYZ>();
                    var previous = polygon[polygon.Count - 1];
                    double previousDistance = plane.Item2 - plane.Item1.DotProduct(previous);
                    foreach (var current in polygon)
                    {
                        double distance = plane.Item2 - plane.Item1.DotProduct(current);
                        bool previousInside = previousDistance >= -GeometryTolerance;
                        bool currentInside = distance >= -GeometryTolerance;
                        if (previousInside != currentInside)
                        {
                            double parameter = previousDistance / (previousDistance - distance);
                            clipped.Add(previous.Add(current.Subtract(previous).Multiply(parameter)));
                        }
                        if (currentInside) clipped.Add(current);
                        previous = current;
                        previousDistance = distance;
                    }
                    polygon = clipped;
                }
                return polygon;
            }

            internal bool Contains(XYZ point)
            {
                return planes.All(plane => plane.Item1.DotProduct(point) <= plane.Item2 + GeometryTolerance) &&
                    (cropLoops.Count == 0 || cropLoops.Any(loop => IsInsidePolygon(loop, point)));
            }

            internal IEnumerable<Tuple<XYZ, XYZ>> VisibleSpans(XYZ a, XYZ b)
            {
                if (cropLoops.Count == 0)
                {
                    yield return Tuple.Create(a, b);
                    yield break;
                }
                var d = b.Subtract(a);
                var limits = new List<double> { 0, 1 };
                foreach (var loop in cropLoops)
                for (int i = 0; i < loop.Count; i++)
                {
                    var start = loop[i];
                    var edge = loop[(i + 1) % loop.Count].Subtract(start);
                    double determinant = Cross2(d, edge);
                    if (Math.Abs(determinant) < GeometryTolerance) continue;
                    var v = start.Subtract(a);
                    double t = Cross2(v, edge) / determinant;
                    double u = Cross2(v, d) / determinant;
                    if (t > 0 && t < 1 && u >= 0 && u <= 1) limits.Add(t);
                }

                limits.Sort();
                for (int i = 1; i < limits.Count; i++)
                {
                    double left = limits[i - 1];
                    double right = limits[i];
                    if (right - left <= GeometryTolerance || !Contains(a.Add(d.Multiply((left + right) / 2)))) continue;
                    yield return Tuple.Create(a.Add(d.Multiply(left)), a.Add(d.Multiply(right)));
                }
            }

            private static bool IsInsidePolygon(List<XYZ> loop, XYZ point)
            {
                bool inside = false;
                for (int i = 0; i < loop.Count; i++)
                {
                    var a = loop[i];
                    var b = loop[(i + 1) % loop.Count];
                    if (Math.Abs(Cross2(b.Subtract(a), point.Subtract(a))) < GeometryTolerance &&
                        point.X >= Math.Min(a.X, b.X) - GeometryTolerance && point.X <= Math.Max(a.X, b.X) + GeometryTolerance &&
                        point.Y >= Math.Min(a.Y, b.Y) - GeometryTolerance && point.Y <= Math.Max(a.Y, b.Y) + GeometryTolerance)
                        return true;
                    if ((a.Y > point.Y) == (b.Y > point.Y)) continue;
                    if (point.X < a.X + (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y)) inside = !inside;
                }
                return inside;
            }

            private static double Cross2(XYZ a, XYZ b) { return a.X * b.Y - a.Y * b.X; }
        }
    }
}
