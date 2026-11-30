using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal static class SheetViewBatchService
    {
        private const string TransactionName = "BIM TD - " + SheetViewBatchCommand.ButtonName;

        internal static IList<SheetViewTemplateOption> ViewOptions(Document document)
        {
            var options = new List<SheetViewTemplateOption>();
            foreach (var view in new FilteredElementCollector(document).OfClass(typeof(View)).Cast<View>())
            {
                if (!IsSourceView(view)) continue;
                var option = new SheetViewTemplateOption
                {
                    Id = view.Id,
                    Name = view.Name,
                    Kind = ViewKind(view),
                    CanDuplicate = view.CanViewBeDuplicated(ViewDuplicateOption.Duplicate),
                    CanDuplicateWithDetailing = view.CanViewBeDuplicated(ViewDuplicateOption.WithDetailing),
                    CanDuplicateAsDependent = view.CanViewBeDuplicated(ViewDuplicateOption.AsDependent)
                };
                if (option.CanDuplicate || option.CanDuplicateWithDetailing || option.CanDuplicateAsDependent)
                    options.Add(option);
            }
            return options.OrderBy(option => option.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(option => option.Kind, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        internal static IList<SheetViewTargetOption> SheetOptions(Document document)
        {
            return new FilteredElementCollector(document).OfClass(typeof(ViewSheet)).Cast<ViewSheet>()
                .Where(sheet => !sheet.IsPlaceholder)
                .OrderBy(sheet => sheet.SheetNumber, Comparer<string>.Create(CompareSheetNumbers))
                .Select(sheet => new SheetViewTargetOption
                {
                    Id = sheet.Id,
                    Number = sheet.SheetNumber,
                    Name = sheet.Name,
                    Label = sheet.SheetNumber + " - " + sheet.Name
                }).ToList();
        }

        internal static SheetViewBatchResult Apply(Document document, IList<SheetViewRequest> requests)
        {
            var created = new List<string>();
            var errors = new List<string>();
            if (requests == null || requests.Count == 0)
                return new SheetViewBatchResult { Created = created, Errors = errors };
            if (document.IsReadOnly || document.IsModifiable)
                throw new InvalidOperationException("The Revit document is not available for a new transaction.");

            var placements = new Dictionary<ElementId, SheetViewPlacement>();
            var placementErrors = new Dictionary<ElementId, string>();
            var familyMarks = new Dictionary<ElementId, IList<SheetPaperRect>>();
            foreach (var group in requests.Where(row => row != null && row.PlaceOnSheet && row.SheetId != null)
                .GroupBy(row => row.SheetId))
            {
                var sheet = document.GetElement(group.Key) as ViewSheet;
                if (sheet == null || sheet.IsPlaceholder) continue;
                try { placements.Add(group.Key, SheetViewPlacement.Read(document, sheet, familyMarks)); }
                catch (Exception exception) { placementErrors.Add(group.Key, exception.Message); }
            }

            using (var batch = new TransactionGroup(document, TransactionName))
            {
                if (batch.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start the batch transaction.");
                for (int index = 0; index < requests.Count; index++)
                {
                    var request = requests[index];
                    string prefix = RowLabel(index, request);
                    if (request == null)
                    {
                        errors.Add(prefix + "Enter the required view settings.");
                        continue;
                    }
                    ViewSheet sheet = request.SheetId == null ? null : document.GetElement(request.SheetId) as ViewSheet;
                    string error;
                    if (request.PlaceOnSheet && (sheet == null || sheet.IsPlaceholder))
                    {
                        errors.Add(prefix + "Select an existing sheet.");
                        continue;
                    }
                    if (request.PlaceOnSheet && placementErrors.TryGetValue(request.SheetId, out error))
                    {
                        errors.Add(prefix + "Sheet " + sheet.SheetNumber + ": " + error);
                        continue;
                    }
                    var placement = request.PlaceOnSheet ? placements[request.SheetId] : null;
                    error = ApplyRow(document, request, sheet, placement);
                    if (error == null)
                        created.Add(request.Name.Trim() + (request.PlaceOnSheet ? " (" + sheet.SheetNumber + ")" : ""));
                    else
                        errors.Add(prefix + (request.PlaceOnSheet ? "Sheet " + sheet.SheetNumber + ": " : "") + error);
                }
                var status = created.Count == 0 ? batch.RollBack() : batch.Assimilate();
                var expected = created.Count == 0 ? TransactionStatus.RolledBack : TransactionStatus.Committed;
                if (status != expected)
                    throw new InvalidOperationException("Revit could not confirm the batch transaction result.");
            }
            return new SheetViewBatchResult { Created = created, Errors = errors };
        }

        private static string ApplyRow(Document document, SheetViewRequest request, ViewSheet sheet, SheetViewPlacement placement)
        {
            var source = request.SourceViewId == null ? null : document.GetElement(request.SourceViewId) as View;
            if (!IsSourceView(source)) return "The source view is unavailable.";
            if (String.IsNullOrWhiteSpace(request.Name)) return "Enter a view name.";
            if (!source.CanViewBeDuplicated(request.DuplicateOption)) return "The source view does not support the selected duplication method.";

            using (var transaction = new Transaction(document, TransactionName))
            {
                if (transaction.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start the view transaction.");
                var failures = new RowFailures();
                transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions().SetForcedModalHandling(true)
                    .SetClearAfterRollback(true).SetFailuresPreprocessor(failures));
                try
                {
                    var duplicate = document.GetElement(source.Duplicate(request.DuplicateOption)) as View;
                    if (duplicate == null) throw new InvalidOperationException("Revit did not return the duplicated view.");
                    duplicate.Name = request.Name.Trim();
                    SheetViewParameters.Apply(duplicate, request.Parameters);
                    if (placement != null) placement.Place(document, sheet, duplicate);
                }
                catch (Autodesk.Revit.Exceptions.RegenerationFailedException)
                {
                    if (transaction.GetStatus() == TransactionStatus.Started) transaction.RollBack();
                    throw;
                }
                catch (Exception exception)
                {
                    if (transaction.RollBack() != TransactionStatus.RolledBack) throw;
                    return exception.Message;
                }
                var status = transaction.Commit();
                if (status == TransactionStatus.Committed) return null;
                if (status == TransactionStatus.RolledBack) return failures.Description ?? "Revit rolled back this view.";
                throw new InvalidOperationException("Revit could not confirm the view transaction result.");
            }
        }

        private static string RowLabel(int index, SheetViewRequest request)
        {
            if (request == null || String.IsNullOrWhiteSpace(request.Name)) return "Row " + (index + 1) + ": ";
            return "Row " + (index + 1) + " (" + request.Name.Trim() + "): ";
        }

        private static bool IsSourceView(View view)
        {
            return view != null && !view.IsTemplate && view.CanBePrinted && ViewKind(view) != null;
        }

        private static string ViewKind(View view)
        {
            var schedule = view as ViewSchedule;
            if (schedule != null)
            {
                if (schedule.IsTitleblockRevisionSchedule || schedule.IsInternalKeynoteSchedule) return null;
#if !REVIT2022
                if (schedule.Definition.IsFilteredBySheet) return null;
#endif
                return "Schedule";
            }
            switch (view.ViewType)
            {
                case ViewType.FloorPlan: return "Floor Plan";
                case ViewType.CeilingPlan: return "Ceiling Plan";
                case ViewType.Elevation: return "Elevation";
                case ViewType.ThreeD: return "3D View";
                case ViewType.Detail: return "Detail View";
                case ViewType.Section: return "Section";
                case ViewType.DraftingView: return "Drafting View";
                case ViewType.AreaPlan: return "Area Plan";
                case ViewType.EngineeringPlan: return "Structural Plan";
                case ViewType.Legend: return "Legend";
                case ViewType.Walkthrough: return "Walkthrough";
                case ViewType.Rendering: return "Rendering";
                default: return null;
            }
        }

        private static int CompareSheetNumbers(string left, string right)
        {
            int i = 0, j = 0;
            while (i < left.Length && j < right.Length)
            {
                if (IsDigit(left[i]) && IsDigit(right[j]))
                {
                    int leftEnd = i, rightEnd = j;
                    while (leftEnd < left.Length && IsDigit(left[leftEnd])) leftEnd++;
                    while (rightEnd < right.Length && IsDigit(right[rightEnd])) rightEnd++;
                    while (i + 1 < leftEnd && left[i] == '0') i++;
                    while (j + 1 < rightEnd && right[j] == '0') j++;
                    int length = (leftEnd - i).CompareTo(rightEnd - j);
                    if (length != 0) return length;
                    int value = String.CompareOrdinal(left, i, right, j, leftEnd - i);
                    if (value != 0) return value;
                    i = leftEnd;
                    j = rightEnd;
                    continue;
                }
                int comparison = Char.ToUpperInvariant(left[i++]).CompareTo(Char.ToUpperInvariant(right[j++]));
                if (comparison != 0) return comparison;
            }
            int remaining = (left.Length - i).CompareTo(right.Length - j);
            return remaining == 0 ? String.CompareOrdinal(left, right) : remaining;
        }

        private static bool IsDigit(char value) { return value >= '0' && value <= '9'; }

        private sealed class RowFailures : IFailuresPreprocessor
        {
            internal string Description { get; private set; }

            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                var failures = accessor.GetFailureMessages().Where(message => message.GetSeverity() > FailureSeverity.Warning)
                    .Select(message => message.GetDescriptionText()).Distinct().ToArray();
                if (failures.Length == 0) return FailureProcessingResult.Continue;
                Description = String.Join(Environment.NewLine, failures);
                return FailureProcessingResult.ProceedWithRollBack;
            }
        }
    }
}
