using System;
using System.Text;
namespace BimTd.Core
{
    public static class WireBudget
    {
        public const int MaxBytes=1024*1024;
        public static void EnsureFits(string id,BridgeData data)
        {
            if(Encoding.UTF8.GetByteCount(JsonCodec.Write(BridgeResponse.Success(id,data)))>MaxBytes-8192)
                throw new ArgumentException("Kết quả UTF-8 quá lớn cho phản hồi MCP. Lọc/phân trang hoặc trả thống kê ngắn trước khi commit.");
        }
        public static BridgeResponse Fit(BridgeResponse response)
        {
            if(Encoding.UTF8.GetByteCount(JsonCodec.Write(response))<MaxBytes)return response;
            if(response.ok&&response.result!=null&&(response.result.committed||response.result.effectOccurred||response.result.posted))
                return BridgeResponse.Success(response.id,new BridgeData{connection=response.result.connection,documentKey=response.result.documentKey,
                    hasDocument=response.result.hasDocument,committed=response.result.committed,effectOccurred=response.result.effectOccurred,posted=response.result.posted,
                    message="Đã xác nhận tác động/commit/post nhưng kết quả đầy đủ vượt giới hạn nên bị rút gọn. Đọc lại trạng thái bằng truy vấn nhỏ; không tự gửi lại thao tác."});
            return BridgeResponse.Failure(response.id,"SIZE","Phản hồi quá lớn; giảm dữ liệu/phân trang. Không xác nhận tác động từ phản hồi này.");
        }
    }
}
