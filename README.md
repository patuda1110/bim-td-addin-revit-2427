# bimTD for Autodesk Revit

**[Tải bimTD cho Revit 2024–2027 (.exe)](https://raw.githubusercontent.com/patuda1110/bim-td-addin-revit-2427/commit-builds/bimTD-Revit-2024-2027.exe)** · [Hướng dẫn cài đặt và kết nối MCP (PDF)](docs/Huong-dan-cai-bimTD-va-ket-noi-MCP.pdf)

**Cài mới hoặc cài đè** · Tải một file EXE ở trên. Bộ cài đã có MCP và cho phép chọn nhiều phiên bản Revit cùng lúc. Mật khẩu hiện ngay dưới ô nhập.

**Đã có bimTD** · Mở Revit, chọn **bimTD → About → Update** để nhận bản mới nhất cho phiên bản Revit đang dùng.

[Bộ cài MCP riêng](https://raw.githubusercontent.com/patuda1110/bim-td-addin-revit-2427/commit-builds/bimTD-MCP-Setup.exe) · [Tải công cụ gỡ cài đặt](https://raw.githubusercontent.com/patuda1110/bim-td-addin-revit-2427/commit-builds/uninstall.exe) · [Lịch sử phát hành](https://github.com/patuda1110/bim-td-addin-revit-2427/releases)

**[Xem ảnh và cách dùng 17 lệnh trên ribbon](docs/ui/README.md)** · [Bản phát hành mới nhất](https://github.com/patuda1110/bim-td-addin-revit-2427/releases/latest)

bimTD bổ sung 17 lệnh cho Autodesk Revit. **Sheet** tạo, chỉnh sửa và xuất hàng loạt sheet và view. **Annotation** kiểm tra chú thích và ghi cao độ. **Family**, **Selection** và **Detection** hỗ trợ quản lý family, lọc đối tượng và rà soát va chạm.

![Các nút trên ribbon bimTD trong Revit](docs/ui/ribbon.png)

## Cài đặt và cập nhật

1. Đóng Revit và thoát các ứng dụng AI. Chạy `bimTD-Revit-2024-2027.exe` rồi tích một hoặc nhiều năm Revit. Bộ cài chỉ liệt kê phiên bản tương thích đã có trên máy. Bạn có thể bấm **Chọn tất cả**.
   - Chọn một thư mục gốc hoặc giữ mặc định. Bộ cài tự tạo từng thư mục con, ví dụ `Revit 2024` và `Revit 2026`.
   - Nhập mật khẩu màu cam ngay dưới ô **Mật khẩu cài đặt**. Bấm biểu tượng mắt để kiểm tra, bấm mắt gạch chéo để ẩn phần đã gõ, rồi chọn **Install**.
   - **Cài đè** sẽ thay bản bimTD cũ của năm đã chọn. Bạn không cần gỡ trước hay tìm lại thư mục cũ. Năm không tích vẫn giữ nguyên.
   - Khi cài nhiều năm, các phiên bản dùng chung máy chủ MCP tại `%LOCALAPPDATA%\bimTD\MCP\bimTD-MCP.exe`. Nếu một năm gặp lỗi, xem thông báo và thử lại riêng năm đó.

   ![Chọn nhiều năm Revit và một thư mục gốc](docs/ui/setup-multiple-years.png)

2. Trong Revit, mở **bimTD → About → Information** để xem phiên bản hiện tại. Bạn có thể tiếp tục làm việc khi có thông báo về bản mới.
3. Khi muốn cập nhật riêng phiên bản Revit đang mở, chọn **bimTD → About → Update**. Nếu bộ cài yêu cầu, mở lại Revit và ứng dụng AI. Máy đang dùng giao diện cũ có thể hiển thị **Check for Updates**. Máy chỉ có **Reload** có thể chạy bộ cài mới một lần để nhận giao diện cập nhật.

**Gỡ cài đặt** · Đóng Revit, tải và chạy [uninstall.exe](https://raw.githubusercontent.com/patuda1110/bim-td-addin-revit-2427/commit-builds/uninstall.exe), chọn năm Revit rồi bấm **Uninstall → Yes**.

**Kết nối Claude, Codex hoặc Antigravity** · Trong **bimTD → About → MCP Server**, chọn **Set Up** cạnh ứng dụng cần dùng nếu chưa hiện **Installed**. Thoát hẳn rồi mở lại ứng dụng đó. Bấm ▶ nếu server chưa chạy. Khi thấy **Connected**, hỏi “Dự án Revit nào đang mở?” để kiểm tra kết nối. Bộ cài MCP riêng dùng khi bạn cần thiết lập lại trên máy đã có bimTD.

## Giao diện các công cụ

Mở từng nhóm bên dưới để xem ảnh và các bước thao tác. Ribbon được chụp trong Revit. Các bảng dùng dữ liệu mẫu để minh họa. Ảnh Update minh họa quá trình nâng từ 0.3.73 lên 0.3.74.

Mở tên nhóm bên dưới để xem ảnh từng lệnh. Bạn có thể bấm vào ảnh để xem kích thước gốc. Ảnh các nhóm nút và thanh trạng thái được chụp trong Revit. Các cửa sổ công cụ được chụp từ giao diện WPF của bimTD với dữ liệu và số phiên bản minh họa.

<details>

<summary><strong>Sheet</strong> · Modify Sheets, Fast Sheets, Fast Views, TD Exporter</summary>

**TD Exporter** · **Selection** chỉ liệt kê sheet của dự án đang mở. Mở **Columns** khi cần xem **Size** hoặc **Revision**. TD Exporter kiểm tra khả năng in khi xuất. Chọn **Views** để tải view của chính dự án đó. Profile cũ và lịch xuất bỏ qua sheet và view liên kết. Muốn xuất bản vẽ của file liên kết, hãy mở file đó làm dự án chính rồi chạy TD Exporter.

Lọc theo **View/Sheet Set**. Bấm **Custom file name** ngay trên tiêu đề cột để đặt tên theo tham số, thêm tiền tố và hậu tố. Bấm đúp vào một ô để sửa riêng.

![Chọn bản vẽ trong TD Exporter](docs/ui/tdsheet.png)

<details>
<summary>Chọn định dạng và xem danh sách file trước khi xuất</summary>

Trong **Format**, tích các định dạng cần xuất. Bấm biểu tượng file để xem thiết lập của từng định dạng. Bạn có thể mở thiết lập DWG trong khi vẫn giữ PDF đã chọn.

**PDF** · Trong **Printer**, chọn **Revit Native** để xuất trực tiếp hoặc **PDF24** để xử lý file bằng PDF24 Creator trên máy. Khi có cả hai, PDF24 là lựa chọn mặc định cho phiên mới. TD Exporter không cài thêm máy in.

- Để tự lưu, bỏ tích **Open PDF24 Assistant**. TD Exporter tạo các trang bằng Revit, sau đó dùng PDF24 Creator để tạo PDF cuối.
- Để in qua máy in PDF24 của Windows, tích **Open PDF24 Assistant** và bấm **Print**. Hoàn tất lưu trong ứng dụng PDF24. Cách này cần dự án cho phép chỉnh sửa, cùng khổ và hướng giấy trong mỗi lệnh in. Không dùng khi đặt lịch.
- Trong **File**, chọn xuất riêng, gộp một file hoặc gộp theo tham số. Chọn **Custom file name** và **Page order** để đặt tên và sắp xếp trang. Đặt khổ giấy và chiều giấy trong **Format** hoặc **Create**.
- Với **Revit Native**, có thể chọn **Export setup** nếu dự án đã lưu thiết lập PDF. Chọn **In-session** để tự chỉnh lại.

![Các tùy chọn PDF trong TD Exporter](docs/ui/tdsheet-format.png)

**Các định dạng khác**

| Định dạng | Cách chọn |
| --- | --- |
| DWG, DXF | Chọn thiết lập có sẵn của Revit. Bật **Override setup values** để chỉnh phiên bản CAD, đơn vị, màu và hình học cho lần xuất này. |
| DGN | Chọn thiết lập hoặc file seed V8. Với view 3D, Revit có thể hỏi trước khi bỏ qua phần tử không hỗ trợ. |
| DWF, DWFx | Đặt khổ, hướng giấy, thuộc tính đối tượng, hình học phòng và chất lượng ảnh. |
| NWC | Chọn view 3D. Máy cần có bộ xuất Navisworks tương ứng với năm Revit. |
| IFC | Chọn view 3D ở file chính. Chọn **Linked files → Separate files** để xuất riêng từng link khi bộ xuất Autodesk hỗ trợ. Tuỳ chọn lưu GUID có thể ghi thay đổi vào dự án và cần xác nhận. |
| IMG, HTML | Chọn loại ảnh, kích thước hoặc mức zoom, hướng và độ phân giải. File HTML nhúng ảnh PNG. |
| XML | Chọn tài liệu hoặc đoạn XML. Bật **Choose elements** để chọn tham số, đổi tên thẻ, thêm nội dung và sắp xếp thứ tự. |

![Thiết lập IFC trong TD Exporter](docs/ui/tdsheet-ifc.png)

Trong **Create**, chọn thư mục và kiểm tra hàng đợi theo dự án. Chọn nhiều dòng rồi mở **Set paper size and orientation** để đặt khổ và hướng riêng cho PDF, DWF và DWFx. Bật **Show excluded items** để xem lý do bỏ qua. Ô tìm kiếm chỉ lọc phần xem trước. Lệnh **Create** chạy tất cả các file có trạng thái **Ready**.

- **Same folder** lưu chung. **Split by format** tách thư mục theo định dạng. **Folder options** cho phép chia tiếp theo tham số hoặc bỏ qua file đã có.
- **Combine** gộp DWF, DWFx và HTML. Tuỳ chọn gộp PDF ở tab **Format**.
- Chọn báo cáo CSV hoặc HTML để lưu kết quả kèm các cột tham số đã thêm trong **Selection**.
- **Scheduling assistant** chạy khi dự án đang được kích hoạt và Revit rảnh trong cùng phiên. Chọn ngày, giờ và các thứ khi lặp hàng tuần. Đóng TD Exporter trước giờ hẹn và giữ máy thức. Dùng chế độ tự lưu.

![Xem trước hàng đợi TD Exporter](docs/ui/tdsheet-create.png)

</details>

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

Bấm **Show Title Block** để xem tên family và type khung tên trên từng sheet. Giữ **Ctrl** để chọn từng hàng hoặc **Shift** để chọn một dải. Mở danh sách **Title Block** ở một hàng đang tô xanh và chọn loại mới. Các sheet trong vùng chọn có thay đổi sẽ tự tích **Include**. Để đổi theo những hàng đã tích **Include**, chọn loại ở phía trên và bấm **Set for Included**. Các ô đã sửa hiện chữ cam. Bấm **Apply** để xác nhận. Di chuột lên ô xám để xem lý do khóa, ví dụ sheet thiếu khung tên, có nhiều khung tên hoặc khung tên đang ghim hay nằm trong group.

![Đổi loại khung tên trên các sheet đã chọn](docs/ui/modify-title-block.png)

</details>

<details>

<summary><strong>Annotation</strong> · Tags Check, Annotation Overlaps, Auto Tag Elevation</summary>

**Tags Check** mở ở chế độ **Current Sheet**. Mở một sheet rồi bấm **Scan**. Nếu chọn **Entire Project**, bạn cần xác nhận trước khi quét. Công cụ chỉ kiểm tra tag, Material Tag và keynote trong các view đã đặt trên sheet.

- **Delete** · Giữ **Ctrl** hoặc **Shift** để chọn nhiều dòng rồi bấm biểu tượng thùng rác và xác nhận. Khi xóa tag trực tiếp trong Revit, dòng tương ứng cũng tự biến mất.
- **Reload** · Bấm mũi tên tròn cạnh thùng rác để kiểm tra lại các dòng còn trong bảng. Dùng **Scan** khi cần tìm lỗi mới hoặc đọc lại nhãn vật liệu mà Revit chỉ hiển thị trên bản vẽ.

Tag có nhiều nhãn đầy đủ giá trị sẽ không bị báo thiếu chỉ vì số dòng chữ khác nhau. Cột **Issue** cho biết lý do cần kiểm tra.

- **Blank** khi giá trị trống hoặc Revit hiện dấu `?` thay cho giá trị.
- **Incomplete label** khi nội dung có khoảng trống giữa các trường hoặc thiếu giá trị sau dấu phân cách.
- **Varies - different** khi Material Tag trỏ tới nhiều đối tượng và hiện `<varies>` do khác vật liệu. Trường hợp Revit không cung cấp đủ thông tin về mặt được gắn tag, công cụ dựa vào dấu `<varies>` trên tag có nhiều tham chiếu. Các trường hợp còn lại có dấu này được ghi là **Varies**.
- **Check leader - outside host** khi đầu mũi tên của Material Tag nằm ngoài đối tượng.

Chọn một dòng rồi bấm **Go to View** hoặc **Go to Sheet**. Dòng đang xem vẫn được tô xanh để bạn dễ theo dõi.

- **Element ID** là mã của chính tag trong dự án. Bấm vào ô rồi nhấn **Ctrl+C** hoặc nhấp phải và chọn **Copy Element ID** để lấy riêng mã số.
- **Annotation Crop** cho biết điểm đặt chữ của tag nằm ở đâu so với khung cắt chú thích của **Source View**. **Inside** gồm cả điểm trên mép khung. **Outside** màu cam chỉ điểm ngoài khung. **Not cropped** nghĩa là view không áp dụng khung cắt chú thích. **Unknown** xuất hiện khi thiếu dữ liệu. Khi quét theo view hoặc sheet, Tags Check cũng tìm tag lỗi thuộc view đó ở ngoài khung chú thích. Công cụ giữ nguyên khung cắt. Trạng thái này chỉ xét điểm đặt chữ, không xác nhận toàn bộ tag có hiển thị trong Revit.

![Giao diện Tags Check](docs/ui/empty-tags.png)

**+ Set** mở bảng tạo bộ bản vẽ. Nhập tên, chọn nơi lưu, tích các bản vẽ rồi bấm **+ Set**. Bạn vẫn có thể thao tác trong Revit khi đang chọn sheet hoặc mở **Load Set**. Dùng Ctrl hoặc Shift để chọn nhiều dòng rồi tích một ô. Tags Check chuyển sang **Sheet Set** và sẵn sàng quét.

- **This computer** lưu bộ cá nhân trên máy theo dự án. Bạn có thể cập nhật bộ cũ sau khi xác nhận.
- **Revit project** tạo bộ View/Sheet Set trong dự án. Đặt tên mới để giữ nguyên các bộ đã có. Lưu hoặc đồng bộ dự án để đồng nghiệp cùng dùng.

![Lưu bộ bản vẽ trong Tags Check](docs/ui/tags-save-set.png)

Bấm **Load Set**, chọn bộ cá nhân hoặc bộ Revit, kiểm tra các sheet đã tích rồi chọn **Use Sheets → Scan**. Để thay đổi phạm vi quét, bấm **Sheets**. Bạn có thể điều chỉnh lựa chọn trước khi quét.

![Chọn một bộ bản vẽ đã lưu bằng Load Set](docs/ui/tags-load-set.png)

![Chọn bộ bản vẽ để quét tag](docs/ui/tags-sheet-set.png)

**Annotation Overlaps** · Mặc định chọn **Current Sheet**. Chọn **Current View** nếu chỉ kiểm tra một view. **Entire Project** có thể mất nhiều thời gian. Khi bấm **Scan**, chọn **Yes** để tiếp tục hoặc **No** để quay lại. Dùng **Save Pair Set** và **Load Pair Set** để lưu và nạp lại các cặp loại chú thích trên máy. Bấm **Scan** để tìm các chú thích chồng lên nhau.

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

**Modify Families** mở ở tab **Edit**. Dùng **All Families**, **Active View** hoặc **Selected Families** để chọn phạm vi. Bấm ↻ để lấy lại dữ liệu sau khi đổi view hoặc thay đổi vùng chọn trong Revit.

![Giao diện Modify Families](docs/ui/modify-families.png)

- **Loadable Families** hiển thị từng type, kể cả type chưa đặt trong dự án khi chọn **All Families**. Đổi tên family sẽ cập nhật tất cả type của family đó. **Change Category** chỉ áp dụng khi Revit cho phép.
- **System Families**, **Model Groups** và **Assemblies** cho sửa tên type hợp lệ. Ô xám là ô bị khóa. **Model In-Place** có thêm **Convert In-Place**.

![Đổi tên type hệ thống](docs/ui/modify-family-group.png)

Chọn **Family Name** hoặc **Type Name** rồi dùng **Find Next**, **Find All**, **Replace** hoặc **Replace All**. Nút **Aa** bật tắt phân biệt hoa thường. Dùng **Selected** hoặc **All** dưới ô Prefix hay Suffix để thêm một lần vào các hàng được chọn hoặc đang hiển thị. Có thể nhấp đúp vào ô để sửa trực tiếp. **Undo** hoàn tác lần sửa gần nhất. **Apply** ghi tất cả thay đổi, kể cả những hàng đang bị lọc. Menu **Export** trong tab này hỗ trợ Excel và CSV. Khi nhập lại Excel, giữ nguyên các cột ID, Category và dùng cùng tên family cho mọi type của nó.

![Đổi tên hàng loạt](docs/ui/modify-family-rename.png)

- **Export** và **Import** dùng chung thư mục thư viện. Trong **Preferences**, thêm thư mục và chọn số cấp thư mục con. Chọn category hoặc family để lưu file RFA. Mỗi file chứa cả family. Khi xuất đè, mặc định giữ tối đa 10 bản trong **zBackup**. Chỉ bật **Delete backup families** nếu muốn xóa bản sao lưu của file được thay thế. Khi có bản Revit mới hơn, giữ file **.bimtd-name** bên cạnh bản sao theo năm. Qua **Import**, chọn thư mục, tick file cần nạp và xác nhận.
- **Worksets** dành cho dự án đã bật Worksharing. Chọn phạm vi, lọc theo category hoặc quy tắc, chọn workset rồi kiểm tra số đối tượng trước khi **Apply**. **Manage Workset** mở công cụ gốc của Revit. Bấm **Refresh** sau khi thay đổi workset. Có thể lưu và mở quy tắc dạng JSON của bimTD.
- **Health** kiểm tra từng family loadable có thể chỉnh sửa. Bấm **Run Health Check** rồi chọn trạng thái để đọc cảnh báo. **Cancel** giữ kết quả đã kiểm tra. Dùng **Export to Excel** để lưu báo cáo. Hãy lưu dự án trước khi chạy trên Revit 2027.

| Xuất family ra thư viện | Nạp family từ thư viện |
| --- | --- |
| ![Tab Export](docs/ui/families-export.png) | ![Tab Import](docs/ui/families-import.png) |

| Quản lý workset | Kiểm tra family |
| --- | --- |
| ![Tab Worksets](docs/ui/families-worksets.png) | ![Tab Health](docs/ui/families-health.png) |

</details>

<details>

<summary><strong>Selection</strong> · Elements, Pattern</summary>

**Elements** · Chọn Category rồi thêm điều kiện theo thuộc tính của đối tượng đã đặt. Mỗi thuộc tính chỉ cần chọn một lần trong bộ lọc. Bảng Available hiển thị Category, Name và Element ID. Với Section Box, Name hiển thị tên view 3D chứa hộp khi Revit cung cấp liên kết. Chọn một hàng để định vị đối tượng trong mô hình. Chạy lại bộ lọc đã lưu trong view hiện tại hoặc toàn mô hình.

![Các bộ lọc đã lưu trong Elements](docs/ui/elements-browser.png)

![Chỉnh điều kiện lọc đối tượng](docs/ui/elements.png)

**Pattern** · Tra cứu kiểu nét, mẫu nét, mẫu tô và vật liệu. Cột **Status** cho biết mục nào đang dùng. Bạn có thể chọn tất cả các dòng đang hiển thị hoặc bỏ chọn. Nếu có mục đang dùng trong nhóm cần xóa, bimTD sẽ báo và giữ lại cả nhóm. Chọn nhiều mục để đổi tên hàng loạt hoặc chọn một vật liệu để sửa **Identity Data**.

![Trạng thái sử dụng trong Pattern](docs/ui/pattern.png)

![Xem trước khi đổi tên nhiều mục](docs/ui/pattern-rename.png)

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

Trong **Quick Search**, bấm **New Feedback**, nhập góp ý rồi bấm **Send Feedback**. Góp ý được lưu trên máy này. Bấm **Open Feedback Folder** để xem lại. Mật khẩu được che khi mở hộp thoại. Bấm biểu tượng mắt để xem hoặc ẩn nội dung đang nhập. Nếu nhập sai, hãy nhập lại từ đầu.

![Gửi góp ý trong Quick Search](docs/ui/feedback.png)

![Hộp thoại mở thư mục Feedback với nút hiện mật khẩu](docs/ui/feedback-password.png)

</details>

<details>

<summary><strong>About</strong> · MCP Server, Update, Information</summary>

**MCP Server** · Bấm ▶ để bật hoặc ■ để tắt server. **Installed** cho biết đã có cấu hình, **Connected** cho biết ứng dụng đang kết nối. Dòng bên dưới liệt kê các phiên Desktop, CLI và VS Code. Bạn có thể mở bảng này trong khi gửi lệnh tới Revit. Cấu hình thủ công dùng đường dẫn tới **bimTD-MCP.exe** và để trống đối số. Với Claude Code, chọn cùng file EXE trong cấu hình MCP riêng của CLI. Thanh trạng thái cạnh phiên bản Revit sẽ báo khi có phiên bản bimTD mới. Để cập nhật, vào **bimTD → About → Update**.

![Giao diện MCP Server](docs/ui/mcp-server.png)

![Biểu tượng Start và Stop trên nền sáng và tối](docs/ui/mcp-server-icons.png)

![Trạng thái kết nối MCP](docs/ui/mcp-connection.png)

**Update** · Tìm và nạp bản cập nhật tương thích với phiên bản Revit đang dùng. Hộp thoại cho biết tiến trình và kết quả.

![Giao diện Update đang nạp phiên bản mới](docs/ui/update.png)

![Thông báo sau khi nạp thành công](docs/ui/update-success.png)

**Information** · Xem phiên bản đang chạy. Khi có bản mới, hộp thoại chỉ cách mở bimTD → About → Update.

![Giao diện Information](docs/ui/information.png)

</details>

## Mã nguồn và bản phát hành

- `src/Addin` chứa giao diện và lệnh Revit. `src/Loader` nạp đúng engine theo năm và runtime. `src/Core` và `server` chứa cầu nối MCP.
- `scripts` chứa công cụ build, xuất gói, ký và phát hành. `installer` chứa mã nguồn bộ cài Windows. `tests` chứa các kiểm thử.
- Mỗi bản phát hành từ khi nhập mã nguồn vào kho có tag trỏ tới commit đã dùng. Trong Assets, chọn file EXE để cài đặt.

## Build và kiểm tra trên Windows

Dùng Windows PowerShell 5.1, .NET Framework 4.8 Developer Pack, .NET SDK phù hợp và Revit API đúng năm. Chạy `scripts/Build.ps1` với `-Year`, `-Runtime`, `-RevitPath` trỏ tới thư mục chứa RevitAPI.dll và RevitAPIUI.dll tương ứng. Các biến thể dùng cho bộ cài là 2024/net48, 2025 và 2026/net8.0-windows hoặc net10.0-windows, và 2027/net10.0-windows.

Chạy `npm test` với Node.js và Python 3. Có thể đặt biến `PYTHON` trỏ đến python.exe. Trên máy build, đặt Node.js Windows x64 26.2.0 và tệp LICENSE vào thư mục SeaNode của BuildTools. Chạy `scripts/Build-McpServer.ps1` để tạo EXE, rồi chạy `scripts/Complete-ProductRelease.ps1 -PrepareOnly` cho bộ cài đầy đủ. Máy người dùng không cần cài Node.js. Đọc giấy phép đi kèm bằng `bimTD-MCP.exe --license`. Nếu cần chỉ mục API cục bộ, dùng `scripts/build_api_index.py --help` với tài liệu XML Autodesk đã cài.

## Phát hành từ máy nhà

Trên máy nhà, mỗi add-in có hai thư mục con tại `D:\REVIT ADDIN\<tên add-in>`. Với bimTD, `bimTD 26` chứa bộ cài, file gỡ `uninstall.exe` và hướng dẫn PDF để gửi người dùng. Thư mục `bimTD Publish` chứa công cụ và tệp dùng để phát hành lên GitHub.

Máy phát hành lưu quyền của tài khoản **patuda1110** trong Git Credential Manager của Windows. Lần thiết lập đầu, chạy `scripts/Publish-GitHubRelease.ps1 -Login` và xác nhận tài khoản trong trình duyệt. Các máy sử dụng add-in chỉ cần truy cập Internet.

Khi mã sản phẩm thay đổi, chạy `scripts/Get-ProductVersion.ps1` rồi commit tệp phiên bản cùng các thay đổi đã kiểm tra trên nhánh `main`. Các bước build, kiểm thử và commit thực hiện trên máy nhà.

Sau mỗi cập nhật tính năng, chạy `scripts/Complete-ProductRelease.ps1 -CommitUpdate` từ commit trên `main`. Lệnh build, kiểm thử và ký gói rồi đẩy mã nguồn cùng bản build lên hai nhánh `main` và `commit-builds` trong cùng một lần. Chỉ tạo GitHub Release khi chủ dự án yêu cầu **Release**.

Máy công ty đã dùng bộ cài từ phiên bản 0.3.25 chỉ cần bấm **bimTD → About → Update**. Nút tải bản build đã kiểm thử của commit mới nhất có thay đổi sản phẩm. Nếu bản cập nhật thay cả loader hoặc MCP, hãy mở lại Revit và Claude Desktop khi thấy thông báo. Máy dùng bản cũ hơn có thể chạy bộ cài mới một lần và tích tất cả các năm Revit đang sử dụng.

Máy phát hành dùng `%LOCALAPPDATA%\BIM TD\BuildTools` cho các thư mục `References\<năm>`, `NuGetCache` và `PortableNode`. Có thể truyền đường dẫn khác bằng `-BuildTools`. Bộ cài và chữ ký đã kiểm tra được lưu theo commit để tiếp tục khi kết nối mạng trở lại.
