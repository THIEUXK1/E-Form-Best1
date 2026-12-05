$ErrorActionPreference = "Continue"
Set-Location "C:\laragon\www\E-Form-Best1\E-Form-Best"

# --no-launch-profile bỏ qua launchSettings.json, nên ASPNETCORE_ENVIRONMENT không được set
# -> app chạy ở Production -> Program.cs BỎ QUA AddRazorRuntimeCompilation -> sửa .cshtml xong
# F5 vẫn ra bản cũ (phải rebuild mới thấy). Đặt tường minh ở đây cho đúng môi trường dev.
$env:ASPNETCORE_ENVIRONMENT = "Development"
# Máy dev trỏ DB thật nhưng không thông mọi dải (vd 10.0.63 BPVN) -> job quét IP ở đây ghi DOWN giả.
# Việc quét để 2 máy chủ làm; biến môi trường được ưu tiên hơn .env.
$env:QuetIp__Bat = "false"
# Tương tự cho job ping Switch: máy dev không ping được 10.0.63/10.0.5 (BPVN) nên ghi DOWN, máy chủ 60.52 ghi UP
# -> 13/10/2026 KK_SwitchLichSu BPVN lật UP/DOWN mỗi phút (112 switch). Để máy chủ theo dõi.
$env:Switch__GhiLichSu = "false"
# Server và lưu trữ: máy dev ping / đọc SNMP được 10.0.60.x nhưng không tới 10.0.63.x (BPVN) -> bật job
# và bỏ dải 10.0.63 để không ghi DOWN giả; 13 máy 10.0.63.x để máy chủ 60.52 theo dõi.
$env:Server__GhiLichSu = "true"
$env:Server__BoQuaDaiIp = "10.0.63."
# Job thăm dò máy in gọi HttpClient liên tục, mỗi request 4 dòng Information -> 12/2026 watch_log.txt phình 15 GB,
# ghi đĩa nhiều làm watch chậm. EF cũng in nguyên câu SQL của mọi job nền (~9 KB/giây). Chỉ giữ cảnh báo/lỗi trên máy dev.
${env:Logging__LogLevel__System.Net.Http.HttpClient} = "Warning"
${env:Logging__LogLevel__Microsoft.EntityFrameworkCore.Database.Command} = "Warning"

while ($true) {
    # IP LAN lấy lại mỗi vòng: máy dev đổi IP (DHCP, 12/2026 từ 10.0.17.60 sang 10.0.3.46) thì bind IP cũ làm app chết ngay khi khởi động.
    $ipLan = (Get-NetIPConfiguration | Where-Object { $_.IPv4DefaultGateway -and $_.NetAdapter.Status -eq 'Up' } |
        Select-Object -First 1).IPv4Address.IPAddress
    $urls = if ($ipLan) { "http://localhost:5274;http://${ipLan}:5274" } else { "http://localhost:5274" }
    & dotnet watch run --non-interactive --no-launch-profile --urls $urls *>> "C:\laragon\www\E-Form-Best1\watch_log.txt"
    Start-Sleep -Seconds 3
}
