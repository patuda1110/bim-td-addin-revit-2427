# Tương Thích Revit 2022–2027

| Revit | Runtime build | Nguồn/build config | Trạng thái tại máy này |
|---|---|---|---|
| 2022 | .NET Framework 4.8 | Có, tham chiếu API2022 | Chưa có API/môi trường để build và thử |
| 2023 | .NET Framework 4.8 | Có, API23.0.1.318 | DLL đã build; kết quả chạy thật ghi ở verification.md |
| 2024 | .NET Framework 4.8 | Có, dùng ElementId.Value | Chưa có API/môi trường để build và thử |
| 2025 | .NET 8 hoặc .NET 10 theo bản cập nhật | Có, phát hiện từ Revit.runtimeconfig.json, cho ghi đè -Runtime | Chưa có API/môi trường để build và thử |
| 2026 | .NET 8 hoặc .NET 10 theo bản cập nhật | Có | Chưa có API/môi trường để build và thử |
| 2027 | .NET 10 | Có | Lõi TCP/JSON đã build và test trên .NET10; add-in chưa có API2027 để build/thử |

Không đánh dấu “hỗ trợ đã kiểm chứng” cho năm chưa thử. Build.ps1 kiểm tra FileMajorPart của RevitAPI.dll phải bằng năm-2000 và dừng nếu sai. Không phân phối thư viện Autodesk trong thư mục gói.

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
