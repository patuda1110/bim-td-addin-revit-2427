using System;
using System.Collections.Generic;
using System.Threading.Tasks;
namespace BimTd.Core
{
    public sealed class UiRequestQueue : IDisposable
    {
        sealed class Work {public BridgeRequest Request;public TaskCompletionSource<BridgeResponse> Completion;}
        readonly object gate=new object();readonly Queue<Work> pending=new Queue<Work>();bool disposed;
        public bool HasPending {get{lock(gate)return pending.Count>0;}}
        public Task<BridgeResponse> Enqueue(BridgeRequest request)
        {
            lock(gate){
                if(disposed||!request.IsValidNow)return Task.FromResult(BridgeResponse.Failure(request.id,"DISCONNECTED","BIM TD đã tắt hoặc yêu cầu hết hạn."));
                if(pending.Count>=32)return Task.FromResult(BridgeResponse.Failure(request.id,"BUSY","Hàng đợi Revit đã đầy."));
                var work=new Work{Request=request,Completion=new TaskCompletionSource<BridgeResponse>(TaskCreationOptions.RunContinuationsAsynchronously)};
                pending.Enqueue(work);return work.Completion.Task;
            }
        }
        public bool Drain(Func<BridgeRequest,BridgeResponse> execute)
        {
            while(true){
                Work work;lock(gate){if(pending.Count==0)return false;work=pending.Dequeue();}
                BridgeResponse response;
                if(!work.Request.IsValidNow)response=BridgeResponse.Failure(work.Request.id,"EXPIRED","Yêu cầu đã hết hạn hoặc phiên đã tắt.");
                else {
                    try{response=execute(work.Request);}
                    catch(Exception){response=BridgeResponse.Failure(work.Request.id,RequestPolicy.MayMutate(work.Request)?"UNKNOWN_OUTCOME":"REVIT","Không xác định đầy đủ kết quả. Đọc lại trạng thái trước khi thao tác tiếp.");}
                }
                work.Completion.TrySetResult(response);
                if(response.ok&&response.result!=null&&response.result.posted)return true;
            }
        }
        public void CancelPending(){lock(gate){while(pending.Count>0){var w=pending.Dequeue();w.Completion.TrySetResult(BridgeResponse.Failure(w.Request.id,"DISCONNECTED","BIM TD đã ngắt kết nối."));}}}
        public void Dispose(){lock(gate){disposed=true;CancelPending();}}
    }
}
