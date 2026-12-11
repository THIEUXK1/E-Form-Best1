using System.Security.Claims;
using System.Text;
using E_Form_Best.Areas.ITForm.Services;
using E_Form_Best.Context;
using E_Form_Best.Models.ITForm;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace E_Form_Best.Areas.ITForm.Controllers
{
    /// <summary>
    /// "Thiết kế sơ đồ": trình vẽ draw.io (diagrams.net) tự host ở wwwroot/drawio, nhúng iframe chế độ embed.
    /// Trình vẽ chỉ lo vẽ; nội dung (XML mxfile) và ảnh xem trước (SVG) gửi về đây lưu IT_SoDoThietKe.
    /// Quyền (chốt 01/12/2026): mọi người đăng nhập được tạo; chủ sơ đồ hoặc All/AdminIT được sửa/xoá;
    /// sơ đồ "công khai" thì người đăng nhập khác xem được (chỉ đọc).
    /// Khác /SoDo: /SoDo là sơ đồ mạng TỰ SINH từ dữ liệu switch/AP/camera, trang này là vẽ tay tự do.
    /// </summary>
    [Area("ITform")]
    public class ThietKeSoDoController : Controller
    {
        private readonly ITFormContext _context;
        private readonly IConfiguration _config;
        private readonly ILogger<ThietKeSoDoController> _logger;

        // XML draw.io có ảnh nhúng có thể to; chặn ở mức đủ rộng nhưng không để 1 lần lưu làm đầy DB.
        private const int NoiDungToiDa = 20 * 1024 * 1024;
        private const int AnhToiDa = 3 * 1024 * 1024;
        private const string TienToAnh = "data:image/svg+xml;base64,";
        // File .vsdx (gốc người dùng mở + bản draw.io xuất) đi kèm dạng base64 trong JSON
        private const int VsdxToiDa = 15 * 1024 * 1024;
        private const int Base64VsdxToiDa = VsdxToiDa / 3 * 4 + 4;
        // XML + ảnh gửi dạng base64 (xem GiaiMaNoiDung) nên tính theo cỡ sau mã hoá (×4/3)
        private const int GuiToiDa = (NoiDungToiDa + AnhToiDa) / 3 * 4 + 2 * Base64VsdxToiDa + 1024 * 1024;

        public ThietKeSoDoController(ITFormContext context, IConfiguration config, ILogger<ThietKeSoDoController> logger)
        {
            _context = context;
            _config = config;
            _logger = logger;
        }

        private int IdToi() => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
        private string? TenToi() => User.Identity?.Name;
        private bool LaQuanTri() => User.IsInRole("All") || User.IsInRole("AdminIT");

        private bool DuocSua(ItSoDoThietKe x) => x.IdNguoiTao == IdToi() || LaQuanTri();
        private bool DuocXem(ItSoDoThietKe x) => DuocSua(x) || x.CongKhai;

        private static string? Gon(string? s, int max)
        {
            s = s?.Trim();
            if (string.IsNullOrEmpty(s)) return null;
            return s.Length > max ? s[..max] : s;
        }

        private void GhiLichSu(int idSoDo, string hanhDong, string? ghiChu) =>
            _context.ItSoDoThietKeLichSus.Add(new ItSoDoThietKeLichSu
            {
                IdSoDo = idSoDo, ThoiGian = DateTime.Now, NguoiThaoTac = TenToi(), HanhDong = hanhDong, GhiChu = Gon(ghiChu, 500)
            });

        /// <summary>
        /// Ghi "MO" cho trang lịch sử sử dụng (quyền All); cùng người cùng sơ đồ trong 30 phút chỉ ghi 1 lần
        /// để F5 / mở lại liên tục không làm đầy bảng. Lỗi ghi log không được chặn việc mở sơ đồ.
        /// </summary>
        private async Task GhiMoAsync(int idSoDo)
        {
            try
            {
                var ten = TenToi();
                var moc = DateTime.Now.AddMinutes(-30);
                if (await _context.ItSoDoThietKeLichSus.AnyAsync(x => x.IdSoDo == idSoDo && x.HanhDong == ItSoDoThietKeLichSu.Mo
                        && x.NguoiThaoTac == ten && x.ThoiGian > moc)) return;
                GhiLichSu(idSoDo, ItSoDoThietKeLichSu.Mo, null);
                await _context.SaveChangesAsync();
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Không ghi được lịch sử mở sơ đồ {Id}", idSoDo); }
        }

        /// <summary>Sơ đồ còn sống (chưa xoá mềm) theo id; null nếu không có.</summary>
        private Task<ItSoDoThietKe?> TimAsync(int id) =>
            _context.ItSoDoThietKes.FirstOrDefaultAsync(x => x.IdSoDo == id && x.NgayXoa == null);

        public const string TenMacDinh = "Biểu đồ không có tiêu đề";

        // ================= File trên thư mục chia sẻ BanVeIT =================
        // DB vẫn là nơi lưu chính (mở/sửa/khoá phiên bản); share chỉ giữ BẢN HIỆN TẠI để mở bằng Visio/draw.io ngoài E-Form.
        // Ghi file SAU khi DB đã commit, lỗi share không làm hỏng lần lưu → chỉ trả cảnh báo.
        private const string DuoiDrawio = ".drawio";
        private const string DuoiVsdx = ".vsdx";
        private const string DuoiGoc = "_goc.vsdx";
        private static readonly string[] CacDuoi = { DuoiDrawio, DuoiVsdx, DuoiGoc };

        private string? ThuMucBanVe() => BanVeFile.ThuMucGoc(_config);

        private string? DuongDanDayDu(string? rel) => rel == null || ThuMucBanVe() is not { } g ? null : Path.Combine(g, rel);

        /// <summary>
        /// Đường dẫn tương đối &lt;mã NV CHỦ sơ đồ&gt;\&lt;tên&gt; (quản trị sửa hộ vẫn ghi vào thư mục của chủ).
        /// Trùng với sơ đồ còn sống khác thì thêm " (id)" để không ghi đè file của nhau.
        /// </summary>
        private async Task<string> ChonFileChiaSeAsync(int idSoDo, int idNguoiTao, string ten)
        {
            var tk = await _context.Users.Where(u => u.IdNguoiDung == idNguoiTao).Select(u => u.Tk).FirstOrDefaultAsync();
            var rel = Path.Combine(BanVeFile.ThuMucNguoi(tk, idNguoiTao), BanVeFile.TenFileAnToan(ten, 120));
            var trung = await _context.ItSoDoThietKes.AnyAsync(x => x.IdSoDo != idSoDo && x.NgayXoa == null && x.FileChiaSe == rel);
            return trung ? $"{rel} ({idSoDo})" : rel;
        }

        /// <summary>Base64 .vsdx → byte[]; .vsdx là file zip nên phải mở đầu bằng "PK".</summary>
        private static byte[]? GiaiMaVsdx(string? b64, out string? loi)
        {
            loi = null;
            if (string.IsNullOrEmpty(b64)) return null;
            if (b64.Length > Base64VsdxToiDa) { loi = $"File Visio quá lớn (tối đa {VsdxToiDa / 1024 / 1024} MB)."; return null; }
            try
            {
                var b = Convert.FromBase64String(b64);
                if (b.Length < 4 || b[0] != (byte)'P' || b[1] != (byte)'K') { loi = "File không phải .vsdx hợp lệ."; return null; }
                return b;
            }
            catch (FormatException) { loi = "File Visio gửi lên bị hỏng."; return null; }
        }

        /// <summary>
        /// Ghi bản hiện tại (.drawio luôn có; .vsdx nếu trình duyệt xuất được) và file gốc (chỉ lần đầu, không ghi đè).
        /// Trả đường dẫn đầy đủ để hiện cho người dùng + cảnh báo (null = đủ cả 2 file).
        /// </summary>
        private async Task<(string? DuongDan, string? CanhBao)> GhiFileChiaSeAsync(int idSoDo, string xml, byte[]? vsdx, byte[]? goc)
        {
            var gocThuMuc = ThuMucBanVe();
            if (gocThuMuc == null) return (null, null);
            try
            {
                var sd = await _context.ItSoDoThietKes.AsNoTracking().Where(x => x.IdSoDo == idSoDo)
                    .Select(x => new { x.Ten, x.IdNguoiTao, x.FileChiaSe }).FirstAsync();
                var rel = sd.FileChiaSe;
                if (rel == null)
                {
                    rel = await ChonFileChiaSeAsync(idSoDo, sd.IdNguoiTao, sd.Ten);
                    // Chỉ chốt khi còn trống: 2 lần lưu song song không đặt 2 tên khác nhau
                    await _context.ItSoDoThietKes.Where(x => x.IdSoDo == idSoDo && x.FileChiaSe == null)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.FileChiaSe, rel));
                    rel = await _context.ItSoDoThietKes.Where(x => x.IdSoDo == idSoDo).Select(x => x.FileChiaSe).FirstAsync() ?? rel;
                }
                var day = Path.Combine(gocThuMuc, rel);
                if (goc != null && !System.IO.File.Exists(day + DuoiGoc)) await BanVeFile.GhiNguyenTuAsync(day + DuoiGoc, goc);
                await BanVeFile.GhiNguyenTuAsync(day + DuoiDrawio, Encoding.UTF8.GetBytes(xml));
                if (vsdx != null) await BanVeFile.GhiNguyenTuAsync(day + DuoiVsdx, vsdx);
                return (day, vsdx == null ? "Chưa xuất được bản .vsdx lần này (đã ghi .drawio)." : null);
            }
            catch (Exception ex)
            {
                return (null, "Đã lưu vào E-Form nhưng chưa ghi được file lên thư mục chia sẻ: " + ex.Message);
            }
        }

        /// <summary>
        /// Đổi tên/chuyển cả bộ file của 1 sơ đồ. Có file đích nào đã tồn tại thì KHÔNG chuyển file nào
        /// (không ghi đè file người khác, không để bộ file bị tách ở 2 tên).
        /// </summary>
        private bool DoiChoFile(string relCu, string relMoi)
        {
            if (ThuMucBanVe() is not { } g) return false;
            var cap = CacDuoi.Select(d => (Cu: Path.Combine(g, relCu) + d, Moi: Path.Combine(g, relMoi) + d))
                .Where(x => System.IO.File.Exists(x.Cu)).ToList();
            if (cap.Any(x => System.IO.File.Exists(x.Moi))) return false;
            foreach (var x in cap)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(x.Moi)!);
                System.IO.File.Move(x.Cu, x.Moi);
            }
            return true;
        }

        /// <summary>
        /// Vào thẳng trình vẽ với sơ đồ trống như draw.io; CHƯA tạo bản ghi (mở trang không sinh rác DB),
        /// lần lưu đầu tiên mới tạo qua LuuMoi. Danh sách sơ đồ mở bằng nút "Mở" trên trang vẽ.
        /// </summary>
        [HttpGet("/ThietKeSoDo")]
        public IActionResult Index(string? cheDo)
        {
            ViewBag.IdSoDo = 0;
            ViewBag.Ten = TenMacDinh;
            ViewBag.DuocSua = true;
            ViewBag.CongKhai = false;
            ViewBag.LaQuanTri = LaQuanTri();
            // ?cheDo=visio: đến từ trang Office bấm chế độ Visio → mở sẵn hộp chọn file Visio
            ViewBag.CheDo = cheDo == "visio" ? "visio" : "so-do";
            return View("Ve");
        }

        /// <summary>
        /// Chế độ AutoCAD: XEM file .dwg/.dxf chọn từ máy, đọc ngay trên trình duyệt (wwwroot/cad-viewer), không lưu DB.
        /// Quyền All / SuaAutoCad (08/12/2026) được SỬA và LƯU ĐÈ file gốc trên máy: file đi qua máy chủ để ODA đổi
        /// định dạng (xem OdaChuyenDoi), đổi xong trả về ngay, máy chủ không giữ bản nào.
        /// </summary>
        [HttpGet("/ThietKeSoDo/AutoCad")]
        public IActionResult AutoCad()
        {
            ViewBag.LaQuanTri = LaQuanTri();
            ViewBag.DuocSuaCad = DuocSuaCad();
            // Chỉ kiểm có cấu hình (không quét ổ chung mỗi lần mở trang); thiếu file thì nút báo lỗi tại chỗ
            ViewBag.CoGoiAgent = !string.IsNullOrWhiteSpace(_config["CadAgent:ThuMucGoi"]);
            return View();
        }

        private bool DuocSuaCad() => User.IsInRole("All") || User.IsInRole("SuaAutoCad");

        // ---- Tải E-Form CAD Agent (09/12/2026): gói zip IT để ở ổ chung (CadAgent:ThuMucGoi), lấy bản sửa mới nhất ----
        // Người dùng không vào thẳng được ổ chung từ trình duyệt (trang http không mở được link file://), nên máy chủ đọc hộ.
        private string? GoiAgentMoiNhat()
        {
            var thuMuc = _config["CadAgent:ThuMucGoi"];
            if (string.IsNullOrWhiteSpace(thuMuc)) return null;
            try
            {
                var tm = new DirectoryInfo(thuMuc);
                if (!tm.Exists) { _logger.LogWarning("CadAgent: không thấy thư mục gói {ThuMuc}", thuMuc); return null; }
                // .msi (cài cho cả máy, 11/12/2026) hoặc .zip (cài cho từng người) — lấy file sửa mới nhất
                return tm.GetFiles("EFormCadAgent-*.*")
                    .Where(f => f.Extension.Equals(".msi", StringComparison.OrdinalIgnoreCase) || f.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
            }
            catch (Exception ex)
            {
                // Ổ chung mất kết nối / app pool không có quyền đọc → báo "chưa có gói", ghi log để IT xem
                _logger.LogWarning(ex, "CadAgent: không đọc được thư mục gói {ThuMuc}", thuMuc);
                return null;
            }
        }

        /// <summary>Kiểm tra có gói để tải không (nút gọi trước khi tải, lỗi thì báo tại chỗ thay vì mở trang lỗi).</summary>
        [HttpGet("/ThietKeSoDo/AutoCad/Agent")]
        public IActionResult AutoCadAgent()
        {
            if (!DuocSuaCad()) return LoiCad("Bạn không có quyền sửa bản vẽ AutoCAD.");
            var goi = GoiAgentMoiNhat();
            if (goi == null) return LoiCad("Chưa có gói CAD Agent trên ổ chung — báo IT.");
            return Json(new { thanhCong = true, duLieu = new { ten = Path.GetFileName(goi) } });
        }

        [HttpGet("/ThietKeSoDo/AutoCad/Agent/Tai")]
        public IActionResult AutoCadTaiAgent()
        {
            if (!DuocSuaCad()) return Forbid();
            var goi = GoiAgentMoiNhat();
            if (goi == null) return NotFound();
            var kieu = goi.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) ? "application/x-msi" : "application/zip";
            return PhysicalFile(goi, kieu, Path.GetFileName(goi));
        }

        // Sửa/Lưu AutoCAD đổi định dạng qua phiên nhiều bước (xem CadPhienDoi: nginx chặn body lớn, WAF chặn nhị phân,
        // ODA chạy lâu hơn thời gian chờ của nginx): Phien → Phan (form d=base64url, 384 KB/phần) → Chay → hỏi trạng thái → KetQua.
        private IActionResult LoiCad(string s) => Json(new { thanhCong = false, thongBao = s });

        private CadPhienDoi.Phien? PhienCua(Guid ma) => CadPhienDoi.Lay(ma, IdToi());
        private const string PhienMat = "Phiên đổi bản vẽ không còn (quá hạn hoặc máy chủ vừa khởi động lại) — thử lại.";

        [HttpPost("/ThietKeSoDo/AutoCad/Phien")]
        [ValidateAntiForgeryToken]
        public IActionResult AutoCadPhien()
        {
            if (!DuocSuaCad()) return LoiCad("Bạn không có quyền sửa bản vẽ AutoCAD.");
            if (IdToi() == 0) return LoiCad("Không xác định được người dùng, đăng nhập lại.");
            if (OdaChuyenDoi.DuongDanExe(_config) == null) return LoiCad("Máy chủ chưa cài ODA File Converter.");
            try { return Json(new { thanhCong = true, duLieu = new { ma = CadPhienDoi.Tao(IdToi()).Ma } }); }
            catch (Exception ex) { return LoiCad(ex.Message); }
        }

        /// <summary>Nhận 1 phần: form d = base64url của đoạn file; thuTu bắt đầu từ 0, gửi lại phần cũ thì bỏ qua.
        /// Vì sao form base64url (đo trên e-form 08/12/2026): nginx trả 403 mọi POST text/plain và mọi body từ ~1 MB;
        /// form/JSON ≤ 512 KB thì qua. base64url để dấu + của base64 không bị đọc thành khoảng trắng khi giải form.</summary>
        [HttpPost("/ThietKeSoDo/AutoCad/Phien/{ma:guid}/Phan")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(CadPhienDoi.PhanToiDa / 3 * 4 + 1024 * 1024)]
        public async Task<IActionResult> AutoCadPhan(Guid ma, int thuTu, long viTri, CancellationToken huy)
        {
            if (!DuocSuaCad()) return LoiCad("Bạn không có quyền sửa bản vẽ AutoCAD.");
            var p = PhienCua(ma);
            if (p == null) return LoiCad(PhienMat);
            try
            {
                var form = await Request.ReadFormAsync(huy);
                var b64 = form["d"].ToString().Trim().Replace('-', '+').Replace('_', '/');
                b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
                var duLieu = Convert.FromBase64String(b64);
                if (duLieu.Length == 0 || duLieu.Length > CadPhienDoi.PhanToiDa) return LoiCad("Phần dữ liệu không hợp lệ.");
                await CadPhienDoi.NhanPhanAsync(p, thuTu, viTri, duLieu, huy);
                return Json(new { thanhCong = true });
            }
            catch (FormatException) { return LoiCad("Phần dữ liệu không phải base64."); }
            catch (Exception ex) { return LoiCad(ex.Message); }
        }

        /// <summary>Bắt đầu đổi nền. viec = DoiDxf (mở để sửa) | Luu (dinhDang = dwg | dxf theo file gốc).</summary>
        [HttpPost("/ThietKeSoDo/AutoCad/Phien/{ma:guid}/Chay")]
        [ValidateAntiForgeryToken]
        public IActionResult AutoCadChay(Guid ma, string? viec, string? ten, string? dinhDang, int soPhan)
        {
            if (!DuocSuaCad()) return LoiCad("Bạn không có quyền sửa bản vẽ AutoCAD.");
            var p = PhienCua(ma);
            if (p == null) return LoiCad(PhienMat);
            if (!CadPhienDoi.DuPhan(p, soPhan)) return LoiCad("Máy chủ nhận thiếu phần bản vẽ — thử lại.");
            var exe = OdaChuyenDoi.DuongDanExe(_config);
            if (exe == null) return LoiCad("Máy chủ chưa cài ODA File Converter.");
            var duoi = Path.GetExtension(ten ?? "").TrimStart('.').ToLowerInvariant();
            var loaiRa = (dinhDang ?? "").Trim().ToUpperInvariant();
            if (viec == "DoiDxf") { if (duoi is not ("dwg" or "dxf")) return LoiCad("Chỉ đổi được file .dwg / .dxf."); }
            else if (viec == "Luu") { if (loaiRa is not ("DWG" or "DXF")) return LoiCad("Định dạng lưu phải là dwg hoặc dxf."); duoi = "dxf"; }
            else return LoiCad("Việc không hợp lệ.");
            try { CadPhienDoi.BatDau(p, exe, viec, duoi, loaiRa, _logger, TenToi(), Gon(ten, 260)); return Json(new { thanhCong = true }); }
            catch (Exception ex) { return LoiCad(ex.Message); }
        }

        [HttpGet("/ThietKeSoDo/AutoCad/Phien/{ma:guid}")]
        public IActionResult AutoCadTrangThai(Guid ma)
        {
            if (!DuocSuaCad()) return LoiCad("Bạn không có quyền sửa bản vẽ AutoCAD.");
            var p = PhienCua(ma);
            if (p == null) return LoiCad(PhienMat);
            return Json(new { thanhCong = true, duLieu = new { trangThai = p.TrangThai, loi = p.Loi } });
        }

        /// <summary>Tải kết quả (đã nén gzip, gửi kèm Content-Encoding để trình duyệt tự giải) rồi xoá phiên.</summary>
        [HttpGet("/ThietKeSoDo/AutoCad/Phien/{ma:guid}/KetQua")]
        public IActionResult AutoCadKetQua(Guid ma)
        {
            if (!DuocSuaCad()) return LoiCad("Bạn không có quyền sửa bản vẽ AutoCAD.");
            var p = PhienCua(ma);
            if (p == null) return LoiCad(PhienMat);
            if (p.TrangThai != "xong" || p.KetQua == null || !System.IO.File.Exists(p.KetQua)) return LoiCad("Bản vẽ chưa đổi xong.");
            Response.Headers.ContentEncoding = "gzip";
            Response.Headers.CacheControl = "no-store";
            Response.Headers["X-Do-Dai-Goc"] = p.DoDaiGoc.ToString();
            Response.OnCompleted(() => { CadPhienDoi.Xoa(p); return Task.CompletedTask; });
            return PhysicalFile(p.KetQua, "application/octet-stream");
        }

        /// <summary>
        /// Lịch sử sử dụng Thiết kế sơ đồ + Tài liệu Office của MỌI người — chỉ tài khoản quyền All.
        /// Gộp 2 bảng lịch sử (IT_SoDoThietKeLichSu, IT_TaiLieuOfficeLichSu), lọc theo khoảng ngày (mặc định 30 ngày),
        /// loại, hành động, từ khoá (người thao tác / tên tài liệu); tối đa 1000 dòng mới nhất.
        /// </summary>
        [HttpGet("/ThietKeSoDo/LichSu")]
        public async Task<IActionResult> LichSu(DateTime? tu, DateTime? den, string? loai, string? hanhDong, string? q)
        {
            if (!User.IsInRole("All")) return Json(new { thanhCong = false, thongBao = "Chỉ tài khoản quyền All xem được lịch sử sử dụng." });
            try
            {
                const int toiDa = 1000;
                var tuNgay = (tu ?? DateTime.Today.AddDays(-30)).Date;
                var denNgay = (den ?? DateTime.Today).Date.AddDays(1); // hết ngày "đến"
                q = q?.Trim();
                hanhDong = string.IsNullOrWhiteSpace(hanhDong) ? null : hanhDong;

                var dsSoDo = new List<DongLichSu>();
                if (loai is null or "" or "so-do")
                {
                    var qs = from ls in _context.ItSoDoThietKeLichSus
                             join sd in _context.ItSoDoThietKes on ls.IdSoDo equals sd.IdSoDo
                             where ls.ThoiGian >= tuNgay && ls.ThoiGian < denNgay
                             select new { ls, sd.Ten, sd.TenFileGoc, sd.NgayXoa, sd.NguoiTao };
                    if (hanhDong != null) qs = qs.Where(x => x.ls.HanhDong == hanhDong);
                    if (!string.IsNullOrEmpty(q)) qs = qs.Where(x => x.ls.NguoiThaoTac!.Contains(q) || x.Ten.Contains(q));
                    dsSoDo = await qs.OrderByDescending(x => x.ls.ThoiGian).Take(toiDa)
                        .Select(x => new DongLichSu
                        {
                            ThoiGian = x.ls.ThoiGian, Nguoi = x.ls.NguoiThaoTac, HanhDong = x.ls.HanhDong, GhiChu = x.ls.GhiChu,
                            Id = x.ls.IdSoDo, Ten = x.Ten, Loai = x.TenFileGoc != null ? "visio" : "so-do",
                            ChuSoHuu = x.NguoiTao, DaXoa = x.NgayXoa != null
                        }).ToListAsync();
                }

                var dsOffice = new List<DongLichSu>();
                if (loai is null or "" or "office")
                {
                    var qo = from ls in _context.ItTaiLieuOfficeLichSus
                             join tl in _context.ItTaiLieuOffices on ls.IdTaiLieu equals tl.IdTaiLieu
                             where ls.ThoiGian >= tuNgay && ls.ThoiGian < denNgay
                             select new { ls, tl.Ten, tl.Loai, tl.NgayXoa, tl.NguoiTao };
                    if (hanhDong != null) qo = qo.Where(x => x.ls.HanhDong == hanhDong);
                    if (!string.IsNullOrEmpty(q)) qo = qo.Where(x => x.ls.NguoiThaoTac!.Contains(q) || x.Ten.Contains(q));
                    dsOffice = await qo.OrderByDescending(x => x.ls.ThoiGian).Take(toiDa)
                        .Select(x => new DongLichSu
                        {
                            ThoiGian = x.ls.ThoiGian, Nguoi = x.ls.NguoiThaoTac, HanhDong = x.ls.HanhDong, GhiChu = x.ls.GhiChu,
                            Id = x.ls.IdTaiLieu, Ten = x.Ten, Loai = x.Loai, ChuSoHuu = x.NguoiTao, DaXoa = x.NgayXoa != null, LaOffice = true
                        }).ToListAsync();
                }

                var ds = dsSoDo.Concat(dsOffice).OrderByDescending(x => x.ThoiGian).Take(toiDa).ToList();
                return Json(new
                {
                    thanhCong = true,
                    duLieu = new
                    {
                        tu = tuNgay.ToString("yyyy-MM-dd"),
                        den = denNgay.AddDays(-1).ToString("yyyy-MM-dd"),
                        biCat = dsSoDo.Count + dsOffice.Count > toiDa, // còn dòng cũ hơn: thu hẹp khoảng ngày để xem
                        soNguoi = ds.Select(x => x.Nguoi).Distinct().Count(),
                        dong = ds.Select(x => new
                        {
                            thoiGian = x.ThoiGian.ToString("dd/MM/yyyy HH:mm"), nguoi = x.Nguoi, hanhDong = x.HanhDong, ghiChu = x.GhiChu,
                            ten = x.Ten, loai = x.Loai, chuSoHuu = x.ChuSoHuu, daXoa = x.DaXoa,
                            // Link mở lại (tài liệu đã xoá thì không có link)
                            url = x.DaXoa ? null : (x.LaOffice ? "/TaiLieuOffice/" + x.Id : "/ThietKeSoDo/" + x.Id)
                        })
                    }
                });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        private sealed class DongLichSu
        {
            public DateTime ThoiGian { get; set; }
            public string? Nguoi { get; set; }
            public string HanhDong { get; set; } = "";
            public string? GhiChu { get; set; }
            public int Id { get; set; }
            public string Ten { get; set; } = "";
            public string Loai { get; set; } = "";
            public string? ChuSoHuu { get; set; }
            public bool DaXoa { get; set; }
            public bool LaOffice { get; set; }
        }

        /// <summary>phamVi: "cua-toi" (mặc định) / "cong-khai" (của người khác đã công khai) / "tat-ca" (chỉ quản trị).</summary>
        [HttpGet("/ThietKeSoDo/DanhSach")]
        public async Task<IActionResult> DanhSach(string? phamVi)
        {
            try
            {
                var idToi = IdToi();
                var q = _context.ItSoDoThietKes.Where(x => x.NgayXoa == null);
                q = phamVi switch
                {
                    "cong-khai" => q.Where(x => x.CongKhai && x.IdNguoiTao != idToi),
                    "tat-ca" when LaQuanTri() => q,
                    _ => q.Where(x => x.IdNguoiTao == idToi),
                };
                var laQuanTri = LaQuanTri();
                var ds = await q.OrderByDescending(x => x.NgayCapNhat ?? x.NgayTao)
                    .Select(x => new
                    {
                        x.IdSoDo, x.Ten, x.AnhXemTruoc, x.CongKhai, x.NguoiTao, x.NguoiCapNhat, x.TenFileGoc,
                        NgayCapNhat = x.NgayCapNhat ?? x.NgayTao,
                        DuocSua = x.IdNguoiTao == idToi || laQuanTri
                    })
                    .ToListAsync();
                return Json(new
                {
                    thanhCong = true,
                    duLieu = ds.Select(x => new
                    {
                        idSoDo = x.IdSoDo, ten = x.Ten, anhXemTruoc = x.AnhXemTruoc, congKhai = x.CongKhai,
                        nguoiTao = x.NguoiTao, nguoiCapNhat = x.NguoiCapNhat, tenFileGoc = x.TenFileGoc,
                        ngayCapNhat = x.NgayCapNhat.ToString("dd/MM/yyyy HH:mm"), duocSua = x.DuocSua
                    })
                });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        /// <summary>Trang vẽ toàn màn hình; bookmark được nên là điều hướng thật.</summary>
        [HttpGet("/ThietKeSoDo/{id:int}")]
        public async Task<IActionResult> Ve(int id)
        {
            var sd = await _context.ItSoDoThietKes.AsNoTracking()
                .Where(x => x.IdSoDo == id && x.NgayXoa == null)
                .Select(x => new ItSoDoThietKe { IdSoDo = x.IdSoDo, Ten = x.Ten, IdNguoiTao = x.IdNguoiTao, CongKhai = x.CongKhai, TenFileGoc = x.TenFileGoc })
                .FirstOrDefaultAsync();
            if (sd == null) return NotFound();
            if (!DuocXem(sd)) return Forbid();
            await GhiMoAsync(sd.IdSoDo);
            ViewBag.IdSoDo = sd.IdSoDo;
            ViewBag.Ten = sd.Ten;
            ViewBag.DuocSua = DuocSua(sd);
            ViewBag.CongKhai = sd.CongKhai;
            ViewBag.LaQuanTri = LaQuanTri();
            ViewBag.CheDo = sd.TenFileGoc != null ? "visio" : "so-do"; // sơ đồ mở từ file Visio thuộc chế độ Visio
            return View();
        }

        [HttpGet("/ThietKeSoDo/{id:int}/NoiDung")]
        public async Task<IActionResult> NoiDung(int id)
        {
            try
            {
                var sd = await _context.ItSoDoThietKes.AsNoTracking()
                    .Where(x => x.IdSoDo == id && x.NgayXoa == null)
                    .Select(x => new ItSoDoThietKe
                    {
                        IdSoDo = x.IdSoDo, Ten = x.Ten, NoiDung = x.NoiDung, PhienBan = x.PhienBan,
                        IdNguoiTao = x.IdNguoiTao, CongKhai = x.CongKhai, FileChiaSe = x.FileChiaSe, TenFileGoc = x.TenFileGoc
                    })
                    .FirstOrDefaultAsync();
                if (sd == null) return Json(new { thanhCong = false, thongBao = "Sơ đồ không tồn tại hoặc đã bị xoá." });
                if (!DuocXem(sd)) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem sơ đồ này." });
                var duocSua = DuocSua(sd);
                return Json(new
                {
                    thanhCong = true,
                    duLieu = new
                    {
                        ten = sd.Ten, noiDung = sd.NoiDung ?? "", phienBan = sd.PhienBan, duocSua, congKhai = sd.CongKhai,
                        // Đường dẫn share chỉ cho người sửa được (người xem công khai không cần biết thư mục của chủ)
                        duongDan = duocSua ? DuongDanDayDu(sd.FileChiaSe) : null, tenFileGoc = sd.TenFileGoc
                    }
                });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        /// <summary>
        /// Vsdx = bản .vsdx trình duyệt xuất từ draw.io (base64, có thể null nếu xuất lỗi).
        /// FileGoc/TenFileGoc = file Visio người dùng vừa mở bằng nút "Mở file Visio" (chỉ có ở lần lưu đầu).
        /// </summary>
        public record YeuCauLuuMoi(string? Ten, string? NoiDung, string? AnhXemTruoc, Guid? MaGui,
            string? Vsdx = null, string? FileGoc = null, string? TenFileGoc = null,
            string? NoiDungB64 = null, string? AnhB64 = null);

        /// <summary>
        /// WAF trên nginx 10.0.58.250 trả 403 cho body có "&lt;svg", "data:image/...", "&amp;lt;b&amp;gt;", "onclick"…
        /// — XML draw.io gần như lần nào cũng dính → trình duyệt gửi XML (NoiDungB64, UTF-8) và ảnh SVG (AnhB64, phần sau
        /// "data:image/svg+xml;base64,") dạng base64 trần. Vẫn nhận NoiDung/AnhXemTruoc thô cho bản JS cũ còn cache.
        /// </summary>
        private static (string? NoiDung, string? Anh, string? Loi) GiaiMaNoiDung(string? noiDung, string? anh, string? noiDungB64, string? anhB64)
        {
            if (noiDungB64 != null)
            {
                if (noiDungB64.Length > NoiDungToiDa / 3 * 4 + 4)
                    return (null, null, $"Sơ đồ quá lớn (tối đa {NoiDungToiDa / 1024 / 1024} MB), bớt ảnh nhúng rồi lưu lại.");
                try { noiDung = Encoding.UTF8.GetString(Convert.FromBase64String(noiDungB64)); }
                catch (FormatException) { return (null, null, "Nội dung sơ đồ gửi lên bị hỏng."); }
            }
            // Ảnh chỉ để xem trước: base64 hỏng/quá to thì bỏ ảnh (AnhHopLe), không chặn lưu
            if (anhB64 != null) anh = TienToAnh + anhB64;
            return (noiDung, anh, null);
        }

        /// <summary>
        /// Lưu lần đầu sơ đồ mở từ /ThietKeSoDo (chưa có id): tạo bản ghi kèm luôn nội dung.
        /// Chống tạo trùng bằng ma_gui (client giữ cố định tới khi tạo xong): lần trùng trả lại đúng sơ đồ đã tạo.
        /// </summary>
        [HttpPost("/ThietKeSoDo/LuuMoi")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(GuiToiDa)]
        public async Task<IActionResult> LuuMoi([FromBody] YeuCauLuuMoi yc)
        {
            if (yc == null) return Json(new { thanhCong = false, thongBao = "Nội dung sơ đồ không hợp lệ." });
            var (noiDung, anhGui, loiMa) = GiaiMaNoiDung(yc.NoiDung, yc.AnhXemTruoc, yc.NoiDungB64, yc.AnhB64);
            if (loiMa != null) return Json(new { thanhCong = false, thongBao = loiMa });
            yc = yc with { NoiDung = noiDung, AnhXemTruoc = anhGui };
            var loi = KiemTraNoiDung(yc.NoiDung);
            if (loi != null) return Json(new { thanhCong = false, thongBao = loi });
            if (yc!.MaGui == null || yc.MaGui == Guid.Empty) return Json(new { thanhCong = false, thongBao = "Thiếu mã gửi, tải lại trang rồi thử lại." });
            if (IdToi() == 0) return Json(new { thanhCong = false, thongBao = "Không xác định được người dùng, đăng nhập lại." });
            var ten = Gon(yc.Ten, 200) ?? TenMacDinh;
            var goc = GiaiMaVsdx(yc.FileGoc, out var loiGoc);
            if (loiGoc != null) return Json(new { thanhCong = false, thongBao = loiGoc });
            var tenFileGoc = goc == null ? null : Gon(Path.GetFileName(yc.TenFileGoc ?? ""), 260) ?? "goc.vsdx";
            var vsdx = GiaiMaVsdx(yc.Vsdx, out _); // bản xuất hỏng thì bỏ, vẫn còn .drawio

            try
            {
                var moi = new ItSoDoThietKe
                {
                    Ten = ten, NoiDung = yc.NoiDung, AnhXemTruoc = AnhHopLe(yc.AnhXemTruoc), PhienBan = 1, MaGui = yc.MaGui,
                    IdNguoiTao = IdToi(), NguoiTao = TenToi(), NgayTao = DateTime.Now, TenFileGoc = tenFileGoc
                };
                await using var gd = await _context.Database.BeginTransactionAsync();
                _context.ItSoDoThietKes.Add(moi);
                await _context.SaveChangesAsync();
                GhiLichSu(moi.IdSoDo, ItSoDoThietKeLichSu.Tao, $"Tạo sơ đồ \"{ten}\" ({yc.NoiDung!.Length / 1024} KB)");
                if (tenFileGoc != null)
                    GhiLichSu(moi.IdSoDo, ItSoDoThietKeLichSu.NhapVisio, $"Mở từ file Visio \"{tenFileGoc}\" ({goc!.Length / 1024} KB)");
                await _context.SaveChangesAsync();
                await gd.CommitAsync();
                var (duongDan, canhBao) = await GhiFileChiaSeAsync(moi.IdSoDo, yc.NoiDung, vsdx, goc);
                return Json(new
                {
                    thanhCong = true, thongBao = "Đã lưu.",
                    duLieu = new { idSoDo = moi.IdSoDo, phienBan = 1, ten, duongDan, canhBaoFile = canhBao, tenFileGoc }
                });
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && (sql.Number == 2601 || sql.Number == 2627))
            {
                _context.ChangeTracker.Clear();
                var cu = await _context.ItSoDoThietKes.Where(x => x.MaGui == yc.MaGui)
                    .Select(x => new { x.IdSoDo, x.PhienBan, x.Ten }).FirstOrDefaultAsync();
                return Json(new { thanhCong = true, thongBao = "Đã lưu.", duLieu = new { idSoDo = cu?.IdSoDo, phienBan = cu?.PhienBan, ten = cu?.Ten } });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        private static string? KiemTraNoiDung(string? noiDung)
        {
            if (noiDung == null || !noiDung.TrimStart().StartsWith('<')) return "Nội dung sơ đồ không hợp lệ.";
            if (noiDung.Length > NoiDungToiDa) return $"Sơ đồ quá lớn (tối đa {NoiDungToiDa / 1024 / 1024} MB), bớt ảnh nhúng rồi lưu lại.";
            return null;
        }

        // Ảnh xem trước chỉ nhận SVG base64 (hiển thị qua <img> nên script trong SVG không chạy); quá to thì bỏ, không chặn lưu
        private static string? AnhHopLe(string? anh) =>
            anh != null && anh.StartsWith(TienToAnh, StringComparison.Ordinal) && anh.Length <= AnhToiDa ? anh : null;

        public record YeuCauLuu(string? NoiDung, string? AnhXemTruoc, int PhienBan, string? Vsdx = null,
            string? NoiDungB64 = null, string? AnhB64 = null);

        /// <summary>
        /// Ghi đè nội dung CHỈ KHI phien_ban trong DB vẫn bằng bản client đang sửa (1 câu UPDATE có điều kiện,
        /// nên 2 người cùng lưu không ghi đè mất bản của nhau). Lưu lại cùng nội dung 2 lần không sinh dữ liệu thừa
        /// ngoài 1 dòng nhật ký.
        /// </summary>
        [HttpPost("/ThietKeSoDo/{id:int}/Luu")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(GuiToiDa)]
        public async Task<IActionResult> Luu(int id, [FromBody] YeuCauLuu yc)
        {
            if (yc == null) return Json(new { thanhCong = false, thongBao = "Nội dung sơ đồ không hợp lệ." });
            var (noiDung, anhGui, loiMa) = GiaiMaNoiDung(yc.NoiDung, yc.AnhXemTruoc, yc.NoiDungB64, yc.AnhB64);
            if (loiMa != null) return Json(new { thanhCong = false, thongBao = loiMa });
            yc = yc with { NoiDung = noiDung, AnhXemTruoc = anhGui };
            var loi = KiemTraNoiDung(yc.NoiDung);
            if (loi != null) return Json(new { thanhCong = false, thongBao = loi });
            var anh = AnhHopLe(yc!.AnhXemTruoc);

            try
            {
                var sd = await _context.ItSoDoThietKes.AsNoTracking()
                    .Where(x => x.IdSoDo == id && x.NgayXoa == null)
                    .Select(x => new ItSoDoThietKe { IdSoDo = x.IdSoDo, IdNguoiTao = x.IdNguoiTao, CongKhai = x.CongKhai })
                    .FirstOrDefaultAsync();
                if (sd == null) return Json(new { thanhCong = false, thongBao = "Sơ đồ không tồn tại hoặc đã bị xoá." });
                if (!DuocSua(sd)) return Json(new { thanhCong = false, thongBao = "Bạn chỉ được xem sơ đồ này, không được sửa." });

                var nguoi = TenToi();
                var bayGio = DateTime.Now;
                await using var gd = await _context.Database.BeginTransactionAsync();
                var soDong = await _context.ItSoDoThietKes
                    .Where(x => x.IdSoDo == id && x.NgayXoa == null && x.PhienBan == yc.PhienBan)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.NoiDung, yc.NoiDung)
                        .SetProperty(x => x.AnhXemTruoc, x => anh ?? x.AnhXemTruoc)
                        .SetProperty(x => x.PhienBan, x => x.PhienBan + 1)
                        .SetProperty(x => x.NguoiCapNhat, nguoi)
                        .SetProperty(x => x.NgayCapNhat, bayGio));
                if (soDong == 0)
                {
                    var hienTai = await _context.ItSoDoThietKes.Where(x => x.IdSoDo == id)
                        .Select(x => new { x.NguoiCapNhat, x.NgayCapNhat }).FirstOrDefaultAsync();
                    return Json(new
                    {
                        thanhCong = false, xungDot = true,
                        thongBao = $"{hienTai?.NguoiCapNhat ?? "Người khác"} vừa lưu sơ đồ này lúc {hienTai?.NgayCapNhat:HH:mm dd/MM}. "
                                   + "Bản của bạn CHƯA được lưu — tải lại để xem bản mới (nên Xuất file giữ bản của bạn trước)."
                    });
                }
                GhiLichSu(id, ItSoDoThietKeLichSu.Luu, $"Lưu phiên bản {yc.PhienBan + 1} ({yc.NoiDung.Length / 1024} KB)");
                await _context.SaveChangesAsync();
                await gd.CommitAsync();
                var (duongDan, canhBao) = await GhiFileChiaSeAsync(id, yc.NoiDung, GiaiMaVsdx(yc.Vsdx, out _), null);
                return Json(new { thanhCong = true, thongBao = "Đã lưu.", duLieu = new { phienBan = yc.PhienBan + 1, duongDan, canhBaoFile = canhBao } });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        public record YeuCauSua(string? Ten, bool? CongKhai);

        /// <summary>Đổi tên và/hoặc bật tắt công khai (gửi trường nào đổi trường đó).</summary>
        [HttpPost("/ThietKeSoDo/{id:int}/CapNhat")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CapNhat(int id, [FromBody] YeuCauSua yc)
        {
            try
            {
                var sd = await TimAsync(id);
                if (sd == null) return Json(new { thanhCong = false, thongBao = "Sơ đồ không tồn tại hoặc đã bị xoá." });
                if (!DuocSua(sd)) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền sửa sơ đồ này." });

                if (yc?.Ten != null)
                {
                    var ten = Gon(yc.Ten, 200);
                    if (ten == null) return Json(new { thanhCong = false, thongBao = "Tên sơ đồ không được để trống." });
                    if (ten != sd.Ten) { GhiLichSu(id, ItSoDoThietKeLichSu.DoiTen, $"\"{sd.Ten}\" → \"{ten}\""); sd.Ten = ten; }
                }
                // File trên share đổi tên theo; không đổi được (đích đã có / share lỗi) thì giữ tên file cũ, sơ đồ vẫn đổi tên
                string? canhBao = null;
                if (sd.FileChiaSe != null && ThuMucBanVe() != null && _context.Entry(sd).Property(x => x.Ten).IsModified)
                {
                    try
                    {
                        var relMoi = await ChonFileChiaSeAsync(id, sd.IdNguoiTao, sd.Ten);
                        if (!string.Equals(relMoi, sd.FileChiaSe, StringComparison.OrdinalIgnoreCase))
                        {
                            if (DoiChoFile(sd.FileChiaSe, relMoi)) sd.FileChiaSe = relMoi;
                            else canhBao = "Tên file trên thư mục chia sẻ chưa đổi được (đã có file trùng tên).";
                        }
                    }
                    catch (Exception ex) { canhBao = "Chưa đổi được tên file trên thư mục chia sẻ: " + ex.Message; }
                }
                if (yc?.CongKhai != null && yc.CongKhai.Value != sd.CongKhai)
                {
                    sd.CongKhai = yc.CongKhai.Value;
                    GhiLichSu(id, ItSoDoThietKeLichSu.ChiaSe, sd.CongKhai ? "Bật công khai" : "Tắt công khai");
                }
                await _context.SaveChangesAsync();
                return Json(new
                {
                    thanhCong = true, thongBao = "Đã cập nhật.",
                    duLieu = new { ten = sd.Ten, congKhai = sd.CongKhai, duongDan = DuongDanDayDu(sd.FileChiaSe), canhBaoFile = canhBao }
                });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        /// <summary>Xoá mềm; bấm 2 lần thì lần sau thấy đã xoá và vẫn báo thành công.</summary>
        [HttpPost("/ThietKeSoDo/{id:int}/Xoa")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Xoa(int id)
        {
            try
            {
                var sd = await _context.ItSoDoThietKes.FirstOrDefaultAsync(x => x.IdSoDo == id);
                if (sd == null) return Json(new { thanhCong = false, thongBao = "Sơ đồ không tồn tại." });
                if (!DuocSua(sd)) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xoá sơ đồ này." });
                if (sd.NgayXoa != null) return Json(new { thanhCong = true, thongBao = "Đã xoá." });
                sd.NgayXoa = DateTime.Now;
                sd.NguoiXoa = TenToi();
                // Share chỉ giữ bản ĐANG DÙNG → chuyển file sang <mã NV>\_DaXoa (không xoá cứng, còn truy vết được)
                if (sd.FileChiaSe != null && ThuMucBanVe() != null)
                {
                    try
                    {
                        var relXoa = Path.Combine(Path.GetDirectoryName(sd.FileChiaSe) ?? "", "_DaXoa",
                            $"{Path.GetFileName(sd.FileChiaSe)} {sd.NgayXoa:yyyyMMdd_HHmmss}");
                        if (DoiChoFile(sd.FileChiaSe, relXoa)) sd.FileChiaSe = relXoa;
                    }
                    catch { /* share lỗi: sơ đồ vẫn xoá mềm trong DB, file để nguyên chỗ cũ */ }
                }
                GhiLichSu(id, ItSoDoThietKeLichSu.Xoa, $"Xoá sơ đồ \"{sd.Ten}\"");
                await _context.SaveChangesAsync();
                return Json(new { thanhCong = true, thongBao = "Đã xoá." });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }
    }
}
