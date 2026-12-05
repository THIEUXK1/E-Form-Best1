using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using WebPush;
using E_Form_Best.Context; // Đảm bảo namespace này đúng
using E_Form_Best.Areas.AdminForm.Controllers; // Nhận diện PushNotificationService
using E_Form_Best.Areas.ITForm.Services; // Thêm namespace của Worker mới
using Microsoft.AspNetCore.Authentication; // Thêm để dùng SignOutAsync
using System.Security.Claims; // Thêm để làm việc với Claims
using Microsoft.AspNetCore.HttpOverrides; // Đọc header X-Forwarded-* do nginx gửi sang
using Microsoft.AspNetCore.RateLimiting; // Giới hạn tần suất request cho trang đăng nhập
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Localization; // Đọc cookie ngôn ngữ, đặt UICulture cho request
using Microsoft.Extensions.Options;
using System.Globalization;
using Microsoft.AspNetCore.DataProtection; // Giữ key mã hoá cookie cố định giữa các lần restart/deploy

// --- NẠP BIẾN MÔI TRƯỜNG TỪ FILE .env (trước mọi cấu hình khác) ---
// Chuỗi kết nối chứa mật khẩu SQL nên không được để trong appsettings.json (file đó nằm trong git).
// Giá trị thật đọc từ .env đặt cạnh ứng dụng; file .env đã bị .gitignore loại trừ.
// Phải chạy TRƯỚC CreateBuilder thì AddEnvironmentVariables() mặc định mới thấy được,
// và OnConfiguring của ITFormContext (chạy sau, cùng tiến trình) cũng dùng chung các biến này.
NapFileEnv(Path.Combine(AppContext.BaseDirectory, ".env"));
NapFileEnv(Path.Combine(Directory.GetCurrentDirectory(), ".env"));

static void NapFileEnv(string duongDan)
{
    if (!File.Exists(duongDan)) return;

    foreach (var dong in File.ReadAllLines(duongDan))
    {
        var noiDung = dong.Trim();
        if (noiDung.Length == 0 || noiDung.StartsWith('#')) continue;

        var viTriDauBang = noiDung.IndexOf('=');
        if (viTriDauBang <= 0) continue;

        var ten = noiDung[..viTriDauBang].Trim();
        // Không cắt phần sau dấu # ở cuối dòng: mật khẩu SQL có thể chứa ký tự #
        var giaTri = noiDung[(viTriDauBang + 1)..].Trim();
        if (giaTri.Length >= 2 && ((giaTri[0] == '"' && giaTri[^1] == '"') || (giaTri[0] == '\'' && giaTri[^1] == '\'')))
            giaTri = giaTri[1..^1];

        // Biến môi trường đặt sẵn ở máy chủ/IIS được ưu tiên hơn file .env
        if (Environment.GetEnvironmentVariable(ten) is null)
            Environment.SetEnvironmentVariable(ten, giaTri);
    }
}

var builder = WebApplication.CreateBuilder(args);

// --- 0. CẤU HÌNH ĐỌC HEADER TỪ REVERSE PROXY (nginx) ---
// Không có phần này, ứng dụng tưởng request đến bằng http nên sinh redirect về http://,
// khiến trình duyệt phải đi thêm một vòng 301 nữa mới quay lại https. Đồng thời client IP
// ghi trong log sẽ là IP của nginx thay vì IP thật của người dùng.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedFor;
    // nginx nằm trên máy khác nên không thuộc danh sách proxy tin cậy mặc định (loopback).
    // Xoá danh sách này để chấp nhận header từ nginx; an toàn vì Kestrel/IIS chỉ nhận
    // kết nối từ nginx, không mở trực tiếp ra Internet.
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// --- 1. ĐĂNG KÝ DATABASE CONTEXT ---
builder.Services.AddDbContext<ITFormContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

// --- 2. ĐĂNG KÝ BACKGROUND SERVICE (CHẠY NGẦM LÚC 12H ĐÊM) ---
builder.Services.AddHostedService<AutoRatingWorker>();

// --- 2b. MODULE QUẢN LÝ MÁY IN ---
// Máy in FUJIFILM dùng chứng thư tự ký cho HTTPS nội bộ nên phải bỏ kiểm chứng thư; phạm vi
// chỉ nằm trong HttpClient tên "MayIn", không ảnh hưởng các lời gọi HTTPS khác của ứng dụng.
builder.Services.AddHttpClient(MayInApiService.TenHttpClient, client =>
{
    client.Timeout = TimeSpan.FromSeconds(builder.Configuration.GetValue<int?>("MayIn:TimeoutGiay") ?? 10);
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
    AllowAutoRedirect = true
});

builder.Services.AddScoped<MayInApiService>();
builder.Services.AddScoped<MayInQuetService>();
builder.Services.AddScoped<MayInLichSuInService>();
builder.Services.AddHostedService<MayInPollWorker>();

// --- 2c. GIÁM SÁT CAMERA: chỉ đọc API của hệ thống BPVN Camera ISAPI (cấu hình CameraIsapi__* trong .env) ---
builder.Services.AddHttpClient(CameraGiamSatService.TenHttpClient, client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddScoped<CameraGiamSatService>();
// Ghi lịch sử camera đổi trạng thái (tắt bằng CameraIsapi__GhiLichSu=false)
builder.Services.AddHostedService<CameraLichSuWorker>();

// Xem trực tiếp: ảnh chụp gọi thẳng đầu ghi (Digest, tài khoản CameraNvr__* trong .env),
// video đi qua go2rtc chạy cùng máy. Client go2rtc không có timeout vì luồng video mở lâu.
builder.Services.AddHttpClient(CameraXemTrucTiepService.TenClientNvr, client =>
{
    client.Timeout = TimeSpan.FromSeconds(8);
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    // Một số đầu ghi chỉ mở ISAPI qua https (10.0.29.254:8003...) bằng chứng thư tự ký;
    // phạm vi bỏ kiểm chỉ trong HttpClient "CameraNvr", giống client "MayIn" ở trên
    ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
    Credentials = new System.Net.NetworkCredential(
        builder.Configuration["CameraNvr:TaiKhoan"] ?? "",
        builder.Configuration["CameraNvr:MatKhau"] ?? "")
});
builder.Services.AddHttpClient(CameraXemTrucTiepService.TenClientGo2rtc, client =>
{
    client.Timeout = Timeout.InfiniteTimeSpan;
});
builder.Services.AddScoped<CameraXemTrucTiepService>();
// Báo cáo tổng quan camera 3 công ty (/QLCamera/TongQuan)
builder.Services.AddScoped<CameraBaoCaoService>();
// Chụp ảnh lưu sẵn theo giờ (chỉ bật ở máy gọi được đầu ghi: CameraNvr__ChupAnhLuu=true)
builder.Services.AddHostedService<CameraAnhLuuWorker>();

// --- 2d. AP WI-FI 3 CÔNG TY (/QLAP): job ping theo dõi online/offline + báo cáo theo kỳ ---
// Tắt job bằng AccessPoint__GhiLichSu=false; máy không thông mạng công ty nào thì bỏ khỏi AccessPoint__CongTyPing
builder.Services.AddScoped<AccessPointBaoCaoService>();
// AP controller (Huawei AC PFVN...) dùng chứng thư tự ký; cookie phiên tự gắn tay nên tắt CookieContainer,
// tắt redirect để nhận ra AC đá về login.html khi phiên hết hạn
builder.Services.AddHttpClient(AccessPointControllerService.TenHttpClient, client =>
{
    client.Timeout = TimeSpan.FromSeconds(30);
})
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
    UseCookies = false,
    AllowAutoRedirect = false,
    AutomaticDecompression = System.Net.DecompressionMethods.All
});
builder.Services.AddSingleton<AccessPointControllerService>();
// Thêm MAC Wi-Fi lên WLC qua app automation (SSH + write memory có thể mất vài chục giây)
builder.Services.AddHttpClient(WlcMacService.TenHttpClient, client => client.Timeout = TimeSpan.FromSeconds(90));
builder.Services.AddScoped<WlcMacService>();
// Thêm MAC PDA/TV vào RADIUS (DaloRADIUS) qua app automation, form riêng cạnh nút WLC ở đơn Wi-Fi
builder.Services.AddHttpClient(RadiusMacService.TenHttpClient, client => client.Timeout = TimeSpan.FromSeconds(20));
builder.Services.AddScoped<RadiusMacService>();
// QA: tra dữ liệu đóng gói NH-MES; singleton để giữ cookie phiên SSO OA giữa các lần tra
builder.Services.AddSingleton<E_Form_Best.Areas.QAForm.Services.MesApiService>();
builder.Services.AddScoped<E_Form_Best.Areas.QAForm.Services.QaThungService>();
builder.Services.AddScoped<E_Form_Best.Areas.QAForm.Services.QaKeService>();
// Bản sao dữ liệu đóng gói MES trong DB (QA_MesDongGoi) + job kéo theo ngày đóng gói. Tắt job bằng MesDongBo__Bat=false
builder.Services.AddScoped<E_Form_Best.Areas.QAForm.Services.MesKhoService>();
builder.Services.AddScoped<E_Form_Best.Areas.QAForm.Services.CheckXuatHangService>();
builder.Services.AddScoped<E_Form_Best.Areas.QAForm.Services.QaKhieuNaiService>();
builder.Services.AddHostedService<E_Form_Best.Areas.QAForm.Services.KhieuNaiDongBoWorker>();
builder.Services.AddHostedService<E_Form_Best.Areas.QAForm.Services.MesDongBoWorker>();
// Ai vào được /QAForm: quyền All hoặc quyền bộ phận QA_VIEW (trừ MEGA) — logic ở QaQuyen.CoQuyenQa
builder.Services.AddAuthorization(o =>
{
    o.AddPolicy(E_Form_Best.Areas.QAForm.Services.QaQuyen.Policy,
        p => p.RequireAssertion(ctx => E_Form_Best.Areas.QAForm.Services.QaQuyen.CoQuyenQa(ctx.User)));
    // MẶC ĐỊNH ĐÓNG: mọi endpoint không gắn [Authorize]/[AllowAnonymous] đều bắt đăng nhập.
    // Trước đây mỗi action tự kiểm IsAuthenticated, quên một chỗ là lộ dữ liệu (vd /QLKiemKe/GetKkThietBis
    // ai không đăng nhập cũng đọc được). Endpoint công khai phải gắn [AllowAnonymous] tường minh.
    // Phân quyền theo vai trò/bộ phận vẫn do từng action kiểm — chốt này chỉ chặn người chưa đăng nhập.
    o.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser().Build();
});
// Bản chụp MAC trên WLC (KK_WlcMac) cho bảng MAC ở đơn Wi-Fi; chỉ quét khi IT bấm "Kiểm tra trên WLC" (bằng tài khoản domain IT nhập)
builder.Services.AddScoped<WlcMacQuetService>();
builder.Services.AddHostedService<AccessPointPingWorker>();

// Quản lý Switch (/QLSwitch): cùng khuôn AP, chỉ ping. Tắt job bằng Switch__GhiLichSu=false
builder.Services.AddScoped<SwitchBaoCaoService>();
builder.Services.AddScoped<ServerBaoCaoService>();
// Báo cáo sự cố hệ thống nội bộ (/TheoDoiHeThong)
builder.Services.AddScoped<HeThongSuCoBaoCaoService>();
builder.Services.AddHostedService<SwitchPingWorker>();
// Tự đánh giá hiệu suất (/QLCongViec/DanhGia), bảng DG_*
builder.Services.AddScoped<E_Form_Best.Areas.QLCongViec.Services.DanhGiaService>();
builder.Services.AddScoped<E_Form_Best.Areas.QLCongViec.Services.DanhGiaQuanLyService>();
builder.Services.AddScoped<E_Form_Best.Areas.QLCongViec.Services.DanhGiaNangLucService>();
builder.Services.AddScoped<E_Form_Best.Areas.QLCongViec.Services.DanhGiaSoLieuService>();
builder.Services.AddScoped<E_Form_Best.Areas.QLCongViec.Services.DanhGiaMucTieuService>();
builder.Services.AddScoped<E_Form_Best.Areas.QLCongViec.Services.DanhGiaLoTrinhService>();
builder.Services.AddScoped<E_Form_Best.Areas.QLCongViec.Services.DanhGiaKyXacNhanService>();
builder.Services.AddScoped<E_Form_Best.Areas.QLCongViec.Services.DanhGiaPhanCongService>();
builder.Services.AddScoped<E_Form_Best.Areas.QLCongViec.Services.TongQuanCaNhanService>();
// Quét dải IP máy chủ (tab "Máy chủ" trang Switch, mặc định PFVN 10.0.193.x). Tắt bằng QuetIp__Bat=false
builder.Services.AddHostedService<QuetIpWorker>();
// Server và lưu trữ (/QLServer): cùng khuôn Switch, chỉ ping. Tắt job bằng Server__GhiLichSu=false
builder.Services.AddHostedService<ServerPingWorker>();
// Sức khoẻ phần cứng server / lưu trữ qua SNMP (ổ cứng, RAM, quạt, nguồn, dung lượng). Tắt bằng ServerSnmp__Bat=false
builder.Services.AddHostedService<ServerSnmpWorker>();
// Sức khoẻ switch lõi / WLC qua SNMP (tab "Thông tin thiết bị" /QLSwitch), danh sách theo dõi = KK_SwitchSucKhoe.
// Tắt bằng SwitchSucKhoe__Bat=false (mặc định theo Switch__GhiLichSu)
builder.Services.AddHostedService<SwitchSucKhoeWorker>();

// Báo cáo định kì (/BaoCaoDinhKy): số liệu đơn IT / công việc / thiết bị cho file Excel tổng hợp
builder.Services.AddScoped<BaoCaoDinhKyService>();
// Chụp số liệu bản quyền/Office/trạng thái thiết bị mỗi ngày (KK_ThietBiChotNgay) để so kỳ trước.
// Tắt bằng ThietBiChotNgay__Bat=false; giờ chụp ThietBiChotNgay__GioChup (mặc định 22)
builder.Services.AddHostedService<ThietBiChotNgayWorker>();

// Cache trong bộ nhớ cho dữ liệu tra cứu ít thay đổi (Công ty, Bộ phận...) để giảm truy vấn DB lặp lại
builder.Services.AddMemoryCache();

// 3. Thêm dịch vụ MVC (Controllers + Views)
var mvcBuilder = builder.Services.AddControllersWithViews();
if (builder.Environment.IsDevelopment())
{
    // Cho phép sửa file .cshtml và thấy thay đổi ngay khi F5 lại trang (không cần build lại project)
    mvcBuilder.AddRazorRuntimeCompilation();
}

// 3b. Đa ngôn ngữ: chuỗi giao diện được dịch SẴN Ở MÁY CHỦ (Resources/*.resx) thay vì
// để Google Translate lật chữ sau khi trang đã vẽ (mỗi lần chuyển trang là nháy một cái).
// Khoá tra cứu chính là câu tiếng Việt, nên tiếng Việt không cần file resource.
// Không đặt ResourcesPath: lớp mốc GiaoDien đã nằm sẵn trong namespace E_Form_Best.Resources,
// khai thêm đường dẫn nữa là thành "Resources.Resources.GiaoDien" và không tìm thấy file.
builder.Services.AddLocalization();
mvcBuilder.AddViewLocalization();

// CHỈ đổi ngôn ngữ HIỂN THỊ (UICulture). Culture định dạng số/ngày giữ nguyên của máy chủ:
// đổi sang vi-VN sẽ đổi dấu phân cách thập phân và làm hỏng việc nhận số từ form.
var vanHoaMayChu = CultureInfo.CurrentCulture;
builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    options.DefaultRequestCulture = new RequestCulture(vanHoaMayChu, new CultureInfo("vi"));
    options.SupportedCultures = new List<CultureInfo> { vanHoaMayChu };
    options.SupportedUICultures = new List<CultureInfo>
    {
        new CultureInfo("vi"),
        new CultureInfo("en"),
        new CultureInfo("zh-CN")
    };
});

// --- 3.5. GIỮ KEY DATA PROTECTION CỐ ĐỊNH ---
// Key này mã hoá cookie đăng nhập và session. Mặc định ASP.NET Core sinh key mới mỗi khi app
// khởi động ở nơi không có user profile (IIS recycle app pool) hoặc khi thư mục deploy bị ghi đè
// -> toàn bộ người dùng bị đá ra đăng nhập lại, log đầy "Error unprotecting the session cookie".
// Ghim key ra thư mục NGOÀI vùng deploy để robocopy không xoá mất khi cập nhật bản build.
// ApplicationName cố định để mọi instance cùng đọc chung một key ring.
var thuMucKeyDataProtection = builder.Configuration["DataProtection:KeyPath"]
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "E-Form-Best", "DataProtection-Keys");

// Tài khoản app pool IIS có thể không có quyền ghi lên ProgramData. Thử tạo thư mục VÀ ghi thử
// một file thăm dò: CreateDirectory thành công không có nghĩa là ghi được file bên trong, mà lỗi
// ghi key chỉ nổ muộn lúc mã hoá cookie đầu tiên (người dùng thấy 500 khi đăng nhập).
// Thà quay về hành vi mặc định cũ (key tạm, người dùng bị đăng xuất khi restart) còn hơn sập app.
var ghiDuocKeyDataProtection = true;
try
{
    Directory.CreateDirectory(thuMucKeyDataProtection);
    var fileThamDo = Path.Combine(thuMucKeyDataProtection, ".probe-quyen-ghi");
    File.WriteAllText(fileThamDo, string.Empty);
    File.Delete(fileThamDo);
}
catch (Exception ex)
{
    ghiDuocKeyDataProtection = false;
    Console.Error.WriteLine(
        $"[CẢNH BÁO] Không ghi được key Data Protection vào '{thuMucKeyDataProtection}': {ex.Message}. " +
        "Quay về key ring mặc định — người dùng sẽ bị đăng xuất mỗi lần app khởi động lại. " +
        "Cấp quyền ghi cho tài khoản app pool trên thư mục này để khắc phục.");
}

if (ghiDuocKeyDataProtection)
{
    var builderDataProtection = builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new DirectoryInfo(thuMucKeyDataProtection))
        .SetApplicationName("E-Form-Best");
    // Mã hoá key khi lưu xuống đĩa bằng DPAPI phạm vi máy (app pool IIS chạy tài khoản khác user
    // đăng nhập nên phải là LocalMachine, không phải CurrentUser). Đổi máy chủ thì key cũ không
    // giải mã được -> người dùng đăng nhập lại một lần, chấp nhận được so với để key trần trên đĩa.
    if (OperatingSystem.IsWindows())
    {
        builderDataProtection.ProtectKeysWithDpapi(protectToLocalMachine: true);
    }
}

// 4. CẤU HÌNH COOKIE AUTHENTICATION (Đã thêm logic kiểm tra SecurityStamp)
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "ITForm_Auth_Cookie";
        options.LoginPath = "/DonXetDuyet/DangNhap";
        options.LogoutPath = "/DonXetDuyet/DangXuat";
        // Hạn vé khi KHÔNG tick "Ghi nhớ" (session cookie); tick thì DangNhap đặt ExpiresUtc 30 ngày
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;

        // --- MỚI: LOGIC KIỂM TRA ĐĂNG XUẤT TOÀN BỘ ---
        options.Events = new CookieAuthenticationEvents
        {
            OnValidatePrincipal = async context =>
            {
                // Kiểm tra an toàn xem Principal có tồn tại không
                if (context.Principal == null)
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync();
                    return;
                }

                // 1. Lấy UserId và SecurityStamp từ Cookie hiện tại (Dùng toán tử ?. để dập tắt cảnh báo null)
                var userId = context.Principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                var stampInCookie = context.Principal.FindFirst("SecurityStamp")?.Value;

                if (!int.TryParse(userId, out var idNguoiDung) || string.IsNullOrEmpty(stampInCookie))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync();
                    return;
                }

                // 2. Lấy Service Database để truy vấn
                var dbContext = context.HttpContext.RequestServices.GetRequiredService<ITFormContext>();

                // 3. Kiểm tra SecurityStamp trong Database
                // So số với khoá chính để SQL seek index; ToString() trên cột buộc quét cả bảng mỗi request
                var currentStampInDb = await dbContext.Users
                    .Where(u => u.IdNguoiDung == idNguoiDung)
                    .Select(u => u.SecurityStamp)
                    .FirstOrDefaultAsync();

                // 4. So sánh: Nếu Stamp thay đổi (do Admin reset hoặc đổi mật khẩu) -> Đuổi người dùng ra
                if (currentStampInDb == null || currentStampInDb != stampInCookie)
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync();
                }
            },

            // FallbackPolicy chặn người chưa đăng nhập: trình duyệt mở trang thì chuyển sang đăng nhập như cũ,
            // còn AJAX (fetch/$.ajax, POST) trả 401 JSON — redirect 302 sẽ ra HTML trang đăng nhập làm res.json() vỡ.
            OnRedirectToLogin = async context =>
            {
                await NhatKyBaoMat.GhiAsync(context.HttpContext, NhatKyBaoMat.ChuaDangNhap);
                var req = context.Request;
                bool laTrangHtml = HttpMethods.IsGet(req.Method)
                    && req.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(req.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.OrdinalIgnoreCase);
                if (laTrangHtml)
                {
                    context.Response.Redirect(context.RedirectUri);
                    return;
                }
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    thanhCong = false,
                    message = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.",
                    thongBao = "Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại."
                });
            },

            // [Authorize(Roles=...)] không đủ quyền: AJAX nhận 403 JSON để JS báo lỗi tại chỗ; trang HTML giữ hành vi cũ
            OnRedirectToAccessDenied = async context =>
            {
                await NhatKyBaoMat.GhiAsync(context.HttpContext, NhatKyBaoMat.KhongDuQuyen);
                var req = context.Request;
                bool laTrangHtml = HttpMethods.IsGet(req.Method)
                    && req.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(req.Headers.XRequestedWith, "XMLHttpRequest", StringComparison.OrdinalIgnoreCase);
                if (laTrangHtml)
                {
                    context.Response.Redirect(context.RedirectUri);
                    return;
                }
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    success = false,
                    thanhCong = false,
                    message = "Bạn không có quyền thực hiện thao tác này.",
                    thongBao = "Bạn không có quyền thực hiện thao tác này."
                });
            }
        };
    });

// 5. Cấu hình Session
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromHours(3);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});

// 5b. GIỚI HẠN TẦN SUẤT ĐĂNG NHẬP THEO IP
// Chốt khoá tài khoản trong ITFormController đếm theo từng user nên không cản được kiểu quét
// "một mật khẩu thử cho hàng nghìn tài khoản" (password spraying) — mỗi tài khoản chỉ sai 1 lần,
// không tài khoản nào chạm ngưỡng 5. Điểm chung của kiểu quét đó là cùng một IP, nên chặn theo IP.
// Bộ đếm phải PHÂN VÙNG theo IP; nếu dùng limiter chung, một kẻ quét sẽ khoá đăng nhập cả công ty.
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy("dang-nhap", httpContext =>
    {
        // UseForwardedHeaders chạy trước nên đây là IP thật của người dùng, không phải IP nginx.
        // Không lấy được IP (trường hợp hiếm) thì gom chung vào một vùng "khong-ro" để vẫn bị giới hạn.
        string khoaIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "khong-ro";

        return RateLimitPartition.GetFixedWindowLimiter(khoaIp, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 10,                   // 10 lần POST đăng nhập
            Window = TimeSpan.FromMinutes(1),   // trong mỗi 1 phút
            QueueLimit = 0                      // vượt là từ chối ngay, không xếp hàng chờ
        });
    });

    // API tra nhân viên theo mã (họ tên/phòng ban): người thật gõ vài mã/phút; tool gõ lần lượt mã NV để gom
    // danh sách nhân viên thì vướng ngay. Phân vùng theo PHIÊN đăng nhập để cả xưởng chung một IP NAT không chặn nhau.
    // UseRateLimiter đứng trước UseAuthentication nên HttpContext.User còn rỗng → lấy băm cookie xác thực làm khoá;
    // không có cookie thì theo IP (request đó cũng bị action trả 401).
    options.AddPolicy("tra-nhan-vien", httpContext =>
    {
        string? cookie = httpContext.Request.Cookies["ITForm_Auth_Cookie"];
        // Cookie nhiều quyền vượt 4KB bị chia khúc: giá trị gốc chỉ là "chunks-N" (ai cũng giống) → lấy khúc đầu
        if (cookie != null && cookie.StartsWith("chunks-", StringComparison.Ordinal))
            cookie = httpContext.Request.Cookies["ITForm_Auth_CookieC1"];
        string khoa = !string.IsNullOrEmpty(cookie)
            ? "ck:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(cookie)))
            : "ip:" + (httpContext.Connection.RemoteIpAddress?.ToString() ?? "khong-ro");

        return RateLimitPartition.GetFixedWindowLimiter(khoa, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 30,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });

    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Trả kèm Retry-After để client biết chờ bao lâu, và một câu tiếng Việt cho người dùng thật
    // lỡ bị dính (thay vì trang lỗi trắng khó hiểu).
    options.OnRejected = async (context, cancellationToken) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
        }

        context.HttpContext.Response.ContentType = "text/plain; charset=utf-8";
        await context.HttpContext.Response.WriteAsync(
            "Bạn đã thử đăng nhập quá nhiều lần. Vui lòng chờ khoảng 1 phút rồi thử lại.",
            cancellationToken);
    };
});

var app = builder.Build();

// Phải đứng trước mọi middleware khác để các middleware sau đó (nhất là HttpsRedirection
// và Cookie Authentication) nhìn thấy đúng scheme https và đúng IP của người dùng.
app.UseForwardedHeaders();

// Cấu hình Pipeline xử lý Request
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();

    // Chỉ bật ngoài Development. Ở máy dev chỉ có endpoint http nên middleware không biết
    // redirect sang cổng https nào, nó tự bỏ qua nhưng ghi cảnh báo "Failed to determine the
    // https port for redirect" rác log. Trên production nginx đã cắt TLS và gửi
    // X-Forwarded-Proto: https nên app thấy scheme đã là https — giữ ở đây cho đúng ý đồ
    // phòng trường hợp có request http lọt thẳng vào Kestrel.
    app.UseHttpsRedirection();
}

// Header bảo mật cho MỌI phản hồi (cả file tĩnh/upload, cả trang lỗi do ExceptionHandler chạy lại pipeline):
//  - X-Frame-Options + CSP frame-ancestors: chống clickjacking — chỉ chính E-Form được nhúng E-Form vào iframe.
//    Cookie SameSite=Lax không đủ vì trình duyệt coi app khác cổng trên cùng IP/tên miền là cùng site.
//    CHỈ dùng frame-ancestors, chưa bật script-src: view còn nhiều onclick/script inline, bật là vỡ.
//  - nosniff: file upload .jpg mà ruột là HTML/JS không bị trình duyệt chạy như trang web.
//  - Referrer-Policy: link ra ngoài không mang theo đường dẫn đầy đủ (id phiếu, query).
app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers["X-Frame-Options"] = "SAMEORIGIN";
    headers["Content-Security-Policy"] = "frame-ancestors 'self'";
    headers["X-Content-Type-Options"] = "nosniff";
    headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    await next();
});

// Font CAD .shx (bộ xem AutoCAD tự host ở wwwroot/cad-viewer) không có trong bảng MIME mặc định → không thêm là 404.
var kieuFileTinh = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
kieuFileTinh.Mappings[".shx"] = "application/octet-stream";
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = kieuFileTinh,
    // Cho phép trình duyệt cache lib/css/js 7 ngày, giảm tải lại các file tĩnh không đổi mỗi lần chuyển trang.
    // Ngoại trừ sw.js: service worker cần luôn được trình duyệt kiểm tra lại để nhận bản cập nhật kịp thời.
    OnPrepareResponse = ctx =>
    {
        var path = ctx.File.Name;
        ctx.Context.Response.Headers.CacheControl = path.Equals("sw.js", StringComparison.OrdinalIgnoreCase)
            ? "no-cache"
            : "public,max-age=604800";
    }
}); // Quan trọng: Để truy cập sw.js và icon thông báo

// Đọc cookie ngôn ngữ (.AspNetCore.Culture) rồi đặt UICulture cho request. Phải đứng
// trước UseRouting để mọi view/controller phía sau đều nhìn thấy đúng ngôn ngữ.
app.UseRequestLocalization(app.Services.GetRequiredService<IOptions<RequestLocalizationOptions>>().Value);

app.UseRouting();

// Phải đứng sau UseRouting thì middleware mới biết request rơi vào endpoint nào để áp đúng
// policy [EnableRateLimiting]. Đặt trước Authentication để chặn ngay, không tốn truy vấn DB.
app.UseRateLimiter();

// 6. THỨ TỰ MIDDLEWARE
app.UseAuthentication();
app.UseAuthorization();
app.UseSession();

// 7. CẤU HÌNH ROUTES

// ƯU TIÊN 0: Endpoint cho công cụ giám sát uptime (không cần đăng nhập, không redirect)
// /health       : ứng dụng còn sống hay không - trả lời ngay, không chạm database.
// /health/ready : kiểm tra luôn kết nối SQL Server, dùng cho uptime check để biết
//                 hệ thống thật sự dùng được, thay vì chỉ biết web server còn chạy.
app.MapGet("/health", () => Results.Ok("Healthy")).AllowAnonymous();

app.MapGet("/health/ready", async (ITFormContext db, ILogger<Program> log) =>
{
    try
    {
        return await db.Database.CanConnectAsync()
            ? Results.Ok("Healthy")
            : Results.Text("Unhealthy: khong ket noi duoc database", statusCode: 503);
    }
    catch (Exception ex)
    {
        // Endpoint công khai: chi tiết lỗi SQL (tên server, login) chỉ ghi log, không trả ra ngoài
        log.LogError(ex, "health/ready: loi ket noi database");
        return Results.Text("Unhealthy: loi ket noi database", statusCode: 503);
    }
}).AllowAnonymous();

// ƯU TIÊN 1: Trang chủ "/" được xử lý trực tiếp bởi action MenuA (xem [HttpGet("/")]
// trong AdminFormController) thay vì trả 302 sang /MenuA, bớt được một vòng round-trip
// cho mọi người dùng khi mở trang.

// ƯU TIÊN 2: Khai báo Route của Area (Phải đặt lên trước các route thông thường)
app.MapControllerRoute(
    name: "area",
    pattern: "{area:exists}/{controller=DangNhap}/{action=Index}/{id?}"
);

// ƯU TIÊN 3: Route mặc định của ứng dụng
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}"
);

// ƯU TIÊN KÈM THEO: Route tùy chỉnh của bạn (đặt xuống dưới cùng để tránh bắt nhầm các route chuẩn của Area)
app.MapControllerRoute(
    name: "homeActions",
    pattern: "{action}/{id?}",
    defaults: new { controller = "Home", action = "Index" }
);

app.Run();