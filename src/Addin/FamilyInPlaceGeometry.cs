using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class FamilyInPlaceGeometry
    {
        internal readonly List<Solid> Bodies = new List<Solid>();
        internal XYZ ProjectOrigin { get; private set; }
        internal Transform DefinitionToFamily { get; private set; }
        internal double ProjectRotation { get; private set; }

        internal static FamilyInPlaceGeometry Read(FamilyInstance source)
        {
            var geometry = new FamilyInPlaceGeometry();
            var localToProject = source.GetTransform();
            var familyFrame = Transform.Identity;
            familyFrame.Origin = geometry.ProjectOrigin = geometry.GetOrigin(source, localToProject);
            var horizontal = new XYZ(localToProject.BasisX.X, localToProject.BasisX.Y, 0);
            familyFrame.BasisX = horizontal.IsZeroLength() ? XYZ.BasisX : horizontal.Normalize();
            // A level-based instance can restore yaw. Bake source tilt and handedness into the family solids.
            familyFrame.BasisY = XYZ.BasisZ.CrossProduct(familyFrame.BasisX);
            geometry.ProjectRotation = Math.Atan2(familyFrame.BasisX.Y, familyFrame.BasisX.X);

            geometry.DefinitionToFamily = familyFrame.Inverse.Multiply(localToProject);
            using (var options = new Options { DetailLevel = ViewDetailLevel.Fine })
                geometry.ReadInstance(source, options, familyFrame.Inverse, new HashSet<ElementId>());

            return geometry;
        }

        internal void CenterAt(double x, double y)
        {
            var corners = new List<XYZ>();
            foreach (var solid in Bodies)
            {
                using (var bounds = solid.GetBoundingBox())
                    foreach (double u in new[] { bounds.Min.X, bounds.Max.X })
                        foreach (double v in new[] { bounds.Min.Y, bounds.Max.Y })
                            foreach (double w in new[] { bounds.Min.Z, bounds.Max.Z })
                                corners.Add(bounds.Transform.OfPoint(new XYZ(u, v, w)));
            }
            var offset = new XYZ((corners.Min(p => p.X) + corners.Max(p => p.X)) * .5 - x,
                (corners.Min(p => p.Y) + corners.Max(p => p.Y)) * .5 - y, 0);
            var shift = Transform.CreateTranslation(-offset);
            DefinitionToFamily = shift.Multiply(DefinitionToFamily);
            for (int i = 0; i < Bodies.Count; i++) Bodies[i] = SolidUtils.CreateTransformed(Bodies[i], shift);
            ProjectOrigin += Transform.CreateRotation(XYZ.BasisZ, ProjectRotation).OfVector(offset);
        }

        internal void CheckPlacement(FamilyInstance placed)
        {
            var actual = Read(placed).Bodies;
            if (Bodies.Count == actual.Count)
            {
                foreach (var solid in Bodies)
                {
                    var tolerance = Math.Max(1e-8, Math.Abs(solid.Volume) * 1e-6);
                    int match = actual.FindIndex(candidate =>
                    {
                        if (Math.Abs(candidate.Volume - solid.Volume) > tolerance ||
                            solid.ComputeCentroid().DistanceTo(candidate.ComputeCentroid()) > 1e-5) return false;
                        using (var common = BooleanOperationsUtils.ExecuteBooleanOperation(solid, candidate, BooleanOperationsType.Intersect))
                            return Math.Abs(common.Volume - solid.Volume) <= tolerance;
                    });
                    if (match < 0) break;
                    actual.RemoveAt(match);
                }
                if (actual.Count == 0) return;
            }
            throw new InvalidOperationException("The rebuilt forms do not match the original solid geometry. The conversion was cancelled.");
        }

        private XYZ GetOrigin(FamilyInstance source, Transform localToProject)
        {
            var origin = localToProject.Origin;
            if (!source.Symbol.Family.IsInPlace)
                return origin;

            var point = source.Location as LocationPoint;
            if (point != null && !point.Point.IsAlmostEqualTo(origin))
                return point.Point;

            // In-place transforms can be relative to the project origin used to draw the original geometry.
            var bounds = source.get_BoundingBox(null);
            if (bounds == null)
                return origin;

            var min = bounds.Min;
            var max = bounds.Max;
            if (min.X <= origin.X && origin.X <= max.X &&
                min.Y <= origin.Y && origin.Y <= max.Y &&
                min.Z <= origin.Z && origin.Z <= max.Z)
                return origin;

            return new XYZ((min.X + max.X) / 2, (min.Y + max.Y) / 2, min.Z);
        }

        private void ReadInstance(FamilyInstance instance, Options options, Transform projectToFamily,
            HashSet<ElementId> visited)
        {
            if (!visited.Add(instance.Id))
                return;

            ReadGeometry(instance.get_Geometry(options), projectToFamily);

            // Shared nested instances have separate project geometry.
            foreach (var id in instance.GetSubComponentIds())
            {
                var nested = instance.Document.GetElement(id) as FamilyInstance;
                if (nested != null)
                    ReadInstance(nested, options, projectToFamily, visited);
            }
        }

        private void ReadGeometry(GeometryElement geometry, Transform toFamily)
        {
            if (geometry == null)
                return;

            foreach (var item in geometry)
            {
                var nested = item as GeometryInstance;
                if (nested != null)
                {
                    var transform = nested.Transform;
                    // Let Revit generate the reflected solid before applying the right-handed family frame.
                    if (transform.HasReflection)
                        ReadGeometry(nested.GetInstanceGeometry(), toFamily);
                    else
                        ReadGeometry(nested.GetSymbolGeometry(), toFamily.Multiply(transform));
                    continue;
                }

                var solid = item as Solid;
                if (solid != null && solid.Faces.Size > 0 && IsVolume(solid))
                    Bodies.Add(SolidUtils.CreateTransformed(solid, toFamily));
            }
        }

        private static bool IsVolume(Solid solid)
        {
            try
            {
                return Math.Abs(solid.Volume) > 0.0;
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException)
            {
                return false;
            }
        }
    }
}
