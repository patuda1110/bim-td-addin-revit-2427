using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using BimTd.Core;

namespace BimTd.Revit
{
    public sealed class RevitDispatcher : IExternalEventHandler, IDisposable
    {
        readonly UiRequestQueue queue = new UiRequestQueue();
        ExternalEvent externalEvent;
        bool disposed;
        volatile bool yieldedForCommand;
        public void Initialize() { externalEvent = ExternalEvent.Create(this); }
        public Task<BridgeResponse> Enqueue(BridgeRequest request)
        {
            if (disposed || !request.IsValidNow) return Task.FromResult(BridgeResponse.Failure(request.id, "DISCONNECTED", "BIM TD đã tắt hoặc yêu cầu hết hạn."));
            var task = queue.Enqueue(request); SignalPending(); return task;
        }
        public void SignalPending()
        {
            if (disposed || yieldedForCommand || !queue.HasPending || externalEvent == null) return;
            try { if (!externalEvent.IsPending) externalEvent.Raise(); }
            catch (ObjectDisposedException) { CancelPending(); }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException) { /* Idling will retry without executing on this thread. */ }
        }
        public void Execute(UIApplication app)
        {
            if (yieldedForCommand) return;
            queue.Drain(request => {
                var response = Read(app, request);
                if (response.ok && response.result != null && response.result.posted) yieldedForCommand = true;
                return response;
            });
        }
        public void OnIdling() { if (yieldedForCommand) { yieldedForCommand = false; return; } SignalPending(); }
        static BridgeResponse Read(UIApplication app, BridgeRequest request)
        {
            var ui = app.ActiveUIDocument;
            var doc = ui == null ? null : ui.Document;
            var data = new BridgeData { hasDocument = ui != null, documentKey = doc == null ? "no-document" : FloorPlanActions.DocumentKey(doc) };
            if (request.operation == "status")
            { data.message = ui == null ? "BIM TD đã kết nối; chưa mở tài liệu." : "BIM TD đã kết nối với tài liệu đang mở."; return BridgeResponse.Success(request.id, data); }
            var view = doc == null ? null : doc.ActiveView;
            if (doc != null) data.document = new DocumentInfo { title = doc.Title, isFamily = doc.IsFamilyDocument, isModified = doc.IsModified,
                key = FloorPlanActions.DocumentKey(doc),
                isWorkshared = doc.IsWorkshared, isReadOnly = doc.IsReadOnly, revitVersion = app.Application.VersionNumber, revitBuild = app.Application.VersionBuild,
                view = view == null ? null : new ViewInfo { id = Id(view.Id), name = view.Name, type = view.ViewType.ToString(), scale = view.Scale } };
            if (request.operation == "capabilities") { data.capabilities = Engine.Current.Scripts.Describe(app.Application.VersionNumber); return BridgeResponse.Success(request.id, data); }
            if (request.operation == "commands" || request.operation == "ribbon" || request.operation == "post_command") return CommandActions.Execute(app, request, data);
            if (request.operation == "execute_csharp") return ScriptRuntime.Execute(app, request, data);
            if (ui == null) return BridgeResponse.Failure(request.id, "NO_DOCUMENT", "Revit chưa mở tài liệu. Mở mô hình rồi thử lại.");
            if (request.operation == "floor_plans" || request.operation == "rename_floor_plans") return FloorPlanActions.Execute(doc, request, data);
            if (request.operation == "levels")
            {
                var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(x => x.Elevation).ThenBy(x => Id(x.Id)).ToList();
                data.total = levels.Count; data.truncated = levels.Count > 2000;
                data.levels = levels.Take(2000).Select(x => new LevelInfo { id = Id(x.Id), name = x.Name,
                    elevationMm = Math.Round(UnitUtils.ConvertFromInternalUnits(x.Elevation, UnitTypeId.Millimeters), 6) }).ToArray();
            }
            else if (request.operation == "selection")
            {
                var ids = ui.Selection.GetElementIds().OrderBy(Id).ToList(); data.total = ids.Count; data.truncated = ids.Count > request.limit;
                data.elements = ids.Take(request.limit).Select(x => doc.GetElement(x)).Where(x => x != null).Select(x => new ElementInfo {
                    id = Id(x.Id), uniqueId = x.UniqueId, name = x.Name, category = x.Category == null ? null : x.Category.Name, typeId = Id(x.GetTypeId()) }).ToArray();
            }
            return BridgeResponse.Success(request.id, data);
        }
        internal static long Id(ElementId id)
        {
#if REVIT2022 || REVIT2023
            return id.IntegerValue;
#else
            return id.Value;
#endif
        }
        public void CancelPending()
        {
            queue.CancelPending();
        }
        public void Dispose() { disposed = true; queue.Dispose(); if (externalEvent != null) externalEvent.Dispose(); }
        public string GetName() { return "BIM TD MCP"; }
    }
}
