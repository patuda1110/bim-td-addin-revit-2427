# bimTD for Autodesk Revit

**Kết nối Claude Desktop hoặc Codex Desktop** · Mở **bimTD → MCP → MCP Server**. Bảng hiển thị trạng thái riêng cho Claude Desktop và Codex Desktop. Bấm **Set Up** bên cạnh ứng dụng bạn dùng. **Installed** nghĩa là cấu hình đã đúng cho bản bimTD này. Sau khi cài, **File locations** hiển thị đường dẫn MCP server và file cấu hình của ứng dụng. Bạn có thể mở lại mục này để sao chép đường dẫn. bimTD tự tìm server trong thư mục cài trên máy đó, ghi cấu hình và khởi động server trong Revit. Thoát hẳn và mở lại ứng dụng đã chọn, rồi hỏi **“Dự án Revit nào đang mở?”**. Nếu đổi thư mục cài hoặc đổi năm Revit, bấm **Update setup** trong phiên bản muốn dùng.


[Bộ cài bimTD mới nhất cho Revit 2024–2027](https://raw.githubusercontent.com/patuda1110/bim-td-addin-revit-2427/commit-builds/bimTD-Revit-2024-2027.exe) · [Hướng dẫn cài đặt và kết nối MCP (PDF)](docs/Huong-dan-cai-bimTD-va-ket-noi-MCP.pdf) · [Các phiên bản đã phát hành](https://github.com/patuda1110/bim-td-addin-revit-2427/releases)

bimTD bổ sung 16 lệnh cho Autodesk Revit. **Sheet** tạo hàng loạt sheet và view. **Annotation** kiểm tra chú thích và ghi cao độ. **Family**, **Selection** và **Detection** hỗ trợ quản lý family, lọc đối tượng và rà soát va chạm.

![Các nút trên ribbon bimTD trong Revit](docs/ui/ribbon.png)

## Cài đặt và cập nhật

1. Đóng Revit, thoát Claude Desktop bằng **Quit**, chạy `bimTD-Revit-2024-2027.exe`, chọn đúng năm Revit và bấm **Install**. Máy đã có bimTD có thể cài đè bằng cùng file này. Bạn có thể giữ thư mục mặc định, kể cả khi lần trước cài ở chỗ khác.
2. Trong Revit, mở **bimTD → MCP → Information** để xem phiên bản hiện tại. Bạn có thể tiếp tục làm việc khi có thông báo về bản mới.
3. Khi muốn nạp bản mới, chọn **bimTD → MCP → Update**. Máy đang dùng giao diện cũ có thể hiển thị **Check for Updates**. Máy chỉ có **Reload** có thể chạy bộ cài mới một lần để nhận giao diện cập nhật.

Để gỡ, đóng Revit, chạy `uninstall.exe`, chọn năm Revit rồi bấm **Uninstall → Yes**.

## Giao diện các công cụ

Mở tên nhóm bên dưới để xem ảnh từng lệnh. Bạn có thể bấm vào ảnh để xem kích thước gốc. Ảnh các nhóm nút và thanh trạng thái được chụp trong Revit. Các cửa sổ công cụ được chụp từ giao diện WPF của bimTD với dữ liệu và số phiên bản minh họa.

<details>

<summary><strong>Sheet</strong> · Modify Sheets, Fast Sheets, Fast Views</summary>

**Fast Sheets** · Nhập hoặc dán tên và số hiệu sheet, chọn khung tên rồi xem trước danh sách để tạo nhiều sheet cùng lúc.

![Giao diện Fast Sheets](docs/ui/fast-sheets.png)

**Fast Views** · Chọn view nguồn, đặt tên các bản sao và chọn chế độ nhân bản. Gõ tên để tìm Scope Box hoặc giá trị parameter. Khi bật **Place on Sheet**, mỗi viewport được đặt ở tâm khung tên. Nếu chọn cùng một sheet cho nhiều view, các viewport sẽ chồng lên nhau tại tâm đó.

![Giao diện Fast Views](docs/ui/fast-views.png)

**Modify Sheets** · Trong **Export Sheets to Excel**, tick các parameter cần xuất, kéo tiêu đề cột vào vị trí mong muốn và chọn **Group by** / **Then by**. Bạn có thể nhóm theo cả parameter chưa tick. Chỉ tick khi muốn xuất thêm cột đó. Tick ngay cạnh tiêu đề **No.** để xuất số thứ tự đang thấy trong preview sang Excel. Mặc định ô này bỏ trống. Dòng tiêu đề nhóm không được đánh số. Preview hiển thị đường dẫn nhóm trên một dòng. Excel giữ đúng thứ tự cột và từng cấp nhóm.

Trong **Modify Sheet**, bạn sẽ thấy tổng số sheet. Bấm **+ Parameter** ở góc trái dưới và chọn **Sheet Number**, **Sheet Name** hoặc tham số khác như **Drawn By**. Mỗi tham số có hai cột **Current** và **New** để đối chiếu. Bấm biểu tượng thùng rác cuối dòng quy tắc để bỏ hai cột và các chỉnh sửa đang chờ của riêng tham số đó. Ngay dưới dòng **Sheet Number**, chọn **Renumber Specified Sheets** cho các sheet đã tick hoặc **Renumber All Sheets** cho toàn bộ danh sách. Nhập số bắt đầu như `ARC 009` hoặc `zz` rồi xem kết quả ở **New Sheet Number** trước khi bấm **Apply**. Tick **Show viewports** để xem số thứ tự, detail number và tên view trong từng sheet. Ctrl chọn các hàng rời nhau, Shift chọn một dải. Bấm một ô tick để áp dụng cho các hàng đang chọn.

![Chọn thao tác với sheet](docs/ui/modify-sheets-actions.png)

![Xuất danh sách sheet](docs/ui/modify-sheets.png)

![Chọn tham số cần sửa](docs/ui/modify-sheet-start.png)

![So sánh và sửa nhiều sheet](docs/ui/rename-sheets.png)

Để đổi khung tên hàng loạt, bấm **+ Title Block**. Tick **Include**, tìm loại khung tên ở phía trên rồi bấm **Set for Included**. Bạn có thể chỉnh lại từng dòng ở **New Title Block**. Đối chiếu với **Current Title Block** rồi bấm **Apply**. bimTD giữ nguyên các sheet thiếu khung tên, có nhiều khung tên hoặc có khung tên bị ghim hay thuộc group. Di chuột lên ô xám để xem lý do.

![Đổi loại khung tên trên các sheet đã chọn](docs/ui/modify-title-block.png)

</details>

<details>

<summary><strong>Annotation</strong> · Empty Tags, Annotation Overlaps, Auto Tag Elevation</summary>

**Empty Tags** · Quét tag và keynote bị trống hoặc hiển thị dấu hỏi. Chọn một kết quả để mở view hoặc sheet chứa nó.

![Giao diện Empty Tags](docs/ui/empty-tags.png)

**Annotation Overlaps** · Chọn phạm vi và cặp loại chú thích cần kiểm tra. Bấm **Scan** để tìm các chú thích chồng lên nhau.

![Giao diện Annotation Overlaps](docs/ui/annotation-overlaps.png)

**Auto Tag Elevation** · Chọn kiểu ghi cao độ cho sàn và trần, phía đặt nhãn và khoảng cách. Đánh dấu các view cần ghi rồi bấm **Apply**.

![Giao diện Auto Tag Elevation](docs/ui/auto-tag-elevation.png)

</details>

<details>

<summary><strong>Family</strong> · Convert In-Place, Create Families, Modify Families</summary>

**Convert In-Place** · Chuyển đối tượng Model In-Place đã chọn thành family có thể nạp lại. Đặt tên và chọn Category, rồi đánh dấu **Duplicate** nếu muốn giữ bản gốc.

![Giao diện Convert In-Place](docs/ui/convert-in-place.png)

**Create Families** · Tạo nhiều tệp RFA theo danh sách. Khai báo Category, kích thước, tham số và thư mục lưu cho các family cần tạo.

![Giao diện Create Families](docs/ui/create-families.png)

**Modify Families** · Chọn nhóm và phạm vi **All Families**, **Active View** hoặc **Selection**. Phạm vi dựa trên view hoặc các đối tượng đang chọn lúc bấm **Continue**. Bấm **Change...** để chọn lại.

- **Loadable Families** cho phép chọn **Family Name** hoặc **Type Name**. Phạm vi toàn dự án bao gồm cả family chưa đặt. Chọn **Family Name** để đổi Category nếu Revit cho phép.
- **System Families** chỉ sửa **Type Name**. Tên family hệ thống do Revit quản lý.
- **Model In-Place** hỗ trợ đổi tên và **Convert In-Place**.

![Chọn nhóm family và phạm vi](docs/ui/modify-family-group.png)

Lọc theo **Categories** hoặc nhập từ khóa. Chọn các hàng cần sửa rồi bấm **Rename**. Khi chưa chọn hàng, **Rename All** áp dụng cho các hàng đang hiển thị được phép sửa. **Preview** bên phải vẫn giữ các thay đổi đã soạn khi đổi bộ lọc. Kiểm tra toàn bộ danh sách trước khi bấm **Apply** vì đổi tên sẽ ảnh hưởng mọi instance dùng family hoặc type đó trong dự án.

![Giao diện Modify Families](docs/ui/modify-families.png)

Trong **Rename**, dùng **Find Next** hoặc **Find All** để tìm. **Match case** phân biệt chữ hoa và chữ thường. **Replace Next** thay từng tên, còn **Preview All** áp dụng quy tắc cho toàn bộ danh sách trong hộp thoại. Tiền tố và hậu tố đã có sẽ được giữ một lần. Bạn cũng có thể sửa trực tiếp ô **New Name**, hoàn tác quy tắc vừa thử bằng **Undo** rồi bấm **Apply** để đưa kết quả về bảng xem trước.

![Đổi tên type hàng loạt](docs/ui/modify-family-rename.png)

</details>

<details>

<summary><strong>Selection</strong> · Elements, Pattern</summary>

**Elements** · Chọn Category rồi thêm điều kiện theo thuộc tính của đối tượng đã đặt. Mỗi thuộc tính chỉ cần chọn một lần trong bộ lọc. Bảng Available hiển thị Category, Name và Element ID. Với Section Box, Name hiển thị tên view 3D chứa hộp khi Revit cung cấp liên kết. Chọn một hàng để định vị đối tượng trong mô hình. Chạy lại bộ lọc đã lưu trong view hiện tại hoặc toàn mô hình.

![Giao diện Elements](docs/ui/elements.png)

**Pattern** · Tra cứu kiểu nét, mẫu nét, mẫu tô và vật liệu. Chọn nhiều mục để đổi tên hàng loạt hoặc chọn một vật liệu để sửa **Identity Data**.

![Giao diện Pattern](docs/ui/pattern.png)

</details>

<details>

<summary><strong>Detection</strong> · Model Clash</summary>

**Model Clash** · Chọn Scope Box hoặc toàn dự án và đặt dung sai. Bấm **Scan**, chọn cặp va chạm rồi dùng **Show Pair** để tìm hai đối tượng.

![Giao diện Model Clash](docs/ui/model-clash.png)

</details>

<details>

<summary><strong>Help</strong> · Quick Search</summary>

**Quick Search** · Nhập câu hỏi bằng tiếng Việt hoặc tiếng Anh để tìm đúng nút trên ribbon và đọc hướng dẫn sử dụng.

![Giao diện Quick Search](docs/ui/quick-search.png)

</details>

<details>

<summary><strong>MCP</strong> · MCP Server, Update, Information</summary>

**MCP Server** · Mở bảng để xem thiết lập của từng ứng dụng, hoặc chọn **Start Server** / **Stop Server**. Thanh trạng thái Revit hiện **Connected** khi ứng dụng đã kết nối.

![Giao diện MCP Server](docs/ui/mcp-server.png)

![Biểu tượng Start và Stop trên nền sáng và tối](docs/ui/mcp-server-icons.png)

![Trạng thái kết nối MCP](docs/ui/mcp-connection.png)

**Update** · Tìm và nạp bản cập nhật tương thích với phiên bản Revit đang dùng. Hộp thoại cho biết tiến trình và kết quả.

![Giao diện Update đang nạp phiên bản mới](docs/ui/update.png)

![Thông báo sau khi nạp thành công](docs/ui/update-success.png)

**Information** · Xem phiên bản đang chạy. Khi có bản mới, hộp thoại chỉ cách mở bimTD → MCP → Update.

![Giao diện Information](docs/ui/information.png)

</details>

## Mã nguồn và bản phát hành

- `src/Addin` chứa giao diện và lệnh Revit. `src/Loader` nạp đúng engine theo năm và runtime. `src/Core` và `server` chứa cầu nối MCP.
- `scripts` chứa công cụ build, xuất gói, ký và phát hành. `installer` chứa mã nguồn bộ cài Windows. `tests` chứa các kiểm thử.
- Mỗi bản phát hành từ khi nhập mã nguồn vào kho có tag trỏ tới commit đã dùng. Trong Assets, chọn file EXE để cài đặt.

## Build và kiểm tra trên Windows

Dùng Windows PowerShell 5.1, .NET Framework 4.8 Developer Pack, .NET SDK phù hợp và Revit API đúng năm. Chạy `scripts/Build.ps1` với `-Year`, `-Runtime`, `-RevitPath` trỏ tới thư mục chứa RevitAPI.dll và RevitAPIUI.dll tương ứng. Các biến thể dùng cho bộ cài là 2024/net48, 2025 và 2026/net8.0-windows hoặc net10.0-windows, và 2027/net10.0-windows.

Chạy `npm test` với Node.js và Python 3. Có thể đặt biến `PYTHON` trỏ đến python.exe. Để đóng gói bộ cài đầy đủ, đặt `node.exe` Windows x64 và `LICENSE` của Node.js vào thư mục `PortableNode` ở gốc checkout, build đủ sáu biến thể, rồi chạy `installer/Pack-MultiSetup.ps1` và `installer/Verify-MultiSetup.ps1`. Bản phân phối này dùng Node.js v24.22.3. Nếu cần chỉ mục API cục bộ, dùng `scripts/build_api_index.py --help` với tài liệu XML Autodesk đã cài.

## Phát hành từ máy nhà

Trên máy nhà, mỗi add-in có hai thư mục con tại `D:\REVIT ADDIN\<tên add-in>`. Với bimTD, `bimTD 26` chứa bộ cài, file gỡ `uninstall.exe` và hướng dẫn PDF để gửi người dùng. Thư mục `bimTD Publish` chứa công cụ và tệp dùng để phát hành lên GitHub.

Máy phát hành lưu quyền của tài khoản **patuda1110** trong Git Credential Manager của Windows. Lần thiết lập đầu, chạy `scripts/Publish-GitHubRelease.ps1 -Login` và xác nhận tài khoản trong trình duyệt. Các máy sử dụng add-in chỉ cần truy cập Internet.

Khi mã sản phẩm thay đổi, chạy `scripts/Get-ProductVersion.ps1` rồi commit tệp phiên bản cùng các thay đổi đã kiểm tra trên nhánh `main`. Các bước build, kiểm thử và commit thực hiện trên máy nhà.

Sau mỗi cập nhật tính năng, chạy `scripts/Complete-ProductRelease.ps1 -CommitUpdate` từ commit trên `main`. Lệnh build, kiểm thử và ký gói rồi đẩy mã nguồn cùng bản build lên hai nhánh `main` và `commit-builds` trong cùng một lần. Chỉ tạo GitHub Release khi chủ dự án yêu cầu **Release**.

Máy công ty đã dùng bộ cài từ phiên bản 0.3.25 chỉ cần bấm **bimTD → MCP → Update**. Nút tải bản build đã kiểm thử của commit mới nhất có thay đổi sản phẩm. Nếu bản cập nhật thay cả loader hoặc MCP, hãy mở lại Revit và Claude Desktop khi thấy thông báo. Máy dùng bản cũ hơn cần chạy bộ cài mới một lần cho mỗi năm Revit đang sử dụng.

Máy phát hành dùng `%LOCALAPPDATA%\BIM TD\BuildTools` cho các thư mục `References\<năm>`, `NuGetCache` và `PortableNode`. Có thể truyền đường dẫn khác bằng `-BuildTools`. Bộ cài và chữ ký đã kiểm tra được lưu theo commit để tiếp tục khi kết nối mạng trở lại.
