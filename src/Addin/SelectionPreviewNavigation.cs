using System;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed class SelectionPreviewNavigation
    {
        readonly UIDocument ui;
        readonly Document document;
        View3D previewView;

        internal SelectionPreviewNavigation(UIDocument ui)
        {
            this.ui = ui;
            document = ui.Document;
        }

        internal void Show(ElementId id)
        {
            var element = document.GetElement(id);
            if (element == null) throw new InvalidOperationException("The element is no longer available.");
            if (!document.IsReadOnly && !element.ViewSpecific)
            {
                using (var bounds = element.get_BoundingBox(null))
                {
                    if (bounds != null)
                    {
                        var view = FindOrCreateView();
                        if (view != null) { ClashPairFocus.ShowElement(ui, view, element); return; }
                    }
                }
            }
            var owner = document.GetElement(element.OwnerViewId) as View;
            if (owner != null && !owner.IsTemplate && owner.Id != ui.ActiveView.Id) ui.ActiveView = owner;
            ui.Selection.SetElementIds(new[] { id });
            ui.ShowElements(id);
        }

        View3D FindOrCreateView()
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
