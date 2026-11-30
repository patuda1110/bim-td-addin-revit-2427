using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class FamilyInPlaceGeometry
    {
        internal sealed class Body
        {
            internal Solid Solid;
            internal ElementId MaterialId;
            internal bool HasMixedMaterials;
            internal ElementId GraphicsStyleId;
        }

        internal readonly List<Body> Bodies = new List<Body>();
        internal int NonSolidCount { get; private set; }
        internal XYZ ProjectOrigin { get; private set; }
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

            using (var options = new Options { DetailLevel = ViewDetailLevel.Fine })
                geometry.ReadInstance(source, options, familyFrame.Inverse, new HashSet<ElementId>());

            return geometry;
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
                if (solid == null)
                {
                    NonSolidCount++;
                    continue;
                }

                if (solid.Faces.Size == 0)
                    continue;
                if (!IsVolume(solid))
                {
                    NonSolidCount++;
                    continue;
                }

                var faces = solid.Faces.Cast<Face>().ToList();
                var materials = faces.Select(face => face.MaterialElementId).Distinct().ToList();
                var styleId = solid.GraphicsStyleId;
                if (styleId == ElementId.InvalidElementId)
                {
                    var faceStyles = faces.Select(face => face.GraphicsStyleId).Distinct().ToList();
                    if (faceStyles.Count == 1)
                        styleId = faceStyles[0];
                }

                Bodies.Add(new Body
                {
                    Solid = SolidUtils.CreateTransformed(solid, toFamily),
                    MaterialId = materials.Count == 1 ? materials[0] : ElementId.InvalidElementId,
                    HasMixedMaterials = materials.Count > 1,
                    GraphicsStyleId = styleId
                });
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
