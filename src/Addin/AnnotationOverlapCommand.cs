using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows.Interop;
using System.Windows.Threading;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace BimTd.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class AnnotationOverlapCommand : IExternalCommand
    {
        internal const string ButtonName = "Annotation Overlaps";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var app = data.Application;
            var ui = app.ActiveUIDocument;
            if (ui == null || ui.Document.IsFamilyDocument) return Result.Cancelled;
            try
            {
                AnnotationOverlapSession.Open(app, ui.Document);
                return Result.Succeeded;
            }
            catch (Exception exception)
            {
                ButtonDialog.Show(ButtonName, "Annotation Overlaps could not open.\n\n" + exception.Message);
                return Result.Cancelled;
            }
        }
    }

    internal sealed class AnnotationOverlapSession : IExternalEventHandler
    {
        static AnnotationOverlapSession active;
        readonly UIApplication uiApplication;
        readonly Application application;
        readonly Document document;
        readonly AnnotationOverlapWindow window;
        readonly ExternalEvent externalEvent;
        readonly AnnotationReviewSelection selection = new AnnotationReviewSelection();
        Action<UIDocument> pending;
        AnnotationOverlapFinding trackedFinding;
        Action<UIDocument> focusAfterActivation;
        ElementId requestedView = ElementId.InvalidElementId;
        IEnumerator<string> scan;
        ElementId scanView = ElementId.InvalidElementId;
        bool scanInvalidated;
        bool closeRequested;
        bool closed;

        AnnotationOverlapSession(UIApplication app, Document document)
        {
            uiApplication = app;
            application = app.Application;
            this.document = document;
            window = new AnnotationOverlapWindow(AnnotationOverlapType.Collect(document), QueueScan,
                (finding, sheet) => Queue(ui => Navigate(ui, finding, sheet)), TrackSelection);
            SetActiveView(app.ActiveUIDocument.ActiveView);
            new WindowInteropHelper(window).Owner = app.MainWindowHandle;
            externalEvent = ExternalEvent.Create(this);
            try
            {
                window.Closing += OnClosing;
                application.DocumentClosed += OnDocumentClosed;
                application.DocumentChanged += OnDocumentChanged;
                uiApplication.ViewActivated += OnViewActivated;
            }
            catch
            {
                CloseInApiContext();
                throw;
            }
        }

        internal static void Open(UIApplication app, Document document)
        {
            if (active != null && document.Equals(active.document))
            {
                active.SetActiveView(app.ActiveUIDocument.ActiveView);
                active.window.RestoreWindow();
                return;
            }
            Stop();
            var session = new AnnotationOverlapSession(app, document);
            active = session;
            try
            {
                session.window.Show();
            }
            catch
            {
                session.CloseInApiContext();
                throw;
            }
        }

        void QueueScan(AnnotationScanScope scope, AnnotationOverlapPairs pairs)
        {
            if (closed || closeRequested || pending != null || scan != null) return;
            focusAfterActivation = null;
            window.SetStatus("Preparing annotation scan...", false);
            Queue(ui =>
            {
                var target = new AnnotationScanTarget(ui.ActiveGraphicalView ?? ui.ActiveView, scope);
                scanView = scope == AnnotationScanScope.EntireProject ? ElementId.InvalidElementId : target.ActiveView.Id;
                scanInvalidated = false;
                scan = AnnotationOverlapService.Scan(document, target, pairs, window.ShowResults).GetEnumerator();
                uiApplication.Idling += OnScanIdle;
            });
        }

        void OnScanIdle(object sender, IdlingEventArgs args)
        {
            try
            {
                if (closed || closeRequested) return;
                var ui = uiApplication.ActiveUIDocument;
                if (ui == null || !document.Equals(ui.Document) || scanInvalidated)
                {
                    FinishScan();
                    window.SetStatus("The active model changed. Activate " + document.Title + " and click Scan again.", true);
                }
                else if (scanView != ElementId.InvalidElementId && !ViewMatchesScan(ui))
                {
                    FinishScan();
                    window.SetStatus("The active view changed. Click Scan again in the view you want to check.", true);
                }
                else if (scan.MoveNext())
                {
                    window.SetStatus(scan.Current, false);
                    args.SetRaiseWithoutDelay();
                }
                else FinishScan();
            }
            catch (Exception exception)
            {
                Log(exception);
                FinishScan();
                window.SetStatus(exception.Message, true);
            }
        }

        bool ViewMatchesScan(UIDocument ui)
        {
            var view = ui.ActiveGraphicalView ?? ui.ActiveView;
            return view != null && view.Id == scanView;
        }

        void OnDocumentChanged(object sender, DocumentChangedEventArgs args)
        {
            if (scan != null && document.Equals(args.GetDocument())) scanInvalidated = true;
        }

        void FinishScan()
        {
            var current = scan;
            if (current == null) return;
            scan = null;
            scanView = ElementId.InvalidElementId;
            Release(() => uiApplication.Idling -= OnScanIdle);
            Release(() => current.Dispose());
            if (!closed && !closeRequested) window.SetBusy(false);
        }

        void Queue(Action<UIDocument> operation)
        {
            if (closed || closeRequested || pending != null || scan != null) return;
            pending = operation;
            window.SetBusy(true);
            try
            {
                if (TryRaise()) return;
                window.SetStatus("Revit is busy. Try again when the current command finishes.", true);
            }
            catch (Exception exception)
            {
                Log(exception);
                window.SetStatus(exception.Message, true);
            }
            pending = null;
            window.SetBusy(false);
        }

        bool TryRaise()
        {
            var request = externalEvent.Raise();
            return request == ExternalEventRequest.Accepted || request == ExternalEventRequest.Pending;
        }

        void TrackSelection(AnnotationOverlapFinding finding)
        {
            trackedFinding = null;
            if (closed || closeRequested) return;
            if (scan == null && IsAtFinding(finding, window.ActiveViewId)) trackedFinding = finding;
            if (trackedFinding == null && (finding != null || !selection.HasSelection)) return;
            if (pending != null || focusAfterActivation != null) return;
            try { if (TryRaise()) return; }
            catch (Exception exception) { Log(exception); }
            trackedFinding = null;
        }

        static bool IsAtFinding(AnnotationOverlapFinding finding, ElementId viewId)
        {
            return finding != null && viewId != null && (finding.ViewId == viewId || finding.SheetId == viewId);
        }

        public void Execute(UIApplication app)
        {
            if (closed) return;
            if (closeRequested)
            {
                CloseInApiContext();
                return;
            }
            var operation = pending;
            pending = null;
            var finding = trackedFinding;
            trackedFinding = null;
            bool clearSelection = window.SelectedFinding == null && selection.HasSelection;
            if (operation == null && finding == null && !clearSelection) return;
            try
            {
                var ui = app.ActiveUIDocument;
                if (ui == null || !document.Equals(ui.Document))
                {
                    if (operation != null) window.SetStatus("Activate " + document.Title + " in Revit to continue.", true);
                    return;
                }
                if (clearSelection) selection.Clear(ui);
                if (operation != null)
                    operation(ui);
                else if (finding != null && ReferenceEquals(finding, window.SelectedFinding))
                {
                    var view = ui.ActiveView;
                    if (view != null && IsAtFinding(finding, view.Id)
                        && document.GetElement(finding.FirstId) != null && document.GetElement(finding.SecondId) != null)
                        SelectPair(ui, finding);
                }
                if (window.SelectedFinding == null) selection.Clear(ui);
            }
            catch (Exception exception)
            {
                Log(exception);
                window.SetStatus(exception.Message, true);
            }
            finally
            {
                if (!closed && operation != null && scan == null && focusAfterActivation == null)
                    window.SetBusy(false);
            }
        }

        void Navigate(UIDocument ui, AnnotationOverlapFinding finding, bool openSheet)
        {
            var view = document.GetElement(openSheet ? finding.SheetId : finding.ViewId) as View;
            if (view == null) throw new InvalidOperationException("This result has changed. Click Scan to refresh the list.");
            if (ui.ActiveView.Id == view.Id)
            {
                Focus(ui, view, finding, openSheet);
                return;
            }

            requestedView = view.Id;
            focusAfterActivation = next => Focus(next, next.ActiveView, finding, openSheet);
            try
            {
                window.SetStatus("Opening " + view.Name + "...", false);
                ui.RequestViewChange(view);
            }
            catch
            {
                focusAfterActivation = null;
                throw;
            }
        }

        void OnViewActivated(object sender, ViewActivatedEventArgs args)
        {
            if (closed || closeRequested) return;
            var view = args.CurrentActiveView;
            bool activated = args.Status == RevitAPIEventStatus.Succeeded;
            if (activated) SetActiveView(view);
            if (focusAfterActivation == null) return;
            var focus = focusAfterActivation;
            focusAfterActivation = null;
            if (!activated || view == null || !document.Equals(view.Document) || view.Id != requestedView)
            {
                window.SetStatus("Revit did not open the requested view. Select the result and try again.", true);
                window.SetBusy(false);
                return;
            }
            Queue(ui => {
                if (ui.ActiveView.Id == view.Id) focus(ui);
                else window.SetStatus("The active view changed. Select the result and try again.", true);
            });
        }

        void SetActiveView(View view)
        {
            window.SetActiveView(view != null && document.Equals(view.Document) ? view.Id : null);
        }

        void Focus(UIDocument ui, View view, AnnotationOverlapFinding finding, bool openSheet)
        {
            var first = document.GetElement(finding.FirstId);
            var second = document.GetElement(finding.SecondId);
            if (first == null || second == null)
                throw new InvalidOperationException("This result has changed. Click Scan to refresh the list.");
            if (ReferenceEquals(finding, window.SelectedFinding)) SelectPair(ui, finding);
            Zoom(ui, view, openSheet ? finding.SheetPoints : finding.ViewPoints);
            window.SetStatus("", false);
        }

        void SelectPair(UIDocument ui, AnnotationOverlapFinding finding)
        {
            var ids = finding.FirstId == finding.SecondId ? new[] { finding.FirstId }
                : new[] { finding.FirstId, finding.SecondId };
            selection.Select(ui, ids);
        }

        internal static void Zoom(UIDocument ui, View view, XYZ[] points)
        {
            if (points == null || points.Length < 2 || points.Any(point => point == null || !XYZ.IsWithinLengthLimits(point))) return;
            var opened = ui.GetOpenUIViews().FirstOrDefault(item => item.ViewId == view.Id);
            if (opened == null) return;
            using (opened)
            {
                XYZ right = view.RightDirection, up = view.UpDirection, direction = view.ViewDirection;
                double left = points.Min(point => point.DotProduct(right));
                double rightEdge = points.Max(point => point.DotProduct(right));
                double bottom = points.Min(point => point.DotProduct(up));
                double top = points.Max(point => point.DotProduct(up));
                double depth = points.Average(point => point.DotProduct(direction));
                double padding = Math.Max(.08 * Math.Max(1, view.Scale), .7 * Math.Max(rightEdge - left, top - bottom));
                XYZ first = right * (left - padding) + up * (bottom - padding) + direction * depth;
                XYZ second = right * (rightEdge + padding) + up * (top + padding) + direction * depth;
                if (XYZ.IsWithinLengthLimits(first) && XYZ.IsWithinLengthLimits(second))
                    opened.ZoomAndCenterRectangle(first, second);
            }
        }

        void OnDocumentClosed(object sender, DocumentClosedEventArgs args)
        {
            if (!document.IsValidObject) CloseInApiContext();
        }

        void OnClosing(object sender, CancelEventArgs args)
        {
            if (closed) return;
            args.Cancel = true;
            if (closeRequested) return;
            closeRequested = true;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(RequestClose));
        }

        void RequestClose()
        {
            if (closed) return;
            try
            {
                if (TryRaise()) return;
            }
            catch (Exception exception) { Log(exception); }
            closeRequested = false;
            window.SetStatus("Revit is busy. Close this window again when the current command finishes.", true);
        }

        void CloseInApiContext()
        {
            if (closed) return;
            closed = true;
            pending = null;
            trackedFinding = null;
            focusAfterActivation = null;
            if (ReferenceEquals(active, this)) active = null;
            window.Closing -= OnClosing;
            FinishScan();
            Release(() => application.DocumentClosed -= OnDocumentClosed);
            Release(() => application.DocumentChanged -= OnDocumentChanged);
            Release(() => uiApplication.ViewActivated -= OnViewActivated);
            Release(() => externalEvent.Dispose());
            Release(() => window.Close());
        }

        static void Release(Action cleanup)
        {
            try { cleanup(); }
            catch (Exception exception) { Log(exception); }
        }

        static void Log(Exception exception)
        {
            try
            {
                var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIM TD", "Logs");
                Directory.CreateDirectory(directory);
                File.AppendAllText(Path.Combine(directory, "annotation-overlaps.log"), DateTime.UtcNow.ToString("o") + " " + exception + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal static void Stop()
        {
            if (active != null) active.CloseInApiContext();
        }

        public string GetName() { return "BIM TD Annotation Overlaps"; }
    }
}
