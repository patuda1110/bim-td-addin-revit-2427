# BIM TD for Autodesk Revit

[Bộ cài BIM TD cho Revit 2024–2027](https://github.com/patuda1110/bim-td-addin-revit-2427/releases/latest/download/Cai-BTD-Revit-2024-2027.exe) · [Các phiên bản đã phát hành](https://github.com/patuda1110/bim-td-addin-revit-2427/releases)

Bộ cài Windows gồm các công cụ Sheet, Annotation, Family, Selection, Detection, Help và cầu nối MCP. Nếu cài lần đầu hoặc trên ribbon vẫn còn nút **Reload**, đóng Revit và chạy bộ cài mới nhất một lần. Sau đó mở **BIM TD → MCP → Check for Updates**. Công cụ tự kiểm tra kho phát hành chính thức. Khi có bản mới, bấm **Apply Update** để nạp ngay trong Revit. Máy nhận bản cập nhật không cần token GitHub.

## Mã nguồn và bản phát hành

- `src/Addin` chứa giao diện và lệnh Revit. `src/Loader` nạp đúng engine theo năm và runtime. `src/Core` và `server` chứa cầu nối MCP.
- `scripts` chứa công cụ build, xuất gói, ký và phát hành. `installer` chứa mã nguồn bộ cài Windows. `tests` chứa các kiểm thử.
- Mỗi bản phát hành từ khi nhập mã nguồn vào kho có tag trỏ tới commit đã dùng. Trong Assets, chọn file EXE để cài đặt. Các DLL và `latest.json` phục vụ nút cập nhật trong Revit.

## Build và kiểm tra trên Windows

Dùng Windows PowerShell 5.1, .NET Framework 4.8 Developer Pack, .NET SDK phù hợp và Revit API đúng năm. Chạy `scripts/Build.ps1` với `-Year`, `-Runtime`, `-RevitPath` trỏ tới thư mục chứa RevitAPI.dll và RevitAPIUI.dll tương ứng. Các biến thể dùng cho bộ cài là 2024/net48, 2025 và 2026/net8.0-windows hoặc net10.0-windows, và 2027/net10.0-windows.

Chạy `npm test` với Node.js và Python 3. Có thể đặt biến `PYTHON` trỏ đến python.exe. Để đóng gói bộ cài đầy đủ, đặt `node.exe` Windows x64 và `LICENSE` của Node.js vào thư mục `PortableNode` ở gốc checkout, build đủ sáu biến thể, rồi chạy `installer/Pack-MultiSetup.ps1` và `installer/Verify-MultiSetup.ps1`. Bản phân phối này dùng Node.js v24.22.3. Nếu cần chỉ mục API cục bộ, dùng `scripts/build_api_index.py --help` với tài liệu XML Autodesk đã cài.

## Phát hành từ máy nhà

Commit mã nguồn trên nhánh `main` trước khi build. Tạo bộ cài, kiểm tra SHA-256 của EXE và chạy `scripts/New-InternetRelease.ps1 -BuildRoot <bin> -Destination <Release>` trên máy giữ khóa ký. Chạy `scripts/Publish-GitHubRelease.ps1` với `-SourceCheckout`, `-ReleaseDirectory`, `-BootstrapInstaller` và `-BootstrapSha256`. Công cụ xác minh tài khoản `patuda1110`, đẩy commit theo kiểu fast-forward và phát hành bản cài với các engine đã ký. Nhập token trong cửa sổ riêng trên máy nhà. Máy nhận cập nhật dùng URL công khai của kho.
