using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;

namespace BimTd.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class ModifyFamiliesCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var ui = data.Application.ActiveUIDocument;
            if (ui == null || ui.Document.IsFamilyDocument) return Result.Cancelled;
            try
            {
                ModifyFamiliesSession.Open(data.Application, ui.Document);
                return Result.Succeeded;
            }
            catch (Exception error)
            {
                ButtonDialog.Show(ModifyFamiliesWindow.ButtonName, "Modify Families could not open.\n\n" + error.Message);
                return Result.Cancelled;
            }
        }
    }

    internal sealed class ModifyFamiliesSession : IExternalEventHandler
    {
        static ModifyFamiliesSession active;
        readonly UIApplication app;
        readonly Document document;
        ModifyFamiliesService service;
        readonly ModifyFamiliesWindow window;
        readonly ExternalEvent external;
        readonly Dictionary<ElementId, HashSet<ElementId>> placements = new Dictionary<ElementId, HashSet<ElementId>>();
        readonly Dictionary<ElementId, ElementId> familyByPlacement = new Dictionary<ElementId, ElementId>();
        readonly HashSet<ElementId> changedElements = new HashSet<ElementId>();
        Dictionary<ElementId, ElementId> familyByType;
        HashSet<ElementId> familyIds;
        Action<UIDocument> pending;
        ElementId waitingFor3D;
        DateTime viewDeadline;
        bool executing, converting, windowClosed, closed;
        bool documentActive = true;

        internal static void Open(UIApplication app, Document document)
        {
            if (active != null && !active.windowClosed && active.document.Equals(document))
            {
                active.window.RestoreWindow();
                return;
            }
            Stop();
            var scope = new ModifyFamilyScope(FamilyTarget.LoadableType, FamilyScope.Project);
            var session = new ModifyFamiliesSession(app, document, scope);
            active = session;
            try { session.window.Show(); }
            catch { session.CloseInApiContext(); throw; }
        }

        ModifyFamiliesSession(UIApplication app, Document document, ModifyFamilyScope scope)
        {
            this.app = app;
            this.document = document;
            service = new ModifyFamiliesService(document, scope);
            var rows = service.List();
            familyIds = new HashSet<ElementId>(rows.Select(row => row.Id));
            window = new ModifyFamiliesWindow(rows,
                selected => Queue(ui => window.EditCategories(selected, service.Categories(selected))),
                changes => Queue(ui => Apply(changes)),
                row => Queue(ui => GoToView(ui, row)),
                row => Queue(ui => Convert(ui, row)), scope, (target, area) => Queue(ui => ChangeScope(ui, target, area)), Queue);
            new WindowInteropHelper(window).Owner = app.MainWindowHandle;
            familyByType = ReadFamilyTypes();
            RebuildPlacements();
            window.SetPlacements(placements.Keys, !document.IsReadOnly);
            TrackSelection();
            external = ExternalEvent.Create(this);
            window.Closed += OnClosed;
            app.ViewActivated += OnViewActivated;
            app.Idling += OnIdle;
            app.Application.DocumentChanged += OnDocumentChanged;
            app.Application.DocumentClosed += OnDocumentClosed;
#if !REVIT2022
            app.SelectionChanged += OnSelectionChanged;
#endif
        }

        void ChangeScope(UIDocument ui, FamilyTarget target, FamilyScope area)
        {
            var scope = ModifyFamilyScope.Read(ui, target, area);
            var next = new ModifyFamiliesService(document, scope);
            var rows = next.List();
            service = next;
            familyIds = new HashSet<ElementId>(rows.Select(row => row.Id));
            familyByType = ReadFamilyTypes();
            RebuildPlacements();
            window.ChangeScope(scope, rows);
            window.SetPlacements(placements.Keys, !document.IsReadOnly);
            TrackSelection();
        }

        UIDocument CurrentDocument()
        {
            var ui = app.ActiveUIDocument;
            return ui != null && document.IsValidObject && document.Equals(ui.Document) ? ui : null;
        }

        void Queue(Action<UIDocument> request)
        {
            if (closed || windowClosed || pending != null || waitingFor3D != null || executing || converting) return;
            pending = request;
            window.SetBusy(true);
            try
            {
                var raised = external.Raise();
                if (raised == ExternalEventRequest.Accepted || raised == ExternalEventRequest.Pending) return;
                window.ShowNotice("Revit is busy. Try again.", true);
            }
            catch (Exception error) { window.ShowNotice(error.Message, true); }
            pending = null;
            SyncBusy();
        }

        public string GetName() { return ModifyFamiliesWindow.ButtonName; }

        public void Execute(UIApplication application)
        {
            if (closed) return;
            if (windowClosed)
            {
                CloseInApiContext();
                return;
            }
            var request = pending;
            pending = null;
            if (request == null) return;
            executing = true;
            try
            {
                var ui = CurrentDocument();
                if (ui == null) throw new InvalidOperationException("Activate the project shown in Modify Families.");
                request(ui);
            }
            catch (Exception error) { if (!windowClosed && !closed) window.ShowNotice(error.Message, true); }
            finally
            {
                executing = false;
                if (!windowClosed && !closed) SyncBusy();
            }
        }

        void Apply(IList<ModifyFamilyChange> changes)
        {
            service.Validate(changes);
            var confirm = ButtonDialog.Create(ModifyFamiliesWindow.ButtonName);
            string noun = changes.All(c => c.FamilyName != null) ? (changes.Count == 1 ? " type" : " types") :
                changes.Any(c => c.FamilyName != null) ? " families and types" :
                (changes.Count == 1 ? " family" : " families");
            confirm.MainInstruction = "Apply changes to " + changes.Count + noun + "?";
            confirm.MainContent = "The changes also affect the placed instances of these families.";
            confirm.CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No;
            confirm.DefaultButton = TaskDialogResult.No;
            if (confirm.Show() != TaskDialogResult.Yes) return;
            int changed = service.Apply(changes);
            ButtonDialog.Show(ModifyFamiliesWindow.ButtonName, "Changed " + changed + noun + ".");
            RefreshChanges(forceFamilyRefresh: true, keepDraft: false);
            window.ShowNotice(null, false);
        }

        void Convert(UIDocument ui, ModifyFamilyRow row)
        {
            var instance = FindInstance(ui, row.Id) as FamilyInstance;
            if (instance == null || !instance.Symbol.Family.IsInPlace)
                throw new InvalidOperationException("The selected Model In-Place instance could not be found.");
            converting = true;
            try
            {
                FamilyInPlaceCommand.PostForInstance(app, document, instance.Id, ConversionCompleted);
                window.ShowNotice("Opening Convert In-Place...", false);
            }
            catch
            {
                converting = false;
                throw;
            }
        }

        void ConversionCompleted(Result result)
        {
            converting = false;
            if (closed || windowClosed) return;
            try
            {
                if (result == Result.Succeeded && document.IsValidObject) RefreshChanges(forceFamilyRefresh: true);
                window.ShowNotice(null, false);
            }
            catch (Exception error) { window.ShowNotice(error.Message, true); }
            finally { SyncBusy(); }
        }

        void GoToView(UIDocument ui, ModifyFamilyRow row)
        {
            var instance = FindInstance(ui, row.Id);
            if (instance == null) throw new InvalidOperationException("This family has no placed instance to show.");
            var ownView = instance as View;
            if (ownView != null)
            {
                if (ownView.IsTemplate) throw new InvalidOperationException("A view template cannot be opened.");
                if (ui.ActiveView.Id != ownView.Id) ui.ActiveView = ownView;
                return;
            }
            var owner = document.GetElement(instance.OwnerViewId) as View;
            if (owner != null && !owner.IsTemplate)
            {
                if (ui.ActiveView.Id != owner.Id) ui.ActiveView = owner;
                ShowInView(ui, instance);
                return;
            }

            var view = ui.ActiveView as View3D;
            if (!(ClashReviewGraphics.CanReview(view) && ClashReviewGraphics.IsSavedView(view)) && !IsDefault3DView(view))
                using (var views = new FilteredElementCollector(document).OfClass(typeof(View3D)))
                    view = views.Cast<View3D>().FirstOrDefault(IsDefault3DView);
            if (view != null)
            {
                FocusIn3D(ui, view, instance);
                return;
            }

            var command = RevitCommandId.LookupPostableCommandId(PostableCommand.Default3DView);
            if (!app.CanPostCommand(command))
                throw new InvalidOperationException("Revit's Default 3D View is unavailable. Finish the current operation and try again.");
            app.PostCommand(command);
            waitingFor3D = instance.Id;
            viewDeadline = DateTime.UtcNow.AddSeconds(3);
            window.ShowNotice("Opening Revit's default 3D view...", false);
        }

        bool IsDefault3DView(View3D view) { return ClashPairFocus.IsDefault3DView(view, app.Application.Username); }

        void FocusIn3D(UIDocument ui, View3D view, Element instance)
        {
            using (var bounds = instance.get_BoundingBox(null))
            {
                if (!document.IsReadOnly && bounds != null)
                    ClashPairFocus.ShowElement(ui, view, instance);
                else
                {
                    ClashPairFocus.Open(ui, view);
                    ShowInView(ui, instance);
                }
            }
            TrackSelection();
            window.ShowNotice(null, false);
        }

        void ShowInView(UIDocument ui, Element instance)
        {
            ui.ShowElements(instance.Id);
            ui.Selection.SetElementIds(new[] { instance.Id });
            TrackSelection();
            window.ShowNotice(null, false);
        }

        Element FindInstance(UIDocument ui, ElementId familyId)
        {
            var selected = ui.Selection.GetElementIds().Select(document.GetElement)
                .FirstOrDefault(element => FamilyId(element) == familyId);
            if (selected != null) return selected;
            RefreshChanges();
            HashSet<ElementId> ids;
            return placements.TryGetValue(familyId, out ids)
                ? ids.Select(document.GetElement).FirstOrDefault(element => FamilyId(element) == familyId) : null;
        }

        ElementId FamilyId(Element element)
        {
            if (element == null || element is ElementType) return ElementId.InvalidElementId;
            var typeId = element.GetTypeId();
            ElementId familyId;
            if (familyByType.TryGetValue(typeId, out familyId)) return familyId;
            if (service.Scope.Types || typeId == ElementId.InvalidElementId) return ElementId.InvalidElementId;
            var symbol = document.GetElement(typeId) as FamilySymbol;
            var family = symbol == null ? null : symbol.Family;
            return family == null ? ElementId.InvalidElementId : family.Id;
        }

        void RefreshChanges(bool forceFamilyRefresh = false, bool keepDraft = true)
        {
            if (!forceFamilyRefresh && changedElements.Count == 0) return;
            var changes = changedElements.ToDictionary(id => id, document.GetElement);
            changedElements.Clear();

            bool refreshFamilies = forceFamilyRefresh ||
                changes.Any(change => change.Value is Family || change.Value is FamilySymbol ||
                    (service.Scope.Types && change.Value is ElementType) || familyIds.Contains(change.Key) || familyByType.ContainsKey(change.Key));
            if (refreshFamilies)
            {
                var rows = service.List();
                familyIds = new HashSet<ElementId>(rows.Select(row => row.Id));
                window.SetRows(rows, keepDraft);
            }

            bool typesChanged = false;
            if (refreshFamilies)
            {
                var types = ReadFamilyTypes();
                typesChanged = types.Count != familyByType.Count || types.Any(type =>
                {
                    ElementId familyId;
                    return !familyByType.TryGetValue(type.Key, out familyId) || familyId != type.Value;
                });
                familyByType = types;
            }

            bool placementsChanged = typesChanged;
            if (typesChanged) RebuildPlacements();
            else
                foreach (var change in changes)
                    placementsChanged |= UpdatePlacement(change.Key, change.Value);

            if (refreshFamilies || placementsChanged)
            {
                window.SetPlacements(placements.Keys, !document.IsReadOnly);
                TrackSelection();
            }
        }

        Dictionary<ElementId, ElementId> ReadFamilyTypes()
        {
            if (service.Scope.Types) return familyIds.ToDictionary(id => id);
            var types = new Dictionary<ElementId, ElementId>();
            using (var symbols = new FilteredElementCollector(document).OfClass(typeof(FamilySymbol)))
                foreach (FamilySymbol symbol in symbols)
                {
                    var family = symbol.Family;
                    if (family != null && familyIds.Contains(family.Id)) types.Add(symbol.Id, family.Id);
                }
            return types;
        }

        void RebuildPlacements()
        {
            placements.Clear();
            familyByPlacement.Clear();
            if (familyByType.Count == 0) return;
            using (var elements = new FilteredElementCollector(document).WhereElementIsNotElementType())
                foreach (var element in elements)
                    UpdatePlacement(element.Id, element);
        }

        bool UpdatePlacement(ElementId id, Element element)
        {
            ElementId previousFamily, nextFamily = null;
            familyByPlacement.TryGetValue(id, out previousFamily);
            if (element != null && !(element is ElementType))
                familyByType.TryGetValue(element.GetTypeId(), out nextFamily);
            if (previousFamily == nextFamily) return false;

            if (previousFamily != null)
            {
                var instances = placements[previousFamily];
                instances.Remove(id);
                if (instances.Count == 0) placements.Remove(previousFamily);
                familyByPlacement.Remove(id);
            }
            if (nextFamily != null)
            {
                HashSet<ElementId> instances;
                if (!placements.TryGetValue(nextFamily, out instances))
                    placements.Add(nextFamily, instances = new HashSet<ElementId>());
                instances.Add(id);
                familyByPlacement[id] = nextFamily;
            }
            return true;
        }

        void TrackSelection()
        {
            var ui = CurrentDocument();
            TrackSelection(ui == null ? new ElementId[0] : ui.Selection.GetElementIds());
        }

        void TrackSelection(IEnumerable<ElementId> elements)
        {
            var ids = new HashSet<ElementId>(elements.Select(document.GetElement).Select(FamilyId).Where(familyIds.Contains));
            window.TrackSelection(ids);
        }

        void OnIdle(object sender, IdlingEventArgs args)
        {
            if (closed || executing) return;
            if (windowClosed)
            {
                CloseInApiContext();
                return;
            }
            if (converting) return;
            if (window.Running)
            {
                if (pending == null)
                {
                    executing = true;
                    try { window.Advance(CurrentDocument()); }
                    finally { executing = false; SyncBusy(); }
                    if (window.Running) args.SetRaiseWithoutDelay();
                }
                return;
            }
#if !REVIT2022
            if (waitingFor3D == null && changedElements.Count == 0) return;
#endif
            var ui = CurrentDocument();
            if (waitingFor3D != null)
            {
                var view = ui == null ? null : ui.ActiveView as View3D;
                bool ready = IsDefault3DView(view);
                if (!ready && ui != null && DateTime.UtcNow < viewDeadline)
                {
                    args.SetRaiseWithoutDelay();
                    return;
                }
                var instance = document.GetElement(waitingFor3D);
                waitingFor3D = null;
                try
                {
                    if (ready && instance != null) FocusIn3D(ui, view, instance);
                    else window.ShowNotice("Revit did not open the default 3D view for the selected instance.", true);
                }
                catch (Exception error) { window.ShowNotice(error.Message, true); }
                SyncBusy();
            }
            if (ui == null || pending != null) return;
            try
            {
                RefreshChanges();
#if REVIT2022
                TrackSelection();
#endif
            }
            catch (Exception error)
            {
                window.ShowNotice(error.Message, true);
            }
        }

        void OnDocumentChanged(object sender, DocumentChangedEventArgs args)
        {
            if (closed || windowClosed || !document.Equals(args.GetDocument())) return;
            changedElements.UnionWith(args.GetAddedElementIds());
            changedElements.UnionWith(args.GetModifiedElementIds());
            changedElements.UnionWith(args.GetDeletedElementIds());
        }

#if !REVIT2022
        void OnSelectionChanged(object sender, SelectionChangedEventArgs args)
        {
            if (!closed && !windowClosed && document.Equals(args.GetDocument())) TrackSelection(args.GetSelectedElements());
        }
#endif

        void OnViewActivated(object sender, ViewActivatedEventArgs args)
        {
            if (closed || windowClosed) return;
            documentActive = CurrentDocument() != null;
            TrackSelection();
            SyncBusy();
        }

        void SyncBusy()
        {
            window.SetBusy(executing || converting || pending != null || waitingFor3D != null || !documentActive);
        }

        void OnDocumentClosed(object sender, DocumentClosedEventArgs args)
        {
            if (!closed && !document.IsValidObject) CloseInApiContext();
        }

        void OnClosed(object sender, EventArgs args)
        {
            if (closed) return;
            windowClosed = true;
            pending = null;
            waitingFor3D = null;
            // WPF closes outside Revit's API context. Idling also handles cleanup if Raise is unavailable.
            Release(() => external.Raise());
        }

        void CloseInApiContext()
        {
            if (closed) return;
            closed = true;
            pending = null;
            waitingFor3D = null;
            changedElements.Clear();
            // Keep the active view and the section box set by Go to View.
            if (active == this) active = null;
            window.Closed -= OnClosed;
            Release(() => app.ViewActivated -= OnViewActivated);
            Release(() => app.Idling -= OnIdle);
            Release(() => app.Application.DocumentChanged -= OnDocumentChanged);
            Release(() => app.Application.DocumentClosed -= OnDocumentClosed);
#if !REVIT2022
            Release(() => app.SelectionChanged -= OnSelectionChanged);
#endif
            Release(() => external.Dispose());
            if (!windowClosed) Release(() => window.Close());
        }

        static void Release(Action cleanup)
        {
            try { cleanup(); }
            catch (Exception error)
            {
                try
                {
                    string logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BIM TD", "Logs");
                    Directory.CreateDirectory(logs);
                    File.AppendAllText(Path.Combine(logs, "modify-families.log"), DateTime.UtcNow.ToString("o") + " " + error + Environment.NewLine);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal static void Stop()
        {
            if (active != null) active.CloseInApiContext();
        }
    }
}
