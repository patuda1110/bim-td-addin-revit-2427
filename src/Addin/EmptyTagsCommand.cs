using System;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class EmptyTagsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var app = data.Application;
            var uiDocument = app.ActiveUIDocument;
            if (uiDocument == null || uiDocument.Document.IsFamilyDocument) return Result.Cancelled;

            try
            {
                EmptyTagsSession.Open(app, uiDocument.Document);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                ButtonDialog.Show("Tags Check", "Tags Check could not complete the operation.\n\n" + ex.Message);
                return Result.Failed;
            }
        }
    }

    internal sealed class EmptyTagsSession : IExternalEventHandler
    {
        static EmptyTagsSession active;
        readonly Document document;
        readonly EmptyTagsWindow window;
        readonly ExternalEvent externalEvent;
        readonly AnnotationReviewSelection selection = new AnnotationReviewSelection();
        Action<UIDocument> pending;
        EmptyTagFinding trackedFinding;
        string[] sheetIds=new string[0];
        bool closed;

        EmptyTagsSession(UIApplication app, Document document)
        {
            this.document = document;
            window = new EmptyTagsWindow(
                scope => Queue(ui => window.ShowResults(scope==AnnotationScanScope.SheetSet
                    ? EmptyTagService.ScanSheets(document,sheetIds)
                    : EmptyTagService.Scan(document,new AnnotationScanTarget(ui.ActiveGraphicalView ?? ui.ActiveView,scope)))),
                (finding, sheet) => Queue(ui => Navigate(ui, finding, sheet)), TrackSelection,
                action => Queue(ui => ChooseSheets(action)));
            new WindowInteropHelper(window).Owner = app.MainWindowHandle;
            externalEvent = ExternalEvent.Create(this);
            window.Closed += (sender, args) => Dispose();
        }

        void ChooseSheets(TagSetAction action)
        {
            var picker=TagSheetPicker.FromDocument(document,sheetIds,action);
            picker.Owner=window;
            if (picker.ShowDialog()!=true) return;
            var selected=picker.SelectedIds;
            bool same=sheetIds.SequenceEqual(selected);
            sheetIds=selected;
            window.SetSheetCount(sheetIds.Length,picker.SavedAs,same);
        }

        internal static void Open(UIApplication app, Document document)
        {
            if (active != null && document.Equals(active.document))
            {
                UpdateActiveView(app.ActiveUIDocument.ActiveView);
                active.window.RestoreWindow();
                return;
            }

            Stop();
            var session = new EmptyTagsSession(app, document);
            active = session;
            try
            {
                UpdateActiveView(app.ActiveUIDocument.ActiveView);
                session.window.Show();
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        void Queue(Action<UIDocument> operation)
        {
            if (closed || pending != null) return;
            pending = operation;
            window.SetError(null);
            window.SetBusy(true);
            try
            {
                if (TryRaise()) return;
                window.SetError("Revit is busy. Try again when the current command finishes.");
            }
            catch (Exception error) { window.SetError(error.Message); }
            pending = null;
            window.SetBusy(false);
        }

        bool TryRaise()
        {
            var request = externalEvent.Raise();
            return request == ExternalEventRequest.Accepted || request == ExternalEventRequest.Pending;
        }

        public void Execute(UIApplication app)
        {
            if (closed) return;
            var operation = pending;
            var finding = trackedFinding;
            trackedFinding = null;
            bool clearSelection = window.SelectedFinding == null && selection.HasSelection;
            if (operation == null && finding == null && !clearSelection) return;
            try
            {
                var ui = app.ActiveUIDocument;
                if (ui == null || !document.Equals(ui.Document))
                {
                    if (operation != null) window.SetError("Activate " + document.Title + " in Revit to continue.");
                    return;
                }
                // Button mouse-up clears the grid selection before this external event runs.
                // Release any previous highlight before navigating, never the new one afterwards.
                if (clearSelection || operation != null) selection.Clear(ui);
                if (operation != null)
                    operation(ui);
                else if (finding != null && ReferenceEquals(finding, window.SelectedFinding))
                {
                    var view = ui.ActiveView;
                    if (view != null && IsAtFinding(finding, view.Id) && document.GetElement(finding.TagId) != null)
                        selection.Select(ui, finding.TagId);
                }
            }
            catch (Exception error) { window.SetError(error.Message); }
            finally
            {
                pending = null;
                if (!closed && operation != null) window.SetBusy(false);
            }
        }

        public string GetName() { return "bimTD - Tags Check"; }

        void TrackSelection(EmptyTagFinding finding)
        {
            if (closed) return;
            trackedFinding = IsAtFinding(finding, window.ActiveViewId) ? finding : null;
            if (pending != null || (trackedFinding == null && (finding != null || !selection.HasSelection))) return;
            try { if (TryRaise()) return; }
            catch (Exception error) { System.Diagnostics.Debug.WriteLine("bimTD Tags Check: " + error.Message); }
            trackedFinding = null;
        }

        static bool IsAtFinding(EmptyTagFinding finding, ElementId viewId)
        {
            return finding != null && viewId != null && ((finding.CanOpenSource && finding.ViewId == viewId)
                || finding.Sheets.Any(sheet => sheet.Id == viewId));
        }

        void Navigate(UIDocument ui, EmptyTagFinding finding, EmptyTagSheet sheet)
        {
            var target = document.GetElement(sheet == null ? finding.ViewId : sheet.Id) as View;
            var tag = document.GetElement(finding.TagId);
            if (target == null || tag == null)
                throw new InvalidOperationException("This result has changed. Click Scan to refresh the list.");

            if (ui.ActiveView == null || ui.ActiveView.Id != target.Id) ui.ActiveView = target;
            UpdateActiveView(ui.ActiveView);
            if (ui.ActiveView == null || ui.ActiveView.Id != target.Id)
                throw new InvalidOperationException("Revit could not open the requested view.");
            selection.Select(ui, finding.TagId);
            if (sheet != null) return;
            if (new TagViewCrop().Classify(target, tag) == "Outside")
            {
                window.SetError("The tag head is outside Crop View. Check the crop settings in the source view.");
                return;
            }
            if (target is View3D) return;
            var head = TagViewCrop.Head(tag);
            if (head != null) AnnotationOverlapSession.Zoom(ui, target, new[] { head, head });
        }

        void Dispose()
        {
            if (closed) return;
            closed = true;
            pending = null;
            trackedFinding = null;
            if (ReferenceEquals(active, this)) active = null;
            externalEvent.Dispose();
        }

        internal static void CloseIfDocumentClosed()
        {
            if (active != null && !active.document.IsValidObject) Stop();
        }

        internal static void UpdateActiveView(View view)
        {
            var session = active;
            if (session != null)
                session.window.SetActiveView(view != null && session.document.Equals(view.Document) ? view.Id : null);
        }

        internal static void Stop()
        {
            var session = active;
            if (session != null) session.window.Close();
        }
    }
}
