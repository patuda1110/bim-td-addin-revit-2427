using System.Collections.Generic;
using Autodesk.Revit.DB;
using Point = System.Windows.Point;
using Rect = System.Windows.Rect;

namespace BimTd.Revit
{
    internal sealed class TagAnnotationCrop
    {
        readonly Dictionary<ElementId, Boundary> cache = new Dictionary<ElementId, Boundary>();

        Boundary GetBoundary(View view)
        {
            Boundary crop;
            if (!cache.TryGetValue(view.Id, out crop))
            {
                try { crop = ReadBoundary(view); }
                catch (Autodesk.Revit.Exceptions.ApplicationException) { crop = new Boundary(); }
                cache.Add(view.Id, crop);
            }
            return crop;
        }

        internal bool IsActive(View view)
        {
            var crop = GetBoundary(view);
            return crop != null && crop.HasBounds;
        }

        internal string Classify(View view, Element tag)
        {
            if (view == null || view.IsTemplate) return "Unknown";
            var crop = GetBoundary(view);
            if (crop == null) return "Not cropped";
            try { return crop.Position(Head(tag)); }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return "Unknown"; }
        }

        internal static XYZ Head(Element tag)
        {
            var independent = tag as IndependentTag;
            var spatial = tag as SpatialElementTag;
            return independent != null ? independent.TagHeadPosition : spatial != null ? spatial.TagHeadPosition : null;
        }

        static Boundary ReadBoundary(View view)
        {
            // Revit can retain the annotation toggle when cropping is disabled.
            if (view is ViewSheet || !view.CropBoxActive) return null;
            using (var manager = view.GetCropRegionShapeManager())
            {
                if (manager == null || !manager.CanHaveAnnotationCrop) return null;
                var active = view.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE);
                if (active == null || !active.HasValue) return new Boundary();
                if (active.AsInteger() == 0) return null;
                using (var shape = manager.GetAnnotationCropShape())
                    return new Boundary(view, shape);
            }
        }

        sealed class Boundary
        {
            readonly XYZ right, up;
            readonly Rect bounds = Rect.Empty;

            internal bool HasBounds { get { return !bounds.IsEmpty; } }

            internal Boundary() { }

            internal Boundary(View view, CurveLoop shape)
            {
                if (shape == null) return;
                right = view.RightDirection;
                up = view.UpDirection;
                // Annotation Crop is rectangular in view coordinates, even for an irregular model crop.
                var rectangle = Rect.Empty;
                foreach (Curve edge in shape) rectangle.Union(Project(edge.GetEndPoint(0)));
                bounds = rectangle;
            }

            Point Project(XYZ point)
            {
                return new Point(point.DotProduct(right), point.DotProduct(up));
            }

            internal string Position(XYZ head)
            {
                if (head == null || !HasBounds) return "Unknown";
                return TagAnnotationCrop.Position(bounds, Project(head));
            }
        }

        internal static string Position(Rect bounds, Point head)
        {
            if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return "Unknown";
            bounds.Inflate(1e-7, 1e-7);
            return bounds.Contains(head) ? "Inside" : "Outside";
        }
    }
}
