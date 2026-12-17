using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal static class ModifySheetExport
    {
        internal static bool Run(UIApplication app)
        {
            var document = app.ActiveUIDocument.Document;
            var rows = new List<ModifySheetExportRow>();
            var fields = new Dictionary<long, ModifySheetExportField>();
            using (var collector = new FilteredElementCollector(document).OfClass(typeof(ViewSheet)))
            {
                foreach (var sheet in collector.Cast<ViewSheet>().Where(sheet => !sheet.IsTemplate))
                {
                    var row = new ModifySheetExportRow { Number = sheet.SheetNumber, Name = sheet.Name };
                    foreach (var parameter in sheet.GetOrderedParameters())
                    {
                        var id = RevitDispatcher.Id(parameter.Id);
                        if (id == (long)BuiltInParameter.SHEET_NAME || id == (long)BuiltInParameter.SHEET_NUMBER ||
                            id == (long)BuiltInParameter.VIEW_NAME || parameter.StorageType == StorageType.None) continue;
                        var definition = parameter.Definition;
                        if (definition == null || string.IsNullOrWhiteSpace(definition.Name)) continue;
                        if (!fields.ContainsKey(id)) fields.Add(id, new ModifySheetExportField { Id = id, Name = definition.Name });
                        if (parameter.HasValue) row.Values[id] = DisplayValue(document, parameter);
                    }
                    rows.Add(row);
                }
            }

            foreach (var group in fields.Values.GroupBy(field => field.Name, StringComparer.CurrentCultureIgnoreCase).ToList())
            {
                if (group.Count() == 1 && !string.Equals(group.Key, "Sheet Number", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(group.Key, "Sheet Name", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(group.Key, "No.", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var field in group) field.Name += " (" + field.Id.ToString(CultureInfo.InvariantCulture) + ")";
            }
            var window = new ModifySheetExportWindow(rows.OrderBy(row => row.Number, ModifySheetExportWorkbook.Natural).ToList(),
                fields.Values.OrderBy(field => field.Name, ModifySheetExportWorkbook.Natural).ToList());
            new WindowInteropHelper(window).Owner = app.MainWindowHandle;
            window.ShowDialog();
            return window.BackRequested;
        }

        internal static string DisplayValue(Document document, Parameter parameter)
        {
            if (parameter.StorageType == StorageType.String) return parameter.AsString() ?? "";
            var display = parameter.AsValueString();
            if (!string.IsNullOrEmpty(display)) return display;
            switch (parameter.StorageType)
            {
                case StorageType.Integer:
                    if (parameter.Definition.GetDataType().Equals(SpecTypeId.Boolean.YesNo))
                        return parameter.AsInteger() == 0 ? "No" : "Yes";
                    return parameter.AsInteger().ToString(CultureInfo.CurrentCulture);
                case StorageType.Double:
                    return parameter.AsDouble().ToString("G17", CultureInfo.CurrentCulture);
                case StorageType.ElementId:
                    var id = parameter.AsElementId();
                    if (id == null || id == ElementId.InvalidElementId) return "";
                    var element = document.GetElement(id);
                    return element == null ? RevitDispatcher.Id(id).ToString(CultureInfo.InvariantCulture) : element.Name;
                default:
                    return "";
            }
        }
    }
}
