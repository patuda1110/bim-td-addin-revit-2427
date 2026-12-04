using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed class SelectionPreviewNavigation
    {
        readonly Document document;
        View3D previewView;
        ElementId openingView;
        DateTime openDeadline;

        internal SelectionPreviewNavigation(UIDocument ui)
        {
            document = ui.Document;
        }

        internal bool TryShow(UIDocument ui, ElementId id)
        {
            // A view change posted by a modeless tool completes after the API callback returns.
            if (openingView != null)
            {
                if (ui.ActiveView.Id != openingView && DateTime.UtcNow < openDeadline) return false;
                bool opened = ui.ActiveView.Id == openingView;
                openingView = null;
                if (!opened) throw new InvalidOperationException("Revit could not open the tracking view. Finish the active command and select the row again.");
            }
            var element = document.GetElement(id);
            if (element == null) throw new InvalidOperationException("The element is no longer available.");
            if (!document.IsReadOnly && !element.ViewSpecific)
            {
                using (var bounds = element.get_BoundingBox(null))
                {
                    if (bounds != null)
                    {
                        var view = FindOrCreateView(ui);
                        if (view != null)
                        {
                            if (!Activate(ui, view)) return false;
                            ClashPairFocus.ShowElement(ui, view, element);
                            return true;
                        }
                    }
                }
            }
            var owner = document.GetElement(element.OwnerViewId) as View;
            if (owner != null && !owner.IsTemplate && !Activate(ui, owner)) return false;
            ui.Selection.SetElementIds(new[] { id });
            ui.ShowElements(id);
            return true;
        }

        bool Activate(UIDocument ui, View target)
        {
            if (ui.ActiveView.Id == target.Id) return true;
            ui.RequestViewChange(target);
            openingView = target.Id;
            openDeadline = DateTime.UtcNow.AddSeconds(20);
            return false;
        }

        internal void CancelPending() { openingView = null; }

        View3D FindOrCreateView(UIDocument ui)
        {
            var active = ui.ActiveView as View3D;
            if (ClashReviewGraphics.CanReview(active)) return active;
            if (previewView != null && previewView.IsValidObject) return previewView;
            const string name = "bimTD - Elements";
            using (var views = new FilteredElementCollector(document).OfClass(typeof(View3D)))
            {
                var usable = views.Cast<View3D>().Where(ClashReviewGraphics.CanReview).ToList();
                previewView = usable.FirstOrDefault(view => view.Name == name)
                    ?? usable.FirstOrDefault(view => ClashPairFocus.IsDefault3DView(view, ui.Application.Application.Username));
            }
            if (previewView != null) return previewView;
            using (var types = new FilteredElementCollector(document).OfClass(typeof(ViewFamilyType)))
            {
                var type = types.Cast<ViewFamilyType>().FirstOrDefault(item => item.ViewFamily == ViewFamily.ThreeDimensional);
                if (type == null) return null;
                try
                {
                    ClashReviewGraphics.Modify(document, "Create Elements 3D View", () => {
                        previewView = View3D.CreateIsometric(document, type.Id);
                        previewView.ViewTemplateId = ElementId.InvalidElementId;
                        using (var views = new FilteredElementCollector(document).OfClass(typeof(View)))
                            if (!views.Cast<View>().Any(view => String.Equals(view.Name, name, StringComparison.OrdinalIgnoreCase)))
                                previewView.Name = name;
                    });
                }
                catch (Autodesk.Revit.Exceptions.ArgumentException)
                {
                    previewView = null;
                    if (!document.IsFamilyDocument) throw;
                }
            }
            return previewView;
        }
    }
}
