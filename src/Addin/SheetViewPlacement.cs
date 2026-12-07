using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class SheetViewPlacement
    {
        private readonly XYZ center;

        private SheetViewPlacement(double left, double bottom, double right, double top)
        {
            if (!(left < right && bottom < top))
                throw new InvalidOperationException("The sheet placement bounds have no area.");
            center = new XYZ((left + right) * 0.5, (bottom + top) * 0.5, 0);
        }

        internal static SheetViewPlacement Read(Document document, ViewSheet sheet)
        {
            var corners = new FilteredElementCollector(document).OwnedByView(sheet.Id)
                .OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType()
                .Cast<FamilyInstance>().SelectMany(block => SheetCorners(block.get_BoundingBox(sheet))).ToList();
            if (corners.Count > 0)
                return new SheetViewPlacement(corners.Min(p => p.X), corners.Min(p => p.Y),
                    corners.Max(p => p.X), corners.Max(p => p.Y));

            var outline = sheet.Outline;
            if (outline == null)
                throw new InvalidOperationException("The sheet has no title block or readable sheet outline.");
            return new SheetViewPlacement(outline.Min.U, outline.Min.V, outline.Max.U, outline.Max.V);
        }

        private static IEnumerable<XYZ> SheetCorners(BoundingBoxXYZ box)
        {
            if (box == null)
                throw new InvalidOperationException("Revit could not read the bounds of a title block on this sheet.");
            var min = box.Min;
            var max = box.Max;
            var transform = box.Transform;
            foreach (var x in new[] { min.X, max.X })
            foreach (var y in new[] { min.Y, max.Y })
            foreach (var z in new[] { min.Z, max.Z })
                yield return transform.OfPoint(new XYZ(x, y, z));
        }

        internal void Place(Document document, ViewSheet sheet, View view)
        {
            var schedule = view as ViewSchedule;
            if (schedule != null)
            {
                var instance = ScheduleSheetInstance.Create(document, sheet.Id, schedule.Id, center);
                document.Regenerate();
                var box = instance.get_BoundingBox(sheet);
                if (box == null)
                    throw new InvalidOperationException("Revit could not read the bounds of the placed schedule.");
                var scheduleCenter = box.Transform.OfPoint((box.Min + box.Max) * 0.5);
                instance.Point = instance.Point + new XYZ(center.X - scheduleCenter.X, center.Y - scheduleCenter.Y, 0);
                return;
            }

            if (!Viewport.CanAddViewToSheet(document, sheet.Id, view.Id))
                throw new InvalidOperationException("Revit does not allow the duplicated view on this sheet.");
            var viewport = Viewport.Create(document, sheet.Id, view.Id, center);
            document.Regenerate();
            viewport.SetBoxCenter(center);
        }
    }
}
