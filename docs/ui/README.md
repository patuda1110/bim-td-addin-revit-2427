# 17 công cụ trong tab bimTD

[Hướng dẫn sử dụng](../../README.md) · [Tải bộ cài](https://raw.githubusercontent.com/patuda1110/bim-td-addin-revit-2427/commit-builds/bimTD-Revit-2024-2027.exe) · [Hướng dẫn cài đặt và kết nối MCP (PDF)](../Huong-dan-cai-bimTD-va-ket-noi-MCP.pdf)

![Ribbon bimTD với 17 lệnh trong 7 nhóm](ribbon.png)

Các nút dưới đây theo thứ tự từ trái sang phải trên ribbon. Bấm tên công cụ để xem ảnh chính hoặc chọn từng thao tác để xem cửa sổ tương ứng. Ảnh ribbon được chụp trong Revit. Các bảng minh họa dùng dữ liệu mẫu.

## Sheet

| Công cụ | Thao tác | Ảnh chi tiết |
| --- | --- | --- |
| [Modify Sheets](modify-sheets-actions.png) | Xuất danh sách bản vẽ hoặc chọn tham số để sửa hàng loạt. | [Xuất Excel](modify-sheets.png) · [Chọn tham số](modify-sheet-start.png) · [So sánh giá trị](rename-sheets.png) · [Đổi khung tên](modify-title-block.png) |
| [Fast Sheets](fast-sheets.png) | Dán tên, số hiệu và chọn khung tên cho nhiều sheet. | Xem **Preview** trước khi tạo. |
| [Fast Views](fast-views.png) | Chọn view gốc, đặt tên bản sao và chọn sheet đích. | Tích **Place on Sheet** để chọn sheet. |
| [TD Exporter](tdsheet.png) | Chọn bản vẽ, định dạng và nơi lưu file. | [In PDF](tdsheet-format.png) · [Thiết lập IFC](tdsheet-ifc.png) · [Hàng đợi xuất file](tdsheet-create.png) |

## Annotation

| Công cụ | Cách dùng |
| --- | --- |
| [Tags Check](empty-tags.png) | Mở sheet rồi bấm **Scan**. Có thể [tạo bộ bản vẽ](tags-save-set.png), [mở bộ đã lưu](tags-load-set.png) và [quét theo bộ](tags-sheet-set.png). |
| [Annotation Overlaps](annotation-overlaps.png) | Chọn phạm vi và cặp loại chú thích cần kiểm tra. Bấm **Scan** để tìm các vị trí chồng chữ. |
| [Auto Tag Elevation](auto-tag-elevation.png) | Chọn kiểu cao độ trần và sàn, phía đặt nhãn và các view cần ghi cao độ. |

## Family

| Công cụ | Cách dùng |
| --- | --- |
| [Convert In-Place](convert-in-place.png) | Chọn Model In-Place và kiểm tra thông tin trước khi chuyển thành family. |
| [Create Families](create-families.png) | Khai báo kích thước, tham số và thư mục đích để tạo file RFA. |
| [Modify Families](modify-families.png) | Chọn phạm vi và nhóm đối tượng. Xem cách [chọn nhóm](modify-family-group.png) và [đổi tên](modify-family-rename.png). |

**Năm tab của Modify Families** · [Export](families-export.png) · [Import](families-import.png) · [Edit](modify-families.png) · [Worksets](families-worksets.png) · [Health](families-health.png)

## Selection

| Công cụ | Cách dùng |
| --- | --- |
| [Elements](elements-browser.png) | Chạy bộ lọc đã lưu hoặc [chọn Category và đặt điều kiện](elements.png). Chọn hàng kết quả để định vị đối tượng. |
| [Pattern](pattern.png) | Xem trạng thái sử dụng của nét, mẫu tô và vật liệu. [Xem trước tên mới](pattern-rename.png) trước khi bấm **Apply**. |

## Detection và Help

| Công cụ | Cách dùng |
| --- | --- |
| [Model Clash](model-clash.png) | Đặt phạm vi và dung sai, bấm **Scan** để tìm va chạm. |
| [Quick Search](quick-search.png) | Tìm lệnh theo câu hỏi, [gửi góp ý](feedback.png) hoặc [mở thư mục góp ý](feedback-password.png). |

## About

| Công cụ | Cách dùng |
| --- | --- |
| [MCP Server](mcp-server.png) | Bấm **Set Up** cho ứng dụng cần kết nối. Dùng [nút tam giác hoặc hình vuông](mcp-server-icons.png) để bật hoặc dừng server. **Connected** cho biết ứng dụng đã kết nối. |
| [Update](update.png) | Cập nhật năm Revit đang dùng. Kiểm tra [thông báo sau khi cập nhật](update-success.png). |
| [Information](information.png) | Xem phiên bản hiện tại và thông báo khi có bản mới. |

Ảnh dưới minh họa trạng thái trước khi cập nhật từ 0.3.73 lên 0.3.74.

![Trạng thái MCP và phiên bản Revit, bimTD](mcp-connection.png)

## Cài đặt

Chọn một hoặc nhiều phiên bản Revit. Nhập mật khẩu được ghi dưới ô nhập. Bấm biểu tượng mắt để xem hoặc ẩn nội dung đang gõ rồi bấm **Install**.

![Bộ cài có nút mắt và ô chọn phiên bản Revit](setup-multiple-years.png)
