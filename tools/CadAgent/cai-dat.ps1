# Cài E-Form CAD Agent cho người dùng hiện tại (không cần quyền admin, trừ khi phải cài ODA kèm theo).
# Chép vào %LOCALAPPDATA%\EFormCadAgent, bật tự chạy khi đăng nhập (HKCU\...\Run), chạy ngay, rồi mở trang AutoCAD
# với ?agent=1 để trình duyệt ghi nhớ máy này có agent. Chạy lại = cập nhật bản mới.
$ErrorActionPreference = 'Stop'
$nguon = $PSScriptRoot
$dich = Join-Path $env:LOCALAPPDATA 'EFormCadAgent'
$exe = Join-Path $dich 'CadAgent.exe'
$khoaRun = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

Write-Host '== Cài E-Form CAD Agent =='

# 1. ODA File Converter (agent dùng ODA cài trên máy để đổi DWG <-> DXF)
$coOda = @(Get-ChildItem "$env:ProgramFiles\ODA" -Directory -Filter 'ODAFileConverter*' -ErrorAction SilentlyContinue |
    Where-Object { Test-Path (Join-Path $_.FullName 'ODAFileConverter.exe') }).Count -gt 0
if (-not $coOda) {
    $msi = Get-ChildItem $nguon -Filter 'ODAFileConverter*.msi' | Select-Object -First 1
    if ($msi) {
        Write-Host "Cài ODA File Converter ($($msi.Name)) — Windows sẽ hỏi quyền admin..."
        $p = Start-Process msiexec.exe -ArgumentList @('/i', "`"$($msi.FullName)`"", '/qb') -Verb RunAs -Wait -PassThru
        if ($p.ExitCode -ne 0) { Write-Warning "Cài ODA lỗi (mã $($p.ExitCode)). Agent vẫn được cài, nhưng chưa đổi được bản vẽ." }
    } else {
        Write-Warning 'Máy chưa có ODA File Converter. Nhờ IT cài (https://www.opendesign.com/guestfiles/oda_file_converter), agent sẽ tự nhận khi có.'
    }
}

# 2. Dừng bản đang chạy (cập nhật) rồi chép file
$cu = @(Get-Process CadAgent -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
$cu | Stop-Process -Force
# Chờ thoát hẳn: chỉ ngủ 0,5 s thì exe (single-file, lớn) còn bị khoá → Copy-Item lỗi, bản cũ đã tắt mà bản mới chưa chép
if ($cu.Count -gt 0) { $cu | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue }
Start-Sleep -Milliseconds 300
New-Item -ItemType Directory -Force $dich | Out-Null
foreach ($f in 'CadAgent.exe', 'appsettings.json', 'eform-url.txt', 'go-cai.ps1', 'go-cai.cmd') {
    Copy-Item (Join-Path $nguon $f) $dich -Force
}

# 3. Tự chạy khi đăng nhập + chạy ngay
Set-ItemProperty -Path $khoaRun -Name 'EFormCadAgent' -Value "`"$exe`""
Start-Process $exe -WorkingDirectory $dich

# 4. Kiểm tra agent trả lời
$ok = $false
for ($i = 0; $i -lt 20 -and -not $ok; $i++) {
    Start-Sleep -Milliseconds 500
    try { $r = Invoke-RestMethod 'http://127.0.0.1:47800/ping' -TimeoutSec 2; $ok = $r.thanhCong } catch { }
}
if (-not $ok) { throw 'Agent không khởi động được (cổng 47800 bị chiếm?). Gửi ảnh màn hình này cho IT.' }
if (-not $r.duLieu.coOda) { Write-Warning 'Agent đã chạy nhưng chưa thấy ODA File Converter.' }
Write-Host "Agent $($r.duLieu.phienBan) đang chạy tại 127.0.0.1:47800."

# 5. Mở trang AutoCAD đánh dấu máy có agent. Lần đầu trình duyệt hỏi "cho phép truy cập mạng cục bộ" → chọn Cho phép.
$url = (Get-Content (Join-Path $dich 'eform-url.txt') -Raw).Trim()
if ($url) { Start-Process "$url/ThietKeSoDo/AutoCad?agent=1" }
Write-Host 'Xong. Nếu trình duyệt hỏi quyền truy cập mạng cục bộ / thiết bị trên máy, chọn Cho phép.'
