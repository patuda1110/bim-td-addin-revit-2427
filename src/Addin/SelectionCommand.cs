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
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var ui = data.Application.ActiveUIDocument;
            if (ui == null) return Result.Cancelled;
            try
            {
                var source = new SelectionSource(ui);
                bool currentView = false;
                var original = ui.Selection.GetElementIds();
                IList<SelectionRule> rules = original.Count == 1
                    ? source.SampleRules(ui.Document.GetElement(original.First())) : new List<SelectionRule>();
                var records = source.Collect(currentView);
                SelectionWindow window;
                bool accepted;
                using (var preview = new SelectionPreviewNavigation(ui, original))
                {
                    window = new SelectionWindow(records, source.GetFields, source.TryParseNumber, source.Collect, rules, currentView, () => source.Warning,
                        new SelectionPresetStore(SelectionPresetStore.DefaultFolder), source.PresetContext, source.FormatSavedNumber, source.CollectCategory);
                    window.FocusElementRequested += id => preview.Show(source.GetElementId(id));
                    new WindowInteropHelper(window).Owner = data.Application.MainWindowHandle;
                    accepted = window.ShowDialog() == true;
                }
                if (!accepted || window.SelectedRecords == null) return Result.Cancelled;
                if (data.Application.ActiveUIDocument == null || !ui.Document.Equals(data.Application.ActiveUIDocument.Document))
                    throw new InvalidOperationException("The active document changed. Open Select Elements again.");
                var requested = window.SelectedRecords.Select(record => source.GetElementId(record.Id)).ToList();
                ui.Selection.SetElementIds(requested);
                var actual = new HashSet<ElementId>(ui.Selection.GetElementIds());
                int kept = requested.Count(id => actual.Contains(id));
                if (kept != requested.Count)
                    ButtonDialog.Show("Elements", "Selected " + kept + " of " + requested.Count + " matching elements. Revit did not retain the remaining elements in the selection.");
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (Exception ex)
            {
                message = ex.Message;
                ButtonDialog.Show("Elements", "Unable to select elements.\n\n" + ex.Message);
                return Result.Failed;
            }
        }
    }
}
