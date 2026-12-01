using System;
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
                    var choose = ButtonDialog.Create(ButtonName);
                    choose.MainInstruction = "What would you like to do with the project sheets?";
                    choose.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Export sheet list", "Choose sheets, columns and an optional grouping parameter.");
                    choose.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Rename sheets", "Edit or replace sheet names in bulk and review the changes before applying.");
                    choose.CommonButtons = TaskDialogCommonButtons.Cancel;
                    switch (choose.Show())
                    {
                        case TaskDialogResult.CommandLink1: again = ModifySheetExport.Run(app); break;
                        case TaskDialogResult.CommandLink2: again = ModifySheetRename.Run(app); break;
                        default: return Result.Cancelled;
                    }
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
