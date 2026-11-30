using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal static class ClashPairFocus
    {
        static readonly Guid FocusId = new Guid("0e41f35e-65a3-4b46-9dc4-8609205fd23e");

        internal static void Show(UIDocument ui, View3D view, ClashPair pair)
        {
            var document = ui.Document;
            var elements = new[] { document.GetElement(pair.FirstId), document.GetElement(pair.SecondId) };
            if (elements.Any(element => element == null))
                throw new InvalidOperationException("An element in the pair is missing. Click " + ClashReviewWindow.ScanLabel + ".");
            Focus(ui, view, elements, "Focus Clash Pair", "Revit could not read the bounds of both elements.");
        }

        internal static void ShowElement(UIDocument ui, View3D view, Element element)
        {
            Focus(ui, view, new[] { element }, "Focus Family Instance", "Revit could not read the bounds of the instance.");
        }

        internal static bool IsDefault3DView(View3D view, string username)
        {
            return ClashReviewGraphics.CanReview(view) && !ClashReviewGraphics.IsSavedView(view)
                && view.Name == (view.Document.IsWorkshared ? "{3D - " + username + "}" : "{3D}");
        }

        static void Focus(UIDocument ui, View3D view, Element[] elements, string transactionName, string missingBounds)
        {
            var points = elements.SelectMany(element =>
            {
                using (var bounds = element.get_BoundingBox(null)) return Corners(bounds);
            }).ToArray();
            if (points.Length < elements.Length * 8) throw new InvalidOperationException(missingBounds);
            var low = new XYZ(points.Min(point => point.X), points.Min(point => point.Y), points.Min(point => point.Z));
            var high = new XYZ(points.Max(point => point.X), points.Max(point => point.Y), points.Max(point => point.Z));
            double padding = Math.Max(0.5, low.DistanceTo(high) * .06);
            var offset = new XYZ(padding, padding, padding);

            using (var box = new BoundingBoxXYZ { Min = low - offset, Max = high + offset })
            {
                var current = ClashSectionBox.Active(view);
                var marker = ReadMarker(view);
                var previous = current != null && marker != null && MatchesFocus(current, marker)
                    ? marker.Get<string>("Previous") : current == null ? "" : current.Encode();
                Open(ui, view);
                ClashReviewGraphics.Modify(ui.Document, transactionName, () =>
                {
                    view.SetSectionBox(box);
                    view.IsSectionBoxActive = true;
                    var focus = new Entity(FocusSchema());
                    focus.Set("Owner", view.UniqueId);
                    focus.Set("Applied", ClashSectionBox.Active(view).Encode());
                    focus.Set("Previous", previous);
                    view.SetEntity(focus);
                });
                ui.Selection.SetElementIds(elements.Select(element => element.Id).ToArray());
                ui.RefreshActiveView();
                Zoom(ui, view, box);
            }
        }

        internal static void Open(UIDocument ui, View3D view)
        {
            if (ui.ActiveView.Id != view.Id) ui.ActiveView = view;
        }

        internal static ClashSectionBox ScopeBox(View3D view, ClashSectionBox selected)
        {
            var current = ClashSectionBox.Active(view);
            var marker = current == null ? null : ReadMarker(view);
            return marker != null && MatchesFocus(current, marker) ? selected : current;
        }

        internal static ClashSectionBox ReviewBox(View3D view)
        {
            var current = ClashSectionBox.Active(view);
            var marker = current == null ? null : ReadMarker(view);
            return marker != null && MatchesFocus(current, marker)
                ? ClashSectionBox.Decode(marker.Get<string>("Previous")) : current;
        }

        internal static void Restore(UIDocument ui, Func<View3D, bool> isDefaultView, bool fullScan)
        {
            var schema = Schema.Lookup(FocusId);
            if (schema == null) return;
            var document = ui.Document;
            var activeViewId = ui.ActiveView.Id;
            bool fitActiveView = false;
            using (var views = new FilteredElementCollector(document).OfClass(typeof(View3D)))
            {
                var marked = views.Cast<View3D>().Where(view =>
                    ((view.Id == activeViewId && ClashReviewGraphics.IsSavedView(view)) || (fullScan && isDefaultView(view)))
                    && ReadMarker(view) != null).ToArray();
                if (marked.Length == 0) return;
                ClashReviewGraphics.Modify(document, "Restore Model Clash Section Box", () =>
                {
                    foreach (var view in marked)
                    {
                        var marker = ReadMarker(view);
                        var current = ClashSectionBox.Active(view);
                        if (MatchesFocus(current, marker))
                        {
                            var previous = ClashSectionBox.Decode(marker.Get<string>("Previous"));
                            if (previous != null) previous.Apply(view);
                            if (previous == null || !ClashReviewGraphics.IsSavedView(view))
                                view.IsSectionBoxActive = false;
                            fitActiveView |= view.Id == activeViewId;
                        }
                        view.DeleteEntity(schema);
                    }
                });
            }
            if (fitActiveView) FitActiveView(ui);
        }

        internal static void Forget(View3D view)
        {
            var schema = Schema.Lookup(FocusId);
            if (schema != null && ReadMarker(view) != null) view.DeleteEntity(schema);
        }

        internal static void FitActiveView(UIDocument ui)
        {
            ui.RefreshActiveView();
            var activeViewId = ui.ActiveView.Id;
            using (var activeView = ui.GetOpenUIViews().FirstOrDefault(item => item.ViewId == activeViewId))
                if (activeView != null) activeView.ZoomToFit();
        }

        static Schema FocusSchema()
        {
            var schema = Schema.Lookup(FocusId);
            if (schema != null) return schema;
            var builder = new SchemaBuilder(FocusId);
            builder.SetSchemaName("BimTdClashPairFocus");
            builder.SetReadAccessLevel(AccessLevel.Public);
            builder.SetWriteAccessLevel(AccessLevel.Public);
            builder.AddSimpleField("Owner", typeof(string));
            builder.AddSimpleField("Applied", typeof(string));
            builder.AddSimpleField("Previous", typeof(string));
            return builder.Finish();
        }

        static Entity ReadMarker(View3D view)
        {
            var schema = Schema.Lookup(FocusId);
            if (schema == null) return null;
            var marker = view.GetEntity(schema);
            return marker.IsValid() && marker.Get<string>("Owner") == view.UniqueId ? marker : null;
        }

        static bool MatchesFocus(ClashSectionBox current, Entity marker)
        {
            return current != null && ClashSectionBox.SameRegion(current, ClashSectionBox.Decode(marker.Get<string>("Applied")));
        }

        static void Zoom(UIDocument ui, View3D view, BoundingBoxXYZ bounds)
        {
            var opened = ui.GetOpenUIViews().FirstOrDefault(item => item.ViewId == view.Id);
            if (opened == null) return;
            using (opened)
            {
                var points = Corners(bounds);
                XYZ right = view.RightDirection, up = view.UpDirection, direction = view.ViewDirection;
                double depth = points.Average(point => direction.DotProduct(point));
                XYZ start = right * points.Min(point => right.DotProduct(point)) + up * points.Min(point => up.DotProduct(point)) + direction * depth;
                XYZ end = right * points.Max(point => right.DotProduct(point)) + up * points.Max(point => up.DotProduct(point)) + direction * depth;
                opened.ZoomAndCenterRectangle(start, end);
            }
        }

        static XYZ[] Corners(BoundingBoxXYZ box)
        {
            if (box == null) return new XYZ[0];
            return (from x in new[] { box.Min.X, box.Max.X }
                    from y in new[] { box.Min.Y, box.Max.Y }
                    from z in new[] { box.Min.Z, box.Max.Z }
                    select box.Transform.OfPoint(new XYZ(x, y, z))).ToArray();
        }

    }
}
