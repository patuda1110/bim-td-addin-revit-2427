using System;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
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
        TagSheetPicker picker;

        EmptyTagsSession(UIApplication app, Document document)
        {
            this.document = document;
            window = new EmptyTagsWindow(
                scope => Queue(ui => window.ShowResults(scope==AnnotationScanScope.SheetSet
                    ? EmptyTagService.ScanSheets(document,sheetIds)
                    : EmptyTagService.Scan(document,new AnnotationScanTarget(ui.ActiveGraphicalView ?? ui.ActiveView,scope)))),
                (finding, sheet) => Queue(ui => Navigate(ui, finding, sheet)), TrackSelection,
                action => Queue(ui => ChooseSheets(action)), null, rows => Queue(ui => DeleteTags(rows)),
                () => Queue(ui => {
                    var crops=new TagAnnotationCrop();
                    window.ReloadListed(row=>EmptyTagService.RefreshListed(document,row,crops));
                }));
            new WindowInteropHelper(window).Owner = app.MainWindowHandle;
            externalEvent = ExternalEvent.Create(this);
            window.Closed += (sender, args) => Dispose();
        }

        void DeleteTags(EmptyTagFinding[] rows)
        {
            if (rows.Length==0) return;
            var dialog=ButtonDialog.Create("Tags Check");
            dialog.MainInstruction="Delete "+rows.Length+(rows.Length==1 ? " selected tag?" : " selected tags?");
            dialog.MainContent="Only the selected annotations will be removed. Their hosts will stay in the project.";
            dialog.ExpandedContent=String.Join(", ",rows.Select(row=>row.ElementId.ToString()));
            dialog.CommonButtons=TaskDialogCommonButtons.Yes|TaskDialogCommonButtons.No;
            dialog.DefaultButton=TaskDialogResult.No;
            if (dialog.Show()!=TaskDialogResult.Yes) return;
            DeleteSelected(document,rows);
            window.RemoveResults(rows);
        }

        internal static void DeleteSelected(Document model,EmptyTagFinding[] rows)
        {
            if (model.IsReadOnly || rows.Length==0) throw new InvalidOperationException("Select tags in an editable project.");
            var ids=new System.Collections.Generic.HashSet<ElementId>();
            foreach (var row in rows)
            {
                var tag=model.GetElement(row.TagId);
                if (tag==null) continue;
                if (!(tag is IndependentTag || tag is SpatialElementTag) || tag.UniqueId!=row.TagUniqueId)
                    throw new InvalidOperationException("A selected tag has changed. No tags were deleted.");
                if (tag.Pinned) throw new InvalidOperationException("Tag "+row.ElementId+" is pinned. No tags were deleted.");
                ids.Add(tag.Id);
            }
            if (ids.Count==0) return;
            using (var tx=new Transaction(model,"bimTD - Delete selected tags"))
            {
                if (tx.Start()!=TransactionStatus.Started) throw new InvalidOperationException("Could not begin tag deletion.");
                try
                {
                    var removed=model.Delete(ids.ToList());
                    if (!ids.SetEquals(removed))
                        throw new InvalidOperationException("Revit would also change other elements. No tags were deleted.");
                    if (tx.Commit()!=TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit did not commit the deletion. The list was kept.");
                }
                catch
                {
                    if (tx.GetStatus()==TransactionStatus.Started) tx.RollBack();
                    throw;
                }
            }
        }

        void ChooseSheets(TagSetAction action)
        {
            if (picker!=null)
            {
                picker.WindowState=System.Windows.WindowState.Normal;
                picker.Activate();
                return;
            }
            var current=TagSheetPicker.FromDocument(document,sheetIds,action);
            current.Owner=window;
            current.Dispatch=operation=>Queue(ui=>{ if (current==picker) operation(); });
            current.Closed+=delegate
            {
                picker=null;
                if (closed || !current.Accepted) return;
                var selected=current.SelectedIds;
                bool same=sheetIds.SequenceEqual(selected);
                sheetIds=selected;
                window.SetSheetCount(sheetIds.Length,current.SavedAs,same);
            };
            current.Show();
            picker=current;
        }

        internal static void DocumentChanged(DocumentChangedEventArgs args)
        {
            var session=active;
            if (session==null || session.closed || !session.window.HasScan) return;
            var doc=args.GetDocument();
            if (!session.document.Equals(doc)) return;
            var deleted=args.GetDeletedElementIds();
            // A group rollback can restore the tags without reporting added IDs.
            // Only reconsider the scan's deleted rows for undo/redo or rollback.
            var restored=args.Operation==UndoOperation.TransactionCommitted ? new long[0] : session.window.DeletedIds();
            if (deleted.Count==0 && restored.Length==0) return;
            session.window.SyncDeletions(deleted.Select(id=>RevitDispatcher.Id(id)),restored,row=>{
                var tag=doc.GetElement(row.TagId);
                return tag!=null && tag.UniqueId==row.TagUniqueId;
            });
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
            if (picker!=null) picker.IsEnabled=false;
            try
            {
                if (TryRaise()) return;
                window.SetError("Revit is busy. Try again when the current command finishes.");
            }
            catch (Exception error) { window.SetError(error.Message); }
            pending = null;
            window.SetBusy(false);
            if (picker!=null) picker.IsEnabled=true;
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
                    if (operation != null)
                    {
                        string message="Activate " + document.Title + " in Revit to continue.";
                        window.SetError(message);
                        if (picker!=null) picker.Notify(message);
                    }
                    return;
                }
                // Clear the previous Revit highlight independently of the selected result row.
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
                if (!closed && picker!=null) picker.IsEnabled=true;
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
                throw new InvalidOperationException("This result has changed. Click Reload to refresh the list.");

            if (ui.ActiveView == null || ui.ActiveView.Id != target.Id) ui.ActiveView = target;
            UpdateActiveView(ui.ActiveView);
            if (ui.ActiveView == null || ui.ActiveView.Id != target.Id)
                throw new InvalidOperationException("Revit could not open the requested view.");
            selection.Select(ui, finding.TagId);
            if (sheet != null) return;
            if (new TagAnnotationCrop().Classify(target, tag) == "Outside")
            {
                window.SetError("The tag head is outside the source view's Annotation Crop.");
                return;
            }
            if (target is View3D) return;
            var head = TagAnnotationCrop.Head(tag);
            if (head != null) AnnotationOverlapSession.Zoom(ui, target, new[] { head, head });
        }

        void Dispose()
        {
            if (closed) return;
            closed = true;
            if (picker!=null && picker.IsVisible) picker.Close();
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
