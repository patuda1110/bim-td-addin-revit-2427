using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class FamilyBatchAxis
    {
        internal string Name;
        internal double Size;
        internal bool IsInstance;
        internal FamilyParameter Parameter;
        internal Dimension Dimension;
        internal Dimension Equality;
    }

    internal static class FamilyBatchFramework
    {
        internal const string CenterLeftRight = "Center (Left/Right)";
        internal const string CenterFrontBack = "Center (Front/Back)";
        const int EqualityText = 1;

        internal static void Create(Document document, FamilyBatchAxis length, FamilyBatchAxis width, FamilyBatchAxis height)
        {
            var views = new FilteredElementCollector(document).OfClass(typeof(View)).Cast<View>()
                .Where(view => !view.IsTemplate).ToList();
            var plan = FindReferencePlan(views);
            var front = views.Where(view => view.ViewType == ViewType.Elevation
                    && Math.Abs(view.ViewDirection.DotProduct(XYZ.BasisY)) > 0.999)
                .OrderByDescending(view => IsNamed(view, "Front"))
                .ThenByDescending(view => IsNamed(view, "Placement Side") || IsNamed(view, "Exterior"))
                .ThenBy(view => view.ViewDirection.Y).FirstOrDefault();
            if (plan == null || front == null)
                throw new InvalidOperationException("This family template needs a reference-level plan and a front elevation.");

            var level = plan.GenLevel ?? new FilteredElementCollector(document).OfClass(typeof(Level)).Cast<Level>()
                .OrderByDescending(item => String.Equals(item.Name, plan.Name, StringComparison.OrdinalIgnoreCase))
                .ThenBy(item => item.ProjectElevation).FirstOrDefault();
            if (level == null)
                throw new InvalidOperationException("The family template has no reference level for the height dimension.");

            var planes = new FilteredElementCollector(document).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>().ToList();
            var centerX = FindCenter(planes, CenterLeftRight, XYZ.BasisX);
            var centerY = FindCenter(planes, CenterFrontBack, XYZ.BasisY);
            var origin = new XYZ(centerX == null ? 0 : centerX.BubbleEnd.X, centerY == null ? 0 : centerY.BubbleEnd.Y,
                level.ProjectElevation);
            var gap = Math.Max(UnitUtils.ConvertToInternalUnits(150, UnitTypeId.Millimeters), Math.Max(length.Size, width.Size) * 0.12);

            LayoutAxis(document, plan, planes, origin, XYZ.BasisX, XYZ.BasisY, length, width, centerX, gap, "Left", CenterLeftRight, "Right");
            LayoutAxis(document, plan, planes, origin, XYZ.BasisY, XYZ.BasisX, width, length, centerY, gap, "Front", CenterFrontBack, "Back");

            var top = origin + XYZ.BasisZ * height.Size;
            var topExtent = length.Size / 2 + gap * 3;
            var topPlane = MakePlane(document, front, planes, top, XYZ.BasisX, XYZ.BasisY, topExtent, "Top");
            document.Regenerate();
            var offset = front.RightDirection * -(length.Size / 2 + gap * 2);
            height.Dimension = Dimension(document, front, origin + offset, top + offset, new Reference(level), topPlane.GetReference());
            height.Dimension.FamilyLabel = height.Parameter;
        }

        internal static void Verify(IEnumerable<FamilyBatchAxis> axes)
        {
            foreach (var axis in axes)
            {
                if (axis.Dimension.FamilyLabel == null || !axis.Dimension.FamilyLabel.Id.Equals(axis.Parameter.Id)
                    || !axis.Dimension.Value.HasValue || Math.Abs(axis.Dimension.Value.Value - axis.Size) > Math.Max(1e-7, axis.Size * 1e-8)
                    || (axis.Equality != null && !axis.Equality.AreSegmentsEqual))
                    throw new InvalidOperationException("Revit did not apply the requested dimension for \"" + axis.Name + "\".");
            }
        }

        static void LayoutAxis(Document document, View plan, List<ReferencePlane> planes, XYZ origin, XYZ axisDirection,
            XYZ crossDirection, FamilyBatchAxis axis, FamilyBatchAxis cross, ReferencePlane center, double gap,
            string first, string middle, string last)
        {
            var start = origin - axisDirection * (axis.Size / 2);
            var end = origin + axisDirection * (axis.Size / 2);
            var extent = cross.Size / 2 + gap * 3;
            var low = MakePlane(document, plan, planes, start, crossDirection, XYZ.BasisZ, extent, first);
            var high = MakePlane(document, plan, planes, end, crossDirection, XYZ.BasisZ, extent, last);
            if (center == null)
            {
                center = MakePlane(document, plan, planes, origin, crossDirection, XYZ.BasisZ, extent, middle);
                center.Pinned = true;
            }

            document.Regenerate();
            var offset = crossDirection * (cross.Size / 2 + gap);
            axis.Equality = Dimension(document, plan, start + offset, end + offset,
                low.GetReference(), center.GetReference(), high.GetReference());
            axis.Equality.AreSegmentsEqual = true;
            var display = axis.Equality.get_Parameter(BuiltInParameter.DIM_DISPLAY_EQ);
            if (display != null && display.AsInteger() != EqualityText &&
                (display.IsReadOnly || !display.Set(EqualityText)))
                throw new InvalidOperationException("Revit could not show EQ text for \"" + axis.Name + "\".");
            offset += crossDirection * gap;
            axis.Dimension = Dimension(document, plan, start + offset, end + offset, low.GetReference(), high.GetReference());
            axis.Dimension.FamilyLabel = axis.Parameter;
        }

        static ReferencePlane MakePlane(Document document, View view, List<ReferencePlane> planes, XYZ center, XYZ spanDirection,
            XYZ cutDirection, double extent, string name)
        {
            var span = spanDirection * extent;
            var plane = document.FamilyCreate.NewReferencePlane(center + span, center - span, cutDirection, view);
            if (planes.Any(item => String.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                name = "BIM TD " + name;
                var stem = name;
                for (int index = 2; planes.Any(item => String.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)); index++)
                    name = stem + " " + index;
            }
            plane.Name = name;
            planes.Add(plane);
            return plane;
        }

        static Dimension Dimension(Document document, View view, XYZ start, XYZ end, params Reference[] references)
        {
            var result = new ReferenceArray();
            foreach (var reference in references)
                result.Append(reference);
            return document.FamilyCreate.NewLinearDimension(view, Line.CreateBound(start, end), result);
        }

        internal static View FindReferencePlan(IEnumerable<View> views)
        {
            return views.Where(view => !view.IsTemplate && view.ViewType == ViewType.FloorPlan)
                .OrderByDescending(view => IsNamed(view, "Ref. Level"))
                .ThenBy(view => view.GenLevel == null ? Double.MaxValue : view.GenLevel.ProjectElevation)
                .FirstOrDefault();
        }

        internal static ReferencePlane FindCenter(IEnumerable<ReferencePlane> planes, string name, XYZ normal)
        {
            return planes.FirstOrDefault(plane => String.Equals(plane.Name, name, StringComparison.OrdinalIgnoreCase)
                && Math.Abs(plane.Normal.DotProduct(normal)) > 0.999);
        }

        static bool IsNamed(View view, string name)
        {
            return String.Equals(view.Name, name, StringComparison.OrdinalIgnoreCase);
        }
    }
}
