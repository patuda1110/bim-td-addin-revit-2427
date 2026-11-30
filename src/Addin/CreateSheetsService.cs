using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class CreateSheetRow : ISheetViewParameterRow, INotifyPropertyChanged
    {
        private string sheetName;
        private string sheetNumber;
        private int rowNumber;
        private readonly string[] nameAffixes = new string[2];
        private readonly string[] numberAffixes = new string[2];
        private ElementId titleBlockTypeId = ElementId.InvalidElementId;

        public CreateSheetRow()
        {
            Parameters = new SheetViewParameterValues();
        }

        public string SheetName
        {
            get { return sheetName; }
            set { if (SetField(ref sheetName, value)) Notify("FinalSheetName"); }
        }

        public string SheetNumber
        {
            get { return sheetNumber; }
            set { if (SetField(ref sheetNumber, value)) Notify("FinalSheetNumber"); }
        }

        public string FinalSheetName { get { return Compose(sheetName, nameAffixes); } }
        public string FinalSheetNumber { get { return Compose(sheetNumber, numberAffixes); } }

        internal string Affix(bool number, bool prefix)
        {
            return (number ? numberAffixes : nameAffixes)[prefix ? 0 : 1] ?? "";
        }

        internal void SetAffix(bool number, bool prefix, string value)
        {
            var affixes = number ? numberAffixes : nameAffixes;
            SetField(ref affixes[prefix ? 0 : 1], value, number ? "FinalSheetNumber" : "FinalSheetName");
        }

        private static string Compose(string value, string[] affixes)
        {
            return string.IsNullOrWhiteSpace(value) ? "" : (affixes[0] + value.Trim() + affixes[1]).Trim();
        }

        public ElementId TitleBlockTypeId
        {
            get { return titleBlockTypeId; }
            set { SetField(ref titleBlockTypeId, value); }
        }

        public SheetViewParameterValues Parameters { get; private set; }
        public int RowNumber { get { return rowNumber; } set { SetField(ref rowNumber, value); } }
        public event PropertyChangedEventHandler PropertyChanged;

        private bool SetField<T>(ref T field, T value, [CallerMemberName] string property = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            Notify(property);
            return true;
        }

        private void Notify(string property)
        {
            var changed = PropertyChanged;
            if (changed != null) changed(this, new PropertyChangedEventArgs(property));
        }
    }

    internal sealed class CreateSheetTitleBlock
    {
        internal CreateSheetTitleBlock(ElementId id, string name)
        {
            Id = id;
            Name = name;
        }

        public ElementId Id { get; private set; }
        public string Name { get; private set; }
    }

    internal sealed class CreateSheetsResult
    {
        public IList<ElementId> CreatedSheetIds { get; private set; }
        public IList<string> Errors { get; private set; }

        internal CreateSheetsResult()
        {
            CreatedSheetIds = new List<ElementId>();
            Errors = new List<string>();
        }
    }

    internal static class CreateSheetsService
    {
        internal static IList<CreateSheetTitleBlock> CollectTitleBlocks(Document document)
        {
            var options = new List<CreateSheetTitleBlock> {
                new CreateSheetTitleBlock(ElementId.InvalidElementId, "None")
            };
            var types = new FilteredElementCollector(document).OfCategory(BuiltInCategory.OST_TitleBlocks)
                .OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>()
                .Select(type => new CreateSheetTitleBlock(type.Id, type.FamilyName + " : " + type.Name))
                .OrderBy(option => option.Name, StringComparer.CurrentCultureIgnoreCase);
            options.AddRange(types);
            return options;
        }

        internal static IList<SheetViewParameterOption> CollectParameters(Document document)
        {
            // Use an ordinary new sheet to discover the parameters available to the batch.
            // This also covers empty projects and projects containing only placeholders.
            IList<SheetViewParameterOption> options;
            using (var inspection = new Transaction(document, "Inspect sheet parameters"))
            {
                if (inspection.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not inspect the available sheet parameters.");

                try
                {
                    var sheet = ViewSheet.Create(document, ElementId.InvalidElementId);
                    options = SheetViewParameters.Collect(new Element[] { sheet }, BuiltInParameter.SHEET_NAME,
                        BuiltInParameter.SHEET_NUMBER, BuiltInParameter.VIEW_NAME);
                }
                finally
                {
                    if (inspection.RollBack() != TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Revit could not close the sheet parameter inspection.");
                }
            }
            var existingSheets = new FilteredElementCollector(document).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .Where(sheet => !sheet.IsPlaceholder);
            SheetViewParameters.CollectSuggestedValues(existingSheets, options);
            return options;
        }

        internal static HashSet<string> CollectSheetNumbers(Document document)
        {
            var numbers = new FilteredElementCollector(document).OfClass(typeof(ViewSheet))
                .Cast<ViewSheet>().Select(sheet => sheet.SheetNumber);
            return new HashSet<string>(numbers, StringComparer.OrdinalIgnoreCase);
        }

        internal static string ValidateRow(CreateSheetRow row, ISet<string> usedNumbers)
        {
            if (row == null || string.IsNullOrWhiteSpace(row.FinalSheetName))
                return "Enter a sheet name.";
            if (string.IsNullOrWhiteSpace(row.FinalSheetNumber))
                return "Enter a sheet number.";
            var number = row.FinalSheetNumber;
            if (usedNumbers.Contains(number))
                return "Sheet number '" + number + "' is already in use.";
            if (row.TitleBlockTypeId == null)
                return "Choose a title block or select None.";
            return null;
        }

        internal static string RowError(int index, string error)
        {
            return string.Format(CultureInfo.CurrentCulture, "Row {0}: {1}", index + 1, error);
        }

        internal static CreateSheetsResult Create(Document document, IList<CreateSheetRow> rows)
        {
            var result = new CreateSheetsResult();
            if (rows.Count == 0) return result;

            var usedNumbers = CollectSheetNumbers(document);
            using (var batch = new TransactionGroup(document, "BIM TD - " + CreateSheetsCommand.ButtonName))
            {
                if (batch.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start the sheet batch.");

                for (int index = 0; index < rows.Count; index++)
                {
                    var row = rows[index];
                    string error = ValidateRow(row, usedNumbers);
                    if (error != null)
                    {
                        result.Errors.Add(RowError(index, error));
                        continue;
                    }

                    ElementId sheetId = TryCreateSheet(document, row, out error);
                    if (sheetId == null)
                    {
                        result.Errors.Add(RowError(index, error));
                        continue;
                    }

                    result.CreatedSheetIds.Add(sheetId);
                    usedNumbers.Add(row.FinalSheetNumber);
                }

                if (result.CreatedSheetIds.Count == 0)
                {
                    if (batch.RollBack() != TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Revit could not close the sheet batch.");
                }
                else if (batch.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit could not commit the sheet batch.");
            }
            return result;
        }

        private static ElementId TryCreateSheet(Document document, CreateSheetRow row, out string error)
        {
            using (var transaction = new Transaction(document, "Create Sheet"))
            {
                if (transaction.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start the sheet transaction.");

                var failures = new SheetFailures();
                transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions().SetClearAfterRollback(true)
                    .SetForcedModalHandling(true).SetFailuresPreprocessor(failures));

                ElementId id;
                try
                {
                    var sheet = ViewSheet.Create(document, row.TitleBlockTypeId);
                    sheet.Name = row.FinalSheetName;
                    sheet.SheetNumber = row.FinalSheetNumber;
                    SheetViewParameters.Apply(sheet, row.Parameters);
                    id = sheet.Id;
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    if (transaction.GetStatus() != TransactionStatus.Started ||
                        transaction.RollBack() != TransactionStatus.RolledBack)
                        throw;
                    error = exception.Message;
                    return null;
                }

                var status = transaction.Commit();
                if (status == TransactionStatus.Committed)
                {
                    error = null;
                    return id;
                }
                if (status != TransactionStatus.RolledBack)
                    throw new InvalidOperationException("Revit could not confirm the sheet transaction.");
                error = failures.Description ?? "Revit rolled back the sheet.";
                return null;
            }
        }

        private sealed class SheetFailures : IFailuresPreprocessor
        {
            internal string Description;

            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                var errors = accessor.GetFailureMessages().Where(failure => failure.GetSeverity() != FailureSeverity.Warning)
                    .Select(failure => failure.GetDescriptionText()).ToArray();
                if (errors.Length == 0) return FailureProcessingResult.Continue;
                Description = string.Join(Environment.NewLine, errors);
                return FailureProcessingResult.ProceedWithRollBack;
            }
        }
    }
}
