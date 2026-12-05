---
description: Build code mới, chạy web dev (hot reload) và mở trình duyệt
---
Chạy đúng một lệnh PowerShell, không ghép tay từng bước:

`powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\chay-web.ps1`

Script tự chọn đường nhanh: app đang chạy và không có `.cs`/`.csproj`/`appsettings*.json`/`.env` mới hơn lúc app
khởi động thì chỉ mở trình duyệt (~1-2s); ngược lại dừng + build + chạy lại. Người dùng muốn chạy lại hẳn thì thêm `-Moi`.

Báo lại dòng `OK ...` (URL, HTTP, PID app, PID supervisor, thời gian). Nếu script in `BUILD LOI` hoặc
"App khong len" thì đọc đúng lỗi đó (`Get-Content watch_log.txt -Tail 30`), sửa nếu là lỗi rõ ràng, rồi chạy lại script.
