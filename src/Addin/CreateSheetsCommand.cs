using System;
using System.Globalization;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class CreateSheetsCommand : IExternalCommand
    {
        internal const string ButtonName = "Fast Sheets";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var ui = data.Application;
            var document = ui.ActiveUIDocument == null ? null : ui.ActiveUIDocument.Document;
            if (document == null || document.IsFamilyDocument)
            {
                ButtonDialog.Show(ButtonName, "Open a Revit project to create sheets.");
                return Result.Cancelled;
            }

            try
            {
                var titleBlocks = CreateSheetsService.CollectTitleBlocks(document);
                var defaultTitleBlockTypeId = document.GetDefaultFamilyTypeId(new ElementId(BuiltInCategory.OST_TitleBlocks));
                var parameters = CreateSheetsService.CollectParameters(document);
                var window = new CreateSheetsWindow(titleBlocks, defaultTitleBlockTypeId,
                    parameters, CreateSheetsService.CollectSheetNumbers(document));
                new WindowInteropHelper(window).Owner = ui.MainWindowHandle;
                if (window.ShowDialog() != true) return Result.Cancelled;

                var result = CreateSheetsService.Create(document, window.Requests);
                var dialog = ButtonDialog.Create(ButtonName);
                int created = result.CreatedSheetIds.Count;
                dialog.MainInstruction = created == 1 ? "Created 1 sheet." :
                    string.Format(CultureInfo.CurrentCulture, "Created {0} sheets.", created);
                if (result.Errors.Count > 0)
                    dialog.MainContent = string.Join(Environment.NewLine, result.Errors);
                dialog.CommonButtons = TaskDialogCommonButtons.Close;
                dialog.Show();
                return created > 0 ? Result.Succeeded : Result.Cancelled;
            }
            catch (Exception exception)
            {
                ButtonDialog.Show(ButtonName, exception.Message);
                return Result.Cancelled;
            }
        }
    }
}
