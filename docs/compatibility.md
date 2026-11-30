# Tương Thích Revit 2022–2027

## Các bản trong bộ cài

Bộ cài `bimTD-Revit-2024-2027.exe` chứa sáu bản build. Cả sáu đã được biên dịch với Revit API đúng năm, đóng gói và kiểm tra bằng công cụ xác minh bộ cài ngoài Revit.

| Revit | Runtime trong bộ cài | Số bản build |
| --- | --- | --- |
| 2024 | .NET Framework 4.8 | 1 |
| 2025 | .NET 8 và .NET 10 | 2 |
| 2026 | .NET 8 và .NET 10 | 2 |
| 2027 | .NET 10 | 1 |

Với Revit 2025 và 2026, chọn runtime khớp bản cập nhật Revit trên máy đích. Kiểm thử trực tiếp các lệnh trong Revit 2024–2027 vẫn cần thực hiện cho từng năm và runtime.

Revit 2023 dùng .NET Framework 4.8. Nhóm đã build bản riêng và thử kết nối MCP trên Revit 2023 (API 23.0.1.318). Mã nguồn cũng có cấu hình .NET Framework 4.8 cho 2022, hiện chưa có kết quả build hay chạy thử cho năm đó. Hai năm này nằm ngoài phạm vi bộ cài 2024–2027.

`Build.ps1` kiểm tra năm của `RevitAPI.dll` trước khi biên dịch. Thư viện Autodesk do máy cài Revit cung cấp.

## Cách tạo bản cho năm khác

```powershell
.\scripts\Build.ps1 -Year 2024 -RevitPath 'C:\Program Files\Autodesk\Revit 2024'
.\scripts\Build.ps1 -Year 2025 -RevitPath 'C:\Program Files\Autodesk\Revit 2025' -Runtime net8.0-windows
.\scripts\Build.ps1 -Year 2027 -RevitPath 'C:\Program Files\Autodesk\Revit 2027' -Runtime net10.0-windows
.\scripts\Install.ps1 -Year 2027 -Runtime net10.0-windows -ConfigureCodex -WhatIf
```

Khi có hai runtime cho cùng năm, phải chọn rõ runtime khớp bản cập nhật Revit đích. Cần xác minh trên từng host thật: tab/nút, Connect, status, document/view, levels, selection rỗng/có dữ liệu, Disconnect, reconnect và đóng ứng dụng.

## Căn cứ nền tảng

- Autodesk: .NET Framework 4.8 ở các bản trước Revit2025; Revit2025 chuyển .NET8:
  https://help.autodesk.com/cloudhelp/2025/ENU/Revit-API/files/Revit_API_Developers_Guide/Introduction/Getting_Started/Using_the_Autodesk_Revit_API/Revit_API_Revit_API_Developers_Guide_Introduction_Getting_Started_Using_the_Autodesk_Revit_API_NET8_Update_html.html
- Autodesk: Revit2027 dùng .NET10:
  https://help.autodesk.com/cloudhelp/2027/ENU/Revit-WhatsNew/files/GUID-8D7A4715-EAF8-4BD1-BE78-061F900D0BCE.htm
- Autodesk: các cập nhật 2025.5/2026.5 chuyển .NET10 (xem đúng bản cập nhật cài trên máy đích):
  https://help.autodesk.com/view/RVT/2024/ENU/?caas=caas%2Fsfdcarticles%2Fsfdcarticles%2FRevit--Requirements-for-products-affected-by-the-Microsoft--NET-10-transition.html
