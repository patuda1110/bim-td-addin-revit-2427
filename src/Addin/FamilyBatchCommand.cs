using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class FamilyBatchCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var ui = data.Application;
            if (ui.ActiveUIDocument == null) return Result.Cancelled;

            try
            {
                var categories = FamilyBatchService.Categories(ui.ActiveUIDocument.Document);
                var hosts = FamilyBatchService.HostingOptions(ui.Application);
                if (categories.Count == 0)
                {
                    ButtonDialog.Show("Create Families", "There are no supported family categories in this document.");
                    return Result.Cancelled;
                }
                var editor = new FamilyBatchWindow(categories, hosts);
                new WindowInteropHelper(editor).Owner = ui.MainWindowHandle;
                if (editor.ShowDialog() != true) return Result.Cancelled;

                var successes = new List<string>();
                var failures = new List<string>();
                foreach (var spec in editor.Requests)
                {
                    var output = Path.Combine(editor.OutputFolder, spec.Name + ".rfa");
                    try
                    {
                        FamilyBatchService.Create(ui.Application, spec, output);
                        successes.Add(Path.GetFileName(output));
                    }
                    catch (Exception ex)
                    {
                        failures.Add(spec.Name + " — " + ex.Message);
                    }
                }

                var report = ButtonDialog.Create("Create Families");
                report.MainInstruction = "Created " + successes.Count + (successes.Count == 1 ? " family." : " families.");
                report.MainContent = failures.Count > 0 ? failures.Count + " could not be created. Expand details for the affected rows."
                    : editor.OutputFolder;
                var summary = new List<string>();
                if (failures.Count > 0) summary.Add("Could not create\n" + string.Join("\n", failures));
                if (successes.Count > 0) summary.Add("Saved to " + editor.OutputFolder + "\n" + string.Join("\n", successes));
                report.ExpandedContent = string.Join("\n\n", summary);
                report.CommonButtons = TaskDialogCommonButtons.Close;
                report.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                ButtonDialog.Show("Create Families", "Create Families could not start.\n\n" + ex.Message);
                return Result.Cancelled;
            }
        }
    }
}
