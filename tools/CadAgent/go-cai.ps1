# Gỡ E-Form CAD Agent của người dùng hiện tại (không gỡ ODA File Converter).
$ErrorActionPreference = 'Stop'
$dich = Join-Path $env:LOCALAPPDATA 'EFormCadAgent'
$exe = Join-Path $dich 'CadAgent.exe'
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'EFormCadAgent' -ErrorAction SilentlyContinue
Get-Process CadAgent -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Start-Sleep -Milliseconds 500
$url = ''
$fUrl = Join-Path $dich 'eform-url.txt'
if (Test-Path $fUrl) { $url = (Get-Content $fUrl -Raw).Trim() }
foreach ($f in 'CadAgent.exe', 'appsettings.json', 'eform-url.txt', 'loi.txt') {
    $p = Join-Path $dich $f
    if (Test-Path $p) { Remove-Item $p -Force -Confirm:$false }
}
# Thư mục còn go-cai.* đang chạy: để lại, không xoá đệ quy
# Báo trình duyệt thôi gọi agent (bỏ đánh dấu ?agent=1)
if ($url) { Start-Process "$url/ThietKeSoDo/AutoCad?agent=0" }
Write-Host 'Đã gỡ E-Form CAD Agent.'
