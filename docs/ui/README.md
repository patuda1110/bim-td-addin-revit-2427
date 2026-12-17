# Công cụ trên tab bimTD

![Các nhóm Sheet, Annotation, Family, Selection, Detection và các nút MCP trên ribbon bimTD](ribbon.png)

Chọn tên công cụ để xem ảnh ở kích thước gốc. Ảnh phía trên cho thấy các nhóm nút trên ribbon. Ảnh này và thanh trạng thái MCP được chụp trong Revit. Các cửa sổ công cụ được chụp từ giao diện WPF của bimTD với dữ liệu và số phiên bản minh họa.

| Nhóm | Công cụ | Cách dùng |
| --- | --- | --- |
| Sheet | [Fast Sheets](fast-sheets.png) | Nhập hoặc dán tên và số hiệu sheet, chọn khung tên rồi xem trước danh sách để tạo nhiều sheet cùng lúc. |
| Sheet | Modify Sheets · [Export](modify-sheets.png) / [Modify Sheet](rename-sheets.png) | Chọn và kéo cột Preview, thêm cấp nhóm rồi xuất Excel. Thêm từng tham số để đối chiếu Current và New, chỉnh sửa hàng loạt hoặc bỏ cột bằng nút thùng rác. |
| Sheet | [Fast Views](fast-views.png) | Chọn view nguồn, đặt tên các bản sao và chọn chế độ nhân bản. Gõ tên để tìm Scope Box hoặc giá trị parameter. Khi bật **Place on Sheet**, mỗi viewport được đặt ở tâm khung tên. Nếu chọn cùng một sheet cho nhiều view, các viewport sẽ chồng lên nhau tại tâm đó. |
| Annotation | [Empty Tags](empty-tags.png) | Quét tag và keynote bị trống hoặc hiển thị dấu hỏi. Chọn một kết quả để mở view hoặc sheet chứa nó. |
| Annotation | [Annotation Overlaps](annotation-overlaps.png) | Chọn phạm vi và cặp loại chú thích cần kiểm tra. Bấm **Scan** để tìm các chú thích chồng lên nhau. |
| Annotation | [Auto Tag Elevation](auto-tag-elevation.png) | Chọn kiểu ghi cao độ cho sàn và trần, phía đặt nhãn và khoảng cách. Đánh dấu các view cần ghi rồi bấm **Apply**. |
| Family | [Convert In-Place](convert-in-place.png) | Chuyển đối tượng Model In-Place đã chọn thành family có thể nạp lại. Đặt tên và chọn Category, rồi đánh dấu **Duplicate** nếu muốn giữ bản gốc. |
| Family | [Create Families](create-families.png) | Tạo nhiều tệp RFA theo danh sách. Khai báo Category, kích thước, tham số và thư mục lưu cho các family cần tạo. |
| Family | [Modify Families](modify-families.png) | Tìm family theo tên, đổi tên hoặc Category rồi xem các thay đổi trong **Preview** trước khi áp dụng. |
| Selection | [Elements](elements.png) | Chọn Category rồi thêm điều kiện theo thuộc tính của đối tượng đã đặt. Chạy lại bộ lọc đã lưu trong view hiện tại hoặc toàn mô hình. |
| Selection | [Pattern](pattern.png) | Tra cứu kiểu nét, mẫu nét, mẫu tô và vật liệu. Chọn nhiều mục để đổi tên hàng loạt hoặc chọn một vật liệu để sửa **Identity Data**. |
| Detection | [Model Clash](model-clash.png) | Chọn Scope Box hoặc toàn dự án và đặt dung sai. Bấm **Scan**, chọn cặp va chạm rồi dùng **Show Pair** để tìm hai đối tượng. |
| Help | [Quick Search](quick-search.png) | Nhập câu hỏi bằng tiếng Việt hoặc tiếng Anh để tìm đúng nút trên ribbon và đọc hướng dẫn sử dụng. |
| MCP | [Start MCP Server / Stop MCP Server](mcp-connection.png) | Bật server trong Revit. Thanh trạng thái hiện Waiting for client khi đang chờ và chỉ chuyển sang Connected khi Claude Desktop hoặc Codex Desktop đã kết nối. |
| MCP | [Update](update.png) | Kiểm tra bản phát hành cho phiên bản Revit đang dùng. Bấm để kiểm tra và nạp bản tương thích. Hộp thoại cho biết tiến trình và kết quả. |
| MCP | [Information](information.png) | Xem phiên bản đang chạy. Khi có bản mới, hộp thoại chỉ cách mở bimTD → MCP → Update. |

[Thông báo của Update khi đã nạp xong](update-success.png).
