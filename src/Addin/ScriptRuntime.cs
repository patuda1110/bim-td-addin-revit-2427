using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BimTd.Core;
namespace BimTd.Revit
{
    internal static class ScriptRuntime
    {
        internal const int MaxLoadedScripts = 128;
        static readonly Dictionary<string, MethodInfo> loaded = new Dictionary<string, MethodInfo>();
        internal static int LoadedCount { get { return loaded.Count; } }
        internal static BridgeResponse Execute(UIApplication app, BridgeRequest request, BridgeData data)
        {
            var prepared = request.PreparedScript;
            if (request.compileOnly != false || prepared == null || !prepared.success) return BridgeResponse.Failure(request.id, "COMPILE_FIRST", "Mã chưa được biên dịch cho phiên Revit này.");
            var doc = app.ActiveUIDocument == null ? null : app.ActiveUIDocument.Document;
            string key = doc == null ? "no-document" : FloorPlanActions.DocumentKey(doc);
            if (request.documentKey != key) return BridgeResponse.Failure(request.id, "DOCUMENT_CHANGED", "Cần documentKey đúng từ document/capabilities trước khi thực thi; không tự chuyển tài liệu.");
            string mode = request.mode ?? "transaction";
            if (mode == "transaction" && (doc == null || doc.IsReadOnly || doc.IsModifiable)) return BridgeResponse.Failure(request.id, "DOCUMENT_STATE", "Tài liệu không sẵn sàng cho transaction tự động.");
            if (!request.IsValidNow) return BridgeResponse.Failure(request.id, "EXPIRED", "Yêu cầu đã hết hạn; chưa chạy script.");
            var watch = Stopwatch.StartNew(); Transaction transaction = null; bool started = false;
            data.compilation = prepared;
            try
            {
                if (mode == "transaction")
                {
                    transaction = new Transaction(doc, request.transactionName ?? "BIM TD - C# Script");
                    if (transaction.Start() != TransactionStatus.Started) throw new InvalidOperationException("Không mở được transaction.");
                    started = true;
                    var options = transaction.GetFailureHandlingOptions(); options.SetClearAfterRollback(true); options.SetFailuresPreprocessor(new RollbackFailures()); transaction.SetFailureHandlingOptions(options);
                }
                MethodInfo run;
                if (!loaded.TryGetValue(prepared.sourceHash, out run))
                {
                    if (loaded.Count >= MaxLoadedScripts) throw new InvalidOperationException("Đã nạp 128 script khác nhau; lưu công việc và khởi động lại Revit. Dùng cùng code + data để tái sử dụng cache.");
                    byte[] bytes = File.ReadAllBytes(prepared.AssemblyPath);
                    if (ScriptCompiler.Hash(bytes) != prepared.AssemblySha256) throw new InvalidOperationException("Artifact biên dịch đã thay đổi; chưa chạy mã.");
                    var assembly = Assembly.Load(bytes);
                    run = assembly.GetType("BimTd.Dynamic.Script", true).GetMethod("Run", BindingFlags.Public | BindingFlags.Static);
                    if (run == null) throw new InvalidOperationException("Không có entry point script.");
                    loaded.Add(prepared.sourceHash, run);
                }
                var context = new ScriptContext(app, request.dataJson, () => request.IsValidNow);
                context.CheckCancellation();
                object value = run.Invoke(null, new object[] { context });
                string json = RuntimeJson.Stringify(value);
                data.execution = new ExecutionInfo { mode = mode, state = "executed", resultJson = json, elapsedMs = watch.ElapsedMilliseconds,
                    note = mode == "transaction" ? "Transaction mô hình được quản lý bởi BIM TD; chưa tự lưu file. Tác động file/network ngoài transaction không có Undo tự động. Metadata document là snapshot trước script; đọc lại sau khi thao tác." : "Không có transaction tự động; code full trust chịu trách nhiệm tác động riêng. Metadata document là snapshot trước script; đọc lại sau khi thao tác." };
                WireBudget.EnsureFits(request.id, data);
                context.CheckCancellation();
                if (transaction != null)
                {
                    var status = transaction.Commit(); started = false;
                    if (status != TransactionStatus.Committed) return BridgeResponse.Failure(request.id, status == TransactionStatus.RolledBack ? "ROLLED_BACK" : "UNKNOWN_OUTCOME", status == TransactionStatus.RolledBack ? "Revit đã hoàn tác transaction của script." : "Chưa xác định kết quả commit. Đọc lại mô hình, không tự gửi lại script.");
                    data.committed = true;
                }
                data.effectOccurred = true;
                data.execution.elapsedMs = watch.ElapsedMilliseconds;
                if (doc != null && doc.IsValidObject && data.document != null) data.document.isModified = doc.IsModified;
                return BridgeResponse.Success(request.id, data);
            }
            catch (Exception ex)
            {
                var cause = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
                string detail = cause.GetType().Name + ": " + cause.Message;
                if (detail.Length > 4000) detail = detail.Substring(0, 4000);
                bool rolled = false;
                if (transaction != null && started)
                {
                    try { rolled = transaction.GetStatus() == TransactionStatus.Started && transaction.RollBack() == TransactionStatus.RolledBack; } catch (Exception) { }
                }
                return BridgeResponse.Failure(request.id, rolled ? "SCRIPT_ROLLED_BACK" : "UNKNOWN_OUTCOME", detail + (rolled ? " Transaction mô hình đã hoàn tác; tác động ngoài mô hình không được đảm bảo hoàn tác." : " Chưa xác định đầy đủ tác động. Đọc lại trạng thái trước khi chạy tiếp, không tự retry."));
            }
            finally { if (transaction != null) transaction.Dispose(); }
        }
        sealed class RollbackFailures : IFailuresPreprocessor
        {
            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            { return accessor.GetFailureMessages().Count > 0 ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue; }
        }
    }
}
