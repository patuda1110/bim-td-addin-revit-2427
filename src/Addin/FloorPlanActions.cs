using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Autodesk.Revit.DB;
using BimTd.Core;

namespace BimTd.Revit
{
    internal static class FloorPlanActions
    {
        static readonly DocumentKeyStore<Document> keys = new DocumentKeyStore<Document>();
        internal static string DocumentKey(Document doc)
        {
            return keys.Get(doc);
        }
        internal static void Forget(Document doc) { keys.Forget(doc); }
        internal static void ClearKeys() { keys.Clear(); }
        static List<ViewPlan> FloorPlans(Document doc)
        {
            return new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                .Where(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan)
                .OrderBy(v => v.GenLevel == null ? Double.MinValue : v.GenLevel.Elevation)
                .ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ThenBy(v => RevitDispatcher.Id(v.Id)).ToList();
        }
        static string Id(ElementId id) { return RevitDispatcher.Id(id).ToString(CultureInfo.InvariantCulture); }
        internal static BridgeResponse Execute(Document doc, BridgeRequest request, BridgeData data)
        {
            var plans = FloorPlans(doc);
            if (request.operation == "floor_plans")
            {
                if(request.offset < 0 || request.limit < 1 || request.limit > 500) return BridgeResponse.Failure(request.id,"ARGUMENT","offset/limit không hợp lệ.");
                data.total = plans.Count;
                data.floorPlans = plans.Skip(request.offset).Take(request.limit).Select(v => new FloorPlanInfo { id = Id(v.Id), name = v.Name,
                    levelId = v.GenLevel == null ? null : Id(v.GenLevel.Id), levelName = v.GenLevel == null ? null : v.GenLevel.Name,
                    primaryViewId = v.GetPrimaryViewId() == ElementId.InvalidElementId ? null : Id(v.GetPrimaryViewId()) }).ToArray();
                data.truncated = (long)request.offset + data.floorPlans.Length < plans.Count;
                if (data.truncated) data.nextOffset = request.offset + data.floorPlans.Length;
                return BridgeResponse.Success(request.id, data);
            }
            if (request.documentKey != data.document.key) return BridgeResponse.Failure(request.id, "DOCUMENT_CHANGED", "Tài liệu đã thay đổi. Đọc lại Floor Plan trước khi đổi tên.");
            if (doc.IsReadOnly || doc.IsModifiable || doc.IsFamilyDocument) return BridgeResponse.Failure(request.id, "READ_ONLY", "Tài liệu không sẵn sàng cho giao dịch đổi tên Floor Plan.");
            try { RenameRules.Validate(request.changes); }
            catch (ArgumentException ex) { return BridgeResponse.Failure(request.id, "ARGUMENT", ex.Message); }
            var lookup = plans.ToDictionary(v => Id(v.Id));
            var targets = new HashSet<string>();
            foreach (var change in request.changes)
            {
                ViewPlan target;
                if (!lookup.TryGetValue(change.viewId, out target) || target.Name != change.expectedName)
                    return BridgeResponse.Failure(request.id, "VIEW_CHANGED", "Floor Plan không còn đúng ID/tên đã đọc; chưa đổi view nào.");
                if (!NamingUtils.IsValidName(change.newName)) return BridgeResponse.Failure(request.id, "NAME", "Tên mới chứa ký tự Revit không cho phép.");
                targets.Add(change.viewId);
            }
            var otherNames = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>()
                .Where(v => !targets.Contains(Id(v.Id))).Select(v => v.Name), StringComparer.OrdinalIgnoreCase);
            if (request.changes.Any(c => otherNames.Contains(c.newName))) return BridgeResponse.Failure(request.id, "NAME_CONFLICT", "Tên mới trùng với view khác trong tài liệu; chưa đổi view nào.");
            var changes = request.changes.Where(c => c.expectedName != c.newName).ToArray();
            bool dryRun = request.dryRun != false;
            data.renamed = changes; data.total = changes.Length; data.dryRun = dryRun;
            try { WireBudget.EnsureFits(request.id, data); } catch (ArgumentException ex) { return BridgeResponse.Failure(request.id,"SIZE",ex.Message); }
            if (dryRun || changes.Length == 0)
            { data.message = dryRun ? "Đã kiểm tra; chưa đổi tên (dry run)." : "Tên đã đúng; không cần đổi."; return BridgeResponse.Success(request.id, data); }
            using (var transaction = new Transaction(doc, "BIM TD - Rename Floor Plans"))
            {
                try
                {
                    if (!request.IsValidNow) return BridgeResponse.Failure(request.id, "EXPIRED", "Yêu cầu đã hủy hoặc hết hạn; chưa đổi tên.");
                    if (transaction.Start() != TransactionStatus.Started) return BridgeResponse.Failure(request.id, "TRANSACTION", "Không mở được giao dịch Revit.");
                    var options = transaction.GetFailureHandlingOptions(); options.SetClearAfterRollback(true); options.SetFailuresPreprocessor(new RollbackOnFailure()); transaction.SetFailureHandlingOptions(options);
                    foreach (var c in changes) lookup[c.viewId].Name = "BIM_TD_TEMP_" + Guid.NewGuid().ToString("N");
                    foreach (var c in changes) lookup[c.viewId].Name = c.newName;
                    if (!request.IsValidNow) { var rolled = transaction.RollBack(); return BridgeResponse.Failure(request.id, rolled == TransactionStatus.RolledBack ? "EXPIRED" : "UNKNOWN_OUTCOME", rolled == TransactionStatus.RolledBack ? "Yêu cầu đã hủy hoặc hết hạn; đã hoàn tác giao dịch." : "Chưa xác định kết quả; đọc lại Floor Plan, không gửi lại lệnh đổi tên."); }
                    var committed = transaction.Commit();
                    if (committed != TransactionStatus.Committed) return BridgeResponse.Failure(request.id, committed == TransactionStatus.RolledBack ? "ROLLED_BACK" : "UNKNOWN_OUTCOME", committed == TransactionStatus.RolledBack ? "Revit đã hoàn tác giao dịch; chưa đổi tên." : "Chưa xác định kết quả giao dịch. Đọc lại Floor Plan trước khi thao tác tiếp.");
                    data.committed = true;
                }
                catch (Exception)
                {
                    var state = transaction.GetStatus();
                    if (state == TransactionStatus.Started) state = transaction.RollBack();
                    return BridgeResponse.Failure(request.id, state == TransactionStatus.RolledBack ? "RENAME" : "UNKNOWN_OUTCOME", state == TransactionStatus.RolledBack ? "Không đổi được toàn bộ tên; giao dịch đã hoàn tác." : "Chưa xác định kết quả đổi tên. Đọc lại Floor Plan, không tự gửi lại lệnh.");
                }
            }
            data.message = "Đã đổi tên Floor Plan trong một giao dịch. Chưa lưu file; có thể Undo trong Revit.";
            data.document.isModified = doc.IsModified;
            if (data.document.view != null) data.document.view.name = doc.ActiveView.Name;
            return BridgeResponse.Success(request.id, data);
        }
        sealed class RollbackOnFailure : IFailuresPreprocessor
        {
            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            { return accessor.GetFailureMessages().Count > 0 ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue; }
        }
    }
}
