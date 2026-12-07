using System.Security.Claims;
using System.Text.Json;
using E_Form_Best.Areas.ITForm.Services;
using E_Form_Best.Context;
using E_Form_Best.Models.ITForm;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace E_Form_Best.Areas.ITForm.Controllers
{
    /// <summary>
    /// Word/Excel/PowerPoint soạn trên web bằng OnlyOffice Docs tự host, đi chung hộp "Mở" của /ThietKeSoDo.
    /// File thật nằm trên share BanVeIT\&lt;mã NV chủ&gt;\&lt;tên&gt;.docx|xlsx|pptx; DB chỉ giữ thông tin + quyền.
    /// Luồng: trình duyệt lấy cấu hình đã ký JWT (/CauHinh) → OnlyOffice tải file qua /File (URL ký HMAC, có hạn)
    /// → người dùng sửa → OnlyOffice gọi /Callback (JWT) kèm link bản mới → E-Form tải về, ghi đè file trên share.
    /// /File và /Callback là [AllowAnonymous] vì máy chủ OnlyOffice không có cookie (chốt 03/12/2026: bắt buộc chữ ký).
    /// Quyền giống sơ đồ: chủ hoặc All/AdminIT sửa; công khai thì người đăng nhập khác chỉ xem.
    /// </summary>
    [Area("ITform")]
    public class TaiLieuOfficeController : Controller
    {
        private readonly ITFormContext _context;
        private readonly IConfiguration _config;
        private readonly IHttpClientFactory _httpFactory;
        private readonly ILogger<TaiLieuOfficeController> _logger;

        private const long FileToiDa = 50L * 1024 * 1024;

        // đuôi → (documentType của OnlyOffice, tên hiển thị, MIME)
        private static readonly Dictionary<string, (string Kieu, string Ten, string Mime)> CacLoai = new(StringComparer.OrdinalIgnoreCase)
        {
            ["docx"] = ("word", "Word", "application/vnd.openxmlformats-officedocument.wordprocessingml.document"),
            ["xlsx"] = ("cell", "Excel", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
            ["pptx"] = ("slide", "PowerPoint", "application/vnd.openxmlformats-officedocument.presentationml.presentation"),
        };

        public TaiLieuOfficeController(ITFormContext context, IConfiguration config, IHttpClientFactory httpFactory,
            ILogger<TaiLieuOfficeController> logger)
        {
            _context = context;
            _config = config;
            _httpFactory = httpFactory;
            _logger = logger;
        }

        private int IdToi() => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
        private string? TenToi() => User.Identity?.Name;
        private bool LaQuanTri() => User.IsInRole("All") || User.IsInRole("AdminIT");
        private bool DuocSua(ItTaiLieuOffice x) => x.IdNguoiTao == IdToi() || LaQuanTri();
        private bool DuocXem(ItTaiLieuOffice x) => DuocSua(x) || x.CongKhai;

        private string? Secret => string.IsNullOrWhiteSpace(_config["OnlyOffice:JwtSecret"]) ? null : _config["OnlyOffice:JwtSecret"];
        private string? DocUrl => string.IsNullOrWhiteSpace(_config["OnlyOffice:Url"]) ? null : _config["OnlyOffice:Url"]!.TrimEnd('/');
        private string? EFormUrl => string.IsNullOrWhiteSpace(_config["OnlyOffice:EFormUrl"]) ? null : _config["OnlyOffice:EFormUrl"]!.TrimEnd('/');
        private string? ThuMucBanVe() => BanVeFile.ThuMucGoc(_config);

        /// <summary>Thư mục file trắng mẫu trong.docx / trong.xlsx / trong.pptx (mặc định BanVeIT\_Mau).</summary>
        private string? ThuMucMau()
        {
            var m = _config["OnlyOffice:ThuMucMau"];
            if (!string.IsNullOrWhiteSpace(m)) return m;
            return ThuMucBanVe() is { } g ? Path.Combine(g, "_Mau") : null;
        }

        private static string? Gon(string? s, int max)
        {
            s = s?.Trim();
            if (string.IsNullOrEmpty(s)) return null;
            return s.Length > max ? s[..max] : s;
        }

        private void GhiLichSu(int id, string hanhDong, string? ghiChu, string? nguoi = null) =>
            _context.ItTaiLieuOfficeLichSus.Add(new ItTaiLieuOfficeLichSu
            {
                IdTaiLieu = id, ThoiGian = DateTime.Now, NguoiThaoTac = nguoi ?? TenToi(), HanhDong = hanhDong, GhiChu = Gon(ghiChu, 500)
            });

        /// <summary>
        /// Ghi "MO" vào lịch sử cho trang lịch sử sử dụng (quyền All); cùng người cùng tài liệu trong 30 phút chỉ ghi 1 lần
        /// để F5 / mở lại liên tục không làm đầy bảng. Lỗi ghi log không được chặn việc mở tài liệu.
        /// </summary>
        private async Task GhiMoAsync(int id)
        {
            try
            {
                var ten = TenToi();
                var moc = DateTime.Now.AddMinutes(-30);
                if (await _context.ItTaiLieuOfficeLichSus.AnyAsync(x => x.IdTaiLieu == id && x.HanhDong == ItTaiLieuOfficeLichSu.Mo
                        && x.NguoiThaoTac == ten && x.ThoiGian > moc)) return;
                GhiLichSu(id, ItTaiLieuOfficeLichSu.Mo, null);
                await _context.SaveChangesAsync();
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Không ghi được lịch sử mở tài liệu {Id}", id); }
        }

        private static JsonResult Loi(string thongBao) => new(new { thanhCong = false, thongBao });

        /// <summary>
        /// Đường dẫn tương đối &lt;mã NV&gt;\&lt;tên&gt;[ (n)].&lt;đuôi&gt; chưa bị file nào (của E-Form hay người dùng tự để vào) chiếm.
        /// </summary>
        private async Task<string> ChonDuongDanAsync(int idNguoiTao, string ten, string loai, int boQuaId = 0)
        {
            var goc = ThuMucBanVe() ?? throw new InvalidOperationException("Chưa cấu hình ThietKeSoDo:ThuMucBanVe.");
            var tk = await _context.Users.Where(u => u.IdNguoiDung == idNguoiTao).Select(u => u.Tk).FirstOrDefaultAsync();
            var thuMuc = BanVeFile.ThuMucNguoi(tk, idNguoiTao);
            var tenFile = BanVeFile.TenFileAnToan(ten, 120);
            for (var i = 1; i < 200; i++)
            {
                var rel = Path.Combine(thuMuc, (i == 1 ? tenFile : $"{tenFile} ({i})") + "." + loai);
                if (System.IO.File.Exists(Path.Combine(goc, rel))) continue;
                if (await _context.ItTaiLieuOffices.AnyAsync(x => x.FileChiaSe == rel && x.IdTaiLieu != boQuaId && x.NgayXoa == null)) continue;
                return rel;
            }
            throw new InvalidOperationException("Không chọn được tên file trống, đổi tên khác rồi thử lại.");
        }

        // ============================ Trang soạn ============================

        /// <summary>Màn bắt đầu của chế độ Word / Excel / PowerPoint: tạo mới, tải lên, danh sách đúng loại.</summary>
        [HttpGet("/TaiLieuOffice")]
        public IActionResult BatDau(string? loai)
        {
            loai = (loai ?? "").ToLowerInvariant();
            if (!CacLoai.TryGetValue(loai, out var l)) loai = "docx";
            ViewBag.CheDo = loai;
            ViewBag.TenLoai = CacLoai[loai].Ten;
            ViewBag.LaQuanTri = LaQuanTri();
            return View();
        }

        /// <summary>Trang soạn toàn màn hình; bookmark được nên là điều hướng thật.</summary>
        [HttpGet("/TaiLieuOffice/{id:int}")]
        public async Task<IActionResult> Soan(int id)
        {
            var tl = await _context.ItTaiLieuOffices.AsNoTracking()
                .Where(x => x.IdTaiLieu == id && x.NgayXoa == null)
                .Select(x => new ItTaiLieuOffice { IdTaiLieu = x.IdTaiLieu, Ten = x.Ten, Loai = x.Loai, IdNguoiTao = x.IdNguoiTao, CongKhai = x.CongKhai })
                .FirstOrDefaultAsync();
            if (tl == null) return NotFound();
            if (!DuocXem(tl)) return Forbid();
            await GhiMoAsync(tl.IdTaiLieu);
            ViewBag.IdTaiLieu = tl.IdTaiLieu;
            ViewBag.Ten = tl.Ten;
            ViewBag.Loai = tl.Loai;
            ViewBag.TenLoai = CacLoai.TryGetValue(tl.Loai, out var l) ? l.Ten : tl.Loai;
            ViewBag.DuocSua = DuocSua(tl);
            ViewBag.CongKhai = tl.CongKhai;
            ViewBag.LaQuanTri = LaQuanTri();
            ViewBag.CheDo = tl.Loai;
            ViewBag.DocUrl = DocUrl; // địa chỉ máy chủ OnlyOffice để nạp api.js, không phải bí mật
            return View();
        }

        /// <summary>Cấu hình trình soạn OnlyOffice, ký JWT ở server (secret không ra client).</summary>
        [HttpGet("/TaiLieuOffice/{id:int}/CauHinh")]
        public async Task<IActionResult> CauHinh(int id)
        {
            try
            {
                if (Secret is not { } secret || DocUrl == null || EFormUrl is not { } eform)
                    return Loi("Chưa cấu hình máy chủ OnlyOffice (OnlyOffice__Url, OnlyOffice__EFormUrl, OnlyOffice__JwtSecret).");
                var tl = await _context.ItTaiLieuOffices.AsNoTracking().FirstOrDefaultAsync(x => x.IdTaiLieu == id && x.NgayXoa == null);
                if (tl == null) return Loi("Tài liệu không tồn tại hoặc đã bị xoá.");
                if (!DuocXem(tl)) return Loi("Bạn không có quyền xem tài liệu này.");
                if (!CacLoai.TryGetValue(tl.Loai, out var loai)) return Loi("Loại file không hỗ trợ.");

                var duocSua = DuocSua(tl);
                var het = DateTimeOffset.UtcNow.AddHours(12).ToUnixTimeSeconds();
                var urlFile = $"{eform}/TaiLieuOffice/{id}/File?v={tl.PhienBan}&het={het}&ky={OnlyOfficeJwt.KyUrl(secret, $"file|{id}|{het}")}";
                // Tài liệu Office chỉ dùng để XEM (kể cả chủ tài liệu / quản trị): không cấp quyền sửa và không gửi
                // callbackUrl, nên OnlyOffice không thể ghi đè file trên share. duocSua chỉ còn dùng cho đổi tên/công khai/xoá.
                var editorConfig = new Dictionary<string, object?>
                {
                    ["mode"] = "view",
                    ["lang"] = "vi",
                    ["user"] = new Dictionary<string, object?> { ["id"] = IdToi().ToString(), ["name"] = TenToi() ?? "" },
                    ["customization"] = new Dictionary<string, object?> { ["compactHeader"] = true },
                };

                var cauHinh = new Dictionary<string, object?>
                {
                    ["documentType"] = loai.Kieu,
                    ["document"] = new Dictionary<string, object?>
                    {
                        ["fileType"] = tl.Loai,
                        // Khoá đổi khi đã lưu xong (phien_ban tăng) để OnlyOffice không dùng bản đệm cũ
                        ["key"] = $"tlo{tl.IdTaiLieu}-{tl.PhienBan}",
                        ["title"] = $"{tl.Ten}.{tl.Loai}",
                        ["url"] = urlFile,
                        ["permissions"] = new Dictionary<string, object?>
                        {
                            ["edit"] = false, ["comment"] = false, ["review"] = false, ["fillForms"] = false,
                            ["modifyFilter"] = false, ["modifyContentControl"] = false, ["download"] = true, ["print"] = true
                        },
                    },
                    ["editorConfig"] = editorConfig,
                };
                cauHinh["token"] = OnlyOfficeJwt.Ky(secret, cauHinh);
                return Json(new { thanhCong = true, duLieu = new { cauHinh, duongDan = duocSua ? Path.Combine(ThuMucBanVe() ?? "", tl.FileChiaSe) : null } });
            }
            catch (Exception ex) { return Loi(ex.Message); }
        }

        // ============================ OnlyOffice gọi vào ============================

        /// <summary>OnlyOffice tải file gốc để mở. Không cookie → kiểm chữ ký HMAC + hạn trong URL.</summary>
        [AllowAnonymous]
        [HttpGet("/TaiLieuOffice/{id:int}/File")]
        public async Task<IActionResult> TaiFile(int id, long het, string? ky)
        {
            // OnlyOffice chỉ báo "Tải về không thành công" chung chung → ghi rõ lý do từ chối ở đây để tra log
            var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
            if (Secret is not { } secret || !OnlyOfficeJwt.DungKyUrl(secret, $"file|{id}|{het}", ky))
            {
                _logger.LogWarning("TaiLieuOffice {Id}/File từ {Ip}: sai chữ ký hoặc chưa cấu hình JwtSecret", id, ip);
                return Unauthorized();
            }
            if (DateTimeOffset.FromUnixTimeSeconds(het) < DateTimeOffset.UtcNow)
            {
                _logger.LogWarning("TaiLieuOffice {Id}/File từ {Ip}: link hết hạn", id, ip);
                return Unauthorized();
            }
            var tl = await _context.ItTaiLieuOffices.AsNoTracking().Where(x => x.IdTaiLieu == id && x.NgayXoa == null)
                .Select(x => new { x.FileChiaSe, x.Loai, x.Ten }).FirstOrDefaultAsync();
            if (tl == null || ThuMucBanVe() is not { } goc)
            {
                _logger.LogWarning("TaiLieuOffice {Id}/File từ {Ip}: không có bản ghi hoặc chưa cấu hình ThuMucBanVe", id, ip);
                return NotFound();
            }
            var duongDan = Path.Combine(goc, tl.FileChiaSe);
            if (!System.IO.File.Exists(duongDan))
            {
                _logger.LogWarning("TaiLieuOffice {Id}/File từ {Ip}: không thấy file {DuongDan}", id, ip, duongDan);
                return NotFound();
            }
            _logger.LogInformation("TaiLieuOffice {Id}/File từ {Ip}: trả file {DuongDan}", id, ip, duongDan);
            var luong = new FileStream(duongDan, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return File(luong, CacLoai.TryGetValue(tl.Loai, out var l) ? l.Mime : "application/octet-stream", $"{tl.Ten}.{tl.Loai}");
        }

        private ContentResult TraOnlyOffice(int loi) => Content($"{{\"error\":{loi}}}", "application/json");

        /// <summary>
        /// OnlyOffice báo trạng thái tài liệu. status 2 = mọi người đã đóng, có bản mới → ghi file + tăng phiên bản;
        /// 6 = người dùng bấm lưu (forcesave) → ghi file, giữ phiên bản (phiên soạn vẫn mở). Trạng thái khác chỉ trả error 0.
        /// Chỉ tin dữ liệu nằm TRONG JWT đã kiểm chữ ký, không tin body thô.
        /// </summary>
        [AllowAnonymous]
        [IgnoreAntiforgeryToken]
        [HttpPost("/TaiLieuOffice/{id:int}/Callback")]
        public async Task<IActionResult> Callback(int id, string? ky)
        {
            if (Secret is not { } secret || !OnlyOfficeJwt.DungKyUrl(secret, $"cb|{id}", ky)) return Unauthorized();
            JsonElement duLieu;
            try
            {
                using var body = await JsonDocument.ParseAsync(Request.Body);
                string? token = body.RootElement.TryGetProperty("token", out var t) ? t.GetString() : null;
                var tuHeader = token == null;
                if (tuHeader)
                {
                    var h = Request.Headers.Authorization.ToString();
                    token = h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? h[7..] : null;
                }
                if (OnlyOfficeJwt.XacThuc(secret, token) is not { } payload) return Unauthorized();
                // JWT ở header bọc dữ liệu trong "payload", JWT trong body thì là chính dữ liệu
                duLieu = tuHeader && payload.TryGetProperty("payload", out var p) ? p : payload;
            }
            catch (JsonException) { return BadRequest(); }

            var trangThai = duLieu.TryGetProperty("status", out var st) && st.TryGetInt32(out var s) ? s : 0;
            if (trangThai != 2 && trangThai != 6) return TraOnlyOffice(0);

            try
            {
                var khoa = duLieu.TryGetProperty("key", out var k) ? k.GetString() ?? "" : "";
                var tienTo = $"tlo{id}-";
                if (!khoa.StartsWith(tienTo) || !int.TryParse(khoa[tienTo.Length..], out var phienBanKhoa)) return TraOnlyOffice(1);
                var url = duLieu.TryGetProperty("url", out var u) ? u.GetString() : null;
                if (!LaUrlOnlyOffice(url)) { _logger.LogWarning("OnlyOffice callback {Id}: url ngoài máy chủ OnlyOffice {Url}", id, url); return TraOnlyOffice(1); }

                var tl = await _context.ItTaiLieuOffices.AsNoTracking().Where(x => x.IdTaiLieu == id && x.NgayXoa == null)
                    .Select(x => new { x.FileChiaSe, x.PhienBan }).FirstOrDefaultAsync();
                if (tl == null || ThuMucBanVe() is not { } goc) return TraOnlyOffice(1);

                var http = _httpFactory.CreateClient();
                http.Timeout = TimeSpan.FromMinutes(2);
                using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                if (!res.IsSuccessStatusCode || res.Content.Headers.ContentLength > FileToiDa * 2) return TraOnlyOffice(1);
                var noiDung = await res.Content.ReadAsByteArrayAsync();
                if (noiDung.Length > FileToiDa * 2) return TraOnlyOffice(1);
                await BanVeFile.GhiNguyenTuAsync(Path.Combine(goc, tl.FileChiaSe), noiDung);

                // Người sửa = người dùng đầu tiên trong danh sách (id là IdNguoiDung E-Form gửi lúc mở)
                string? nguoi = null;
                if (duLieu.TryGetProperty("users", out var us) && us.ValueKind == JsonValueKind.Array && us.GetArrayLength() > 0
                    && int.TryParse(us[0].GetString(), out var idNguoi))
                    nguoi = await _context.Users.Where(x => x.IdNguoiDung == idNguoi).Select(x => x.HoTen).FirstOrDefaultAsync();

                var bayGio = DateTime.Now;
                var tang = trangThai == 2 && phienBanKhoa == tl.PhienBan ? 1 : 0;
                await _context.ItTaiLieuOffices.Where(x => x.IdTaiLieu == id)
                    .ExecuteUpdateAsync(x => x
                        .SetProperty(y => y.PhienBan, y => y.PhienBan + tang)
                        .SetProperty(y => y.KichThuoc, noiDung.LongLength)
                        .SetProperty(y => y.NguoiCapNhat, nguoi)
                        .SetProperty(y => y.NgayCapNhat, bayGio));
                GhiLichSu(id, ItTaiLieuOfficeLichSu.Luu,
                    $"{(trangThai == 6 ? "Bấm lưu" : "Đóng tài liệu")} ({noiDung.Length / 1024} KB)", nguoi);
                await _context.SaveChangesAsync();
                return TraOnlyOffice(0);
            }
            catch (Exception ex)
            {
                // error 1 → OnlyOffice giữ bản sửa và báo lỗi lưu cho người dùng, không mất dữ liệu
                _logger.LogError(ex, "OnlyOffice callback {Id} lỗi ghi file", id);
                return TraOnlyOffice(1);
            }
        }

        /// <summary>Chỉ tải bản mới từ chính máy chủ OnlyOffice (chặn callback giả trỏ sang máy khác).</summary>
        private bool LaUrlOnlyOffice(string? url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https")) return false;
            foreach (var cauHinh in new[] { _config["OnlyOffice:Url"], _config["OnlyOffice:UrlNoiBo"] })
                if (Uri.TryCreate(cauHinh, UriKind.Absolute, out var c) && string.Equals(c.Host, uri.Host, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        // ============================ Danh sách / tạo / tải lên ============================

        /// <summary>phamVi: "cua-toi" (mặc định) / "cong-khai" / "tat-ca" (chỉ quản trị) — giống /ThietKeSoDo/DanhSach.</summary>
        [HttpGet("/TaiLieuOffice/DanhSach")]
        public async Task<IActionResult> DanhSach(string? phamVi)
        {
            try
            {
                var idToi = IdToi();
                var laQuanTri = LaQuanTri();
                var q = _context.ItTaiLieuOffices.Where(x => x.NgayXoa == null);
                q = phamVi switch
                {
                    "cong-khai" => q.Where(x => x.CongKhai && x.IdNguoiTao != idToi),
                    "tat-ca" when laQuanTri => q,
                    _ => q.Where(x => x.IdNguoiTao == idToi),
                };
                var ds = await q.OrderByDescending(x => x.NgayCapNhat ?? x.NgayTao)
                    .Select(x => new
                    {
                        x.IdTaiLieu, x.Ten, x.Loai, x.CongKhai, x.NguoiTao, x.NguoiCapNhat,
                        NgayCapNhat = x.NgayCapNhat ?? x.NgayTao, DuocSua = x.IdNguoiTao == idToi || laQuanTri
                    })
                    .ToListAsync();
                return Json(new
                {
                    thanhCong = true,
                    duLieu = ds.Select(x => new
                    {
                        idTaiLieu = x.IdTaiLieu, ten = x.Ten, loai = x.Loai, congKhai = x.CongKhai, nguoiTao = x.NguoiTao,
                        nguoiCapNhat = x.NguoiCapNhat, ngayCapNhat = x.NgayCapNhat.ToString("dd/MM/yyyy HH:mm"),
                        ngaySapXep = x.NgayCapNhat.ToString("yyyyMMddHHmmss"), duocSua = x.DuocSua
                    })
                });
            }
            catch (Exception ex) { return Loi(ex.Message); }
        }

        /// <summary>
        /// Ghi file mới lên share rồi tạo bản ghi. ma_gui chống bấm 2 lần: trùng thì trả lại tài liệu đã tạo
        /// và xoá file vừa ghi (file do chính lần gọi này tạo ra, chưa ai dùng).
        /// </summary>
        private async Task<IActionResult> TaoTaiLieuAsync(string ten, string loai, byte[] noiDung, Guid maGui, string hanhDong, string ghiChu)
        {
            var cu = await _context.ItTaiLieuOffices.Where(x => x.MaGui == maGui).Select(x => (int?)x.IdTaiLieu).FirstOrDefaultAsync();
            if (cu != null) return Json(new { thanhCong = true, duLieu = new { idTaiLieu = cu, url = $"/TaiLieuOffice/{cu}" } });

            var goc = ThuMucBanVe();
            if (goc == null) return Loi("Chưa cấu hình thư mục lưu file (ThietKeSoDo:ThuMucBanVe).");
            var rel = await ChonDuongDanAsync(IdToi(), ten, loai);
            var duongDan = Path.Combine(goc, rel);
            await BanVeFile.GhiNguyenTuAsync(duongDan, noiDung);
            try
            {
                var moi = new ItTaiLieuOffice
                {
                    Ten = ten, Loai = loai, FileChiaSe = rel, KichThuoc = noiDung.LongLength, PhienBan = 1, MaGui = maGui,
                    IdNguoiTao = IdToi(), NguoiTao = TenToi(), NgayTao = DateTime.Now
                };
                await using var gd = await _context.Database.BeginTransactionAsync();
                _context.ItTaiLieuOffices.Add(moi);
                await _context.SaveChangesAsync();
                GhiLichSu(moi.IdTaiLieu, hanhDong, ghiChu);
                await _context.SaveChangesAsync();
                await gd.CommitAsync();
                return Json(new { thanhCong = true, duLieu = new { idTaiLieu = moi.IdTaiLieu, url = $"/TaiLieuOffice/{moi.IdTaiLieu}" } });
            }
            catch (Exception ex)
            {
                try { System.IO.File.Delete(duongDan); } catch (IOException) { /* để lại file mồ côi còn hơn che lỗi chính */ }
                _context.ChangeTracker.Clear();
                if (ex is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } })
                {
                    var daTao = await _context.ItTaiLieuOffices.Where(x => x.MaGui == maGui).Select(x => (int?)x.IdTaiLieu).FirstOrDefaultAsync();
                    if (daTao != null) return Json(new { thanhCong = true, duLieu = new { idTaiLieu = daTao, url = $"/TaiLieuOffice/{daTao}" } });
                }
                throw;
            }
        }

        public record YeuCauTaoMoi(string? Loai, string? Ten, Guid? MaGui);

        /// <summary>Tạo file trắng từ mẫu _Mau\trong.docx|xlsx|pptx (mẫu do IT đặt sẵn, đổi mẫu không cần sửa code).</summary>
        [HttpPost("/TaiLieuOffice/TaoMoi")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TaoMoi([FromBody] YeuCauTaoMoi yc)
        {
            try
            {
                var loai = (yc?.Loai ?? "").ToLowerInvariant();
                if (!CacLoai.TryGetValue(loai, out var l)) return Loi("Loại tài liệu không hợp lệ.");
                if (yc!.MaGui == null || yc.MaGui == Guid.Empty) return Loi("Thiếu mã gửi, tải lại trang rồi thử lại.");
                if (IdToi() == 0) return Loi("Không xác định được người dùng, đăng nhập lại.");
                var mau = ThuMucMau() is { } m ? Path.Combine(m, "trong." + loai) : null;
                if (mau == null || !System.IO.File.Exists(mau))
                    return Loi($"Chưa có file mẫu trống cho {l.Ten} ({mau ?? "_Mau\\trong." + loai}). Báo IT đặt file mẫu, hoặc dùng \"Tải lên\".");
                var ten = Gon(yc.Ten, 200) ?? $"{l.Ten} không có tiêu đề";
                return await TaoTaiLieuAsync(ten, loai, await System.IO.File.ReadAllBytesAsync(mau), yc.MaGui.Value,
                    ItTaiLieuOfficeLichSu.Tao, $"Tạo {l.Ten} trống \"{ten}\"");
            }
            catch (Exception ex) { return Loi(ex.Message); }
        }

        /// <summary>Tải lên .docx/.xlsx/.pptx có sẵn; file vào share của người tải, mở soạn ngay.</summary>
        [HttpPost("/TaiLieuOffice/TaiLen")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(FileToiDa + 1024 * 1024)]
        [RequestFormLimits(MultipartBodyLengthLimit = FileToiDa + 1024 * 1024)]
        public async Task<IActionResult> TaiLen(IFormFile? file, Guid? maGui)
        {
            try
            {
                if (file == null || file.Length == 0) return Loi("Chưa chọn file.");
                if (maGui == null || maGui == Guid.Empty) return Loi("Thiếu mã gửi, tải lại trang rồi thử lại.");
                if (IdToi() == 0) return Loi("Không xác định được người dùng, đăng nhập lại.");
                var tenGoc = Path.GetFileName(file.FileName);
                var loai = Path.GetExtension(tenGoc).TrimStart('.').ToLowerInvariant();
                if (loai is "doc" or "xls" or "ppt")
                    return Loi($"File .{loai} đời cũ: mở bằng Office rồi Lưu thành .{loai}x trước khi tải lên.");
                if (!CacLoai.TryGetValue(loai, out var l)) return Loi("Chỉ nhận file .docx, .xlsx, .pptx.");
                if (file.Length > FileToiDa) return Loi($"File quá lớn (tối đa {FileToiDa / 1024 / 1024} MB).");
                using var ms = new MemoryStream();
                await file.CopyToAsync(ms);
                var noiDung = ms.ToArray();
                // .docx/.xlsx/.pptx đều là file zip → phải mở đầu bằng "PK" (chặn file đổi đuôi)
                if (noiDung.Length < 4 || noiDung[0] != (byte)'P' || noiDung[1] != (byte)'K')
                    return Loi("File không đúng định dạng Office (có thể bị đổi đuôi hoặc có mật khẩu).");
                var ten = Gon(Path.GetFileNameWithoutExtension(tenGoc), 200) ?? $"{l.Ten} tải lên";
                return await TaoTaiLieuAsync(ten, loai, noiDung, maGui.Value, ItTaiLieuOfficeLichSu.TaiLen,
                    $"Tải lên \"{tenGoc}\" ({noiDung.Length / 1024} KB)");
            }
            catch (Exception ex) { return Loi(ex.Message); }
        }

        // ============================ Đổi tên / chia sẻ / xoá ============================

        /// <summary>Chuyển file trên share; đích đã có file thì không chuyển (không ghi đè file người khác).</summary>
        private bool ChuyenFile(string relCu, string relMoi)
        {
            if (ThuMucBanVe() is not { } g) return false;
            var cu = Path.Combine(g, relCu);
            var moi = Path.Combine(g, relMoi);
            if (!System.IO.File.Exists(cu)) return true; // file đã mất: chỉ cập nhật đường dẫn, lần lưu sau ghi lại
            if (System.IO.File.Exists(moi)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(moi)!);
            System.IO.File.Move(cu, moi);
            return true;
        }

        public record YeuCauSua(string? Ten, bool? CongKhai);

        [HttpPost("/TaiLieuOffice/{id:int}/CapNhat")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CapNhat(int id, [FromBody] YeuCauSua yc)
        {
            try
            {
                var tl = await _context.ItTaiLieuOffices.FirstOrDefaultAsync(x => x.IdTaiLieu == id && x.NgayXoa == null);
                if (tl == null) return Loi("Tài liệu không tồn tại hoặc đã bị xoá.");
                if (!DuocSua(tl)) return Loi("Bạn không có quyền sửa tài liệu này.");

                string? canhBao = null;
                if (yc?.Ten != null)
                {
                    var ten = Gon(yc.Ten, 200);
                    if (ten == null) return Loi("Tên tài liệu không được để trống.");
                    if (ten != tl.Ten)
                    {
                        GhiLichSu(id, ItTaiLieuOfficeLichSu.DoiTen, $"\"{tl.Ten}\" → \"{ten}\"");
                        tl.Ten = ten;
                        try
                        {
                            var relMoi = await ChonDuongDanAsync(tl.IdNguoiTao, ten, tl.Loai, id);
                            if (ChuyenFile(tl.FileChiaSe, relMoi)) tl.FileChiaSe = relMoi;
                            else canhBao = "Tên file trên thư mục chia sẻ chưa đổi được (đã có file trùng tên).";
                        }
                        catch (Exception ex) { canhBao = "Chưa đổi được tên file trên thư mục chia sẻ: " + ex.Message; }
                    }
                }
                if (yc?.CongKhai != null && yc.CongKhai.Value != tl.CongKhai)
                {
                    tl.CongKhai = yc.CongKhai.Value;
                    GhiLichSu(id, ItTaiLieuOfficeLichSu.ChiaSe, tl.CongKhai ? "Bật công khai" : "Tắt công khai");
                }
                await _context.SaveChangesAsync();
                return Json(new
                {
                    thanhCong = true, thongBao = "Đã cập nhật.",
                    duLieu = new { ten = tl.Ten, congKhai = tl.CongKhai, duongDan = Path.Combine(ThuMucBanVe() ?? "", tl.FileChiaSe), canhBaoFile = canhBao }
                });
            }
            catch (Exception ex) { return Loi(ex.Message); }
        }

        /// <summary>Xoá mềm; file chuyển sang &lt;mã NV&gt;\_DaXoa (không xoá cứng, còn truy vết được).</summary>
        [HttpPost("/TaiLieuOffice/{id:int}/Xoa")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Xoa(int id)
        {
            try
            {
                var tl = await _context.ItTaiLieuOffices.FirstOrDefaultAsync(x => x.IdTaiLieu == id);
                if (tl == null) return Loi("Tài liệu không tồn tại.");
                if (!DuocSua(tl)) return Loi("Bạn không có quyền xoá tài liệu này.");
                if (tl.NgayXoa != null) return Json(new { thanhCong = true, thongBao = "Đã xoá." });
                tl.NgayXoa = DateTime.Now;
                tl.NguoiXoa = TenToi();
                string? canhBao = null;
                try
                {
                    var relXoa = Path.Combine(Path.GetDirectoryName(tl.FileChiaSe) ?? "", "_DaXoa",
                        $"{Path.GetFileNameWithoutExtension(tl.FileChiaSe)} {tl.NgayXoa:yyyyMMdd_HHmmss}{Path.GetExtension(tl.FileChiaSe)}");
                    if (ChuyenFile(tl.FileChiaSe, relXoa)) tl.FileChiaSe = relXoa;
                }
                catch (Exception ex) { canhBao = "File trên thư mục chia sẻ chưa chuyển vào _DaXoa: " + ex.Message; }
                GhiLichSu(id, ItTaiLieuOfficeLichSu.Xoa, $"Xoá \"{tl.Ten}.{tl.Loai}\"");
                await _context.SaveChangesAsync();
                return Json(new { thanhCong = true, thongBao = canhBao ?? "Đã xoá." });
            }
            catch (Exception ex) { return Loi(ex.Message); }
        }
    }
}
