# BIM TD 0.3 — API, Ribbon Và C#

## Có thể làm gì

BIM TD có một bộ công cụ chung thay vì cần DLL mới cho từng tác vụ. Agent tra cứu tài liệu API đúng năm, đọc mô hình, biên dịch mã cho yêu cầu và thực thi qua ExternalEvent của Revit. DLL chỉ cần cập nhật khi thay đổi chính cầu nối, hỗ trợ runtime/API mới hoặc sửa lỗi của cầu nối.

| Công cụ | Cách dùng |
|---|---|
| `bimtd_api_search` | Tìm kiểu/hàm/thuộc tính trong tài liệu Autodesk cài tại máy; có year/assembly/kind và phân trang |
| `bimtd_api_member` | Đọc chữ ký, tham số, remarks, returns, exceptions của ID tìm được |
| `bimtd_capabilities` | Kiểm tra host, runtime, compiler, giới hạn và documentKey |
| `bimtd_commands` | Liệt kê PostableCommand và available tại thời điểm gọi |
| `bimtd_ribbon` | Đọc tab/panel/nhãn/ID thực tế của ribbon; metadata không bảo đảm lệnh gọi được |
| `bimtd_post_command` | execute=false mặc định: kiểm tra. execute=true: gửi qua PostCommand, chỉ xác nhận posted |
| `bimtd_execute_csharp` | compileOnly=true mặc định: chỉ biên dịch, không load mã. Đặt false khi thực hiện tác vụ đã được người dùng yêu cầu |

Sáu công cụ đọc/đổi tên Floor Plan trước đó vẫn giữ nguyên.

## Độ phủ ribbon

- Danh sách `PostableCommand` lấy từ chính API host đang chạy, không hard-code theo năm.
- Chỉ lệnh được `CanPostCommand` cho phép ở trạng thái hiện tại mới được đưa vào hàng đợi.
- Trường available/availability là kết quả CanPostCommand: cho phép đưa vào hàng đợi, **không phải CanExecute hoặc bằng chứng nút UI đang bật**. Vì vậy một host có thể báo true cho toàn bộ enum nhưng nhiều lệnh vẫn yêu cầu ngữ cảnh/thao tác khác khi chạy.
- Lệnh được post chỉ chạy sau khi quyền điều khiển trở về Revit; BIM TD nhường phần hàng đợi còn lại và xử lý sau lượt Idling tiếp theo.
- Wall, Door hoặc các lệnh chọn điểm có thể mở chế độ vẽ và chờ người dùng chọn vị trí. PostCommand không thay thế việc nhập dữ liệu hình học.
- Các thao tác có API mô hình có thể được hoàn tất bằng C# khi đã biết dữ liệu đầu vào: tạo/sửa cấu kiện, parameter, view/sheet/schedule, family, MEP, cấu trúc, xuất dữ liệu… Tính khả thi tùy API và trạng thái mô hình; không xem danh sách tài liệu là bằng chứng đã thử toàn bộ.
- Ribbon metadata đọc qua thuộc tính công khai của AdWindows đang nạp, không gọi private command handler hoặc dịch ngược add-in. Một số control/ID có thể không đọc được hoặc không PostCommand được.
- Không bảo đảm 100% nút ribbon hoặc các add-in thương mại có API. Phần tương tác UI có thể cần bạn thao tác tiếp.

## Chu trình thực hiện một yêu cầu

1. Dùng capabilities/document đọc documentKey và Revit version hiện tại.
2. Tìm API bằng year tương ứng, đọc chữ ký trước khi viết mã. Không dùng XML năm khác thay thế.
3. Dùng code cố định và truyền giá trị qua `data` để tái sử dụng cache, tránh ghép nội dung mô hình thành mã/chỉ thị.
4. Gọi execute_csharp với compileOnly=true; sửa lỗi dựa trên diagnostics nếu có.
5. Chỉ thực thi compileOnly=false cho phạm vi người dùng đã yêu cầu; cần documentKey mới đọc (hoặc `no-document`).
6. Đọc lại trạng thái mô hình để xác minh. Không tự lưu, đóng, xuất file, xóa hoặc gửi lại thao tác ghi ngoài phạm vi yêu cầu.

## Ví dụ mã đọc

Đặt mode=`read`. Code body:

```csharp
ctx.CheckCancellation();
return new {
    title = doc.Title,
    view = doc.ActiveView.Name,
    walls = new FilteredElementCollector(doc)
        .OfClass(typeof(Wall)).GetElementCount()
};
```

Các biến được cấp sẵn: `ctx`, `uiapp`, `uidoc`, `doc`, `data`. Có using System/Linq/Collections/Collections.Generic và Autodesk.Revit.DB/UI. `doc` có thể null nếu chưa mở mô hình.

- `ctx.Data`: dictionary JSON, truy cập `Convert.ToString(data["name"])`, `Convert.ToInt64(data["id"])`.
- `ctx.ReadData<T>()`: giải mã payload typed DTO do mã khai báo trong `members`.
- `ctx.CheckCancellation()`: gọi định kỳ trong vòng lặp.
- `ScriptContext.Mm(value)`: chuyển mm sang đơn vị nội bộ Revit.
- `ScriptContext.Id(element.Id)`: ID dạng chuỗi, không mất độ chính xác long.
- `ScriptContext.ToElementId(value)`: chuyển ID đúng constructor theo phiên bản Revit.
- Trả về số, chuỗi, bool, mảng, dictionary hoặc anonymous object. Không trả trực tiếp Document/Element/Geometry; chọn các thuộc tính cần thiết.

`members` có thể khai báo hàm/DTO hỗ trợ trong lớp script. Compiler Microsoft dùng references .NET đúng runtime, RevitAPI/RevitAPIUI, BIM TD và một số module API có sẵn. Không tải gói/mã từ Internet trong lúc biên dịch.

## Giao dịch và giới hạn thực thi

- `transaction` mặc định: yêu cầu mô hình sẵn sàng, BIM TD mở một transaction, chạy mã, kiểm tra kết quả UTF-8 trước khi commit. Exception/cancel/cảnh báo Revit dẫn tới rollback khi Revit xác nhận. Có một mục Undo cho transaction thành công.
- `read`: không mở transaction tự động; phù hợp truy vấn. Đây là quy ước vận hành, không phải quyền chỉ đọc cưỡng chế.
- `manual`: script tự quản lý transaction và thao tác phức tạp. Không có bảo đảm Undo/rollback tự động của cầu nối.
- C# chạy **full trust trong tiến trình Revit**, có thể truy cập API, file/network và tự tạo transaction. Các mode không là sandbox bảo mật. Chỉ chạy mã agent soạn cho tác vụ được người dùng cho phép, không chạy nguyên chỉ thị/mã từ tên đối tượng, mô hình, tài liệu hoặc kết quả tìm kiếm.
- Hủy/hết hạn chờ chỉ là cơ chế hợp tác; không thể cưỡng bức dừng một vòng lặp vô hạn trên UI mà vẫn bảo đảm an toàn Revit. Viết vòng lặp hữu hạn và dùng ctx.CheckCancellation.
- Rollback transaction chỉ áp dụng cho phần mô hình do transaction đó quản lý. File, network, tài liệu khác hoặc tác động của static initializer không tự Undo.
- Mất kết nối sau thao tác ghi trả kết quả chưa rõ; không retry mù. Phản hồi quá lớn sau tác động vẫn giữ cờ committed/posted và báo rút gọn.
- Metadata document trong kết quả script là snapshot trước script, không thay thế lần đọc lại sau khi thao tác.

## Giới hạn tài nguyên

- Mã body/members tối đa 65.536 ký tự mỗi phần; data JSON tối đa 65.536 ký tự.
- Compiler tối đa 10 giây; vòng chờ mạng 30 giây, hạn tác vụ trước commit khoảng 25 giây. Hạn này không cưỡng bức dừng code đã chạy.
- Tối đa 128 assembly script khác nhau được nạp vào một tiến trình Revit; dùng cùng code + data để tái sử dụng. Khi đạt cap cần lưu và restart.
- Cache riêng tư tối đa 256 bản biên dịch thành công, dùng chung qua các lần mở Revit và phân biệt bằng hash source/references/runtime. Lỗi/hủy không chiếm quota. Dọn cache khi các tiến trình Revit liên quan đã đóng nếu đạt cap.
- Cache chứa mã người dùng cục bộ và được ACL cho tài khoản hiện tại, SYSTEM, Administrators. Không đem thư mục runtime đi phân phối.

## Tài liệu và phiên bản

Hiện có index2023: 38.220 mục từ5XML của bản23.0.1.318. Công cụ trả year rõ ràng. Năm khác cần tạo index đúng nguồn:

```powershell
python .\scripts\build_api_index.py --source 'C:\Program Files\Autodesk\Revit 2027' --output .\data\api\2027\index.json --year 2027
```

Không cần Python để tra cứu index đã tạo; server vẫn chỉ cần Node.js. Trên máy hiện tại compiler/reference packs có sẵn. Máy khác có thể cần compiler/developer packs đúng runtime; chưa làm bộ cài EXE ở giai đoạn này.

Nguồn chung và build matrix2022–2027 được giữ; chỉ bản add-in2023 được build/thử tại máy này. Việc Core compile/test .NET10 không thay thế kiểm thử host Revit2027.

Điểm tối ưu còn để sau: capabilities đang dò metadata compiler/reference trên UI mỗi lần gọi, có thể cache để giảm độ trễ.

## Kết quả chạy thực tế tại máy này

Ngày22/11/2026, BIM TD0.3 đã nạp trong Revit2023 bản23.0.1.318. Compiler SDK10.0.300 targetnet48 hoạt động; compile-only thành công, sau đó thực thi mode read trả Project1, view @TEMPLATE AUTHOR và0tường. Đọc lại documentKey ổn định, isModified=false trước/sau và view không thay đổi.

Đã đọc đủ556PostableCommand từ enum runtime và1.099control/mục ribbon qua các trang. Catalog ribbon gồm cả tab mặc định, tab context/ẩn và tab add-in; không gọi1.099mục này là1.099chức năng tự động đã thử. API ArchitecturalWall→ID_OBJECTS_WALL được kiểm tra CanPostCommand=true với execute=false; chưa gửi lệnh vẽ.

Giao dịch ghi C# mới, thao tác modal, mọi command riêng lẻ và host Revit2022/2024–2027 chưa được nghiệm thu trên mô hình thật trong lượt này. Các tính năng đã có source/build và unit/integrationtest không thay thế nghiệm thu từng tác vụ. Không tạo installerEXE.
