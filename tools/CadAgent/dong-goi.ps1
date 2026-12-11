# Đóng gói E-Form CAD Agent thành 1 file zip để phát cho máy người dùng.
#   powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\CadAgent\dong-goi.ps1 -EFormUrl https://<địa chỉ e-form>
# -EFormUrl: địa chỉ trang E-Form người dùng mở (có thể nhiều, ngăn bằng dấu phẩy) — agent chỉ nhận yêu cầu từ đúng các
# địa chỉ này. Kết quả: tools\CadAgent\dist\EFormCadAgent-<phiên bản>.zip (giải nén → chạy cai-dat.cmd).
# Muốn bộ cài tự cài luôn ODA: chép bộ cài ODA (ODAFileConverter*.msi) vào tools\CadAgent\oda\ trước khi đóng gói.
param(
    [Parameter(Mandatory = $true)][string]$EFormUrl
)
$ErrorActionPreference = 'Stop'
$goc = $PSScriptRoot
$ra = Join-Path $goc 'dist'
$tam = Join-Path $ra ('tam-' + (Get-Date -Format 'yyyyMMddHHmmss'))   # thư mục mới mỗi lần, không xoá đệ quy

$nguon = @($EFormUrl -split ',' | ForEach-Object { $_.Trim().TrimEnd('/') } | Where-Object { $_ })
if ($nguon.Count -eq 0) { throw 'Thiếu -EFormUrl.' }

dotnet publish (Join-Path $goc 'CadAgent.csproj') -c Release -o $tam -v q -clp:ErrorsOnly --nologo
if ($LASTEXITCODE -ne 0) { throw 'Publish lỗi.' }

# appsettings.json của gói: thay danh sách nguồn cho phép bằng địa chỉ E-Form thật
$cfgFile = Join-Path $tam 'appsettings.json'
$cfg = Get-Content $cfgFile -Raw -Encoding UTF8 | ConvertFrom-Json
$cfg.CadAgent.NguonChoPhep = $nguon
[IO.File]::WriteAllText($cfgFile, ($cfg | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText((Join-Path $tam 'eform-url.txt'), $nguon[0], (New-Object Text.UTF8Encoding($false)))

foreach ($f in 'cai-dat.ps1', 'cai-dat.cmd', 'go-cai.ps1', 'go-cai.cmd') { Copy-Item (Join-Path $goc $f) $tam }
$oda = Get-ChildItem (Join-Path $goc 'oda') -Filter 'ODAFileConverter*.msi' -ErrorAction SilentlyContinue | Select-Object -First 1
if ($oda) { Copy-Item $oda.FullName $tam }
Get-ChildItem $tam -Filter '*.pdb' | Remove-Item -Confirm:$false

$phienBan = ([xml](Get-Content (Join-Path $goc 'CadAgent.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$zip = Join-Path $ra "EFormCadAgent-$phienBan.zip"
if (Test-Path $zip) { Remove-Item $zip -Confirm:$false }
Compress-Archive -Path (Join-Path $tam '*') -DestinationPath $zip
Write-Host "Đã đóng gói: $zip"
Write-Host "Nguồn cho phép: $($nguon -join ', ')"
if (-not $oda) { Write-Host 'Gói không kèm ODA: máy người dùng phải tự cài ODA File Converter.' }
