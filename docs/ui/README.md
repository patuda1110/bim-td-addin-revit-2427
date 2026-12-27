# Công cụ trên tab bimTD

![Các nhóm Sheet, Annotation, Family, Selection, Detection và các nút MCP trên ribbon bimTD](ribbon.png)

Chọn tên công cụ để xem ảnh ở kích thước gốc. Ảnh phía trên cho thấy các nhóm nút trên ribbon. Ảnh này và thanh trạng thái MCP được chụp trong Revit. Các cửa sổ công cụ được chụp từ giao diện WPF của bimTD với dữ liệu và số phiên bản minh họa.

| Nhóm | Công cụ | Cách dùng |
| --- | --- | --- |
| Sheet | [Fast Sheets](fast-sheets.png) | Nhập hoặc dán tên và số hiệu sheet, chọn khung tên rồi xem trước danh sách để tạo nhiều sheet cùng lúc. |
| Sheet | Modify Sheets · [Export](modify-sheets.png) / [Modify Sheet](rename-sheets.png) | Chọn và kéo cột Preview, thêm cấp nhóm rồi xuất Excel. Thêm từng tham số để đối chiếu Current và New, chỉnh sửa hàng loạt hoặc bỏ cột bằng nút thùng rác. |
| Sheet | [Fast Views](fast-views.png) | Chọn view nguồn, đặt tên các bản sao và chọn chế độ nhân bản. Gõ tên để tìm Scope Box hoặc giá trị parameter. Khi bật **Place on Sheet**, mỗi viewport được đặt ở tâm khung tên. Nếu chọn cùng một sheet cho nhiều view, các viewport sẽ chồng lên nhau tại tâm đó. |
| Annotation | [Tags Check](empty-tags.png) | Mặc định chọn Entire Project. Chọn Current Sheet để quét nhanh hơn. Công cụ chỉ kiểm tra tag, Material Tag và keynote trong các view đã đặt trên sheet. Dùng **Ctrl** hoặc **Shift** để chọn nhiều dòng, bấm **Delete Selected** rồi xác nhận. Các tag đã xóa sẽ biến mất khỏi bảng ngay, không cần quét lại. Nhãn trống hoặc hiện `?` được ghi là **Blank**. Material Tag hiện `<varies>` do nhiều đối tượng khác vật liệu được ghi là **Varies - different**. Tag đủ giá trị không bị báo thiếu vì có nhiều nhãn. Xem Annotation Crop và nhấn Ctrl+C trong ô Element ID để sao chép mã tag. Dùng [Save Set](tags-save-set.png) để lưu bộ sheet trên máy hoặc trong dự án và Load Set để nạp lại. |
| Annotation | [Annotation Overlaps](annotation-overlaps.png) | Mặc định chọn **Current Sheet**. Chọn **Current View** nếu chỉ kiểm tra một view. **Entire Project** có thể mất nhiều thời gian. Dùng **Save Pair Set** và **Load Pair Set** để lưu và nạp lại các cặp loại chú thích trên máy. Bấm **Scan** để tìm các chú thích chồng lên nhau. |
| Annotation | [Auto Tag Elevation](auto-tag-elevation.png) | Chọn kiểu ghi cao độ cho sàn và trần, phía đặt nhãn và khoảng cách. Đánh dấu các view cần ghi rồi bấm **Apply**. |
| Family | [Convert In-Place](convert-in-place.png) | Chuyển đối tượng Model In-Place đã chọn thành family có thể nạp lại. Đặt tên và chọn Category, rồi đánh dấu **Duplicate** nếu muốn giữ bản gốc. |
| Family | [Create Families](create-families.png) | Tạo nhiều tệp RFA theo danh sách. Khai báo Category, kích thước, tham số và thư mục lưu cho các family cần tạo. |
| Family | [Modify Families](modify-families.png) | Tìm family theo tên, đổi tên hoặc Category rồi xem các thay đổi trong **Preview** trước khi áp dụng. |
| Selection | [Elements](elements.png) | Chọn Category rồi thêm điều kiện theo thuộc tính của đối tượng đã đặt. Chạy lại bộ lọc đã lưu trong view hiện tại hoặc toàn mô hình. |
| Selection | [Pattern](pattern.png) | Tra cứu kiểu nét, mẫu nét, mẫu tô và vật liệu. Cột **Status** cho biết mục nào đang dùng. Bạn có thể chọn tất cả các dòng đang hiển thị hoặc bỏ chọn. Nếu có mục đang dùng trong nhóm cần xóa, bimTD sẽ báo và giữ lại cả nhóm. Chọn nhiều mục để đổi tên hàng loạt hoặc chọn một vật liệu để sửa **Identity Data**. |
| Detection | [Model Clash](model-clash.png) | Chọn Scope Box hoặc toàn dự án và đặt dung sai. Bấm **Scan**, chọn cặp va chạm rồi dùng **Show Pair** để tìm hai đối tượng. |
| Help | [Quick Search](quick-search.png) | Nhập câu hỏi bằng tiếng Việt hoặc tiếng Anh để tìm đúng nút trên ribbon và đọc hướng dẫn sử dụng. |
| About | [MCP Server](mcp-server.png) | Bật server bằng ▶ và kiểm tra kết nối của từng ứng dụng Claude Desktop, Codex Desktop hoặc Antigravity. **Installed** cho biết đã có cấu hình. **Connected** cho biết ứng dụng đang kết nối. Bên dưới là loại phiên Desktop, CLI hoặc VS Code. Mở File locations để xem đường dẫn bimTD-MCP.exe. |
| About | [Update](update.png) | Kiểm tra và nạp bản cập nhật tương thích với phiên bản Revit đang dùng. Hộp thoại cho biết tiến trình và kết quả. |
| About | [Information](information.png) | Xem phiên bản đang chạy. Khi có bản mới, hộp thoại chỉ cách mở bimTD → About → Update. |

[Thông báo của Update khi đã nạp xong](update-success.png).
