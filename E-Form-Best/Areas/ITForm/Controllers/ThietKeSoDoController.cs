using System.Security.Claims;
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

        // XML draw.io có ảnh nhúng có thể to; chặn ở mức đủ rộng nhưng không để 1 lần lưu làm đầy DB.
        private const int NoiDungToiDa = 20 * 1024 * 1024;
        private const int AnhToiDa = 3 * 1024 * 1024;
        private const string TienToAnh = "data:image/svg+xml;base64,";

        public ThietKeSoDoController(ITFormContext context) => _context = context;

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

        /// <summary>Sơ đồ còn sống (chưa xoá mềm) theo id; null nếu không có.</summary>
        private Task<ItSoDoThietKe?> TimAsync(int id) =>
            _context.ItSoDoThietKes.FirstOrDefaultAsync(x => x.IdSoDo == id && x.NgayXoa == null);

        public const string TenMacDinh = "Biểu đồ không có tiêu đề";

        /// <summary>
        /// Vào thẳng trình vẽ với sơ đồ trống như draw.io; CHƯA tạo bản ghi (mở trang không sinh rác DB),
        /// lần lưu đầu tiên mới tạo qua LuuMoi. Danh sách sơ đồ mở bằng nút "Mở" trên trang vẽ.
        /// </summary>
        [HttpGet("/ThietKeSoDo")]
        public IActionResult Index()
        {
            ViewBag.IdSoDo = 0;
            ViewBag.Ten = TenMacDinh;
            ViewBag.DuocSua = true;
            ViewBag.CongKhai = false;
            ViewBag.LaQuanTri = LaQuanTri();
            return View("Ve");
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
                        x.IdSoDo, x.Ten, x.AnhXemTruoc, x.CongKhai, x.NguoiTao, x.NguoiCapNhat,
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
                        nguoiTao = x.NguoiTao, nguoiCapNhat = x.NguoiCapNhat,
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
                .Select(x => new ItSoDoThietKe { IdSoDo = x.IdSoDo, Ten = x.Ten, IdNguoiTao = x.IdNguoiTao, CongKhai = x.CongKhai })
                .FirstOrDefaultAsync();
            if (sd == null) return NotFound();
            if (!DuocXem(sd)) return Forbid();
            ViewBag.IdSoDo = sd.IdSoDo;
            ViewBag.Ten = sd.Ten;
            ViewBag.DuocSua = DuocSua(sd);
            ViewBag.CongKhai = sd.CongKhai;
            ViewBag.LaQuanTri = LaQuanTri();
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
                        IdNguoiTao = x.IdNguoiTao, CongKhai = x.CongKhai
                    })
                    .FirstOrDefaultAsync();
                if (sd == null) return Json(new { thanhCong = false, thongBao = "Sơ đồ không tồn tại hoặc đã bị xoá." });
                if (!DuocXem(sd)) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem sơ đồ này." });
                return Json(new
                {
                    thanhCong = true,
                    duLieu = new { ten = sd.Ten, noiDung = sd.NoiDung ?? "", phienBan = sd.PhienBan, duocSua = DuocSua(sd), congKhai = sd.CongKhai }
                });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        public record YeuCauLuuMoi(string? Ten, string? NoiDung, string? AnhXemTruoc, Guid? MaGui);

        /// <summary>
        /// Lưu lần đầu sơ đồ mở từ /ThietKeSoDo (chưa có id): tạo bản ghi kèm luôn nội dung.
        /// Chống tạo trùng bằng ma_gui (client giữ cố định tới khi tạo xong): lần trùng trả lại đúng sơ đồ đã tạo.
        /// </summary>
        [HttpPost("/ThietKeSoDo/LuuMoi")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(NoiDungToiDa + AnhToiDa + 1024 * 1024)]
        public async Task<IActionResult> LuuMoi([FromBody] YeuCauLuuMoi yc)
        {
            var loi = KiemTraNoiDung(yc?.NoiDung);
            if (loi != null) return Json(new { thanhCong = false, thongBao = loi });
            if (yc!.MaGui == null || yc.MaGui == Guid.Empty) return Json(new { thanhCong = false, thongBao = "Thiếu mã gửi, tải lại trang rồi thử lại." });
            if (IdToi() == 0) return Json(new { thanhCong = false, thongBao = "Không xác định được người dùng, đăng nhập lại." });
            var ten = Gon(yc.Ten, 200) ?? TenMacDinh;

            try
            {
                var moi = new ItSoDoThietKe
                {
                    Ten = ten, NoiDung = yc.NoiDung, AnhXemTruoc = AnhHopLe(yc.AnhXemTruoc), PhienBan = 1, MaGui = yc.MaGui,
                    IdNguoiTao = IdToi(), NguoiTao = TenToi(), NgayTao = DateTime.Now
                };
                await using var gd = await _context.Database.BeginTransactionAsync();
                _context.ItSoDoThietKes.Add(moi);
                await _context.SaveChangesAsync();
                GhiLichSu(moi.IdSoDo, ItSoDoThietKeLichSu.Tao, $"Tạo sơ đồ \"{ten}\" ({yc.NoiDung!.Length / 1024} KB)");
                await _context.SaveChangesAsync();
                await gd.CommitAsync();
                return Json(new { thanhCong = true, thongBao = "Đã lưu.", duLieu = new { idSoDo = moi.IdSoDo, phienBan = 1, ten } });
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

        public record YeuCauLuu(string? NoiDung, string? AnhXemTruoc, int PhienBan);

        /// <summary>
        /// Ghi đè nội dung CHỈ KHI phien_ban trong DB vẫn bằng bản client đang sửa (1 câu UPDATE có điều kiện,
        /// nên 2 người cùng lưu không ghi đè mất bản của nhau). Lưu lại cùng nội dung 2 lần không sinh dữ liệu thừa
        /// ngoài 1 dòng nhật ký.
        /// </summary>
        [HttpPost("/ThietKeSoDo/{id:int}/Luu")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(NoiDungToiDa + AnhToiDa + 1024 * 1024)]
        public async Task<IActionResult> Luu(int id, [FromBody] YeuCauLuu yc)
        {
            var loi = KiemTraNoiDung(yc?.NoiDung);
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
                return Json(new { thanhCong = true, thongBao = "Đã lưu.", duLieu = new { phienBan = yc.PhienBan + 1 } });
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
                if (yc?.CongKhai != null && yc.CongKhai.Value != sd.CongKhai)
                {
                    sd.CongKhai = yc.CongKhai.Value;
                    GhiLichSu(id, ItSoDoThietKeLichSu.ChiaSe, sd.CongKhai ? "Bật công khai" : "Tắt công khai");
                }
                await _context.SaveChangesAsync();
                return Json(new { thanhCong = true, thongBao = "Đã cập nhật.", duLieu = new { ten = sd.Ten, congKhai = sd.CongKhai } });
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
                GhiLichSu(id, ItSoDoThietKeLichSu.Xoa, $"Xoá sơ đồ \"{sd.Ten}\"");
                await _context.SaveChangesAsync();
                return Json(new { thanhCong = true, thongBao = "Đã xoá." });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }
    }
}
