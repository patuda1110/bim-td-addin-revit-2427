using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed class SelectionPreviewNavigation : IDisposable
    {
        readonly UIDocument ui;
        readonly Document document;
        readonly View originalView;
        readonly ElementId[] originalSelection;
        TransactionGroup previewTransactions;
        View3D previewView;
        bool hasPreviewed;

        internal SelectionPreviewNavigation(UIDocument ui, ICollection<ElementId> originalSelection)
        {
            this.ui = ui;
            document = ui.Document;
            originalView = ui.ActiveView;
            this.originalSelection = originalSelection.ToArray();
        }

        internal void Show(ElementId id)
        {
            var element = document.GetElement(id);
            if (element == null) throw new InvalidOperationException("The element is no longer available.");
            hasPreviewed = true;
            if (!document.IsReadOnly && !element.ViewSpecific)
            {
                using (var bounds = element.get_BoundingBox(null))
                {
                    if (bounds != null && EnsurePreviewView() != null)
                    {
                        ClashPairFocus.ShowElement(ui, previewView, element);
                        return;
                    }
                }
            }

            // Annotations need their owner view. Other elements without model bounds use the opening view.
            if (!document.IsReadOnly)
            {
                var owner = document.GetElement(element.OwnerViewId) as View;
                Activate(owner ?? originalView);
            }
            ui.Selection.SetElementIds(new[] { id });
            ui.ShowElements(id);
        }

        View3D EnsurePreviewView()
        {
            if (previewView != null) return previewView;
            ViewFamilyType type;
            using (var types = new FilteredElementCollector(document).OfClass(typeof(ViewFamilyType)))
                type = types.Cast<ViewFamilyType>().FirstOrDefault(item => item.ViewFamily == ViewFamily.ThreeDimensional);
            if (type == null || originalView == null) return null;

            if (previewTransactions == null)
            {
                // Keep the preview view and its section boxes out of the model and Undo.
                previewTransactions = new TransactionGroup(document, "Preview Elements in 3D");
                if (previewTransactions.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not begin the 3D preview.");
            }

            View3D created = null;
            try
            {
                ClashReviewGraphics.Modify(document, "Open Elements 3D Preview", () =>
                {
                    created = View3D.CreateIsometric(document, type.Id);
                    created.ViewTemplateId = ElementId.InvalidElementId;
                });
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException)
            {
                if (!document.IsFamilyDocument) throw;
                return null;
            }
            previewView = created;
            return previewView;
        }

        void Activate(View view)
        {
            var current = ui.ActiveView;
            if (view != null && view.IsValidObject && !view.IsTemplate && current != null && current.Id != view.Id)
                ui.ActiveView = view;
        }

        public void Dispose()
        {
            if (!hasPreviewed) return;
            try
            {
                if (!document.IsReadOnly) Activate(originalView);
                if (previewView != null && previewView.IsValidObject && ui.ActiveView != null && ui.ActiveView.Id != previewView.Id)
                {
                    using (var opened = ui.GetOpenUIViews().FirstOrDefault(view => view.ViewId == previewView.Id))
                        if (opened != null) opened.Close();
                }
            }
            finally
            {
                try
                {
                    if (previewTransactions != null)
                    {
                        using (previewTransactions)
                        {
                            if (previewTransactions.GetStatus() == TransactionStatus.Started && previewTransactions.RollBack() != TransactionStatus.RolledBack)
                                throw new InvalidOperationException("Revit could not finish the 3D preview.");
                        }
                    }
                }
                finally { ui.Selection.SetElementIds(originalSelection); }
            }
        }
    }
}
