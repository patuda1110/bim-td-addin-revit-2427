using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed class ModifySheetRule
    {
        readonly string find, replacement, prefix, suffix;
        internal ModifySheetRule(string find = "", string replacement = "", string prefix = "", string suffix = "")
        {
            this.find = find; this.replacement = replacement; this.prefix = prefix; this.suffix = suffix;
        }
        internal string Apply(string value) { return PatternBulkRename.Preview(value, find, replacement, prefix, suffix); }
        internal bool HasInput { get { return find.Length + replacement.Length + prefix.Length + suffix.Length > 0; } }
        internal bool Matches(string value)
        {
            return prefix.Length > 0 || suffix.Length > 0 ||
                (find.Length > 0 && System.Text.RegularExpressions.Regex.IsMatch(value,
                    System.Text.RegularExpressions.Regex.Escape(find), System.Text.RegularExpressions.RegexOptions.IgnoreCase |
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant));
        }
        internal string WithAffixes(string value) { return prefix + value + suffix; }
    }

    internal sealed class SheetViewportEntry
    {
        public int Position { get; internal set; }
        public string DetailNumber { get; private set; }
        public string ViewName { get; private set; }

        internal SheetViewportEntry(string number, string name)
        {
            DetailNumber = string.IsNullOrWhiteSpace(number) ? null : number;
            ViewName = name;
        }
    }

    internal sealed class SheetParameterDraft : INotifyPropertyChanged
    {
        readonly ModifySheetRenameRow row;
        readonly SheetViewParameterOption option;
        readonly string original;
        string current, manual;
        ModifySheetRule rule = new ModifySheetRule();
        internal SheetParameterDraft(ModifySheetRenameRow row, SheetViewParameterOption option, string value)
        {
            this.row = row;
            this.option = option;
            Editable = value != null;
            original = current = value ?? "";
        }

        public bool Editable { get; private set; }
        public bool ResultEditable { get { return Editable && row.Included; } }
        internal bool Changed { get { return ResultEditable && Result != original; } }
        public string Current
        {
            get { return current; }
            set
            {
                if (!Editable || value == current) return;
                current = value ?? "";
                manual = null;
                row.Included = true;
                Notify("Current");
                Refresh();
            }
        }
        public string Result
        {
            get { return ResultEditable ? manual ?? rule.Apply(current) : original; }
            set
            {
                if (!ResultEditable || value == Result) return;
                manual = value ?? "";
                Refresh();
            }
        }
        internal void KeepOriginal() { Result = original; }
        internal void SetRule(ModifySheetRule value) { rule = value; Refresh(); }
        internal void Refresh()
        {
            Notify("ResultEditable");
            Notify("Result");
            row.ParameterChanged();
        }
        internal void Apply(ViewSheet sheet)
        {
            if (!Changed) return;
            var parameter = sheet.Parameters.Cast<Parameter>().FirstOrDefault(p => SheetViewParameters.Key(p) == option.Key);
            if (parameter == null || parameter.IsReadOnly)
                throw new InvalidOperationException(option.Name + " is unavailable or read-only.");
            var stored = parameter.HasValue ? ModifySheetExport.DisplayValue(sheet.Document, parameter) : "";
            if (stored != original)
                throw new InvalidOperationException(option.Name + " changed since opening Modify Sheet.");
            if (!SheetViewParameters.SetValue(sheet.Document, parameter, Result, option))
                throw new ArgumentException("Enter a valid value for " + option.Name + ". " + option.Hint + ".");
        }

        public event PropertyChangedEventHandler PropertyChanged;
        void Notify(string property)
        {
            var changed = PropertyChanged;
            if (changed != null) changed(this, new PropertyChangedEventArgs(property));
        }
    }

    internal sealed class ModifySheetRenameRow : INotifyPropertyChanged
    {
        public Dictionary<string, SheetParameterDraft> Fields { get; private set; }
        internal void ParameterChanged() { Notify("Changed"); }
        bool included, showViewports;
        string currentNumber, currentName, ruleName, ruleNumber, manualName, manualNumber, sequenceDigits;
        ModifySheetRule nameRule = new ModifySheetRule();
        ModifySheetRule numberRule = new ModifySheetRule();
        internal ElementId Id { get; private set; }
        public int RowNumber { get; internal set; }
        public string Number { get; private set; }
        public string OriginalName { get; private set; }
        public IList<SheetViewportEntry> Viewports { get; private set; }
        internal ElementId BlockId { get; private set; }
        internal CreateSheetTitleBlock OriginalBlock { get; private set; }
        public string SheetLabel { get { return Number + "  ·  " + OriginalName; } }
        public string TitleBlock { get; private set; }
        public string BlockHint { get; private set; }
        public bool CanReplaceBlock { get { return OriginalBlock != null && BlockHint == null; } }
        public bool BlockEditable { get { return Included && CanReplaceBlock; } }
        CreateSheetTitleBlock proposedBlock;
        public CreateSheetTitleBlock NewBlock
        {
            get { return BlockEditable ? proposedBlock ?? OriginalBlock : OriginalBlock; }
            set
            {
                if (!CanReplaceBlock || value == null || value == NewBlock) return;
                proposedBlock = value;
                Included = true;
                Notify("NewBlock");
                Notify("BlockChanged");
            }
        }
        public bool BlockChanged { get { return BlockEditable && NewBlock.Id != OriginalBlock.Id; } }

        internal void SetBlock(ElementId id, CreateSheetTitleBlock block, string label, string hint)
        {
            BlockId = id;
            OriginalBlock = block;
            TitleBlock = label;
            BlockHint = hint;
        }

        internal void DiscardBlock()
        {
            proposedBlock = null;
            Notify("NewBlock");
            Notify("BlockChanged");
        }

        public bool HasViewports { get { return Viewports.Count > 0; } }

        internal ModifySheetRenameRow(SheetViewTargetOption sheet, bool selected, IEnumerable<SheetViewportEntry> viewports)
        {
            Fields = new Dictionary<string, SheetParameterDraft>();
            Id = sheet.Id;
            ruleNumber = currentNumber = Number = sheet.Number;
            ruleName = currentName = OriginalName = sheet.Name;
            included = selected;
            Viewports = viewports.OrderBy(v => v.DetailNumber == null)
                .ThenBy(v => v.DetailNumber, ModifySheetExportWorkbook.Natural)
                .ThenBy(v => v.ViewName, ModifySheetExportWorkbook.Natural).ToArray();
            for (int i = 0; i < Viewports.Count; i++) Viewports[i].Position = i + 1;
        }

        public bool ShowViewports
        {
            get { return showViewports; }
            set
            {
                if (showViewports == value || !HasViewports) return;
                showViewports = value;
                Notify("ShowViewports");
            }
        }

        public bool Included
        {
            get { return included; }
            set
            {
                if (included == value) return;
                included = value;
                foreach (var draft in Fields.Values) draft.Refresh();
                Notify("Included");
                Notify("BlockEditable");
                Notify("NewBlock");
                Notify("BlockChanged");
                Notify("NewName");
                Notify("NewNumber");
            }
        }

        public string CurrentNumber
        {
            get { return currentNumber; }
            set
            {
                if (value == currentNumber) return;
                currentNumber = value ?? "";
                manualNumber = sequenceDigits = null;
                ruleNumber = numberRule.Apply(currentNumber);
                Included = true;
                Notify("CurrentNumber");
                Notify("NewNumber");
            }
        }

        public string CurrentName
        {
            get { return currentName; }
            set
            {
                if (value == currentName) return;
                currentName = value ?? "";
                ruleName = nameRule.Apply(currentName);
                manualName = null;
                Included = true;
                Notify("CurrentName");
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

        public string NewNumber
        {
            get { return included ? manualNumber ?? ruleNumber : Number; }
            set
            {
                if (NewNumber == value || !included) return;
                manualNumber = value == ruleNumber ? null : value ?? "";
                Notify("NewNumber");
            }
        }

        internal bool NumberChanged { get { return Included && Number != NewNumber; } }
        internal bool NameChanged { get { return Included && OriginalName != NewName; } }
        internal bool Changed { get { return BlockChanged || NameChanged || NumberChanged || Fields.Values.Any(draft => draft.Changed); } }

        internal void UpdateRules(ModifySheetRule names, ModifySheetRule numbers)
        {
            nameRule = names;
            numberRule = numbers;
            var name = names.Apply(currentName);
            if (ruleName != name) { ruleName = name; if (included && manualName == null) Notify("NewName"); }
            RefreshNumber();
        }

        internal void DiscardName()
        {
            nameRule = new ModifySheetRule();
            currentName = ruleName = OriginalName;
            manualName = null;
            Notify("CurrentName");
            Notify("NewName");
        }

        internal void DiscardNumber()
        {
            numberRule = new ModifySheetRule();
            currentNumber = ruleNumber = Number;
            manualNumber = sequenceDigits = null;
            Notify("CurrentNumber");
            Notify("NewNumber");
        }

        internal void SetSequence(string digits)
        {
            sequenceDigits = digits;
            RefreshNumber();
        }

        void RefreshNumber()
        {
            string value = sequenceDigits == null ? numberRule.Apply(currentNumber) : numberRule.WithAffixes(sequenceDigits);
            if (ruleNumber == value) return;
            ruleNumber = value;
            if (included && manualNumber == null) Notify("NewNumber");
        }

        internal bool HasManualName { get { return manualName != null; } }
        internal bool HasManualNumber { get { return manualNumber != null; } }
        internal bool HasSequence { get { return sequenceDigits != null; } }

        internal void RestoreName()
        {
            if (manualName != null) { manualName = null; Notify("NewName"); }
        }

        internal void RestoreNumber(bool clearSequence = false)
        {
            if (clearSequence) SetSequence(null);
            if (manualNumber != null) { manualNumber = null; Notify("NewNumber"); }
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
            var rows = SheetViewBatchService.SheetOptions(doc).Select(sheet =>
                new ModifySheetRenameRow(sheet, selected.Contains(sheet.Id), ReadViewports(doc, (ViewSheet)doc.GetElement(sheet.Id)))).ToArray();
            var blocks = CreateSheetsService.CollectTitleBlocks(doc).Where(b => b.Id != ElementId.InvalidElementId).ToArray();
            ReadBlocks(doc, rows, blocks);
            var sheets = rows.ToDictionary(row => row, row => (ViewSheet)doc.GetElement(row.Id));
            var options = new Lazy<IList<SheetViewParameterOption>>(() => SheetViewParameters.Collect(sheets.Values,
                BuiltInParameter.SHEET_NAME, BuiltInParameter.SHEET_NUMBER, BuiltInParameter.VIEW_NAME));
            var window = new ModifySheetRenameWindow(rows, ExistingNumbers(doc), () => options.Value, (row, option) =>
            {
                var parameter = sheets[row].Parameters.Cast<Parameter>().FirstOrDefault(p => SheetViewParameters.Key(p) == option.Key);
                if (parameter == null || parameter.IsReadOnly) return null;
                return parameter.HasValue ? ModifySheetExport.DisplayValue(doc, parameter) : "";
            }, blocks);
            new WindowInteropHelper(window).Owner = app.MainWindowHandle;
            if (window.ShowDialog() == true)
            {
                Apply(doc, window.Changes);
                ButtonDialog.Show(ButtonName, "Updated " + SheetCount(window.Changes.Count) + ".");
            }
            return window.Back;
        }

        static void ReadBlocks(Document doc, IEnumerable<ModifySheetRenameRow> rows, IList<CreateSheetTitleBlock> blocks)
        {
            var byType = blocks.ToDictionary(b => b.Id);
            using (var collector = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks)
                .OfClass(typeof(FamilyInstance)).WhereElementIsNotElementType())
            {
                var bySheet = collector.Cast<FamilyInstance>().ToLookup(b => b.OwnerViewId);
                foreach (var row in rows)
                {
                    var placed = bySheet[row.Id].ToArray();
                    if (placed.Length != 1)
                    {
                        var labels = placed.Select(b => b.Symbol.FamilyName + " : " + b.Name);
                        row.SetBlock(null, null, placed.Length == 0 ? "None" : string.Join("  |  ", labels),
                            placed.Length == 0 ? "This sheet has no title block." : "Multiple title blocks. Edit this sheet individually in Revit.");
                        continue;
                    }
                    var instance = placed[0];
                    CreateSheetTitleBlock original;
                    byType.TryGetValue(instance.GetTypeId(), out original);
                    string hint = original == null ? "Title block type is unavailable." : instance.Pinned ? "Unpin this title block in Revit first." :
                        instance.GroupId != ElementId.InvalidElementId ? "This title block belongs to a group." : null;
                    row.SetBlock(instance.Id, original, original == null ? instance.Name : original.Name, hint);
                }
            }
        }

        static void ReplaceBlock(Document doc, ModifySheetRenameRow row)
        {
            if (!row.BlockChanged) return;
            var block = doc.GetElement(row.BlockId) as FamilyInstance;
            var target = doc.GetElement(row.NewBlock.Id) as FamilySymbol;
            if (block == null || block.OwnerViewId != row.Id || block.Pinned || block.GroupId != ElementId.InvalidElementId ||
                block.GetTypeId() != row.OriginalBlock.Id || target == null || target.Category == null ||
                target.Category.Id != block.Category.Id || !block.IsValidType(target.Id))
                throw new InvalidOperationException("The title block has changed or the requested type is incompatible.");
            if (!target.IsActive) target.Activate();
            block.Symbol = target;
            if (block.GetTypeId() != target.Id || block.OwnerViewId != row.Id)
                throw new InvalidOperationException("Revit did not apply the requested title block.");
        }

        static IList<SheetViewportEntry> ReadViewports(Document doc, ViewSheet sheet)
        {
            var entries = new List<SheetViewportEntry>();
            foreach (var id in sheet.GetAllViewports())
            {
                var viewport = doc.GetElement(id) as Viewport;
                if (viewport == null) continue;
                var view = doc.GetElement(viewport.ViewId) as View;
                if (view == null) continue;
                var detail = viewport.get_Parameter(BuiltInParameter.VIEWPORT_DETAIL_NUMBER);
                var number = detail == null ? null : detail.AsString();
                entries.Add(new SheetViewportEntry(number, view.Name));
            }
            return entries;
        }

        static IList<string> ExistingNumbers(Document doc)
        {
            using (var sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)))
                return sheets.Cast<ViewSheet>().Select(sheet => sheet.SheetNumber).ToArray();
        }

        internal static string SheetCount(int count) { return count + (count == 1 ? " sheet" : " sheets"); }

        internal static bool ValidFirstNumber(string first)
        {
            return !string.IsNullOrWhiteSpace(first) && !first.Any(char.IsControl) && NamingUtils.IsValidName(first);
        }

        internal static string NextNumber(string value)
        {
            // Increment the last run of digits, preserving padding and surrounding text.
            int end = value.Length - 1;
            while (end >= 0 && (value[end] < '0' || value[end] > '9')) end--;
            bool numeric = end >= 0;
            if (!numeric)
            {
                end = value.TrimEnd().Length - 1;
                if (end < 0 || !(value[end] >= 'A' && value[end] <= 'Z' || value[end] >= 'a' && value[end] <= 'z'))
                    return value.Insert(end + 1, "1");
            }
            char low = numeric ? '0' : char.IsUpper(value[end]) ? 'A' : 'a';
            char high = numeric ? '9' : low == 'A' ? 'Z' : 'z';
            char[] next = value.ToCharArray();
            int i = end;
            while (i >= 0 && next[i] == high) next[i--] = low;
            if (i >= 0 && next[i] >= low && next[i] < high)
            {
                next[i]++;
                return new string(next);
            }
            return new string(next).Insert(i + 1, numeric ? "1" : low.ToString());
        }

        internal static bool SetSequence(IEnumerable<ModifySheetRenameRow> rows, string first, bool allSheets = false)
        {
            if (!ValidFirstNumber(first)) return false;
            string next = first;
            foreach (var row in rows.Where(item => allSheets || item.Included))
            {
                if (allSheets)
                {
                    if (!row.Included)
                    {
                        row.Included = true;
                        row.NewName = row.OriginalName;
                    }
                    row.RestoreNumber();
                }
                row.SetSequence(next);
                next = NextNumber(next);
            }
            return true;
        }

        internal static string Validate(IList<ModifySheetRenameRow> changes, IEnumerable<string> existingNumbers)
        {
            var used = existingNumbers.GroupBy(number => number, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
            foreach (var row in changes.Where(r => r.NumberChanged))
            {
                int count;
                if (used.TryGetValue(row.Number, out count)) used[row.Number] = count - 1;
            }
            foreach (var row in changes)
            {
                if (row.NameChanged)
                {
                    if (string.IsNullOrWhiteSpace(row.NewName)) return "Enter a name for sheet " + row.Number + ".";
                    if (row.NewName.Any(char.IsControl) || !NamingUtils.IsValidName(row.NewName))
                        return "Sheet " + row.Number + " contains a character Revit does not allow in a name.";
                }
                if (!row.NumberChanged) continue;
                if (string.IsNullOrWhiteSpace(row.NewNumber)) return "Enter a number for sheet " + row.Number + ".";
                if (row.NewNumber.Any(char.IsControl) || !NamingUtils.IsValidName(row.NewNumber))
                    return "Sheet " + row.Number + " contains a character Revit does not allow in a number.";
                int count;
                if (used.TryGetValue(row.NewNumber, out count) && count > 0)
                    return "Sheet number '" + row.NewNumber + "' is already in use.";
                used[row.NewNumber] = 1;
            }
            return null;
        }

        internal static IEnumerable<KeyValuePair<ModifySheetRenameRow, string>> NumberAssignments(
            IList<ModifySheetRenameRow> changes, IEnumerable<string> existingNumbers)
        {
            var renumbered = changes.Where(row => row.NumberChanged).ToArray();
            var used = new HashSet<string>(existingNumbers.Concat(renumbered.Select(row => row.NewNumber)), StringComparer.OrdinalIgnoreCase);
            int next = 1;
            foreach (var row in renumbered)
            {
                string temporary;
                do { temporary = "BIMTD-TEMP-" + next++; } while (!used.Add(temporary));
                yield return new KeyValuePair<ModifySheetRenameRow, string>(row, temporary);
            }
            foreach (var row in renumbered)
                yield return new KeyValuePair<ModifySheetRenameRow, string>(row, row.NewNumber);
        }

        static void Apply(Document doc, IList<ModifySheetRenameRow> changes)
        {
            if (doc.IsReadOnly || doc.IsModifiable) throw new InvalidOperationException("The project is unavailable for editing.");
            var existing = ExistingNumbers(doc);
            var error = Validate(changes, existing);
            if (error != null) throw new InvalidOperationException(error);
            var sheets = new Dictionary<ModifySheetRenameRow, ViewSheet>();
            foreach (var row in changes)
            {
                var sheet = doc.GetElement(row.Id) as ViewSheet;
                if (sheet == null || sheet.IsPlaceholder || sheet.Name != row.OriginalName || sheet.SheetNumber != row.Number)
                    throw new InvalidOperationException("Sheet " + row.Number + " has changed. Reopen Modify Sheet to refresh the preview.");
                sheets.Add(row, sheet);
            }
            using (var transaction = new Transaction(doc, "bimTD - Modify Sheet"))
            {
                if (transaction.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start the sheet update.");
                var failures = new RenameFailures();
                transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
                    .SetForcedModalHandling(true).SetClearAfterRollback(true).SetFailuresPreprocessor(failures));
                ModifySheetRenameRow active = null;
                try
                {
                    foreach (var operation in NumberAssignments(changes, existing))
                    {
                        active = operation.Key;
                        sheets[active].SheetNumber = operation.Value;
                    }
                    foreach (var row in changes)
                    {
                        active = row;
                        var sheet = sheets[row];
                        ReplaceBlock(doc, row);
                        foreach (var draft in row.Fields.Values) draft.Apply(sheet);
                        if (row.NameChanged) sheet.Name = row.NewName;
                        if (sheet.Name != row.NewName || sheet.SheetNumber != row.NewNumber)
                            throw new InvalidOperationException("The stored value differs from the preview.");
                    }
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException) { throw; }
                catch (Exception ex)
                {
                    if (transaction.RollBack() != TransactionStatus.RolledBack) throw;
                    throw new InvalidOperationException("Could not update sheet " + active.Number + ". " + ex.Message, ex);
                }
                if (transaction.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException(failures.Error ?? "Revit could not confirm the sheet update.");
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
