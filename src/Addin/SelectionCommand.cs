using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    public sealed class SelectionCommandAvailability : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication applicationData, CategorySet selectedCategories)
        { return Engine.Current != null && applicationData != null && applicationData.ActiveUIDocument != null; }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class SelectElementsCommand : IExternalCommand
    {
        static Session current;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var ui = data.Application.ActiveUIDocument;
            if (ui == null) return Result.Cancelled;
            try
            {
                if (current != null && current.Document.Equals(ui.Document))
                {
                    current.Window.RestoreWindow();
                    return Result.Succeeded;
                }
                Stop();
                current = new Session(ui);
                current.Window.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                Stop();
                ButtonDialog.Show("Elements", "Unable to open Elements.\n\n" + ex.Message);
                return Result.Cancelled;
            }
        }

        internal static void Stop()
        {
            if (current != null) current.Window.Close();
        }

        internal static void CloseDocument(Document document)
        {
            if (current != null && current.Document.Equals(document)) Stop();
        }

        internal static void DocumentChanged(Document document)
        {
            if (current != null && !current.Executing && current.Document.Equals(document)) current.Dirty = true;
        }

        internal static void OnIdle(UIApplication application)
        {
            if (current != null && application != null) current.Run(application);
        }

        sealed class Session
        {
            internal readonly Document Document;
            internal readonly SelectionWindow Window;
            readonly SelectionSource source;
            readonly SelectionPreviewNavigation preview;
            string focusId;
            ElementId inspectedId;
            ElementId lastModelSelection;
            DateTime nextSelectionCheck;

            void Inspect(ElementId id, bool force = false)
            {
                if (!force && Equals(id, inspectedId)) return;
                var element = id == null ? null : Document.GetElement(id);
                Window.ShowProperties(element == null ? null : element.Name, element == null ? null : source.Inspect(element));
                inspectedId = id;
            }
            readonly UIDocument ui;
            readonly Queue<Action> pending = new Queue<Action>();
            internal bool Executing, Dirty;

            internal Session(UIDocument ui)
            {
                this.ui = ui;
                Document = ui.Document;
                source = new SelectionSource(ui);
                var original = ui.Selection.GetElementIds();
                IList<SelectionRule> rules = original.Count == 1
                    ? source.SampleRules(Document.GetElement(original.First())) : new List<SelectionRule>();
                preview = new SelectionPreviewNavigation(ui);
                Window = new SelectionWindow(source.Collect(false), source.GetFields, source.TryParseNumber, source.Collect, rules, false,
                    () => source.Warning, new SelectionPresetStore(SelectionPresetStore.DefaultFolder), source.PresetContext,
                    source.FormatSavedNumber, source.CollectCategory);
                Window.InRevit = action => {
                    if (Executing) action();
                    else if (current == this) pending.Enqueue(action);
                };
                Window.SelectedCategory = () => {
                    var selected = ui.Selection.GetElementIds();
                    return selected.Count == 1 ? source.SampleRules(Document.GetElement(selected.First())).FirstOrDefault() : null;
                };
                Window.FocusElementRequested += id => {
                    Inspect(source.GetElementId(id));
                    focusId = id;
                };
                Window.ApplyRequested += Select;
                Window.Closed += (s, e) => { pending.Clear(); if (current == this) current = null; };
                new WindowInteropHelper(Window).Owner = ui.Application.MainWindowHandle;
            }

            internal void Run(UIApplication app)
            {
                if (Executing || (!Dirty && pending.Count == 0 && focusId == null && DateTime.UtcNow < nextSelectionCheck)) return;
                nextSelectionCheck = DateTime.UtcNow.AddMilliseconds(300);
                if (!Document.IsValidObject) { Window.Close(); return; }
                if (app.ActiveUIDocument == null || !Document.Equals(app.ActiveUIDocument.Document))
                {
                    focusId = null;
                    preview.CancelPending();
                    if (pending.Count != 0)
                    {
                        pending.Clear();
                        Window.Fail("Activate the project where Elements was opened.");
                        Dirty = true;
                    }
                    return;
                }
                Executing = true;
                try
                {
                    var selected = app.ActiveUIDocument.Selection.GetElementIds();
                    var single = selected.Count == 1 ? selected.First() : null;
                    if (!Equals(single, lastModelSelection) || Dirty)
                    {
                        Inspect(single, Dirty);
                        lastModelSelection = single;
                    }
                    while (current == this && pending.Count != 0) pending.Dequeue()();
                    if (current != this) return;
                    if (focusId != null && focusId == Window.SelectedPreviewId)
                    {
                        try { if (!preview.TryShow(app.ActiveUIDocument, source.GetElementId(focusId))) return; }
                        catch (Exception ex) { Window.PreviewFailed(ex); }
                    }
                    focusId = null;
                    preview.CancelPending();
                    if (Dirty) { Dirty = false; source.Invalidate(); Window.RefreshModel(); }
                }
                catch (Exception ex) { pending.Clear(); Window.Fail(ex.Message); }
                finally { Executing = false; }
            }

            void Select(IList<SelectionRecord> records)
            {
                var requested = records.Select(record => source.GetElementId(record.Id)).ToList();
                ui.Selection.SetElementIds(requested.Where(id => Document.GetElement(id) != null).ToList());
                var actual = new HashSet<ElementId>(ui.Selection.GetElementIds());
                int kept = requested.Count(actual.Contains);
                if (kept != requested.Count)
                    ButtonDialog.Show("Elements", "Selected " + kept + " of " + requested.Count + " matching elements.");
            }
        }
    }
}
