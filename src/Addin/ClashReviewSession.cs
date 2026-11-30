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
    public sealed class ModelClashCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var ui = data.Application.ActiveUIDocument;
            if (ui == null) return Result.Cancelled;
            if (ui.Document.IsFamilyDocument || ui.Document.IsReadOnly)
            {
                ButtonDialog.Show("Model Clash", "Open a writable Revit project to review model clashes.");
                return Result.Cancelled;
            }

            try
            {
                ClashReviewSession.Open(data.Application, ui);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                ButtonDialog.Show("Model Clash", "Model Clash could not open.\n\n" + ex.Message);
                return Result.Cancelled;
            }
        }
    }

    internal sealed class ClashSavedViewChoice
    {
        internal ElementId Id;
        internal string Name;
        internal bool CanOpen;
    }

    internal sealed class ClashReviewSession : IExternalEventHandler
    {
        enum Operation { None, Scan, CreateView, OpenView, Recolor, ShowPair, ClearPair, FillAll, ClearAll, Select, Close }

        static ClashReviewSession active;
        readonly UIApplication uiApplication;
        readonly Application application;
        readonly Document document;
        readonly ExternalEvent externalEvent;
        readonly ClashReviewWindow window;
        readonly HashSet<ElementId> previewViews = new HashSet<ElementId>();
        ElementId viewId = ElementId.InvalidElementId;
        ElementId openViewId = ElementId.InvalidElementId;
        ElementId requestedViewId = ElementId.InvalidElementId;
        ClashSectionBox scannedBox;
        View3D[] savedViews = new View3D[0];
        string[] scopeBoxIds = new string[0];
        IList<ClashPair> pairs = new ClashPair[0];
        HashSet<string> highlighted = new HashSet<string>(StringComparer.Ordinal);
        Operation pending;
        ClashPair selected;
        ClashPair waitingForDefault3D;
        DateTime default3DDeadline;
        bool hasScanned;
        bool executing;
        bool documentIsActive = true;
        bool closed;

        View3D Target { get { return viewId == ElementId.InvalidElementId ? null : document.GetElement(viewId) as View3D; } }

        internal static void Open(UIApplication application, UIDocument ui)
        {
            if (active != null && active.document.Equals(ui.Document))
            {
                active.window.RestoreWindow();
                return;
            }
            if (active != null) active.CloseSession();

            var session = new ClashReviewSession(application, ui);
            active = session;
            try
            {
                session.UpdateActions(false);
                session.window.Show();
            }
            catch
            {
                session.CloseSession();
                throw;
            }
        }

        ClashReviewSession(UIApplication uiApplication, UIDocument ui)
        {
            this.uiApplication = uiApplication;
            application = uiApplication.Application;
            document = ui.Document;
            window = new ClashReviewWindow(() => Request(Operation.Scan), fill => Request(fill ? Operation.FillAll : Operation.ClearAll),
                (pair, show) => RequestPair(show ? Operation.ShowPair : Operation.ClearPair, pair), pair => RequestPair(Operation.Select, pair),
                () => Request(Operation.CreateView), RequestOpenView, ClearScanResults, () => Request(Operation.Recolor));
            RefreshScopeBoxes();
            SyncTarget(ui.ActiveView);
            RefreshCreatableScopes();
            window.TrackRevitSelection(ui.Selection.GetElementIds());
            new WindowInteropHelper(window).Owner = uiApplication.MainWindowHandle;
            externalEvent = ExternalEvent.Create(this);
            window.Closing += OnWindowClosing;
            uiApplication.ViewActivated += OnViewActivated;
#if REVIT2022
            uiApplication.Idling += OnSelectionIdle;
#else
            uiApplication.SelectionChanged += OnRevitSelectionChanged;
#endif
            application.DocumentChanged += OnDocumentChanged;
            application.DocumentClosed += OnDocumentClosed;
            application.DocumentSaving += OnDocumentSaving;
            application.DocumentSavingAs += OnDocumentSavingAs;
            application.DocumentSynchronizingWithCentral += OnDocumentSynchronizing;
        }

        void SetTarget(View3D view, bool restoreColor)
        {
            var id = view == null ? ElementId.InvalidElementId : view.Id;
            if (view != null && (viewId != id || restoreColor))
            {
                bool hasColors = ClashReviewGraphics.HasColors(view);
                bool isSaved = ClashReviewGraphics.IsSavedView(view);
                if (isSaved || hasColors)
                    window.SetColor(ClashReviewGraphics.ViewColor(view));
                if (hasColors && !isSaved) previewViews.Add(id);
            }
            viewId = id;
            window.SetTarget(view == null ? null : view.Name, ClashReviewGraphics.IsSavedView(view));
        }

        void SyncTarget(View activeView, bool restoreColor = false)
        {
            savedViews = ClashReviewGraphics.FindSavedViews(document);
            var current = activeView as View3D;
            var target = Target;
            if (ClashReviewGraphics.CanReview(current)) target = current;
            else if (!ClashReviewGraphics.CanReview(target)) target = savedViews.FirstOrDefault() ?? FindPreview();
            SetTarget(target, restoreColor);
            highlighted = ClashReviewGraphics.ActivePairs(target, pairs);
            RefreshSavedViewMenu(activeView);
        }

        void RefreshScopeBoxes()
        {
            using (var boxes = new FilteredElementCollector(document).OfCategory(BuiltInCategory.OST_VolumeOfInterest)
                .WhereElementIsNotElementType())
            {
                var choices = boxes.OrderBy(box => box.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(box => new SheetViewSearchChoice<string>(box.UniqueId, box.Name)).ToArray();
                scopeBoxIds = choices.Select(choice => choice.Value).ToArray();
                window.SetScopeBoxes(choices);
            }
        }

        void RefreshCreatableScopes()
        {
            if (savedViews.Length == 0)
            {
                window.SetCreatableScopes(scopeBoxIds.Concat(new[] { ClashReviewWindow.EntireProjectScope }));
                return;
            }
            var reviews = savedViews.Select(view =>
            {
                var scope = ClashReviewGraphics.ReadScope(view);
                return new { SourceId = scope == null ? null : scope.SourceId, Box = SavedBox(view, scope) };
            }).ToArray();
            var creatable = new List<string>();
            if (!reviews.Any(review => review.Box == null))
                creatable.Add(ClashReviewWindow.EntireProjectScope);
            foreach (var id in scopeBoxIds)
            {
                if (reviews.Any(review => review.SourceId == id)) continue;
                var box = ReadSourceBox(document.GetElement(id), null);
                if (box == null || !reviews.Any(review => ClashSectionBox.SameRegion(review.Box, box))) creatable.Add(id);
            }
            window.SetCreatableScopes(creatable);
        }

        View3D FindPreview()
        {
            using (var views = new FilteredElementCollector(document).OfClass(typeof(View3D)))
                return views.Cast<View3D>().Where(ClashReviewGraphics.CanReview)
                    .OrderBy(view => view.IsSectionBoxActive).FirstOrDefault();
        }

        void ApplyColors(View3D view, IEnumerable<string> keys)
        {
            if (view == null) return;
            highlighted = ClashReviewGraphics.ApplyPairs(view, keys, window.HighlightColor);
            if (highlighted.Count > 0 && !ClashReviewGraphics.IsSavedView(view)) previewViews.Add(view.Id);
        }

        void OnViewActivated(object sender, ViewActivatedEventArgs args)
        {
            if (closed) return;
            var view = args.CurrentActiveView;
            bool wasActive = documentIsActive;
            documentIsActive = view != null && document.Equals(view.Document);
            if (documentIsActive)
            {
                if (!wasActive) RefreshScopeBoxes();
                SyncTarget(view);
                if (!wasActive) RefreshCreatableScopes();
            }
            SyncRevitSelection();
            UpdateActions(pending != Operation.None);
        }

        void SyncRevitSelection()
        {
            var ui = uiApplication.ActiveUIDocument;
            window.TrackRevitSelection(documentIsActive && ui != null && document.Equals(ui.Document)
                ? ui.Selection.GetElementIds() : Enumerable.Empty<ElementId>());
        }

#if REVIT2022
        void OnSelectionIdle(object sender, IdlingEventArgs args)
        {
            if (!closed && documentIsActive) SyncRevitSelection();
        }
#else
        void OnRevitSelectionChanged(object sender, SelectionChangedEventArgs args)
        {
            if (!closed && documentIsActive && document.Equals(args.GetDocument()))
                window.TrackRevitSelection(args.GetSelectedElements());
        }
#endif

        void OnDocumentChanged(object sender, DocumentChangedEventArgs args)
        {
            if (closed || executing || pending != Operation.None || !documentIsActive || !document.Equals(args.GetDocument())) return;
            var modified = args.GetModifiedElementIds();
            var deleted = args.GetDeletedElementIds();
            bool scopeBoxesChanged;
            using (var boxes = new ElementCategoryFilter(BuiltInCategory.OST_VolumeOfInterest))
                scopeBoxesChanged = args.GetModifiedElementIds(boxes).Any() || args.GetAddedElementIds(boxes).Any();
            if (scopeBoxesChanged || deleted.Count > 0) RefreshScopeBoxes();
            using (var sections = new ElementCategoryFilter(BuiltInCategory.OST_SectionBox))
            {
                if (!scopeBoxesChanged && deleted.Count == 0 && !modified.Contains(viewId)
                    && !savedViews.Any(view => modified.Contains(view.Id))
                    && !args.GetModifiedElementIds(sections).Any()
                    && !args.GetAddedElementIds().Any(id => ClashReviewGraphics.IsSavedView(document.GetElement(id) as View3D))) return;
            }
            var ui = uiApplication.ActiveUIDocument;
            if (ui == null || !document.Equals(ui.Document) || ui.ActiveView == null) return;
            SyncTarget(ui.ActiveView, true);
            RefreshCreatableScopes();
            UpdateActions(false);
        }

        void RequestPair(Operation operation, ClashPair pair)
        {
            if (pending != Operation.None || waitingForDefault3D != null || closed) return;
            selected = pair;
            Request(operation);
        }

        void RequestOpenView(ElementId id)
        {
            if (closed || pending != Operation.None || waitingForDefault3D != null) return;
            openViewId = id;
            Request(Operation.OpenView);
        }

        void Request(Operation operation)
        {
            if (closed || (operation != Operation.Close && (pending != Operation.None || waitingForDefault3D != null))) return;
            if ((operation == Operation.Scan || operation == Operation.CreateView) && window.SelectedScopeBoxId == null)
            {
                window.PromptForScope();
                return;
            }
            var alreadyQueued = pending != Operation.None;
            pending = operation;
            requestedViewId = viewId;
            UpdateActions(true);
            if (operation == Operation.Scan) window.SetStatus("Scanning model...", false);
            if (alreadyQueued) return;

            try
            {
                var request = externalEvent.Raise();
                if (request == ExternalEventRequest.Accepted || request == ExternalEventRequest.Pending) return;
                window.SetStatus("Revit is busy. Try again when the current command finishes.", true);
            }
            catch (Exception ex)
            {
                window.SetStatus("Revit could not queue the request. " + ex.Message, true);
            }
            pending = Operation.None;
            UpdateActions(false);
        }

        public void Execute(UIApplication app)
        {
            if (closed) return;
            var operation = pending;
            pending = Operation.None;
            executing = true;
            try
            {
                if (operation == Operation.None) return;
                if (operation == Operation.Close || !document.IsValidObject)
                {
                    CloseSession();
                    return;
                }

                var ui = app.ActiveUIDocument;
                if (ui == null || !document.Equals(ui.Document))
                {
                    window.SetStatus("Activate " + document.Title + " in Revit, then try again.", true);
                    return;
                }

                documentIsActive = true;
                SyncTarget(ui.ActiveView);
                var view = Target;
                bool changesColors = operation == Operation.ShowPair || operation == Operation.ClearPair
                    || operation == Operation.FillAll || operation == Operation.ClearAll || operation == Operation.Recolor;
                if (viewId != requestedViewId && changesColors)
                {
                    window.SetStatus("The active view changed. Try the action again in this view.", true);
                    return;
                }
                switch (operation)
                {
                    case Operation.ShowPair:
                    case Operation.ClearPair:
                        if (view == null || selected == null || !pairs.Any(pair => pair.Key == selected.Key)) break;
                        var changed = new HashSet<string>(highlighted, StringComparer.Ordinal);
                        bool showPair = operation == Operation.ShowPair;
                        bool changedPair = showPair ? changed.Add(selected.Key) : changed.Remove(selected.Key);
                        if (changedPair) ApplyColors(view, changed);
                        if (!showPair)
                            window.SetStatus("Pair color cleared. Elements in other highlighted pairs stay colored.", false);
                        else if (highlighted.Contains(selected.Key))
                        {
                            window.ClearPairSelection(selected.Key);
                            window.SetStatus("Pair highlighted.", false);
                        }
                        else
                            window.SetStatus("An element in the pair is missing. Click " + ClashReviewWindow.ScanLabel + ".", true);
                        break;
                    case Operation.FillAll:
                        if (view == null || pairs.Count == 0) break;
                        ApplyColors(view, highlighted.Concat(pairs.Select(pair => pair.Key)));
                        window.SetStatus(pairs.All(pair => highlighted.Contains(pair.Key)) ? "All clash pairs highlighted."
                            : "Some elements are missing. Click " + ClashReviewWindow.ScanLabel + ".", false);
                        break;
                    case Operation.ClearAll:
                        if (view == null || highlighted.Count == 0) break;
                        ApplyColors(view, Enumerable.Empty<string>());
                        window.SetStatus("All clash colors cleared.", false);
                        break;
                    case Operation.Recolor:
                        ApplyColors(view, highlighted);
                        break;
                    case Operation.Scan:
                        double tolerance;
                        if (!window.TryGetTolerance(out tolerance)) break;
                        var scope = ReadSelectedScope();
                        ClashPairFocus.Restore(ui, IsDefault3DView, fullScan: scope == null);
                        Scan(view, BoxOf(scope), tolerance);
                        break;
                    case Operation.CreateView:
                        CreateSavedView(ui);
                        break;
                    case Operation.OpenView:
                        var saved = savedViews.FirstOrDefault(candidate => candidate.Id == openViewId);
                        if (saved == null) throw new InvalidOperationException("The saved review view is no longer available.");
                        OpenSavedView(ui, saved);
                        break;
                    case Operation.Select:
                        ShowPair(app, ui, selected);
                        break;
                }
                if (view != null && ui.ActiveView.Id == view.Id && operation != Operation.Select)
                    ui.RefreshActiveView();
            }
            catch (Exception ex)
            {
                window.SetStatus("Model Clash could not complete the request. " + ex.Message, true);
            }
            finally
            {
                executing = false;
                if (!closed) UpdateActions(false);
            }
        }

        bool IsDefault3DView(View3D view)
        {
            return ClashPairFocus.IsDefault3DView(view, application.Username);
        }

        void ShowPair(UIApplication app, UIDocument ui, ClashPair pair)
        {
            if (pair == null) return;
            var view = ui.ActiveView as View3D;
            if (ClashReviewGraphics.CanReview(view) && ClashReviewGraphics.IsSavedView(view))
            {
                FocusPair(ui, view, pair);
                return;
            }
            if (!IsDefault3DView(view))
                using (var views = new FilteredElementCollector(document).OfClass(typeof(View3D)))
                    view = views.Cast<View3D>().FirstOrDefault(IsDefault3DView);
            if (view != null)
            {
                FocusPair(ui, view, pair);
                return;
            }

            var command = RevitCommandId.LookupPostableCommandId(PostableCommand.Default3DView);
            if (!app.CanPostCommand(command))
                throw new InvalidOperationException("Revit's Default 3D View command is unavailable. Finish the current operation and try again.");
            waitingForDefault3D = pair;
            default3DDeadline = DateTime.UtcNow.AddSeconds(3);
            uiApplication.Idling += OnDefault3DIdle;
            try { app.PostCommand(command); }
            catch { StopWaitingForDefault3D(); throw; }
            window.SetStatus("Opening Revit's default 3D view...", false);
        }

        void OnDefault3DIdle(object sender, IdlingEventArgs args)
        {
            var pair = waitingForDefault3D;
            if (pair == null) return;
            if (closed || pending == Operation.Close)
            {
                StopWaitingForDefault3D();
                return;
            }

            var ui = uiApplication.ActiveUIDocument;
            var view = ui != null && document.Equals(ui.Document) ? ui.ActiveView as View3D : null;
            bool ready = IsDefault3DView(view);
            if (!ready && ui != null && document.Equals(ui.Document) && DateTime.UtcNow < default3DDeadline)
            {
                args.SetRaiseWithoutDelay();
                return;
            }

            StopWaitingForDefault3D();
            try
            {
                if (ready) FocusPair(ui, view, pair);
                else window.SetStatus("Revit did not open the default 3D view. Click Show Pair to try again.", true);
            }
            catch (Exception error) { window.SetStatus("Model Clash could not focus the pair. " + error.Message, true); }
            finally { UpdateActions(false); }
        }

        void StopWaitingForDefault3D()
        {
            if (waitingForDefault3D == null) return;
            waitingForDefault3D = null;
            uiApplication.Idling -= OnDefault3DIdle;
        }

        void FocusPair(UIDocument ui, View3D view, ClashPair pair)
        {
            ClashPairFocus.Show(ui, view, pair);
            SyncTarget(ui.ActiveView);
            window.SetStatus("Focused pair " + pair.ElementIds + ".", false);
        }

        void ClearScanResults()
        {
            if (!hasScanned) return;
            hasScanned = false;
            pairs = new ClashPair[0];
            window.ClearResults();
        }

        static ClashSectionBox BoxOf(ClashReviewScope value) { return value == null ? null : value.Box; }

        ClashReviewScope ReadSelectedScope()
        {
            var sourceId = window.SelectedScopeBoxId;
            if (sourceId == null) throw new InvalidOperationException("Choose a Scope Box or Entire Project.");
            if (sourceId == ClashReviewWindow.EntireProjectScope) return null;
            var box = ReadSourceBox(document.GetElement(sourceId), null);
            if (box == null)
                throw new InvalidOperationException("The selected scope box is unavailable. Choose another Scope Box or Entire Project.");
            return new ClashReviewScope(box, sourceId);
        }

        static ClashSectionBox ReadSourceBox(Element source, ClashSectionBox fallback)
        {
            if (ClashSectionBox.IsScopeBox(source)) return ClashSectionBox.FromScopeBox(source);
            // Existing review views can still reference a 3D view's section box.
            return ClashPairFocus.ScopeBox(source as View3D, fallback);
        }

        void Scan(View3D view, ClashSectionBox box, double tolerance)
        {
            var scan = ScanScope(box, tolerance);
            RefreshScanColors(view, scan);
            ShowScan(scan, box);
        }

        ClashScan ScanScope(ClashSectionBox box, double tolerance)
        {
            return ClashScanner.Scan(document, UnitUtils.ConvertToInternalUnits(tolerance, UnitTypeId.Millimeters), box);
        }

        void RefreshScanColors(View3D view, ClashScan scan)
        {
            var stillHighlighted = ClashReviewGraphics.ActivePairs(view, scan.Pairs);
            stillHighlighted.IntersectWith(scan.Pairs.Select(pair => pair.Key));
            if (stillHighlighted.Count > 0 || ClashReviewGraphics.HasColors(view))
                ApplyColors(view, stillHighlighted);
            else
                highlighted = stillHighlighted;
        }

        void ShowScan(ClashScan scan, ClashSectionBox box)
        {
            pairs = scan.Pairs;
            scannedBox = box;
            hasScanned = true;
            window.ShowResults(scan, highlighted.Count > 0);
        }

        static ClashSectionBox SavedBox(View3D view, ClashReviewScope savedScope)
        {
            return ClashPairFocus.ReviewBox(view) ?? BoxOf(savedScope);
        }

        View3D FindScopeView(ClashSectionBox box, ElementId exclude)
        {
            return savedViews.FirstOrDefault(view => view.Id != exclude &&
                ClashSectionBox.SameRegion(SavedBox(view, ClashReviewGraphics.ReadScope(view)), box));
        }

        void CreateSavedView(UIDocument ui)
        {
            var chosen = ReadSelectedScope();
            bool linked = chosen != null && savedViews.Any(view =>
            {
                var savedScope = ClashReviewGraphics.ReadScope(view);
                return savedScope != null && savedScope.SourceId == chosen.SourceId;
            });
            if (linked || FindScopeView(BoxOf(chosen), ElementId.InvalidElementId) != null)
            {
                RefreshCreatableScopes();
                window.SetStatus("This scope already has a review. Use Open 3D Scanned View.", false);
                return;
            }
            var scopeName = chosen == null ? null : document.GetElement(chosen.SourceId).Name;
            var matchingColors = hasScanned && ClashSectionBox.SameRegion(scannedBox, BoxOf(chosen))
                ? highlighted.Intersect(pairs.Select(pair => pair.Key)).ToArray() : new string[0];
            View3D saved;
            using (var group = new TransactionGroup(document, "Prepare Model Clash 3D View"))
            {
                if (group.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start preparing the review view.");
                saved = ClashReviewGraphics.CreateSavedView(document, chosen, scopeName);
                if (matchingColors.Length > 0) ClashReviewGraphics.ApplyPairs(saved, matchingColors, window.HighlightColor);
                if (group.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit did not save the review view.");
            }
            ClashPairFocus.Open(ui, saved);
            if (chosen != null) ClashPairFocus.FitActiveView(ui);
            SyncTarget(ui.ActiveView);
            RefreshCreatableScopes();
            window.SetStatus("3D review view created.", false);
        }

        void OpenSavedView(UIDocument ui, View3D saved)
        {
            var previous = ClashReviewGraphics.ReadScope(saved);
            var box = SavedBox(saved, previous);
            var sourceId = previous == null ? null : previous.SourceId;
            var source = string.IsNullOrEmpty(sourceId) ? null : document.GetElement(sourceId);
            bool hasScopeBox = ClashSectionBox.IsScopeBox(source);
            if (hasScopeBox)
            {
                var sourceBox = ReadSourceBox(source, null);
                if (sourceBox != null && FindScopeView(sourceBox, saved.Id) == null) box = sourceBox;
            }
            else if (!ClashSectionBox.SameRegion(box, BoxOf(previous)))
            {
                // A box edited in its own review view takes precedence over its former source.
                sourceId = null;
            }
            else if (source != null)
            {
                var sourceBox = ReadSourceBox(source, box);
                if (sourceBox != null && FindScopeView(sourceBox, saved.Id) == null) box = sourceBox;
            }

            bool changed = !ClashSectionBox.SameRegion(box, BoxOf(previous));
            if (changed && FindScopeView(box, saved.Id) != null)
                throw new InvalidOperationException("Another 3D review view already uses this section box.");
            bool adjustBox = !ClashSectionBox.SameRegion(box, ClashSectionBox.Active(saved));
            bool linkChanged = box != null && sourceId != (previous == null ? null : previous.SourceId);
            bool updateScope = changed || adjustBox || linkChanged;
            string name = saved.Name;
            if (box == null || hasScopeBox)
                name = ClashReviewGraphics.ReviewName(document, box == null ? null : source.Name, saved.Id);
            bool rename = !string.Equals(name, saved.Name, StringComparison.Ordinal);
            double tolerance = 0;
            if (changed && !window.TryGetTolerance(out tolerance)) return;
            var scan = changed ? ScanScope(box, tolerance) : null;
            if (updateScope || rename)
            {
                var updated = box == null ? null : new ClashReviewScope(box, sourceId);
                using (var group = new TransactionGroup(document, "Update Clash Review Section Box"))
                {
                    if (group.Start() != TransactionStatus.Started)
                        throw new InvalidOperationException("Revit could not start updating the review view.");
                    ClashReviewGraphics.Modify(document, "Update Clash Review View", () =>
                    {
                        if (rename) saved.Name = name;
                        if (updateScope)
                        {
                            ClashReviewGraphics.WriteScope(saved, updated);
                            ClashPairFocus.Forget(saved);
                        }
                    });
                    if (scan != null) RefreshScanColors(saved, scan);
                    if (group.Assimilate() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit did not update the review view.");
                }
            }
            ClashPairFocus.Open(ui, saved);
            SyncTarget(ui.ActiveView);
            if (updateScope) RefreshCreatableScopes();
            window.SelectScopeBox(hasScopeBox ? sourceId : box == null ? ClashReviewWindow.EntireProjectScope : null);
            if (scan != null)
                ShowScan(scan, box);
            else
                window.SetStatus("3D review view opened.", false);
            if (changed || adjustBox) ClashPairFocus.FitActiveView(ui);
        }

        void UpdateActions(bool working)
        {
            bool busy = working || waitingForDefault3D != null || !documentIsActive;
            window.SetState(busy, viewId != ElementId.InvalidElementId, highlighted);
        }

        void RefreshSavedViewMenu(View activeView)
        {
            window.SetSavedViews(savedViews.Select(view => new ClashSavedViewChoice
            {
                Id = view.Id,
                Name = view.Name,
                CanOpen = activeView == null || activeView.Id != view.Id || HasSectionChange(view)
            }));
        }

        bool HasSectionChange(View3D view)
        {
            var saved = ClashReviewGraphics.ReadScope(view);
            var current = ClashSectionBox.Active(view);
            if (!ClashSectionBox.SameRegion(current, BoxOf(saved))) return true;
            if (saved == null || string.IsNullOrEmpty(saved.SourceId)) return false;
            var source = document.GetElement(saved.SourceId);
            var box = ReadSourceBox(source, saved.Box);
            return box != null && !ClashSectionBox.SameRegion(box, saved.Box) && FindScopeView(box, view.Id) == null;
        }

        public string GetName() { return "BIM TD Model Clash"; }

        void OnWindowClosing(object sender, CancelEventArgs args)
        {
            if (closed) return;
            args.Cancel = true;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => Request(Operation.Close)));
        }

        void OnDocumentClosed(object sender, DocumentClosedEventArgs args)
        {
            if (!document.IsValidObject) CloseSession();
        }

        void OnDocumentSaving(object sender, DocumentSavingEventArgs args) { ClearBeforeSave(args.Document); }
        void OnDocumentSavingAs(object sender, DocumentSavingAsEventArgs args) { ClearBeforeSave(args.Document); }
        void OnDocumentSynchronizing(object sender, DocumentSynchronizingWithCentralEventArgs args) { ClearBeforeSave(args.Document); }

        void ClearBeforeSave(Document savingDocument)
        {
            if (closed || !document.Equals(savingDocument)) return;
            try
            {
                if (!ClearPreviewColors()) return;
                highlighted = ClashReviewGraphics.ActivePairs(Target, pairs);
                window.SetStatus("Temporary colors cleared before saving.", false);
                UpdateActions(pending != Operation.None);
            }
            catch (Exception ex)
            {
                window.SetStatus("Model Clash could not clear its temporary graphics before saving. " + ex.Message, true);
            }
        }

        bool ClearPreviewColors()
        {
            bool cleared = false;
            foreach (var id in previewViews)
            {
                var view = document.GetElement(id) as View3D;
                if (ClashReviewGraphics.IsSavedView(view) || !ClashReviewGraphics.HasColors(view)) continue;
                ClashReviewGraphics.Clear(view);
                cleared = true;
            }
            return cleared;
        }

        void CloseSession()
        {
            if (closed) return;
            if (document.IsValidObject) ClearPreviewColors();
            Dispose();
        }

        void Dispose()
        {
            closed = true;
            StopWaitingForDefault3D();
            if (active == this) active = null;
            uiApplication.ViewActivated -= OnViewActivated;
#if REVIT2022
            uiApplication.Idling -= OnSelectionIdle;
#else
            uiApplication.SelectionChanged -= OnRevitSelectionChanged;
#endif
            application.DocumentChanged -= OnDocumentChanged;
            application.DocumentClosed -= OnDocumentClosed;
            application.DocumentSaving -= OnDocumentSaving;
            application.DocumentSavingAs -= OnDocumentSavingAs;
            application.DocumentSynchronizingWithCentral -= OnDocumentSynchronizing;
            externalEvent.Dispose();
            window.Closing -= OnWindowClosing;
            window.Close();
        }

        internal static void Stop()
        {
            var session = active;
            if (session == null) return;
            try { session.CloseSession(); }
            catch (Exception ex)
            {
                try
                {
                    string logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIM TD", "Logs");
                    Directory.CreateDirectory(logs);
                    File.AppendAllText(Path.Combine(logs, "model-clash.log"), DateTime.UtcNow.ToString("o") + Environment.NewLine + ex + Environment.NewLine);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                session.Dispose();
            }
        }
    }
}
