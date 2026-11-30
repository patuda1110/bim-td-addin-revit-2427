using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using RevitException = Autodesk.Revit.Exceptions.ApplicationException;

namespace BimTd.Revit
{
    internal sealed class AnnotationOverlapFinding
    {
        internal AnnotationOverlapFinding(AnnotationPlot first, AnnotationPlot second, View view, ViewSheet sheet,
            XYZ[] sheetPoints, bool sameView)
        {
            FirstId = first.Ink.Id;
            SecondId = second.Ink.Id;
            ViewId = sameView && !(view is ViewSheet) ? view.Id : ElementId.InvalidElementId;
            SheetId = sheet == null ? ElementId.InvalidElementId : sheet.Id;
            ViewName = sameView ? view.Name : first.ViewName + " / " + second.ViewName;
            SheetNumber = sheet == null ? "-" : sheet.SheetNumber;
            SheetName = sheet == null ? "Unplaced" : sheet.Name;
            AnnotationA = first.Ink.Label;
            AnnotationB = second.Ink.Label;
            ElementIds = RevitDispatcher.Id(FirstId) + " / " + RevitDispatcher.Id(SecondId);
            Estimated = first.Ink.Estimated || second.Ink.Estimated;
            ViewPoints = sameView ? first.Ink.Corners.Concat(second.Ink.Corners).ToArray() : null;
            SheetPoints = sheetPoints;
        }

        internal ElementId FirstId { get; private set; }
        internal ElementId SecondId { get; private set; }
        internal ElementId ViewId { get; private set; }
        internal ElementId SheetId { get; private set; }
        internal XYZ[] ViewPoints { get; private set; }
        internal XYZ[] SheetPoints { get; private set; }
        internal bool Estimated { get; private set; }
        internal bool HasSheet { get { return SheetId != ElementId.InvalidElementId; } }
        internal bool CanOpenView { get { return ViewId != ElementId.InvalidElementId; } }
        public string SheetNumber { get; private set; }
        public string SheetName { get; private set; }
        public string ViewName { get; private set; }
        public string AnnotationA { get; private set; }
        public string AnnotationB { get; private set; }
        public string ElementIds { get; private set; }
    }

    internal sealed class AnnotationOverlapScan
    {
        internal AnnotationOverlapScan(IList<AnnotationOverlapFinding> findings, int viewsChecked, int unreadable)
        {
            Findings = findings;
            ViewsChecked = viewsChecked;
            Unreadable = unreadable;
            EstimatedPairs = findings.Count(item => item.Estimated);
        }

        public IList<AnnotationOverlapFinding> Findings { get; private set; }
        public int ViewsChecked { get; private set; }
        public int Unreadable { get; private set; }
        public int EstimatedPairs { get; private set; }
    }

    internal sealed class AnnotationPlot
    {
        internal readonly AnnotationInk Ink;
        internal readonly ElementId Layer;
        internal readonly string ViewName;
        internal readonly UV[] Points;
        internal readonly ElementId CategoryId;
        internal readonly double Left, Right, Bottom, Top;

        internal AnnotationPlot(AnnotationInk ink, ElementId layer, string viewName, UV[] points, ElementId categoryId)
        {
            Ink = ink;
            Layer = layer;
            ViewName = viewName;
            Points = points;
            CategoryId = categoryId;
            Left = points.Min(point => point.U);
            Right = points.Max(point => point.U);
            Bottom = points.Min(point => point.V);
            Top = points.Max(point => point.V);
        }
    }

    internal static class AnnotationOverlapService
    {
        // Ignore contact and sub-pixel intersection noise using a physical paper-space distance.
        const double PaperOverlap = 0.12 / 304.8;

        sealed class SheetPlacement
        {
            internal readonly ViewSheet Sheet;
            internal readonly ElementId ViewportId;
            internal readonly Transform ToSheet;
            internal readonly XYZ[] ViewportBounds;

            internal SheetPlacement(ViewSheet sheet, Viewport viewport)
            {
                Sheet = sheet;
                ViewportId = viewport.Id;
                try
                {
                    var bounds = viewport.GetBoxOutline();
                    ViewportBounds = new[] { bounds.MinimumPoint, bounds.MaximumPoint };
                }
                catch (RevitException) { }
#if !REVIT2022
                try { if (viewport.HasViewportTransforms()) ToSheet = viewport.GetProjectionToSheetTransform(); }
                catch (RevitException) { }
#endif
            }
        }

        internal static IEnumerable<string> Scan(Document document, AnnotationScanTarget target, AnnotationOverlapPairs pairs,
            Action<AnnotationOverlapScan> completed)
        {
            using (var filter = new ElementMulticategoryFilter(pairs.Categories))
            {
                var findings = new List<AnnotationOverlapFinding>();
                var sheets = new Dictionary<ElementId, List<AnnotationPlot>>();
                bool entireProject = target.Scope == AnnotationScanScope.EntireProject;
                var viewIds = entireProject ? new HashSet<ElementId>() : new HashSet<ElementId>(target.ViewIds());
                yield return "Indexing annotations by their owner views...";
                var owners = IndexByOwner(document, filter, entireProject ? null : RelatedViews(document, viewIds));
                if (entireProject) viewIds = RelatedViews(document, owners.Keys);
                var locations = ReadPlacements(document, viewIds, target.Sheet);
                bool compareOnSheets = target.Scope != AnnotationScanScope.CurrentView;
                int viewsChecked = 0, unreadable = 0;

                foreach (var id in viewIds)
                {
                    var view = document.GetElement(id) as View;
                    if (view == null || view.IsTemplate || !FilteredElementCollector.IsViewValidForElementIteration(document, id)) continue;
                    yield return string.Format("Scanning {0:N0} of {1:N0} views and sheets...", viewsChecked + 1, viewIds.Count);
                    List<AnnotationPlot> plot;
                    bool canMapToSheet;
                    try
                    {
                        var elements = RelatedViewIds(document, view).Where(owners.ContainsKey).SelectMany(owner => owners[owner]);
                        plot = ReadPlot(document, view, elements, target.Scope == AnnotationScanScope.CurrentView,
                            ref unreadable, out canMapToSheet);
                    }
                    catch (RevitException) { unreadable++; continue; }
                    viewsChecked++;

                    var directSheet = view as ViewSheet;
                    if (directSheet != null)
                    {
                        if (compareOnSheets) SheetPlots(sheets, directSheet.Id).AddRange(plot);
                        foreach (var pair in Overlaps(plot, pairs, false))
                            findings.Add(new AnnotationOverlapFinding(pair.Item1, pair.Item2, view, directSheet,
                                OnSheet(pair.Item1, pair.Item2, Transform.Identity), true));
                        continue;
                    }

                    List<SheetPlacement> placements;
                    if (!locations.TryGetValue(view.Id, out placements)) placements = new List<SheetPlacement>();
                    if (compareOnSheets && canMapToSheet)
                        foreach (var placement in placements)
                        {
                            if (placement.ToSheet == null) continue;
                            var sheetPlots = SheetPlots(sheets, placement.Sheet.Id);
                            sheetPlots.AddRange(plot.Select(item => new AnnotationPlot(item.Ink, placement.ViewportId, view.Name,
                                ProjectToSheet(item, placement.ToSheet), item.CategoryId)));
                        }

                    foreach (var pair in Overlaps(plot, pairs, false))
                    {
                        if (placements.Count == 0)
                            findings.Add(new AnnotationOverlapFinding(pair.Item1, pair.Item2, view, null, null, true));
                        foreach (var placement in placements)
                        {
                            var points = canMapToSheet && placement.ToSheet != null
                                ? OnSheet(pair.Item1, pair.Item2, placement.ToSheet) : placement.ViewportBounds;
                            findings.Add(new AnnotationOverlapFinding(pair.Item1, pair.Item2, view, placement.Sheet, points, true));
                        }
                    }
                }

                foreach (var sheetEntry in sheets)
                {
                    var sheet = document.GetElement(sheetEntry.Key) as ViewSheet;
                    if (sheet == null) continue;
                    yield return "Checking overlaps across viewports on " + sheet.SheetNumber + "...";
                    foreach (var pair in Overlaps(sheetEntry.Value, pairs, true))
                        findings.Add(new AnnotationOverlapFinding(pair.Item1, pair.Item2, sheet, sheet,
                            OnSheet(pair.Item1, pair.Item2, Transform.Identity), false));
                }

                completed(new AnnotationOverlapScan(findings.OrderBy(item => !item.HasSheet)
                    .ThenBy(item => item.SheetNumber, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(item => item.ViewName, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(item => RevitDispatcher.Id(item.FirstId)).ThenBy(item => RevitDispatcher.Id(item.SecondId))
                    .ToList(), viewsChecked, unreadable));
            }
        }

        static Dictionary<ElementId, List<ElementId>> IndexByOwner(Document document, ElementFilter categories, ISet<ElementId> owners)
        {
            // View-scoped collectors can rebuild the graphics cache of every closed view they inspect.
            var result = new Dictionary<ElementId, List<ElementId>>();
            using (var annotations = new FilteredElementCollector(document).WherePasses(categories).WhereElementIsNotElementType())
            {
                if (owners != null && owners.Count == 1) annotations.OwnedByView(owners.Single());
                foreach (var element in annotations)
                {
                    var owner = element.OwnerViewId;
                    if (owner == ElementId.InvalidElementId || (owners != null && !owners.Contains(owner))) continue;
                    List<ElementId> ids;
                    if (!result.TryGetValue(owner, out ids)) result.Add(owner, ids = new List<ElementId>());
                    ids.Add(element.Id);
                }
            }
            return result;
        }

        static HashSet<ElementId> RelatedViews(Document document, IEnumerable<ElementId> owners)
        {
            var related = new HashSet<ElementId>();
            foreach (var owner in owners)
            {
                if (related.Contains(owner)) continue;
                var view = document.GetElement(owner) as View;
                if (view != null && !view.IsTemplate) related.UnionWith(RelatedViewIds(document, view));
            }
            return related;
        }

        static IEnumerable<ElementId> RelatedViewIds(Document document, View view)
        {
            if (view is ViewSheet) return new[] { view.Id };
            try
            {
                var primaryId = view.GetPrimaryViewId();
                var primary = primaryId == ElementId.InvalidElementId ? view : document.GetElement(primaryId) as View;
                if (primary != null) return new[] { primary.Id }.Concat(primary.GetDependentViewIds()).Distinct();
            }
            catch (RevitException) { }
            return new[] { view.Id };
        }

        static Dictionary<ElementId, List<SheetPlacement>> ReadPlacements(Document document,
            ISet<ElementId> viewIds, ViewSheet targetSheet)
        {
            var result = new Dictionary<ElementId, List<SheetPlacement>>();
            using (var collector = new FilteredElementCollector(document).OfClass(typeof(Viewport)))
                foreach (Viewport viewport in collector)
                {
                    if (!viewIds.Contains(viewport.ViewId) || targetSheet != null && viewport.SheetId != targetSheet.Id) continue;
                    var sheet = document.GetElement(viewport.SheetId) as ViewSheet;
                    if (sheet == null || sheet.IsPlaceholder) continue;
                    List<SheetPlacement> placements;
                    if (!result.TryGetValue(viewport.ViewId, out placements))
                        result.Add(viewport.ViewId, placements = new List<SheetPlacement>());
                    placements.Add(new SheetPlacement(sheet, viewport));
                }
            return result;
        }

        static List<AnnotationPlot> SheetPlots(IDictionary<ElementId, List<AnnotationPlot>> sheets, ElementId id)
        {
            List<AnnotationPlot> list;
            if (!sheets.TryGetValue(id, out list)) sheets.Add(id, list = new List<AnnotationPlot>());
            return list;
        }

        static List<AnnotationPlot> ReadPlot(Document document, View view, IEnumerable<ElementId> candidates,
            bool useActiveViewBounds, ref int unreadable, out bool canMapToSheet)
        {
            var projection = new AnnotationProjection(view);
            canMapToSheet = projection.HasSheetCoordinates;
            var plots = new List<AnnotationPlot>();
            var categoryVisibility = new Dictionary<ElementId, bool>();
            bool annotationsHidden = view.AreAnnotationCategoriesHidden;
            var lines = new ElementId(BuiltInCategory.OST_Lines);
            foreach (var id in candidates)
            {
                var element = document.GetElement(id);
                var category = element == null ? null : element.Category;
                if (category == null || (annotationsHidden && category.CategoryType == CategoryType.Annotation)) continue;
                try
                {
                    bool visible;
                    if (!categoryVisibility.TryGetValue(category.Id, out visible))
                    {
                        visible = !view.CanCategoryBeHidden(category.Id) || !view.GetCategoryHidden(category.Id);
                        categoryVisibility.Add(category.Id, visible);
                    }
                    if (!visible || element.IsHidden(view)) continue;
                    var annotations = AnnotationInkReader.Read(document, view, element, useActiveViewBounds);
                    if (annotations.Count == 0) unreadable++;
                    bool annotationCropApplies = category.CategoryType == CategoryType.Annotation && category.Id != lines;
                    foreach (var ink in annotations)
                    {
                        if (annotationCropApplies && !projection.InsideAnnotationCrop(ink.Corners)) continue;
                        var points = projection.Plot(ink.Corners);
                        if (points == null) continue;
                        var region = new AnnotationPlot(ink, view.Id, view.Name, points, category.Id);
                        if (region.Right - region.Left > PaperOverlap && region.Top - region.Bottom > PaperOverlap)
                            plots.Add(region);
                    }
                }
                catch (RevitException) { unreadable++; }
            }
            return plots;
        }

        static IEnumerable<Tuple<AnnotationPlot, AnnotationPlot>> Overlaps(IEnumerable<AnnotationPlot> plots,
            AnnotationOverlapPairs pairs, bool differentViewport)
        {
            var sorted = plots.OrderBy(plot => plot.Left).ThenBy(plot => plot.Bottom).ToArray();
            var seen = new HashSet<Tuple<long, long>>();
            for (int i = 0; i < sorted.Length; i++)
            {
                var first = sorted[i];
                for (int j = i + 1; j < sorted.Length && sorted[j].Left < first.Right - PaperOverlap; j++)
                {
                    var second = sorted[j];
                    if (first.Ink.Id == second.Ink.Id || differentViewport && first.Layer == second.Layer ||
                        !pairs.Contains(first.CategoryId, second.CategoryId) || !Intersects(first, second)) continue;
                    var a = RevitDispatcher.Id(first.Ink.Id);
                    var b = RevitDispatcher.Id(second.Ink.Id);
                    if (seen.Add(Tuple.Create(Math.Min(a, b), Math.Max(a, b)))) yield return Tuple.Create(first, second);
                }
            }
        }

        static bool Intersects(AnnotationPlot first, AnnotationPlot second)
        {
            return Math.Min(first.Top, second.Top) - Math.Max(first.Bottom, second.Bottom) > PaperOverlap
                && Math.Min(first.Right, second.Right) - Math.Max(first.Left, second.Left) > PaperOverlap
                && HasOverlapOnAxes(first.Points, second.Points) && HasOverlapOnAxes(second.Points, first.Points);
        }

        static bool HasOverlapOnAxes(UV[] first, UV[] second)
        {
            for (int index = 0; index < first.Length; index++)
            {
                var p = first[index];
                var q = first[(index + 1) % first.Length];
                double x = q.V - p.V, y = p.U - q.U;
                double length = Math.Sqrt(x * x + y * y);
                if (length <= 1e-9) continue;
                double firstMin, firstMax, secondMin, secondMax;
                ProjectAxis(first, x, y, out firstMin, out firstMax);
                ProjectAxis(second, x, y, out secondMin, out secondMax);
                if (Math.Min(firstMax, secondMax) - Math.Max(firstMin, secondMin) <= PaperOverlap * length) return false;
            }
            return true;
        }

        static void ProjectAxis(UV[] points, double x, double y, out double minimum, out double maximum)
        {
            minimum = maximum = points[0].U * x + points[0].V * y;
            for (int i = 1; i < points.Length; i++)
            {
                double value = points[i].U * x + points[i].V * y;
                minimum = Math.Min(minimum, value);
                maximum = Math.Max(maximum, value);
            }
        }

        static UV[] ProjectToSheet(AnnotationPlot plot, Transform transform)
        {
            return plot.Points.Select(point => transform.OfPoint(new XYZ(point.U, point.V, 0)))
                .Select(point => new UV(point.X, point.Y)).ToArray();
        }

        static XYZ[] OnSheet(AnnotationPlot first, AnnotationPlot second, Transform transform)
        {
            return ProjectToSheet(first, transform).Concat(ProjectToSheet(second, transform))
                .Select(point => new XYZ(point.U, point.V, 0)).ToArray();
        }

        sealed class AnnotationProjection
        {
            readonly XYZ right;
            readonly XYZ up;
            readonly double scale;
            readonly bool sheet;
            readonly Transform modelToCrop;
            readonly double cropLeft, cropRight, cropBottom, cropTop;
#if !REVIT2022
            readonly List<Tuple<Transform, UV[]>> regions = new List<Tuple<Transform, UV[]>>();
#endif

            internal AnnotationProjection(View view)
            {
                right = view.RightDirection;
                up = view.UpDirection;
                sheet = view is ViewSheet;
                scale = sheet ? 1 : Math.Max(1, view.Scale);
                if (!sheet && view.CropBoxActive)
                {
                    var parameter = view.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE);
                    if (parameter != null && parameter.AsInteger() != 0)
                    {
                        try
                        {
                            using (var manager = view.GetCropRegionShapeManager())
                            using (var bounds = view.CropBox)
                            {
                                if (bounds != null)
                                {
                                    cropLeft = bounds.Min.X - scale * manager.LeftAnnotationCropOffset;
                                    cropRight = bounds.Max.X + scale * manager.RightAnnotationCropOffset;
                                    cropBottom = bounds.Min.Y - scale * manager.BottomAnnotationCropOffset;
                                    cropTop = bounds.Max.Y + scale * manager.TopAnnotationCropOffset;
                                    modelToCrop = bounds.Transform.Inverse;
                                }
                            }
                        }
                        catch (RevitException) { }
                    }
                }
#if !REVIT2022
                if (!sheet && view.HasViewTransforms())
                    foreach (var region in view.GetModelToProjectionTransforms())
                    {
                        using (var boundary = region.GetBoundary())
                        {
                            var points = boundary == null ? null : boundary.SelectMany(curve => curve.Tessellate()).Select(ModelPlane).ToArray();
                            regions.Add(Tuple.Create(region.GetModelToProjectionTransform(), points));
                        }
                    }
#endif
            }

            internal bool HasSheetCoordinates
            {
                get
                {
#if REVIT2022
                    return sheet;
#else
                    return sheet || regions.Count > 0;
#endif
                }
            }

            internal UV[] Plot(XYZ[] corners)
            {
                if (sheet) return corners.Select(point => new UV(point.X, point.Y)).ToArray();
#if !REVIT2022
                if (regions.Count > 0)
                {
                    var region = regions[0];
                    if (regions.Count > 1)
                    {
                        var projected = corners.Select(ModelPlane).ToArray();
                        var center = new UV(projected.Average(point => point.U), projected.Average(point => point.V));
                        region = regions.FirstOrDefault(item => item.Item2 == null || Contains(item.Item2, center));
                        if (region == null) return null;
                    }
                    return corners.Select(point => region.Item1.OfPoint(point)).Select(point => new UV(point.X, point.Y)).ToArray();
                }
#endif
                return corners.Select(ModelPlane).Select(point => new UV(point.U / scale, point.V / scale)).ToArray();
            }

            internal bool InsideAnnotationCrop(IEnumerable<XYZ> corners)
            {
                return modelToCrop == null || corners.Select(point => modelToCrop.OfPoint(point)).All(point =>
                    point.X >= cropLeft && point.X <= cropRight && point.Y >= cropBottom && point.Y <= cropTop);
            }

            UV ModelPlane(XYZ point) { return new UV(point.DotProduct(right), point.DotProduct(up)); }

            static bool Contains(UV[] path, UV point)
            {
                bool inside = false;
                for (int i = 0, j = path.Length - 1; i < path.Length; j = i++)
                {
                    var a = path[i]; var b = path[j];
                    if ((a.V > point.V) != (b.V > point.V) &&
                        point.U < (b.U - a.U) * (point.V - a.V) / (b.V - a.V) + a.U)
                        inside = !inside;
                }
                return inside;
            }
        }
    }
}
