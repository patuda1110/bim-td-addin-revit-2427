using System;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class ModifySheetsCommand : IExternalCommand
    {
        internal const string ButtonName = "Modify Sheets";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var app = data.Application;
            if (app.ActiveUIDocument == null || app.ActiveUIDocument.Document.IsFamilyDocument) return Result.Cancelled;
            try
            {
                var again = true;
                while (again)
                {
                    var choose = new ModifySheetActionWindow();
                    new WindowInteropHelper(choose).Owner = app.MainWindowHandle;
                    if (choose.ShowDialog() != true) return Result.Cancelled;
                    again = choose.ExportSelected ? ModifySheetExport.Run(app) : ModifySheetRename.Run(app);
                }
                return Result.Succeeded;
            }
            catch (Exception error)
            {
                ButtonDialog.Show(ButtonName, error.Message);
                return Result.Cancelled;
            }
        }
    }
}
