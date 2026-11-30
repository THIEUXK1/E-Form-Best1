using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using E_Form_Best.Context;
using E_Form_Best.Models.ITForm;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace E_Form_Best.Areas.NhaAn.Controllers
{
    /// <summary>
    /// Đặt món nhà ăn (/NhaAn#datdoan) + hoá đơn (/NhaAn#hoadon) + duyệt tài khoản đặt món.
    /// Luồng: người dùng điền SĐT/họ tên/phòng ban/email → gửi yêu cầu → NhaAnQuanLy hoặc All duyệt →
    /// từ đó đặt món được nhiều lần (không phải kích hoạt lại). Quản lý có thể khoá tài khoản.
    /// Hoá đơn: mỗi người xem/huỷ đơn của mình (trước giờ chốt); quản lý xem tất cả + tổng số lượng từng món.
    /// </summary>
    [Area("NhaAn")]
    public class NhaAnDatMonController : Controller
    {
        private readonly ITFormContext _context;
        private readonly IConfiguration _config;

        public NhaAnDatMonController(ITFormContext context, IConfiguration config)
        {
            _context = context;
            _config = config;
        }

        public record CaDat(string Ma, string Ten, string GioAn, string GioChot);
        public record TaiKhoanVao(string? SoDienThoai, string? HoTen, string? PhongBan, string? Email);
        public record DuyetVao(int IdNguoiDung, string? HanhDong, string? LyDo);
        public record MonDatVao(int IdMon, int SoLuong);
        public record MonAnVao(int? IdMon, string? Loai, string? Phan, string? Nhom, string? TenMon, string? TenMonTrung, string? MoTa, decimal? Gia, bool Hien = true);
        public record XoaMonVao(int IdMon);
        public record DatMonVao(Guid MaGui, string? Ngay, string? Ca, string? GhiChu, List<MonDatVao>? DsMon);
        public record HuyDonVao(int IdDon);

        private static readonly Regex MauSdt = new(@"^(?:\+?84|0)(3|5|7|8|9)\d{8}$", RegexOptions.Compiled);
        private static readonly Regex MauEmail = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

        private const string DoiTuongMon = "MON_AN";

        private bool CoQuyenQuanLy() => User.IsInRole("NhaAnQuanLy") || User.IsInRole("All");
        private int? IdNguoiDung => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
        private string? NguoiThaoTac => User.Identity?.Name;
        private JsonResult Loi(string thongBao) => Json(new { thanhCong = false, thongBao });

        private List<CaDat> DsCa() => _config.GetSection("NhaAn:Ca").GetChildren()
            .Select(x => new CaDat(x["Ma"] ?? "", x["Ten"] ?? x["Ma"] ?? "", x["GioAn"] ?? "", x["GioChot"] ?? ""))
            .Where(x => x.Ma != "")
            .ToList();
        private CaDat? TimCa(string? ma) => DsCa().FirstOrDefault(x => x.Ma.Equals(ma?.Trim(), StringComparison.OrdinalIgnoreCase));
        private int SoNgayToiDa => int.TryParse(_config["NhaAn:DatMon:SoNgayToiDa"], out var n) && n > 0 ? n : 7;
        private int SoLuongToiDa => int.TryParse(_config["NhaAn:DatMon:SoLuongToiDa"], out var n) && n > 0 ? Math.Min(n, 99) : 50;

        private static DateTime? DocNgay(string? s) =>
            DateTime.TryParseExact(s?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.Date : null;

        /// <summary>Hết hạn đặt/huỷ khi qua giờ chốt của bữa trong ngày ăn (không cấu hình giờ chốt = chốt lúc 0h ngày đó).</summary>
        private static bool DaChot(DateTime ngay, CaDat ca) =>
            DateTime.Now >= (TimeSpan.TryParseExact(ca.GioChot, @"hh\:mm", CultureInfo.InvariantCulture, out var t) ? ngay.Date + t : ngay.Date);

        /// <summary>Chuẩn hoá SĐT di động VN về dạng 0xxxxxxxxx; null nếu sai định dạng.</summary>
        private static string? ChuanSdt(string? s)
        {
            var so = Regex.Replace(s ?? "", @"[\s.\-()]", "");
            if (!MauSdt.IsMatch(so)) return null;
            return so.StartsWith("+84") ? "0" + so[3..] : so.StartsWith("84") ? "0" + so[2..] : so;
        }

        private void GhiLichSu(string doiTuong, int id, string hanhDong, string? noiDung)
        {
            _context.NaLichSus.Add(new NaLichSu
            {
                ThoiGian = DateTime.Now,
                NguoiThaoTac = NguoiThaoTac,
                DoiTuong = doiTuong,
                IdDoiTuong = id,
                HanhDong = hanhDong,
                NoiDung = noiDung?.Length > 2000 ? noiDung[..2000] : noiDung,
            });
        }

        private static object TaiKhoanJson(NaTaiKhoan t) => new
        {
            idNguoiDung = t.IdNguoiDung,
            soDienThoai = t.SoDienThoai,
            hoTen = t.HoTen,
            phongBan = t.PhongBan,
            email = t.Email,
            trangThai = t.TrangThai,
            ngayGui = t.NgayGui.ToString("dd/MM/yyyy HH:mm"),
            nguoiDuyet = t.NguoiDuyet,
            ngayDuyet = t.NgayDuyet?.ToString("dd/MM/yyyy HH:mm"),
            lyDo = t.LyDo,
        };

        #region Tài khoản đặt món

        /// <summary>Trạng thái tài khoản đặt món của mình + thông tin điền sẵn từ hồ sơ + danh sách bữa còn đặt được.</summary>
        [HttpGet("/NhaAn/TaiKhoan")]
        public async Task<IActionResult> TaiKhoan()
        {
            var idNd = IdNguoiDung;
            if (idNd == null) return Loi("Phiên đăng nhập không hợp lệ, hãy đăng nhập lại.");
            try
            {
                var tk = await _context.NaTaiKhoans.AsNoTracking().FirstOrDefaultAsync(x => x.IdNguoiDung == idNd);
                var hoSo = await _context.Users.AsNoTracking().Where(u => u.IdNguoiDung == idNd)
                    .Select(u => new { u.HoTen, u.PhongBan, u.SoDienThoai, u.Tk }).FirstOrDefaultAsync();

                // Các ngày còn đặt được: hôm nay → +SoNgayToiDa, mỗi ngày kèm các bữa chưa chốt
                var dsCa = DsCa();
                var dsNgay = Enumerable.Range(0, SoNgayToiDa + 1)
                    .Select(i => DateTime.Today.AddDays(i))
                    .Select(n => new { ngay = n.ToString("yyyy-MM-dd"), dsCa = dsCa.Where(c => !DaChot(n, c)).Select(c => c.Ma).ToList() })
                    .Where(x => x.dsCa.Count > 0)
                    .ToList();

                return Json(new
                {
                    thanhCong = true,
                    duLieu = new
                    {
                        taiKhoan = tk == null ? null : TaiKhoanJson(tk),
                        dienSan = new { hoTen = hoSo?.HoTen, phongBan = hoSo?.PhongBan, soDienThoai = hoSo?.SoDienThoai, maNv = hoSo?.Tk },
                        laQuanLy = CoQuyenQuanLy(),
                        dsCa,
                        dsNgay,
                        soLuongToiDa = SoLuongToiDa,
                    }
                });
            }
            catch (Exception ex)
            {
                return Loi("Không tải được tài khoản đặt món: " + ex.Message);
            }
        }

        /// <summary>Gửi (hoặc gửi lại sau khi bị từ chối) yêu cầu kích hoạt. Đã duyệt thì chỉ cập nhật thông tin liên hệ.</summary>
        [HttpPost("/NhaAn/TaiKhoan/Gui")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GuiTaiKhoan([FromBody] TaiKhoanVao vao)
        {
            var idNd = IdNguoiDung;
            if (idNd == null) return Loi("Phiên đăng nhập không hợp lệ, hãy đăng nhập lại.");
            var sdt = ChuanSdt(vao?.SoDienThoai);
            var hoTen = vao?.HoTen?.Trim() ?? "";
            var phongBan = vao?.PhongBan?.Trim() ?? "";
            var email = string.IsNullOrWhiteSpace(vao?.Email) ? null : vao!.Email!.Trim();
            if (sdt == null) return Loi("Số điện thoại di động không hợp lệ (10 số, bắt đầu 03/05/07/08/09).");
            if (hoTen == "" || hoTen.Length > 100) return Loi("Nhập họ tên (tối đa 100 ký tự).");
            if (phongBan == "" || phongBan.Length > 200) return Loi("Nhập phòng ban (tối đa 200 ký tự).");
            if (email != null && (email.Length > 150 || !MauEmail.IsMatch(email))) return Loi("Email không hợp lệ.");
            try
            {
                var tk = await _context.NaTaiKhoans.FirstOrDefaultAsync(x => x.IdNguoiDung == idNd);
                string thongBao;
                if (tk == null)
                {
                    tk = new NaTaiKhoan { IdNguoiDung = idNd.Value, NgayGui = DateTime.Now, TrangThai = NaTaiKhoan.ChoDuyet };
                    _context.NaTaiKhoans.Add(tk);
                    thongBao = "Đã gửi yêu cầu kích hoạt, chờ quản lý nhà ăn duyệt.";
                }
                else if (tk.TrangThai == NaTaiKhoan.Khoa)
                {
                    return Loi("Tài khoản đặt món đã bị khoá" + (string.IsNullOrWhiteSpace(tk.LyDo) ? "" : ": " + tk.LyDo) + ". Liên hệ quản lý nhà ăn.");
                }
                else if (tk.TrangThai == NaTaiKhoan.DaDuyet)
                {
                    thongBao = "Đã cập nhật thông tin liên hệ.";
                }
                else
                {
                    // Chờ duyệt: sửa thông tin; bị từ chối: gửi lại → về chờ duyệt
                    tk.TrangThai = NaTaiKhoan.ChoDuyet;
                    tk.NgayGui = DateTime.Now;
                    tk.LyDo = null;
                    thongBao = "Đã gửi lại yêu cầu kích hoạt, chờ quản lý nhà ăn duyệt.";
                }
                tk.SoDienThoai = sdt;
                tk.HoTen = hoTen;
                tk.PhongBan = phongBan;
                tk.Email = email;
                tk.NgayCapNhat = DateTime.Now;
                GhiLichSu(NaLichSu.DoiTuongKichHoat, idNd.Value, "GUI", $"{hoTen} · {sdt} · {phongBan}{(email == null ? "" : " · " + email)} → {tk.TrangThai}");
                await _context.SaveChangesAsync();
                return Json(new { thanhCong = true, thongBao, duLieu = TaiKhoanJson(tk) });
            }
            catch (DbUpdateException)
            {
                return Loi("Yêu cầu vừa được gửi ở lượt bấm khác, tải lại trang để xem trạng thái.");
            }
            catch (Exception ex)
            {
                return Loi("Không gửi được: " + ex.Message);
            }
        }

        /// <summary>Quản lý: danh sách yêu cầu / tài khoản đặt món.</summary>
        [HttpGet("/NhaAn/TaiKhoan/DanhSach")]
        public async Task<IActionResult> DanhSachTaiKhoan(string? trangThai)
        {
            if (!CoQuyenQuanLy()) return Loi("Bạn không có quyền duyệt tài khoản đặt món.");
            try
            {
                var q = _context.NaTaiKhoans.AsNoTracking();
                if (!string.IsNullOrWhiteSpace(trangThai)) q = q.Where(x => x.TrangThai == trangThai);
                var ds = await (from t in q
                                join u in _context.Users.AsNoTracking() on t.IdNguoiDung equals u.IdNguoiDung
                                orderby t.TrangThai == NaTaiKhoan.ChoDuyet descending, t.NgayGui descending
                                select new { t, u.Tk })
                                .Take(500)
                                .ToListAsync();
                var dem = await _context.NaTaiKhoans.AsNoTracking()
                    .GroupBy(x => x.TrangThai).Select(g => new { g.Key, So = g.Count() }).ToListAsync();
                return Json(new
                {
                    thanhCong = true,
                    duLieu = new
                    {
                        ds = ds.Select(x => new { maNv = x.Tk, taiKhoan = TaiKhoanJson(x.t) }),
                        dem = dem.ToDictionary(x => x.Key, x => x.So),
                    }
                });
            }
            catch (Exception ex)
            {
                return Loi("Không tải được danh sách: " + ex.Message);
            }
        }

        /// <summary>Quản lý: DUYET / TU_CHOI / KHOA / MO_KHOA một tài khoản.</summary>
        [HttpPost("/NhaAn/TaiKhoan/Duyet")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DuyetTaiKhoan([FromBody] DuyetVao vao)
        {
            if (!CoQuyenQuanLy()) return Loi("Bạn không có quyền duyệt tài khoản đặt món.");
            var lyDo = string.IsNullOrWhiteSpace(vao?.LyDo) ? null : vao!.LyDo!.Trim();
            if (lyDo?.Length > 300) return Loi("Lý do tối đa 300 ký tự.");
            try
            {
                var tk = await _context.NaTaiKhoans.FirstOrDefaultAsync(x => x.IdNguoiDung == vao!.IdNguoiDung);
                if (tk == null) return Loi("Không tìm thấy yêu cầu kích hoạt.");
                var truoc = tk.TrangThai;
                switch (vao!.HanhDong)
                {
                    case "DUYET":
                    case "MO_KHOA":
                        tk.TrangThai = NaTaiKhoan.DaDuyet;
                        tk.LyDo = null;
                        break;
                    case "TU_CHOI":
                        if (lyDo == null) return Loi("Nhập lý do từ chối để người gửi biết.");
                        tk.TrangThai = NaTaiKhoan.TuChoi;
                        tk.LyDo = lyDo;
                        break;
                    case "KHOA":
                        tk.TrangThai = NaTaiKhoan.Khoa;
                        tk.LyDo = lyDo;
                        break;
                    default:
                        return Loi("Thao tác không hợp lệ.");
                }
                if (truoc == tk.TrangThai) return Json(new { thanhCong = true, thongBao = "Không có gì thay đổi.", duLieu = TaiKhoanJson(tk) });
                tk.NguoiDuyet = NguoiThaoTac;
                tk.NgayDuyet = DateTime.Now;
                tk.NgayCapNhat = DateTime.Now;
                GhiLichSu(NaLichSu.DoiTuongKichHoat, tk.IdNguoiDung, vao.HanhDong!, $"{tk.HoTen}: {truoc} → {tk.TrangThai}{(lyDo == null ? "" : " · " + lyDo)}");
                await _context.SaveChangesAsync();
                var thongBao = tk.TrangThai switch
                {
                    NaTaiKhoan.DaDuyet => $"Đã duyệt {tk.HoTen}.",
                    NaTaiKhoan.TuChoi => $"Đã từ chối {tk.HoTen}.",
                    _ => $"Đã khoá {tk.HoTen}.",
                };
                return Json(new { thanhCong = true, thongBao, duLieu = TaiKhoanJson(tk) });
            }
            catch (Exception ex)
            {
                return Loi("Không lưu được: " + ex.Message);
            }
        }

        #endregion

        #region Danh sách món

        private static object MonJson(NaMonAn m) => new
        {
            idMon = m.IdMon, loai = m.Loai, phan = m.Phan, phanTrung = m.PhanTrung, nhom = m.Nhom, nhomTrung = m.NhomTrung,
            tenMon = m.TenMon, tenMonTrung = m.TenMonTrung, moTa = m.MoTa, gia = m.Gia, hien = m.Hien, thuTu = m.ThuTu,
            nguoiCapNhat = m.NguoiCapNhat ?? m.NguoiTao, ngayCapNhat = (m.NgayCapNhat ?? m.NgayTao).ToString("dd/MM/yyyy HH:mm"),
        };

        /// <summary>Danh sách món cho trang Đặt đồ ăn. Quản lý với tatCa=true lấy cả món đang ẩn (tab Quản lý món).</summary>
        [HttpGet("/NhaAn/MonAn")]
        public async Task<IActionResult> MonAn(bool tatCa = false)
        {
            if (tatCa && !CoQuyenQuanLy()) return Loi("Bạn không có quyền quản lý món.");
            try
            {
                var q = _context.NaMonAns.AsNoTracking().Where(x => x.NgayXoa == null);
                if (!tatCa) q = q.Where(x => x.Hien);
                var ds = await q.OrderBy(x => x.Loai).ThenBy(x => x.ThuTu).ThenBy(x => x.IdMon).ToListAsync();
                return Json(new { thanhCong = true, duLieu = ds.Select(MonJson) });
            }
            catch (Exception ex)
            {
                return Loi("Không tải được danh sách món: " + ex.Message);
            }
        }

        /// <summary>Quản lý: thêm món (IdMon null) hoặc sửa món — giá, mô tả nguyên liệu, ẩn/hiện, tên, nhóm.</summary>
        [HttpPost("/NhaAn/MonAn/Luu")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> LuuMon([FromBody] MonAnVao vao)
        {
            if (!CoQuyenQuanLy()) return Loi("Bạn không có quyền quản lý món.");
            if (vao == null) return Loi("Thiếu dữ liệu.");
            var loai = vao.Loai == NaMonAn.ComKhach ? NaMonAn.ComKhach : vao.Loai == NaMonAn.ComSuat ? NaMonAn.ComSuat : null;
            var ten = vao.TenMon?.Trim() ?? "";
            var nhom = vao.Nhom?.Trim() ?? "";
            string? Gon(string? x) => string.IsNullOrWhiteSpace(x) ? null : x.Trim();
            var tenTrung = Gon(vao.TenMonTrung);
            var moTa = Gon(vao.MoTa);
            var phan = loai == NaMonAn.ComKhach ? Gon(vao.Phan) : null;
            if (loai == null) return Loi("Chọn loại: Cơm suất hoặc Cơm khách.");
            if (ten == "" || ten.Length > 200) return Loi("Nhập tên món (tối đa 200 ký tự).");
            if (nhom == "" || nhom.Length > 100) return Loi("Nhập nhóm món (tối đa 100 ký tự).");
            if (tenTrung?.Length > 200) return Loi("Tên tiếng Trung tối đa 200 ký tự.");
            if (moTa?.Length > 500) return Loi("Mô tả nguyên liệu tối đa 500 ký tự.");
            if (phan?.Length > 50) return Loi("Phần tối đa 50 ký tự.");
            if (vao.Gia is < 0 or > 100_000_000) return Loi("Giá không hợp lệ.");
            var gia = vao.Gia.HasValue ? Math.Round(vao.Gia.Value, 0) : (decimal?)null;
            try
            {
                var trung = await _context.NaMonAns.AnyAsync(x => x.NgayXoa == null && x.Loai == loai && x.TenMon == ten && x.IdMon != (vao.IdMon ?? 0));
                if (trung) return Loi($"Đã có món \"{ten}\" trong {(loai == NaMonAn.ComKhach ? "cơm khách" : "cơm suất")}.");

                NaMonAn mon;
                string hanhDong, noiDung;
                if (vao.IdMon is null or 0)
                {
                    // Món mới xếp cuối nhóm cùng loại
                    var thuTu = (await _context.NaMonAns.Where(x => x.Loai == loai).MaxAsync(x => (int?)x.ThuTu) ?? 0) + 10;
                    mon = new NaMonAn { Loai = loai, NguoiTao = NguoiThaoTac, NgayTao = DateTime.Now, ThuTu = thuTu };
                    _context.NaMonAns.Add(mon);
                    hanhDong = NaLichSu.Tao;
                    noiDung = $"{ten} · giá {gia?.ToString("N0") ?? "—"}";
                }
                else
                {
                    mon = await _context.NaMonAns.FirstOrDefaultAsync(x => x.IdMon == vao.IdMon && x.NgayXoa == null)
                        ?? throw new KeyNotFoundException();
                    hanhDong = NaLichSu.CapNhat;
                    var doi = new List<string>();
                    if (mon.TenMon != ten) doi.Add($"tên {mon.TenMon} → {ten}");
                    if (mon.Gia != gia) doi.Add($"giá {mon.Gia?.ToString("N0") ?? "—"} → {gia?.ToString("N0") ?? "—"}");
                    if (mon.MoTa != moTa) doi.Add("mô tả");
                    if (mon.Hien != vao.Hien) doi.Add(vao.Hien ? "hiện" : "ẩn");
                    if (mon.Nhom != nhom || mon.Phan != phan || mon.TenMonTrung != tenTrung || mon.Loai != loai) doi.Add("nhóm/tên Trung");
                    if (doi.Count == 0) return Json(new { thanhCong = true, thongBao = "Không có gì thay đổi.", duLieu = MonJson(mon) });
                    noiDung = $"{mon.TenMon}: " + string.Join("; ", doi);
                    mon.NguoiCapNhat = NguoiThaoTac;
                    mon.NgayCapNhat = DateTime.Now;
                }
                // Nhóm đổi → lấy lại tên Trung của nhóm/phần từ món cùng nhóm sẵn có
                if (mon.Nhom != nhom || mon.Loai != loai)
                {
                    var mau = await _context.NaMonAns.AsNoTracking()
                        .Where(x => x.NgayXoa == null && x.Loai == loai && x.Nhom == nhom)
                        .Select(x => new { x.NhomTrung, x.PhanTrung }).FirstOrDefaultAsync();
                    mon.NhomTrung = mau?.NhomTrung;
                    mon.PhanTrung = mau?.PhanTrung;
                }
                mon.Loai = loai;
                mon.Phan = phan;
                mon.Nhom = nhom;
                mon.TenMon = ten;
                mon.TenMonTrung = tenTrung;
                mon.MoTa = moTa;
                mon.Gia = gia;
                mon.Hien = vao.Hien;
                await _context.SaveChangesAsync();
                GhiLichSu(DoiTuongMon, mon.IdMon, hanhDong, noiDung);
                await _context.SaveChangesAsync();
                return Json(new { thanhCong = true, thongBao = hanhDong == NaLichSu.Tao ? $"Đã thêm món {ten}." : $"Đã lưu {ten}.", duLieu = MonJson(mon) });
            }
            catch (KeyNotFoundException)
            {
                return Loi("Không tìm thấy món (có thể đã bị xoá).");
            }
            catch (DbUpdateException)
            {
                return Loi("Món vừa được người khác lưu, tải lại danh sách rồi sửa tiếp.");
            }
            catch (Exception ex)
            {
                return Loi("Không lưu được: " + ex.Message);
            }
        }

        /// <summary>Quản lý: xoá mềm món (đơn cũ vẫn giữ tên + giá món lúc đặt).</summary>
        [HttpPost("/NhaAn/MonAn/Xoa")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> XoaMon([FromBody] XoaMonVao vao)
        {
            if (!CoQuyenQuanLy()) return Loi("Bạn không có quyền quản lý món.");
            try
            {
                var mon = await _context.NaMonAns.FirstOrDefaultAsync(x => x.IdMon == vao.IdMon && x.NgayXoa == null);
                if (mon == null) return Json(new { thanhCong = true, thongBao = "Món đã xoá trước đó." });
                mon.NgayXoa = DateTime.Now;
                mon.NguoiXoa = NguoiThaoTac;
                GhiLichSu(DoiTuongMon, mon.IdMon, NaLichSu.Xoa, mon.TenMon);
                await _context.SaveChangesAsync();
                return Json(new { thanhCong = true, thongBao = $"Đã xoá món {mon.TenMon}." });
            }
            catch (Exception ex)
            {
                return Loi("Không xoá được: " + ex.Message);
            }
        }

        #endregion

        #region Đặt món

        /// <summary>Đặt món: chỉ tài khoản DA_DUYET; món phải có trong danh sách món; MaGui chống bấm đặt 2 lần.</summary>
        [HttpPost("/NhaAn/DatMon")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DatMon([FromBody] DatMonVao vao)
        {
            var idNd = IdNguoiDung;
            if (idNd == null) return Loi("Phiên đăng nhập không hợp lệ, hãy đăng nhập lại.");
            if (vao == null || vao.MaGui == Guid.Empty) return Loi("Thiếu mã đơn, tải lại trang rồi đặt lại.");
            var ngay = DocNgay(vao.Ngay);
            var ca = TimCa(vao.Ca);
            if (ngay == null || ca == null) return Loi("Chọn ngày và bữa ăn.");
            if (ngay < DateTime.Today || ngay > DateTime.Today.AddDays(SoNgayToiDa)) return Loi($"Chỉ đặt được từ hôm nay tới {SoNgayToiDa} ngày tới.");
            if (DaChot(ngay.Value, ca)) return Loi($"{ca.Ten} ngày {ngay:dd/MM} đã chốt lúc {ca.GioChot}, chọn bữa khác.");
            var ghiChu = string.IsNullOrWhiteSpace(vao.GhiChu) ? null : vao.GhiChu.Trim();
            if (ghiChu?.Length > 500) return Loi("Ghi chú tối đa 500 ký tự.");
            if (vao.DsMon == null || vao.DsMon.Count == 0) return Loi("Giỏ món đang trống.");
            if (vao.DsMon.Count > 50) return Loi("Một đơn tối đa 50 món khác nhau.");

            try
            {
                var tk = await _context.NaTaiKhoans.AsNoTracking().FirstOrDefaultAsync(x => x.IdNguoiDung == idNd);
                if (tk?.TrangThai != NaTaiKhoan.DaDuyet) return Loi("Tài khoản đặt món chưa được duyệt.");

                // Đơn đã tạo bằng cùng MaGui (bấm 2 lần / mạng chập chờn gửi lại) → trả lại đơn cũ, không tạo thêm
                var daCo = await _context.NaDonDats.AsNoTracking().Where(x => x.MaGui == vao.MaGui && x.IdNguoiDung == idNd)
                    .Select(x => x.IdDon).FirstOrDefaultAsync();
                if (daCo > 0) return Json(new { thanhCong = true, thongBao = $"Đơn #{daCo} đã được ghi nhận.", duLieu = new { idDon = daCo } });

                // Món phải còn trong danh sách (chưa xoá, đang hiện); giá lấy từ DB, không tin giá client gửi
                var idMons = vao.DsMon.Select(x => x.IdMon).Distinct().ToList();
                var dsMon = await _context.NaMonAns.AsNoTracking()
                    .Where(x => idMons.Contains(x.IdMon) && x.NgayXoa == null && x.Hien)
                    .ToDictionaryAsync(x => x.IdMon);
                var chiTiet = new List<NaDonDatChiTiet>();
                foreach (var m in vao.DsMon)
                {
                    if (!dsMon.TryGetValue(m.IdMon, out var mon)) return Loi("Có món trong giỏ không còn bán, xoá khỏi giỏ rồi đặt lại.");
                    if (m.SoLuong < 1 || m.SoLuong > SoLuongToiDa) return Loi($"Số lượng \"{mon.TenMon}\" phải từ 1 đến {SoLuongToiDa}.");
                    var trung = chiTiet.FirstOrDefault(x => x.IdMon == mon.IdMon);
                    if (trung != null) { trung.SoLuong = Math.Min(trung.SoLuong + m.SoLuong, SoLuongToiDa); continue; }
                    chiTiet.Add(new NaDonDatChiTiet
                    {
                        IdMon = mon.IdMon, Loai = mon.Loai, Nhom = mon.Nhom, TenMon = mon.TenMon, TenMonTrung = mon.TenMonTrung,
                        SoLuong = m.SoLuong, DonGia = mon.Gia,
                    });
                }
                var tongTien = chiTiet.Sum(x => (x.DonGia ?? 0) * x.SoLuong);

                var don = new NaDonDat
                {
                    IdNguoiDung = idNd.Value,
                    SoDienThoai = tk.SoDienThoai,
                    Ngay = ngay.Value,
                    Ca = ca.Ma,
                    GhiChu = ghiChu,
                    TrangThai = NaDonDat.Dat,
                    MaGui = vao.MaGui,
                    NgayTao = DateTime.Now,
                    ChiTiets = chiTiet,
                };
                _context.NaDonDats.Add(don);
                await _context.SaveChangesAsync();
                GhiLichSu(NaLichSu.DoiTuongDonDat, don.IdDon, NaLichSu.Tao,
                    $"{ngay:dd/MM/yyyy} · {ca.Ten}: " + string.Join(", ", chiTiet.Select(x => $"{x.TenMon} x{x.SoLuong}")));
                await _context.SaveChangesAsync();
                return Json(new
                {
                    thanhCong = true,
                    thongBao = $"Đặt món thành công — đơn #{don.IdDon} ({ca.Ten} {ngay:dd/MM})" + (tongTien > 0 ? $", {tongTien:N0}đ." : "."),
                    duLieu = new { idDon = don.IdDon }
                });
            }
            catch (DbUpdateException)
            {
                // UNIQUE ma_gui: lượt bấm song song đã tạo đơn
                return Json(new { thanhCong = true, thongBao = "Đơn đã được ghi nhận." });
            }
            catch (Exception ex)
            {
                return Loi("Không đặt được món: " + ex.Message);
            }
        }

        #endregion

        #region Hoá đơn

        /// <summary>
        /// Hoá đơn trong khoảng ngày. Người thường: chỉ đơn của mình. Quản lý với tatCa=true: mọi đơn + tổng số lượng từng món.
        /// </summary>
        [HttpGet("/NhaAn/HoaDon")]
        public async Task<IActionResult> HoaDon(string? tuNgay, string? denNgay, string? ca, bool tatCa = false, bool kemHuy = false)
        {
            var idNd = IdNguoiDung;
            if (idNd == null) return Loi("Phiên đăng nhập không hợp lệ, hãy đăng nhập lại.");
            if (tatCa && !CoQuyenQuanLy()) return Loi("Bạn chỉ xem được đơn của mình.");
            var tu = DocNgay(tuNgay) ?? DateTime.Today;
            var den = DocNgay(denNgay) ?? tu.AddDays(6);
            if (den < tu || (den - tu).TotalDays > 62) return Loi("Khoảng ngày không hợp lệ (tối đa 62 ngày).");
            try
            {
                var q = _context.NaDonDats.AsNoTracking().Where(x => x.Ngay >= tu && x.Ngay <= den);
                if (!tatCa) q = q.Where(x => x.IdNguoiDung == idNd);
                if (!string.IsNullOrWhiteSpace(ca)) q = q.Where(x => x.Ca == ca);
                if (!kemHuy) q = q.Where(x => x.TrangThai == NaDonDat.Dat);

                var dsDon = await (from d in q
                                   join u in _context.Users.AsNoTracking() on d.IdNguoiDung equals u.IdNguoiDung
                                   join t in _context.NaTaiKhoans.AsNoTracking() on d.IdNguoiDung equals t.IdNguoiDung into tj
                                   from t in tj.DefaultIfEmpty()
                                   orderby d.Ngay descending, d.Ca, d.NgayTao descending
                                   select new
                                   {
                                       d.IdDon, d.Ngay, d.Ca, d.GhiChu, d.TrangThai, d.SoDienThoai, d.NgayTao, d.NgayHuy, d.NguoiHuy, d.IdNguoiDung,
                                       MaNv = u.Tk,
                                       HoTen = t != null ? t.HoTen : u.HoTen,
                                       PhongBan = t != null ? t.PhongBan : u.PhongBan,
                                   })
                                   .Take(1000)
                                   .ToListAsync();
                var idDons = dsDon.Select(x => x.IdDon).ToList();
                var chiTiet = await _context.NaDonDatChiTiets.AsNoTracking()
                    .Where(x => idDons.Contains(x.IdDon))
                    .Select(x => new { x.IdDon, x.Loai, x.Nhom, x.TenMon, x.TenMonTrung, x.SoLuong, x.DonGia })
                    .ToListAsync();

                var dsCa = DsCa();
                var ketQua = dsDon.Select(d =>
                {
                    var caDat = dsCa.FirstOrDefault(c => c.Ma == d.Ca);
                    return new
                    {
                        idDon = d.IdDon,
                        ngay = d.Ngay.ToString("yyyy-MM-dd"),
                        ca = d.Ca,
                        ghiChu = d.GhiChu,
                        trangThai = d.TrangThai,
                        soDienThoai = d.SoDienThoai,
                        maNv = d.MaNv,
                        hoTen = d.HoTen,
                        phongBan = d.PhongBan,
                        ngayTao = d.NgayTao.ToString("dd/MM/yyyy HH:mm"),
                        ngayHuy = d.NgayHuy?.ToString("dd/MM/yyyy HH:mm"),
                        nguoiHuy = d.NguoiHuy,
                        laCuaToi = d.IdNguoiDung == idNd,
                        // Người đặt huỷ được trước giờ chốt; quản lý huỷ được bất kỳ đơn còn hiệu lực
                        duocHuy = d.TrangThai == NaDonDat.Dat && ((d.IdNguoiDung == idNd && caDat != null && !DaChot(d.Ngay, caDat)) || CoQuyenQuanLy()),
                        dsMon = chiTiet.Where(c => c.IdDon == d.IdDon)
                            .Select(c => new { c.Loai, c.Nhom, c.TenMon, c.TenMonTrung, c.SoLuong, donGia = c.DonGia, thanhTien = c.DonGia * c.SoLuong }),
                        tongTien = chiTiet.Where(c => c.IdDon == d.IdDon).Sum(c => (c.DonGia ?? 0) * c.SoLuong),
                        thieuGia = chiTiet.Any(c => c.IdDon == d.IdDon && c.DonGia == null),
                    };
                }).ToList();

                // Tổng số lượng từng món theo ngày + bữa (đơn còn hiệu lực) — để bếp chuẩn bị
                var tongMon = tatCa
                    ? (from d in dsDon.Where(x => x.TrangThai == NaDonDat.Dat)
                       join c in chiTiet on d.IdDon equals c.IdDon
                       group c by new { d.Ngay, d.Ca, c.TenMon, c.TenMonTrung } into g
                       orderby g.Key.Ngay, g.Key.Ca, g.Sum(x => x.SoLuong) descending
                       select new
                       {
                           ngay = g.Key.Ngay.ToString("yyyy-MM-dd"), ca = g.Key.Ca, tenMon = g.Key.TenMon, tenMonTrung = g.Key.TenMonTrung,
                           soLuong = g.Sum(x => x.SoLuong), soDon = g.Count(), thanhTien = g.Sum(x => (x.DonGia ?? 0) * x.SoLuong),
                       })
                      .ToList<object>()
                    : null;

                return Json(new
                {
                    thanhCong = true,
                    duLieu = new { tuNgay = tu.ToString("yyyy-MM-dd"), denNgay = den.ToString("yyyy-MM-dd"), dsCa, dsDon = ketQua, tongMon, quaGioiHan = dsDon.Count >= 1000 }
                });
            }
            catch (Exception ex)
            {
                return Loi("Không tải được hoá đơn: " + ex.Message);
            }
        }

        /// <summary>Huỷ đơn: người đặt trước giờ chốt; quản lý bất kỳ lúc nào. Không xoá dòng (TrangThai HUY).</summary>
        [HttpPost("/NhaAn/HoaDon/Huy")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> HuyDon([FromBody] HuyDonVao vao)
        {
            var idNd = IdNguoiDung;
            if (idNd == null) return Loi("Phiên đăng nhập không hợp lệ, hãy đăng nhập lại.");
            try
            {
                var don = await _context.NaDonDats.FirstOrDefaultAsync(x => x.IdDon == vao.IdDon);
                // Không phải đơn của mình và không phải quản lý → báo như không tồn tại (chống dò id)
                if (don == null || (don.IdNguoiDung != idNd && !CoQuyenQuanLy())) return Loi("Không tìm thấy đơn.");
                if (don.TrangThai == NaDonDat.Huy) return Json(new { thanhCong = true, thongBao = "Đơn đã huỷ trước đó." });
                var ca = TimCa(don.Ca);
                if (!CoQuyenQuanLy() && (ca == null || DaChot(don.Ngay, ca)))
                    return Loi($"Đơn #{don.IdDon} đã qua giờ chốt, không huỷ được. Liên hệ quản lý nhà ăn.");
                don.TrangThai = NaDonDat.Huy;
                don.NgayHuy = DateTime.Now;
                don.NguoiHuy = NguoiThaoTac;
                GhiLichSu(NaLichSu.DoiTuongDonDat, don.IdDon, NaLichSu.Huy, $"{don.Ngay:dd/MM/yyyy} · {ca?.Ten ?? don.Ca}");
                await _context.SaveChangesAsync();
                return Json(new { thanhCong = true, thongBao = $"Đã huỷ đơn #{don.IdDon}." });
            }
            catch (Exception ex)
            {
                return Loi("Không huỷ được: " + ex.Message);
            }
        }

        #endregion
    }
}
