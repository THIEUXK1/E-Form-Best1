using CadAgent;
using CadAgent.HinhHoc;
using E_Form_Best.Areas.ITForm.Services;

// E-Form CAD Agent — chạy ngầm trên máy người dùng (bật lúc đăng nhập, xem cai-dat.ps1).
// Trang /ThietKeSoDo/AutoCad (mở từ máy chủ như cũ) hỏi http://127.0.0.1:<Cong>/ping; có agent thì gửi bản vẽ thẳng
// vào đây để ODA trên chính máy này đổi DWG ↔ DXF → bản vẽ không đi qua mạng, không vướng nginx 413 / WAF 403,
// không phải chia phần base64. Không có agent thì trang quay về luồng máy chủ (CadPhienDoi) như trước.
//
// An toàn: chỉ nghe 127.0.0.1 (máy khác không gọi được); chỉ nhận yêu cầu có Origin nằm trong CadAgent:NguonChoPhep
// (trang web lạ mở trên máy này bị chặn ở bước preflight); chỉ có một việc nhận byte → đổi → trả byte, không đọc/ghi
// file nào khác trên máy. Quyền Sửa AutoCAD vẫn do máy chủ quyết định (trang chỉ gọi agent khi người dùng có quyền).

var thuMucExe = AppContext.BaseDirectory;
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = thuMucExe });
// Bản cài MSI cho cả máy (11/12/2026): msiexec ... EFORMURL=<địa chỉ> ghi HKLM\SOFTWARE\EFormCadAgent\NguonChoPhep
// (MSI không sửa được appsettings.json) → đọc ở đây, đè danh sách trong appsettings. Bản cài zip cũ không có khoá này.
if (OperatingSystem.IsWindows())
{
    using var khoa = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EFormCadAgent");
    if (khoa?.GetValue("NguonChoPhep") is string dsNguon && !string.IsNullOrWhiteSpace(dsNguon))
        builder.Configuration.AddInMemoryCollection(dsNguon
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select((s, i) => new KeyValuePair<string, string?>($"CadAgent:NguonChoPhep:{i}", s)));
}
var cong = builder.Configuration.GetValue("CadAgent:Cong", 47800);
var nguonChoPhep = (builder.Configuration.GetSection("CadAgent:NguonChoPhep").Get<string[]>() ?? Array.Empty<string>())
    .Select(s => s.Trim().TrimEnd('/'))
    .Where(s => s.Length > 0)
    .ToHashSet(StringComparer.OrdinalIgnoreCase);
const long DungLuongToiDa = 600L * 1024 * 1024; // trang giới hạn bản vẽ 500 MB
// false = bỏ ACadSharp, DWG luôn qua ODA (dùng khi một bản vẽ hiển thị sai để so hai đường)
var docDwgTrucTiep = builder.Configuration.GetValue("CadAgent:DocDwgTrucTiep", true);
// true (mặc định từ 11/12/2026) = /luu-sua cho ODA đổi DXF → DWG một lượt không audit (nhanh ~2,5 lần); AutoCAD 2023
// AUDIT 0 lỗi trên 5 bản vẽ thử. Bản lưu nào AutoCAD báo lỗi → đặt false để quay về hai lượt có audit như đường cũ.
var luuMotBuoc = builder.Configuration.GetValue("CadAgent:LuuMotBuoc", true);

builder.WebHost.ConfigureKestrel(k =>
{
    k.ListenLocalhost(cong);
    k.Limits.MaxRequestBodySize = DungLuongToiDa;
});

var app = builder.Build();
var phienBan = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

// CORS tự viết (không dùng UseCors) vì cần thêm Access-Control-Allow-Private-Network: Chrome/Edge chặn trang mạng nội bộ
// gọi vào 127.0.0.1 nếu preflight không có header này.
app.Use(async (ctx, tiep) =>
{
    var origin = ctx.Request.Headers.Origin.ToString().TrimEnd('/');
    if (origin.Length > 0)
    {
        if (!nguonChoPhep.Contains(origin))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        var h = ctx.Response.Headers;
        h.AccessControlAllowOrigin = origin;
        h.Vary = "Origin";
        h.AccessControlAllowMethods = "GET, POST, OPTIONS";
        h.AccessControlAllowHeaders = "Content-Type, X-EForm-Cad";
        h.AccessControlExposeHeaders = "X-EForm-Ma"; // trang đọc mã băm bản gốc để Lưu chỉ gửi phần sửa (/luu-sua)
        h["Access-Control-Allow-Private-Network"] = "true";
        h.AccessControlMaxAge = "600";
    }
    if (HttpMethods.IsOptions(ctx.Request.Method))
    {
        ctx.Response.StatusCode = StatusCodes.Status204NoContent;
        return;
    }
    await tiep();
});

app.MapGet("/ping", () => Results.Json(new
{
    thanhCong = true,
    // coHinh: agent từ 1.1.0 có lõi đọc bản vẽ (/hinh) — trang dùng bộ xem nhanh thay cho bộ xem web
    // coHinh không phụ thuộc ODA: DWG đọc thẳng bằng ACadSharp; ODA chỉ còn bắt buộc cho Sửa/Lưu
    // coLuuSua: agent từ 1.3.0 nhận /luu-sua (chỉ gửi phần đã sửa)
    duLieu = new { ten = "EFormCadAgent", phienBan, coOda = TimOda(app.Configuration) != null, coHinh = true, phienBanHinh = DungHinh.PhienBanGoi, docDwgTrucTiep, coLuuSua = true }
}));

// Lõi đọc bản vẽ trên máy (11/12/2026): ODA đổi DWG → DXF, agent tự đọc DXF và dựng sẵn hình (đoạn thẳng, tam giác tô,
// chữ, bảng đối tượng) thành gói nhị phân → trang đẩy thẳng lên GPU, không phải phân tích bản vẽ bằng JS/WebAssembly
// trong giới hạn bộ nhớ của tab. Gói và DXF giữ trong bộ nhớ đệm theo SHA-256 nội dung (BoNhoDem).
app.MapPost("/hinh", async (HttpContext ctx, string? ten, CancellationToken huy) =>
{
    if (ctx.Request.Headers["X-EForm-Cad"] != "1" || ctx.Request.Headers.Origin.Count == 0)
        return Loi("Yêu cầu không hợp lệ.");
    var exe = TimOda(app.Configuration);
    var duoi = Path.GetExtension(ten ?? "").TrimStart('.').ToLowerInvariant();
    if (duoi is not ("dwg" or "dxf")) return Loi("Chỉ đọc được file .dwg / .dxf.");

    string? tam = null;
    try
    {
        var vao = await DocThanAsync(ctx, huy);
        if (vao.Length == 0) return Loi("Không nhận được bản vẽ.");
        var ma = BoNhoDem.MaBam(vao);
        string fHinh;
        using (await BoNhoDem.GiuAsync(ma, huy))
        {
            fHinh = BoNhoDem.DuongDan(ma, "hinh-" + phienBan + (docDwgTrucTiep ? "" : "-oda"));
            if (!File.Exists(fHinh))
            {
                tam = fHinh + "." + Guid.NewGuid().ToString("N") + ".tam";
                var duongTam = tam;
                // DWG: đọc thẳng bằng ACadSharp (vài giây, không cần ODA). Lỗi / đọc ra rỗng → dự phòng ODA như cũ.
                var xong = false;
                if (duoi == "dwg" && docDwgTrucTiep)
                {
                    try { xong = await Task.Run(() => DungHinh.TaoTuDwg(vao, duongTam, huy), huy); }
                    catch (OperationCanceledException) when (huy.IsCancellationRequested) { throw; }
                    catch (Exception ex) { GhiLoi(new InvalidOperationException("ACadSharp không đọc được, chuyển sang ODA: " + ex.Message, ex)); }
                }
                if (!xong)
                {
                    if (exe != null)
                    {
                        var fDxf = await LayDxfAsync(exe, vao, duoi, ma, huy);
                        await Task.Run(() => DungHinh.Tao(fDxf, duongTam, huy), huy);
                    }
                    else if (duoi == "dxf")
                    {
                        // Không có ODA: đọc thẳng file DXF (ASCII) — DXF bản cũ / nhị phân có thể thiếu
                        var fDxf = BoNhoDem.DuongDan(ma, "dxf");
                        if (!File.Exists(fDxf)) await BoNhoDem.GhiAsync(fDxf, vao, huy);
                        await Task.Run(() => DungHinh.Tao(fDxf, duongTam, huy), huy);
                    }
                    else return Loi("Không đọc được bản vẽ này và máy chưa cài ODA File Converter để thử cách khác.");
                }
                File.Move(tam, fHinh, true);
            }
            BoNhoDem.Cham(fHinh);
        }
        _ = Task.Run(BoNhoDem.Don);
        ctx.Response.Headers.CacheControl = "no-store";
        return Results.File(fHinh, "application/octet-stream");
    }
    catch (OperationCanceledException) when (huy.IsCancellationRequested) { return Results.Empty; }
    catch (Exception ex)
    {
        GhiLoi(ex);
        return Loi(ex.Message);
    }
    finally { if (tam != null) BoNhoDem.XoaIm(tam); }
});

// viec = DoiDxf (ten = tên file gốc .dwg/.dxf) | Luu (dinhDang = DWG/DXF, thân là DXF bộ xem xuất). Thân = byte thô.
app.MapPost("/doi", async (HttpContext ctx, string? viec, string? ten, string? dinhDang, CancellationToken huy) =>
{
    // Header riêng buộc trình duyệt preflight → Origin luôn được kiểm ở trên; thiếu Origin (không phải trình duyệt) thì từ chối
    if (ctx.Request.Headers["X-EForm-Cad"] != "1" || ctx.Request.Headers.Origin.Count == 0)
        return Loi("Yêu cầu không hợp lệ.");
    var exe = TimOda(app.Configuration);
    if (exe == null) return Loi("Máy này chưa cài ODA File Converter.");

    var duoi = Path.GetExtension(ten ?? "").TrimStart('.').ToLowerInvariant();
    var loaiRa = (dinhDang ?? "").Trim().ToUpperInvariant();
    if (viec == "DoiDxf") { if (duoi is not ("dwg" or "dxf")) return Loi("Chỉ đổi được file .dwg / .dxf."); }
    else if (viec == "Luu") { if (loaiRa is not ("DWG" or "DXF")) return Loi("Định dạng lưu phải là dwg hoặc dxf."); }
    else return Loi("Việc không hợp lệ.");

    try
    {
        var vao = await DocThanAsync(ctx, huy);
        if (vao.Length == 0) return Loi("Không nhận được bản vẽ.");
        ctx.Response.Headers.CacheControl = "no-store";
        if (viec == "DoiDxf")
        {
            // Bộ xem nhanh vừa đọc file này qua /hinh → DXF đã có trong bộ nhớ đệm, chuyển sang sửa không phải chờ ODA lại
            var ma = BoNhoDem.MaBam(vao);
            string fDxf;
            using (await BoNhoDem.GiuAsync(ma, huy)) fDxf = await LayDxfAsync(exe, vao, duoi, ma, huy);
            ctx.Response.Headers["X-EForm-Ma"] = ma;
            return Results.File(fDxf, "application/octet-stream");
        }
        var kq = await OdaChuyenDoi.TuDxfAsync(exe, vao, loaiRa, huy);
        return Results.Bytes(kq, "application/octet-stream");
    }
    catch (OperationCanceledException) when (huy.IsCancellationRequested) { return Results.Empty; }
    catch (Exception ex)
    {
        GhiLoi(ex);
        return Loi(ex.Message);
    }
});

// Lưu chỉ gửi phần đã sửa (11/12/2026). ma = mã băm file gốc (header X-EForm-Ma của /doi DoiDxf), coGoc = số byte DXF gốc
// trang đang giữ (đối chiếu đúng bản). Thân JSON { doiTuong: {handle: chữ DXF}, sua: [handle], them: [handle] }.
// Không còn bản gốc trong bộ nhớ đệm (bị dọn / lệch) → khongCoGoc = true, trang tự quay về gửi cả DXF qua /doi Luu.
app.MapPost("/luu-sua", async (HttpContext ctx, string? ma, string? dinhDang, long? coGoc, CancellationToken huy) =>
{
    if (ctx.Request.Headers["X-EForm-Cad"] != "1" || ctx.Request.Headers.Origin.Count == 0)
        return Loi("Yêu cầu không hợp lệ.");
    var exe = TimOda(app.Configuration);
    if (exe == null) return Loi("Máy này chưa cài ODA File Converter.");
    var loaiRa = (dinhDang ?? "").Trim().ToUpperInvariant();
    if (loaiRa is not ("DWG" or "DXF")) return Loi("Định dạng lưu phải là dwg hoặc dxf.");
    // ma ghép thẳng vào đường dẫn bộ nhớ đệm → chỉ nhận đúng dạng SHA-256 hex
    if (ma == null || ma.Length != 64 || !ma.All(Uri.IsHexDigit)) return Loi("Mã bản gốc không hợp lệ.");
    ma = ma.ToLowerInvariant();

    try
    {
        var vao = await ctx.Request.ReadFromJsonAsync<LuuSuaVao>(huy);
        if (vao?.DoiTuong == null) return Loi("Không nhận được phần sửa.");
        // Handle rỗng / null (trang lỗi) → bỏ, không để NullReference rơi ra thành thông báo khó hiểu
        var doiTuong = vao.DoiTuong.Where(x => !string.IsNullOrWhiteSpace(x.Key) && x.Value != null)
            .ToDictionary(x => x.Key.Trim().ToUpperInvariant(), x => x.Value);
        var sua = (vao.Sua ?? []).Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim().ToUpperInvariant()).ToHashSet();
        var them = (vao.Them ?? []).Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim().ToUpperInvariant()).ToHashSet();

        byte[] dxf;
        using (await BoNhoDem.GiuAsync(ma, huy))
        {
            var fGoc = BoNhoDem.DuongDan(ma, "dxf");
            if (!File.Exists(fGoc) || (coGoc != null && new FileInfo(fGoc).Length != coGoc))
                return Results.Json(new { thanhCong = false, khongCoGoc = true, thongBao = "Agent không còn bản gốc để ghép." });
            BoNhoDem.Cham(fGoc);
            var goc = await File.ReadAllBytesAsync(fGoc, huy);
            using var ms = new MemoryStream(goc.Length + 1024 * 1024);
            GhepPhanSua.Ghep(goc, doiTuong, sua, them, ms);
            dxf = ms.ToArray();
        }
        var kq = await OdaChuyenDoi.TuDxfAsync(exe, dxf, loaiRa, huy, luuMotBuoc);
        ctx.Response.Headers.CacheControl = "no-store";
        return Results.Bytes(kq, "application/octet-stream");
    }
    catch (OperationCanceledException) when (huy.IsCancellationRequested) { return Results.Empty; }
    catch (Exception ex)
    {
        GhiLoi(ex);
        return Loi(ex.Message);
    }
});

app.Run();

static IResult Loi(string s) => Results.Json(new { thanhCong = false, thongBao = s });

static async Task<byte[]> DocThanAsync(HttpContext ctx, CancellationToken huy)
{
    using var ms = new MemoryStream();
    await ctx.Request.Body.CopyToAsync(ms, huy);
    return ms.ToArray();
}

// DXF (ODA viết lại) của bản vẽ có mã băm `ma`: có sẵn trong bộ nhớ đệm thì dùng, không thì chạy ODA rồi giữ lại.
// Nơi gọi phải đang giữ khoá BoNhoDem.GiuAsync(ma).
static async Task<string> LayDxfAsync(string exe, byte[] vao, string duoi, string ma, CancellationToken huy)
{
    var f = BoNhoDem.DuongDan(ma, "dxf");
    if (File.Exists(f)) { BoNhoDem.Cham(f); return f; }
    var dxf = await OdaChuyenDoi.SangDxfAsync(exe, vao, duoi, huy);
    await BoNhoDem.GhiAsync(f, dxf, huy);
    return f;
}

// Oda:Exe trong appsettings.json nếu có; không thì tìm bản ODA mới nhất trong Program Files (máy người dùng có thể
// cài phiên bản khác 27.10 của máy chủ).
static string? TimOda(IConfiguration config)
{
    var exe = config[OdaChuyenDoi.KhoaExe];
    if (!string.IsNullOrWhiteSpace(exe)) return File.Exists(exe) ? exe : null;
    var goc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ODA");
    if (!Directory.Exists(goc)) return null;
    return Directory.GetDirectories(goc, "ODAFileConverter*")
        .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
        .Select(d => Path.Combine(d, "ODAFileConverter.exe"))
        .FirstOrDefault(File.Exists);
}

// Chạy ngầm không có console: lỗi ghi ra %LOCALAPPDATA%\EFormCadAgent\loi.txt để IT xem khi người dùng báo
static void GhiLoi(Exception ex)
{
    try
    {
        var tm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EFormCadAgent");
        Directory.CreateDirectory(tm);
        var f = Path.Combine(tm, "loi.txt");
        if (File.Exists(f) && new FileInfo(f).Length > 1024 * 1024) File.Delete(f);
        File.AppendAllText(f, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {ex.GetType().Name}: {ex.Message}{Environment.NewLine}");
    }
    catch { /* không ghi được log thì thôi, không làm hỏng kết quả trả về */ }
}

internal sealed record LuuSuaVao(Dictionary<string, string>? DoiTuong, string[]? Sua, string[]? Them);
