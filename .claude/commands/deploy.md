---
description: Đẩy code mới lên 2 máy chủ IIS (60.39 + 60.52) rồi commit + push master
---
Người dùng đã cho phép sẵn: deploy cả 2 máy, sau đó commit + push master. Không hỏi lại, trừ khi một bước bên dưới DỪNG.

0. `git status --short -- E-Form-Best tools` + `git diff --stat`: không có gì đổi → báo "không có code mới", KHÔNG deploy.
   Lướt diff (không đọc hết file lớn): chạm luồng duyệt/phân quyền/`_Layout`/middleware → nêu trong báo cáo.
1. Chạy đúng một lệnh (đã gồm: đối chiếu entity với DB prod, nâng `?v`, publish, staging song song, deploy từng máy, kiểm DB),
   chạy NỀN (`run_in_background`, timeout 600000) rồi chờ thông báo — không poll file output:
   `powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\deploy-2-server.ps1 2>&1 | Select-Object -Last 30`
   - Script chỉ gửi file KHÁC manifest đang chạy trên từng máy (`_deploy_manifest.txt` trong site), gói 1 tar.
     Chỉ đổi wwwroot (JS/CSS/ảnh) → không tắt site (GianDoanGiay ≈ 0). Nghi site lệch (ai sửa tay trên máy chủ) → thêm `-DayDu`.
   - Lỗi `build` khoá file `bin\Debug` do web dev đang chạy thì kệ — script publish Release ra thư mục riêng.
   - `SCHEMA THIEU`: KHÔNG deploy, KHÔNG tự chạy DDL. Báo danh sách bảng/cột thiếu, tìm script trong `.claude/plans/sql/`,
     hỏi người dùng (prod `10.0.60.33` chỉ chạy DDL khi được xác nhận).
   - `DUNG:` khác (staging, SSH, máy đầu lỗi): đọc đúng dòng lỗi, kiểm SSH/ổ đĩa, chạy lại một lần; vẫn lỗi thì báo.
2. Deploy OK cả 2 máy → commit + push, chỉ thư mục `E-Form-Best/` và `tools/` (không `.claude/`, `scratch/`, `.vscode/`, `.env`):
   - `git add -- E-Form-Best tools` · xem `git diff --cached --stat` để viết message (tiếng Việt không dấu, theo kiểu `git log --oneline -5`)
   - Ghi message (kèm dòng `Co-Authored-By`) ra file trong scratchpad rồi `git commit -q -F <file>` — KHÔNG `-m` có dấu `"`
     (PowerShell 5.1 tách sai tham số, commit hỏng im lặng). Ghi file bằng `[IO.File]::WriteAllText($f, $msg)` —
     `Set-Content -Encoding utf8` của PS 5.1 chèn BOM vào đầu message. Kiểm `$LASTEXITCODE` và `git log --oneline -1` đã đổi.
   - Có file `MM` (người dùng sửa tiếp sau deploy): chỉ commit phần đã staged = bản đang chạy trên máy chủ, báo phần chưa lên.
   - `git push -q` · kiểm `git status -sb` thấy `master...origin/master` (exit 255 do cảnh báo LF/CRLF của git là vô hại).
   - Nếu đang ở nhánh khác master: hỏi người dùng gộp vào master hay push nhánh.
3. Báo ngắn: gián đoạn mỗi máy, file lỗi, `.env` giữ nguyên, DB OK, mã commit, và trang nào nên mở thử trên máy chủ.
