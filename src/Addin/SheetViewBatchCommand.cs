using System;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class SheetViewBatchCommand : IExternalCommand
    {
        internal const string ButtonName = "Fast Views";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var ui = data.Application.ActiveUIDocument;
            if (ui == null || ui.Document.IsFamilyDocument || ui.Document.IsReadOnly)
            {
                ButtonDialog.Show(ButtonName, "Open a writable Revit project to create views.");
                return Result.Cancelled;
            }

            try
            {
                var document = ui.Document;
                var templates = SheetViewBatchService.ViewOptions(document);
                if (templates.Count == 0)
                {
                    ButtonDialog.Show(ButtonName, "This project has no views that can be duplicated.");
                    return Result.Cancelled;
                }
                var parameters = SheetViewParameters.Collect(templates.Select(item => document.GetElement(item.Id)),
                    BuiltInParameter.VIEW_NAME);
                var window = new SheetViewBatchWindow(templates, SheetViewBatchService.SheetOptions(document),
                    sources => parameters.Where(option => sources.Any(option.AppliesTo)).ToList());
                new WindowInteropHelper(window).Owner = data.Application.MainWindowHandle;
                if (window.ShowDialog() != true) return Result.Cancelled;

                var result = SheetViewBatchService.Apply(document, window.RequestedViews);
                var report = ButtonDialog.Create(ButtonName);
                report.MainInstruction = "Created " + result.Created.Count + (result.Created.Count == 1 ? " view." : " views.");
                if (result.Errors.Count != 0)
                    report.MainContent = result.Errors.Count + " row(s) could not be completed.";
                report.ExpandedContent = string.Join("\n", result.Created.Concat(result.Errors).Take(35));
                report.CommonButtons = TaskDialogCommonButtons.Close;
                report.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                ButtonDialog.Show(ButtonName, "The views could not be created.\n\n" + ex.Message);
                return Result.Cancelled;
            }
        }
    }
}
