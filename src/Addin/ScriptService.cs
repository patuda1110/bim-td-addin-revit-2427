using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BimTd.Core;
namespace BimTd.Revit
{
    internal sealed class ScriptService
    {
        readonly ScriptCompiler compiler;
        readonly RevitDispatcher dispatcher;
        readonly string runtime;
        internal ScriptService(string root, RevitDispatcher dispatcher)
        {
            this.dispatcher = dispatcher;
#if NETFRAMEWORK
            runtime = "net48";
#else
            runtime = Environment.Version.Major >= 10 ? "net10.0-windows" : "net8.0-windows";
#endif
            string apiRoot = Path.GetDirectoryName(typeof(Document).Assembly.Location);
            var references = new[] { typeof(Document).Assembly.Location, typeof(UIApplication).Assembly.Location, typeof(ScriptContext).Assembly.Location }
                .Concat(new[] { "RevitAPIIFC.dll", "RevitAPISteel.dll", "RevitAPIExtData.dll" }.Select(n => Path.Combine(apiRoot, n)).Where(File.Exists)).ToArray();
            compiler = new ScriptCompiler(new CompilerConfiguration { Runtime = runtime, CacheRoot = Path.Combine(root, "runtime", "script-cache"), AdditionalReferences = references });
        }
        internal Task<BridgeResponse> Dispatch(BridgeRequest request)
        {
            return request.operation == "execute_csharp" ? Prepare(request) : dispatcher.Enqueue(request);
        }
        async Task<BridgeResponse> Prepare(BridgeRequest request)
        {
            if (String.IsNullOrWhiteSpace(request.code) || request.code.Length > 65536 || (request.members ?? "").Length > 65536 || (request.dataJson ?? "{}").Length > 65536)
                return BridgeResponse.Failure(request.id, "ARGUMENT", "Mã hoặc dữ liệu script không hợp lệ/quá lớn.");
            if (String.IsNullOrEmpty(request.mode)) request.mode = "transaction";
            if (request.mode != "transaction" && request.mode != "read" && request.mode != "manual") return BridgeResponse.Failure(request.id, "ARGUMENT", "Mode phải là transaction/read/manual.");
            if (request.transactionName != null && (request.transactionName.Length < 1 || request.transactionName.Length > 128)) return BridgeResponse.Failure(request.id, "ARGUMENT", "Tên giao dịch không hợp lệ.");
            try { if (!(RuntimeJson.Parse(request.dataJson ?? "{}") is System.Collections.Generic.IDictionary<string, object>)) return BridgeResponse.Failure(request.id, "ARGUMENT", "data phải là object."); }
            catch (Exception) { return BridgeResponse.Failure(request.id, "ARGUMENT", "data JSON không hợp lệ."); }
            string source = "using System; using System.Linq; using System.Collections; using System.Collections.Generic; using Autodesk.Revit.DB; using Autodesk.Revit.UI; using BimTd.Revit;\n" +
                "namespace BimTd.Dynamic { public static class Script { public static object Run(ScriptContext ctx) { var uiapp=ctx.UIApp; var uidoc=ctx.UIDoc; var doc=ctx.Doc; var data=ctx.Data; ctx.CheckCancellation();\n#line 1 \"BIMTD_UserCode.cs\"\n" +
                request.code + "\n#line default\n}\n" + (request.members ?? "") + "\n} }";
            request.PreparedScript = await Task.Run(() => compiler.Compile(source, () => request.IsValidNow)).ConfigureAwait(false);
            if (!request.PreparedScript.success || request.compileOnly != false)
                return BridgeResponse.Success(request.id, new BridgeData { compilation = request.PreparedScript, execution = new ExecutionInfo { mode = request.mode, state = request.PreparedScript.success ? "compiled-only" : "compile-failed", note = "Chưa nạp hoặc thực thi mã trong Revit." } });
            if (!request.IsValidNow) return BridgeResponse.Failure(request.id, "EXPIRED", "Yêu cầu hết hạn sau biên dịch; chưa thực thi.");
            return await dispatcher.Enqueue(request).ConfigureAwait(false);
        }
        internal CapabilitiesInfo Describe(string year)
        {
            string description = null, diagnostic = null;
            try { description = compiler.Describe(); } catch (Exception ex) { diagnostic = ex.Message; }
            return new CapabilitiesInfo { runtime = runtime, revitVersion = year, compiler = description, compilerAvailable = description != null, compilerDiagnostic = diagnostic,
                loadedScripts = ScriptRuntime.LoadedCount, scriptLimit = ScriptRuntime.MaxLoadedScripts,
                operations = new[] { "status", "document", "levels", "selection", "floor_plans", "rename_floor_plans", "commands", "ribbon", "post_command", "execute_csharp" },
                scriptTrust = "Full trust trong tiến trình Revit; không sandbox. Compile-only không load mã. Chỉ chạy mã cho yêu cầu user đã cho phép.",
                cancellation = "Hợp tác qua ctx.CheckCancellation và kiểm tra trước commit. Hết hạn MCP không thể cưỡng bức dừng vòng lặp C# trên UI.",
                ribbonPolicy = "Chỉ PostableCommand/external command được CanPostCommand cho phép. Posted không phải completed; có thể cần thao tác UI." };
        }
    }
}
