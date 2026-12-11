# Đóng gói E-Form CAD Agent thành file MSI cài cho cả máy (đẩy được qua GPO/SCCM).
#   powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\CadAgent\dong-goi-msi.ps1 -EFormUrl https://<địa chỉ e-form>
# -EFormUrl: địa chỉ mặc định ghi vào MSI (lúc cài vẫn đổi được: msiexec /i ... EFORMURL=https://...).
# Kết quả: tools\CadAgent\dist\EFormCadAgent-<phiên bản>.msi — chép lên ổ chung CadAgent:ThuMucGoi để nút "Tải CAD Agent" phát.
# Cài tay: bấm đúp (Windows hỏi quyền admin). Cài hàng loạt: msiexec /i EFormCadAgent-x.y.z.msi /qn
# Gỡ: Apps & Features, hoặc msiexec /x EFormCadAgent-x.y.z.msi /qn
param(
    [Parameter(Mandatory = $true)][string]$EFormUrl
)
$ErrorActionPreference = 'Stop'
$goc = $PSScriptRoot
$ra = Join-Path $goc 'dist'
$tam = Join-Path $ra ('msi-' + (Get-Date -Format 'yyyyMMddHHmmss'))   # thư mục mới mỗi lần, không xoá đệ quy
$tep = Join-Path $tam 'goc'

$nguon = @($EFormUrl -split ',' | ForEach-Object { $_.Trim().TrimEnd('/') } | Where-Object { $_ })
if ($nguon.Count -eq 0) { throw 'Thiếu -EFormUrl.' }

dotnet publish (Join-Path $goc 'CadAgent.csproj') -c Release -o $tep -v q -clp:ErrorsOnly --nologo
if ($LASTEXITCODE -ne 0) { throw 'Publish agent lỗi.' }

# appsettings.json trong MSI: không ghi địa chỉ (agent lấy từ HKLM do MSI ghi theo EFORMURL)
$cfgFile = Join-Path $tep 'appsettings.json'
$cfg = Get-Content $cfgFile -Raw -Encoding UTF8 | ConvertFrom-Json
$cfg.CadAgent.NguonChoPhep = @()
[IO.File]::WriteAllText($cfgFile, ($cfg | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding($false)))
Get-ChildItem $tep -Filter '*.pdb' | Remove-Item -Confirm:$false

$phienBan = ([xml](Get-Content (Join-Path $goc 'CadAgent.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
dotnet build (Join-Path $goc 'msi\EFormCadAgent.wixproj') -c Release -o (Join-Path $tam 'msi') -v q -clp:ErrorsOnly --nologo `
    "-p:ThuMucGoc=$tep" "-p:PhienBan=$phienBan" "-p:EFormUrl=$($nguon -join ',')" `
    "-p:BaseIntermediateOutputPath=$(Join-Path $tam 'obj')\"
if ($LASTEXITCODE -ne 0) { throw 'Build MSI lỗi.' }

$msi = Join-Path $ra "EFormCadAgent-$phienBan.msi"
if (Test-Path $msi) { Remove-Item $msi -Confirm:$false }
Copy-Item (Join-Path $tam 'msi\EFormCadAgent.msi') $msi
Write-Host "Đã đóng gói: $msi"
Write-Host "Địa chỉ mặc định: $($nguon -join ', ')  (đổi lúc cài: EFORMURL=...)"
Write-Host 'MSI không kèm ODA File Converter: cài ODA riêng trên máy người dùng.'
