# Đóng Gói bimTD Để Cài Sang Máy Khác

## Phạm vi

Gói độc lập dùng cùng engine/loader bimTD nhưng không kèm MCP server, Node.js, Codex hay mã nguồn. Các nút thực thi trực tiếp trong Revit không cần kết nối AI. Những chức năng chỉ có qua MCP vẫn cần gói có MCP. Hướng dẫn bên dưới dùng script PowerShell kèm theo gói xuất riêng cho từng năm Revit. Để cài bản phân phối 2024–2027 bằng EXE, xem [hướng dẫn cài bimTD và kết nối MCP](Huong-dan-cai-bimTD-va-ket-noi-MCP.pdf).

Chỉ phân phối bản build đúng năm và runtime Revit đã kiểm chứng. Ví dụ bên dưới xuất gói riêng cho Revit 2023/net48. Các năm và runtime trong bộ cài EXE được liệt kê trong [bảng tương thích](compatibility.md). Không chép DLL Autodesk vào gói.

## Chuẩn bị tại máy phát triển

1. Build đầy đủ engine và loader bằng `scripts/Build.ps1 -Year 2023` (không dùng EngineOnly cho lần đầu chuyển sang định dạng gói này).
2. Khi chưa muốn cập nhật bản đang dùng, thực hiện build trong bản sao dự án tạm: Build.ps1 cập nhật build-info ngay khi build xong. Không Install/Reload vào Revit hiện tại.
3. Chạy test rồi dùng `scripts/Export-Package.ps1 -Year 2023 -Destination '<thư mục mới>'` tại bản đã build.
4. Nếu có nhiều runtime cho một năm, truyền thêm `-Runtime` đúng bản cập nhật Revit đích.
5. Muốn dùng MCP thì thêm `-IncludeMcp`; server, package.json và data (nếu có) sẽ được kèm theo.

Export kiểm tra năm/runtime, phiên bản định dạng gói, SHA-256, định danh assembly và giới hạn đường dẫn. Build dùng loader cũ bị từ chối để tránh xuất ra gói thiếu server mà loader không nhận được. EngineOnly giữ nguyên mức hỗ trợ đóng gói của loader cũ. Thư mục đích phải chưa tồn tại; script không ghi đè gói đã xuất.

## Cấu trúc gói độc lập

```text
BIMTD-2023/
  BIMTD.package.json
  INSTALL.txt
  scripts/
    Install.ps1
    Uninstall.ps1
  bin/2023/net48/
    build-info.json
    revisions/<hash>/<engine>.dll
    loader/<hash>/BimTd.Loader.dll
```

Export không sao chép runtime, token, cấu hình Codex của máy phát triển, backups, log, source, các revision cũ hay thư viện Autodesk. Giữ nguyên toàn bộ thư mục xuất ra khi chuyển máy; có thể nén thư mục đó để vận chuyển.

## Cài tại máy nhận

1. Có Revit đúng năm/runtime, không cần cài SDK để dùng gói đã build.
2. Giải nén/chép vào một vị trí cố định mà người dùng Windows có quyền ghi, ví dụ thư mục BIMTD trong LocalAppData. Không chạy trực tiếp trong file ZIP.
3. Đóng Revit, mở PowerShell trong thư mục gói và chạy:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Install.ps1 -Year 2023 -WhatIf
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Install.ps1 -Year 2023
```

4. Mở Revit, chấp nhận nạp bimTD nếu được hỏi. Kiểm tra Information và các nút trực tiếp trên máy đích.

Script đăng ký manifest cho tài khoản Windows đang chạy và tạo backup tại thư mục gói. Không cần quyền admin nếu thư mục gói và profile thuộc quyền người dùng. Không di chuyển gói sau khi đã cài; nếu đổi chỗ thì đóng Revit và chạy lại Install tại vị trí mới.

Gói độc lập giữ cột MCP theo giao diện hiện có. Connect MCP từ chối bật kết nối và giải thích gói không có MCP. Mặc định không có TCP listener; không cần bấm Connect để dùng nút trực tiếp. Gói có MCP cần Node.js >=22 để chạy server; chỉ thêm `-ConfigureCodex` khi có Codex CLI và muốn đăng ký kết nối đó.

Để gỡ đăng ký, đóng Revit rồi chạy:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Uninstall.ps1 -Year 2023
```

Script gỡ giữ lại thư mục gói, backup và dữ liệu. Với gói có MCP, `-RemoveCodex` là tùy chọn riêng.

## Kiểm chứng thay đổi ngày 2026-11-25

Engine và loader đã được biên dịch bằng API Revit 2023 trong bản sao tạm. Bộ Node tests, gồm cài/gỡ bằng APPDATA tạm với PATH không có Node/Codex, gói sạch, gói có MCP, checksum sai, đường dẫn vượt thư mục và nhận diện root bằng helper C# đã biên dịch, được chạy tại bản sao đó. Chưa Install/Reload vào Revit thật và chưa kiểm chứng trên máy đích thứ hai. DLL/build-info của bản dự án đang dùng được giữ nguyên.
