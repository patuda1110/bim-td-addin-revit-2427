using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed class ModifySheetRenameRow : INotifyPropertyChanged
    {
        bool included;
        string ruleName;
        string manualName;
        internal ElementId Id { get; private set; }
        public string Number { get; private set; }
        public string OriginalName { get; private set; }

        internal ModifySheetRenameRow(SheetViewTargetOption sheet, bool selected)
        {
            Id = sheet.Id;
            Number = sheet.Number;
            ruleName = OriginalName = sheet.Name;
            included = selected;
        }

        public bool Included
        {
            get { return included; }
            set
            {
                if (included == value) return;
                included = value;
                Notify("Included");
                Notify("NewName");
            }
        }

        public string NewName
        {
            get { return included ? manualName ?? ruleName : OriginalName; }
            set
            {
                if (NewName == value || !included) return;
                manualName = value == ruleName ? null : value ?? "";
                Notify("NewName");
            }
        }

        internal bool Changed { get { return Included && OriginalName != NewName; } }

        internal void UpdateRule(string find, string replacement, string prefix, string suffix)
        {
            var updated = PatternBulkRename.Preview(OriginalName, find, replacement, prefix, suffix);
            if (ruleName == updated) return;
            ruleName = updated;
            if (included && manualName == null) Notify("NewName");
        }

        internal void UseRule()
        {
            if (manualName == null) return;
            manualName = null;
            Notify("NewName");
        }

        public event PropertyChangedEventHandler PropertyChanged;
        void Notify(string property)
        {
            var changed = PropertyChanged;
            if (changed != null) changed(this, new PropertyChangedEventArgs(property));
        }
    }

    internal static class ModifySheetRename
    {
        internal const string ButtonName = "Modify Sheets";

        internal static bool Run(UIApplication app)
        {
            var ui = app.ActiveUIDocument;
            var doc = ui.Document;
            var selected = new HashSet<ElementId>(ui.Selection.GetElementIds());
            var rows = SheetViewBatchService.SheetOptions(doc)
                .Select(sheet => new ModifySheetRenameRow(sheet, selected.Contains(sheet.Id))).ToArray();
            var window = new ModifySheetRenameWindow(rows);
            new WindowInteropHelper(window).Owner = app.MainWindowHandle;
            if (window.ShowDialog() == true)
            {
                Apply(doc, window.Changes);
                ButtonDialog.Show(ButtonName, "Renamed " + SheetCount(window.Changes.Count) + ".");
            }
            return window.Back;
        }

        internal static string SheetCount(int count)
        {
            return count + (count == 1 ? " sheet" : " sheets");
        }

        internal static string Validate(IEnumerable<ModifySheetRenameRow> rows)
        {
            foreach (var row in rows)
            {
                if (string.IsNullOrWhiteSpace(row.NewName))
                    return "Enter a name for sheet " + row.Number + ".";
                if (row.NewName.Any(char.IsControl) || !NamingUtils.IsValidName(row.NewName))
                    return "Sheet " + row.Number + " contains a character Revit does not allow in a name.";
            }
            return null;
        }

        static void Apply(Document doc, IList<ModifySheetRenameRow> changes)
        {
            if (doc.IsReadOnly || doc.IsModifiable)
                throw new InvalidOperationException("The project is unavailable for editing.");
            using (var transaction = new Transaction(doc, "bimTD - Rename Sheets"))
            {
                if (transaction.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start the sheet rename.");
                var failures = new RenameFailures();
                transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
                    .SetForcedModalHandling(true).SetClearAfterRollback(true).SetFailuresPreprocessor(failures));
                foreach (var row in changes)
                {
                    var sheet = doc.GetElement(row.Id) as ViewSheet;
                    if (sheet == null || sheet.IsPlaceholder || sheet.Name != row.OriginalName || sheet.SheetNumber != row.Number)
                        throw new InvalidOperationException("Sheet " + row.Number + " has changed. Reopen Rename Sheets to refresh the preview.");
                    try
                    {
                        sheet.Name = row.NewName;
                        if (sheet.Name != row.NewName)
                            throw new InvalidOperationException("The stored name differs from the preview.");
                    }
                    catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException("Could not rename sheet " + row.Number + ". " + ex.Message, ex);
                    }
                }
                var status = transaction.Commit();
                if (status != TransactionStatus.Committed)
                    throw new InvalidOperationException(failures.Error ?? "Revit could not confirm the sheet rename.");
            }
        }

        sealed class RenameFailures : IFailuresPreprocessor
        {
            internal string Error;
            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                var errors = accessor.GetFailureMessages().Where(f => f.GetSeverity() > FailureSeverity.Warning)
                    .Select(f => f.GetDescriptionText()).Distinct().ToArray();
                if (errors.Length == 0) return FailureProcessingResult.Continue;
                Error = string.Join(Environment.NewLine, errors);
                return FailureProcessingResult.ProceedWithRollBack;
            }
        }
    }
}
