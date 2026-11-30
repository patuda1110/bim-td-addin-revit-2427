using System;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class PatternDefinitionsCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var ui = data.Application.ActiveUIDocument;
            if (ui == null) return Result.Cancelled;
            try
            {
                using (var service = new PatternDefinitionService(ui))
                {
                    var window = new PatternDefinitionsWindow(service.List, service.Rename, service.Delete, !ui.Document.IsReadOnly,
                        service.Undo, () => service.CanUndo, service.ReadMaterialIdentity, service.ApplyMaterialIdentity);
                    new WindowInteropHelper(window).Owner = data.Application.MainWindowHandle;
                    window.ShowDialog();
                }
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                ButtonDialog.Show("Pattern", "Pattern could not complete the operation.\n\n" + ex.Message);
                return Result.Failed;
            }
        }
    }
}
