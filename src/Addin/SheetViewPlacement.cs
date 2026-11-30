using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class SheetViewPlacement
    {
        private readonly SheetPaperRect frame;
        private readonly IList<SheetPaperRect> titleBlockObstacles;

        private SheetViewPlacement(SheetPaperRect frame, IList<SheetPaperRect> titleBlockObstacles)
        {
            this.frame = frame;
            this.titleBlockObstacles = titleBlockObstacles;
        }

        internal static SheetViewPlacement Read(Document document, ViewSheet sheet,
            IDictionary<ElementId, IList<SheetPaperRect>> familyMarks)
        {
            var outline = sheet.Outline;
            var paper = new SheetPaperRect(outline.Min.U, outline.Min.V, outline.Max.U, outline.Max.V);
            var blocks = new FilteredElementCollector(document).OwnedByView(sheet.Id)
                .OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>().ToList();
            if (blocks.Count > 1)
                throw new InvalidOperationException("The sheet has multiple title blocks, so a single printable frame could not be determined.");

            var marks = new List<SheetPaperRect>();
            SheetPaperRect frame;
            List<SheetPaperRect> blocked;
            if (blocks.Count == 0)
            {
                foreach (var line in new FilteredElementCollector(document, sheet.Id).OwnedByView(sheet.Id)
                    .OfClass(typeof(CurveElement)).OfType<DetailCurve>())
                    AddCurve(line.GeometryCurve, Transform.Identity, marks);
                if (!SheetViewPaperLayout.TryReadFrame(paper, marks, out frame, out blocked))
                {
                    if (marks.Count == 0 || !SheetViewPaperLayout.TryReadFrame(
                        marks.Aggregate((combined, mark) => combined.Union(mark)), marks, out frame, out blocked))
                        throw new InvalidOperationException("Revit could not identify a closed printable frame from the sheet detail lines.");
                }
            }
            else
            {
                var block = blocks[0];
                using (var options = new Options())
                {
                    options.View = sheet;
                    ReadGeometry(block.get_Geometry(options), Transform.Identity, marks);
                }
                if (!SheetViewPaperLayout.TryReadFrame(paper, marks, out frame, out blocked))
                {
                    IList<SheetPaperRect> localMarks;
                    var typeId = block.GetTypeId();
                    if (!familyMarks.TryGetValue(typeId, out localMarks))
                    {
                        localMarks = ReadFamilyMarks(document, block);
                        familyMarks.Add(typeId, localMarks);
                    }
                    var transform = block.GetTransform();
                    marks = localMarks.Select(mark => TransformBounds(mark, transform)).ToList();
                    if (!SheetViewPaperLayout.TryReadFrame(paper, marks, out frame, out blocked))
                        throw new InvalidOperationException("Revit could not identify a closed printable frame in the title block.");
                }
            }

            frame = frame.Expand(-SheetViewPaperLayout.Clearance);
            if (!frame.HasArea) throw new InvalidOperationException("The printable frame is too small for placement.");
            return new SheetViewPlacement(frame, blocked);
        }

        internal void Place(Document document, ViewSheet sheet, View view)
        {
            var occupied = ExistingObstacles(document, sheet);
            SheetPaperRect region;
            if (!SheetViewPaperLayout.TryLargestClear(frame, occupied, 0, 0, out region))
                throw new InvalidOperationException("There is no clear region inside the printable frame.");

            var initial = new XYZ(region.CenterX, region.CenterY, 0);
            double targetX;
            double targetY;
            var schedule = view as ViewSchedule;
            if (schedule != null)
            {
                var instance = ScheduleSheetInstance.Create(document, sheet.Id, schedule.Id, initial);
                document.Regenerate();
                var extent = PaperBounds(instance.get_BoundingBox(sheet));
                if (!extent.HasArea) throw new InvalidOperationException("Revit did not return the schedule's printable bounds.");
                region = Fit(occupied, extent, extent.CenterX, extent.CenterY, out targetX, out targetY);
                instance.Point = instance.Point + new XYZ(targetX - extent.CenterX, targetY - extent.CenterY, 0);
                document.Regenerate();
                extent = PaperBounds(instance.get_BoundingBox(sheet));
                Verify(region, extent, extent.CenterX, extent.CenterY, targetX, targetY);
                return;
            }

            if (!Viewport.CanAddViewToSheet(document, sheet.Id, view.Id))
                throw new InvalidOperationException("Revit does not allow the duplicated view on this sheet.");
            var viewport = Viewport.Create(document, sheet.Id, view.Id, initial);
            document.Regenerate();
            var center = viewport.GetBoxCenter();
            region = Fit(occupied, ViewportBounds(viewport), center.X, center.Y, out targetX, out targetY);
            viewport.SetBoxCenter(new XYZ(targetX, targetY, center.Z));
            document.Regenerate();
            center = viewport.GetBoxCenter();
            Verify(region, ViewportBounds(viewport), center.X, center.Y, targetX, targetY);
        }

        private SheetPaperRect Fit(IList<SheetPaperRect> occupied, SheetPaperRect extent, double centerX, double centerY,
            out double targetX, out double targetY)
        {
            if (!extent.HasArea)
                throw new InvalidOperationException("Revit did not return printable bounds for the view.");

            SheetPaperRect region;
            if (!SheetViewPaperLayout.TryLargestClear(frame, occupied, extent.Width, extent.Height, out region))
            {
                var required = "The view including any label needs " + PaperDimensions(extent) + ".";
                if (extent.Width > frame.Width || extent.Height > frame.Height)
                    throw new InvalidOperationException(required + " The usable printable frame is " + PaperDimensions(frame) + ".");
                SheetPaperRect largest;
                if (!SheetViewPaperLayout.TryLargestClear(frame, occupied, 0, 0, out largest))
                    throw new InvalidOperationException(required + " There is no clear region inside the printable frame.");
                throw new InvalidOperationException(required + " No clear region fits. The largest clear region is "
                    + PaperDimensions(largest) + ".");
            }

            // The label can extend further on one side of the viewport. Keep the viewport as
            // close to the region's center as possible while fitting its entire printed footprint.
            targetX = Math.Max(region.Left + (centerX - extent.Left),
                Math.Min(region.CenterX, region.Right - (extent.Right - centerX)));
            targetY = Math.Max(region.Bottom + (centerY - extent.Bottom),
                Math.Min(region.CenterY, region.Top - (extent.Top - centerY)));
            return region;
        }

        private static string PaperDimensions(SheetPaperRect extent)
        {
            return String.Format(CultureInfo.CurrentCulture, "{0:0.#} \u00d7 {1:0.#} mm",
                extent.Width * 304.8, extent.Height * 304.8);
        }

        private static void Verify(SheetPaperRect region, SheetPaperRect extent, double centerX, double centerY,
            double targetX, double targetY)
        {
            var tolerance = SheetViewPaperLayout.BoundsTolerance;
            if (!extent.HasArea || !region.Contains(extent, tolerance)
                || Math.Abs(targetX - centerX) > tolerance || Math.Abs(targetY - centerY) > tolerance)
                throw new InvalidOperationException("Revit could not keep the view and its label within the clear region.");
        }

        private List<SheetPaperRect> ExistingObstacles(Document document, ViewSheet sheet)
        {
            var occupied = new List<SheetPaperRect>(titleBlockObstacles);
            foreach (var id in sheet.GetAllViewports())
            {
                var viewport = document.GetElement(id) as Viewport;
                if (viewport == null) continue;
                AddObstacle(PaperBounds(viewport.GetBoxOutline()), occupied);
                AddObstacle(PaperBounds(viewport.GetLabelOutline()), occupied);
            }
            var titleBlockCategoryId = new ElementId(BuiltInCategory.OST_TitleBlocks);
            foreach (var element in new FilteredElementCollector(document, sheet.Id).OwnedByView(sheet.Id).WhereElementIsNotElementType())
            {
                if (element is View || element is Viewport) continue;
                if (element.Category != null && element.Category.Id.Equals(titleBlockCategoryId)) continue;
                var box = element.get_BoundingBox(sheet);
                if (box != null) AddObstacle(PaperBounds(box), occupied);
            }
            return occupied;
        }

        private static void AddObstacle(SheetPaperRect extent, ICollection<SheetPaperRect> occupied)
        {
            if (extent.HasArea || extent.Height > 0 || extent.Width > 0)
                occupied.Add(extent.Expand(SheetViewPaperLayout.Clearance));
        }

        private static SheetPaperRect ViewportBounds(Viewport viewport)
        {
            var outline = PaperBounds(viewport.GetBoxOutline());
            var label = PaperBounds(viewport.GetLabelOutline());
            return label.HasArea ? outline.Union(label) : outline;
        }

        private static SheetPaperRect PaperBounds(Outline outline)
        {
            if (outline == null || outline.IsEmpty) return default(SheetPaperRect);
            return Segment(outline.MinimumPoint, outline.MaximumPoint);
        }

        private static SheetPaperRect PaperBounds(BoundingBoxXYZ box)
        {
            if (box == null) return default(SheetPaperRect);
            var a = box.Min;
            var b = box.Max;
            var points = from x in new[] { a.X, b.X }
                         from y in new[] { a.Y, b.Y }
                         from z in new[] { a.Z, b.Z }
                         select box.Transform.OfPoint(new XYZ(x, y, z));
            return ProjectedBounds(points);
        }

        private static SheetPaperRect ProjectedBounds(IEnumerable<XYZ> points)
        {
            return points.Select(point => Segment(point, point)).Aggregate((combined, point) => combined.Union(point));
        }

        private static IList<SheetPaperRect> ReadFamilyMarks(Document document, FamilyInstance block)
        {
            var symbol = block.Symbol;
            var family = symbol == null ? null : symbol.Family;
            if (family == null || !family.IsEditable)
                throw new InvalidOperationException("The title block has no readable family geometry.");

            var familyDocument = document.EditFamily(family);
            try
            {
                var manager = familyDocument.FamilyManager;
                var current = manager.CurrentType;
                var selected = manager.Types.Cast<FamilyType>().FirstOrDefault(type => type.Name == symbol.Name);
                if (selected == null || (current != null && current.Name == selected.Name))
                    return ReadFamilyElements(familyDocument);
                using (var typeSelection = new Transaction(familyDocument, "Read title block type"))
                {
                    if (typeSelection.Start() != TransactionStatus.Started)
                        throw new InvalidOperationException("Revit could not read the placed title-block type.");
                    try
                    {
                        manager.CurrentType = selected;
                        familyDocument.Regenerate();
                        return ReadFamilyElements(familyDocument);
                    }
                    finally
                    {
                        if (typeSelection.GetStatus() == TransactionStatus.Started) typeSelection.RollBack();
                    }
                }
            }
            finally
            {
                if (!familyDocument.Close(false))
                    throw new InvalidOperationException("Revit could not release the title-block family document.");
            }
        }

        private static List<SheetPaperRect> ReadFamilyElements(Document familyDocument)
        {
            var marks = new List<SheetPaperRect>();
            var view = familyDocument.ActiveView ?? new FilteredElementCollector(familyDocument)
                .OfClass(typeof(View)).Cast<View>().Where(candidate => !candidate.IsTemplate
                    && (candidate.ViewType == ViewType.DrawingSheet || candidate.ViewType == ViewType.FloorPlan
                        || candidate.ViewType == ViewType.DraftingView))
                .OrderBy(candidate => candidate.ViewType == ViewType.DrawingSheet ? 0 : 1).FirstOrDefault();
            bool useView = view != null && FilteredElementCollector.IsViewValidForElementIteration(familyDocument, view.Id);
            var elements = useView ? new FilteredElementCollector(familyDocument, view.Id) : new FilteredElementCollector(familyDocument);
            foreach (var element in elements.WhereElementIsNotElementType())
            {
                var curve = element as CurveElement;
                if (curve != null)
                {
                    if (curve.CurveElementType != CurveElementType.ReferenceLine)
                        AddCurve(curve.GeometryCurve, Transform.Identity, marks);
                    continue;
                }
                if (element is ReferencePlane || element is View || element is Dimension || element.Category == null) continue;
                var box = element.get_BoundingBox(view);
                if (box == null) continue;
                var extent = PaperBounds(box);
                if (extent.HasArea) marks.Add(extent);
            }
            return marks;
        }

        private static SheetPaperRect TransformBounds(SheetPaperRect extent, Transform transform)
        {
            var corners = from x in new[] { extent.Left, extent.Right }
                          from y in new[] { extent.Bottom, extent.Top }
                          select transform.OfPoint(new XYZ(x, y, 0));
            return ProjectedBounds(corners);
        }

        private static void ReadGeometry(GeometryElement geometry, Transform toSheet, ICollection<SheetPaperRect> marks)
        {
            if (geometry == null) return;
            foreach (var item in geometry)
            {
                var instance = item as GeometryInstance;
                if (instance != null)
                {
                    ReadGeometry(instance.GetSymbolGeometry(), toSheet.Multiply(instance.Transform), marks);
                    continue;
                }
                var curve = item as Curve;
                if (curve != null)
                {
                    AddCurve(curve, toSheet, marks);
                    continue;
                }
                var line = item as PolyLine;
                if (line != null)
                {
                    AddPath(line.GetCoordinates(), toSheet, marks);
                    continue;
                }
                var solid = item as Solid;
                if (solid != null && solid.Faces.Size > 0)
                {
                    var box = solid.GetBoundingBox();
                    box.Transform = toSheet.Multiply(box.Transform);
                    marks.Add(PaperBounds(box));
                    continue;
                }
                var mesh = item as Mesh;
                if (mesh != null && mesh.Vertices.Count > 0)
                    marks.Add(ProjectedBounds(mesh.Vertices.Select(toSheet.OfPoint)));
            }
        }

        private static void AddCurve(Curve curve, Transform toSheet, ICollection<SheetPaperRect> marks)
        {
            if (curve == null || !curve.IsBound) return;
            if (curve is Line)
                marks.Add(Segment(toSheet.OfPoint(curve.GetEndPoint(0)), toSheet.OfPoint(curve.GetEndPoint(1))));
            else AddPath(curve.Tessellate(), toSheet, marks);
        }

        private static void AddPath(IList<XYZ> points, Transform toSheet, ICollection<SheetPaperRect> marks)
        {
            for (int index = 1; index < points.Count; index++)
                marks.Add(Segment(toSheet.OfPoint(points[index - 1]), toSheet.OfPoint(points[index])));
        }

        private static SheetPaperRect Segment(XYZ a, XYZ b)
        {
            return new SheetPaperRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        }
    }
}
