using System.Security.Claims;
using System.Text.RegularExpressions;
using E_Form_Best.Areas.ITForm.Services;
using E_Form_Best.Context;
using E_Form_Best.Models.ITForm;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace E_Form_Best.Areas.ITForm.Controllers
{
    /// <summary>
    /// "Công cụ đa dụng": trang gom menu các tiện ích nhỏ của IT, để menu trái không phình ra.
    /// Chỉ AdminIT (và All — quyền tổng) thấy mục menu và vào được trang; quyền từng công cụ vẫn kiểm ở controller của nó.
    /// </summary>
    [Area("ITform")]
    public class CongCuDaDungController : Controller
    {
        private readonly ITFormContext _context;
        private readonly WlcMacService _wlc;
        private readonly WlcMacQuetService _quet;
        private readonly RadiusMacService _radius;

        public CongCuDaDungController(ITFormContext context, WlcMacService wlc, WlcMacQuetService quet, RadiusMacService radius)
        {
            _context = context;
            _wlc = wlc;
            _quet = quet;
            _radius = radius;
        }

        /// <summary>Nhan = nhãn nhóm nhỏ trên thẻ; DiemNoiBat = chip tính năng dưới mô tả; Url = trang riêng; Modal = mở popup ngay trên trang Công cụ đa dụng (id phần tử popup).</summary>
        public record CongCu(string Ten, string MoTa, string Icon, string Mau, string Nhan, string? Url = null, string? Modal = null, string[]? DiemNoiBat = null);

        // Thêm công cụ mới → thêm 1 dòng vào đây
        private static readonly List<CongCu> DsCongCu = new()
        {
            new("Thêm MAC Wi-Fi nhanh", "Đẩy MAC lên WLC / RADIUS không cần tạo đơn Wi-Fi", "fa-wifi", "#10b981", "Mạng", Modal: "modalMacNhanh",
                DiemNoiBat: new[] { "WLC", "RADIUS", "Không ghi đè" }),
            new("Quản lý CCDC", "Quản lý công cụ dụng cụ", "fa-wrench", "#f97316", "Tài sản", Url: "/QLCCDC",
                DiemNoiBat: new[] { "Cho mượn", "Nhận trả", "Phiếu mượn" }),
        };

        private bool LaQuanTri() => User.IsInRole("All") || User.IsInRole("AdminIT");

        // Cấu hình từng công ty cho popup Thêm MAC nhanh: JS dựng lại profile / nút WLC / loại RADIUS khi đổi công ty
        public record MucChon(string Ma, string Ten);
        public record CongTyMac(string CongTy, List<MucChon> DsWlc, List<MucChon> DsHoSo, List<MucChon> DsNhomRadius);

        [HttpGet("/CongCuDaDung")]
        public IActionResult Index()
        {
            if (!LaQuanTri()) return Forbid();
            ViewBag.DsCongCu = DsCongCu;
            ViewBag.DsCongTyMac = _wlc.DsCongTyCoCauHinh().Select(c => new CongTyMac(
                c,
                _wlc.DsWlc(c).Select(w => new MucChon(w.Ip, w.Ten)).ToList(),
                _wlc.DsHoSo(c).Select(h => new MucChon(h.Ma, $"{h.WlanProfile} ({h.AaaList})")).ToList(),
                _radius.CoCauHinh(c) ? _radius.DsNhom(c).Select(n => new MucChon(n.Ma, $"{n.LoaiThietBi} (group {n.Group})")).ToList() : new()
            )).ToList();
            return View();
        }

        // ===== Thêm MAC Wi-Fi nhanh =====
        // Cùng luồng popup "+" ở chi tiết đơn Wi-Fi (WifiMacController) nhưng MAC/mô tả nhập tay, dùng khi cần thêm gấp mà không có đơn.
        // WlcMacService tự tra trước, MAC đã có thì giữ nguyên (không ghi đè); RADIUS có sẵn trả ALREADY_EXISTS
        // → bấm lại nhiều lần không sinh cấu hình trùng. Lịch sử ghi LichSuFormIT với idFormIT = null (không có đơn).

        public class MacNhanhVao
        {
            public string? CongTy { get; set; }
            public string? Mac { get; set; }
            public string? HoSo { get; set; }
            public string? Nhom { get; set; }
            public string? MoTa { get; set; }
            public string? TaiKhoan { get; set; }
            public string? MatKhau { get; set; }
            /// <summary>Có giá trị = chỉ thêm lên đúng 1 WLC (nút riêng từng WLC).</summary>
            public string? IpWlc { get; set; }
        }

        /// <summary>Kiểm quyền, công ty, MAC; canTaiKhoan = kiểm thêm tài khoản/mật khẩu domain đã nhập.</summary>
        private (string? Loi, string CongTy, string Mac, string TaiKhoan) KiemDauVao(MacNhanhVao? vao, bool canTaiKhoan)
        {
            if (!LaQuanTri()) return ("Bạn không có quyền dùng công cụ này.", "", "", "");
            if (vao == null) return ("Dữ liệu gửi lên không hợp lệ.", "", "", "");
            var congTy = vao.CongTy?.Trim() ?? "";
            if (!_wlc.DsCongTyCoCauHinh().Contains(congTy)) return ("Chọn công ty có cấu hình WLC.", "", "", "");
            var mac = WlcMacService.ChuanHoaMac(vao.Mac);
            if (mac == null) return ("MAC sai định dạng (cần đủ 12 ký tự hex, vd AA:BB:CC:DD:EE:FF).", "", "", "");
            if (!canTaiKhoan) return (null, congTy, mac, "");

            // Tài khoản đi vào phiên SSH: chỉ nhận dạng tên đăng nhập AD (giống WifiMacController)
            var taiKhoan = vao.TaiKhoan?.Trim() ?? "";
            if (taiKhoan.Length == 0) return ("Nhập tài khoản domain.", "", "", "");
            if (!Regex.IsMatch(taiKhoan, @"^[A-Za-z0-9._@\\-]{1,64}$")) return ("Tài khoản domain không hợp lệ.", "", "", "");
            if (string.IsNullOrEmpty(vao.MatKhau)) return ("Nhập mật khẩu tài khoản domain.", "", "", "");
            return (null, congTy, mac, taiKhoan);
        }

        private string NguoiLam(string taiKhoan, string cach) =>
            $"{User.FindFirst(ClaimTypes.Name)?.Value} ({User.FindFirst("MaNv")?.Value}), {cach} {taiKhoan}";

        /// <summary>Bảng bên phải popup: trạng thái MAC trên từng WLC theo bản chụp + RADIUS theo lịch sử E-Form. Không cần mật khẩu.</summary>
        [HttpPost("/CongCuDaDung/MacWifi/TrangThai")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> TrangThaiMac([FromBody] MacNhanhVao? vao)
        {
            var (loi, congTy, mac, _) = KiemDauVao(vao, false);
            if (loi != null) return Json(new { thanhCong = false, thongBao = loi });
            try
            {
                var tt = (await _quet.TrangThaiAsync(congTy, new[] { mac }))[mac];
                return Json(new
                {
                    thanhCong = true,
                    duLieu = new
                    {
                        mac,
                        wlc = tt.Select(t => new { t.Ip, t.Co }),
                        quetLuc = tt.Max(t => t.QuetLuc)?.ToString("HH:mm:ss d/M/yyyy"),
                        radius = await CoTrenRadiusAsync(mac)
                    }
                });
            }
            catch (Exception ex)
            {
                return Json(new { thanhCong = false, thongBao = "Không đọc được trạng thái MAC: " + ex.Message });
            }
        }

        [HttpPost("/CongCuDaDung/MacWifi/KiemTra")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> KiemTraMacWifi([FromBody] MacNhanhVao? vao)
        {
            var (loi, congTy, mac, taiKhoan) = KiemDauVao(vao, true);
            if (loi != null) return Json(new { thanhCong = false, thongBao = loi });

            var ds = await _wlc.KiemTraMacAsync(congTy, mac, taiKhoan, vao!.MatKhau!, HttpContext.RequestAborted);
            foreach (var k in ds)
            {
                if (k.DaTonTai) await _quet.GhiNhanAsync(k.Ip, mac, true, k.HienCo?.WlanProfile, k.HienCo?.AaaList, k.HienCo?.MoTa);
                else if (k.ThanhCong) await _quet.GhiNhanAsync(k.Ip, mac, false);
            }
            return TraKetQuaWlc(mac, ds);
        }

        [HttpPost("/CongCuDaDung/MacWifi/Them")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ThemMacWifi([FromBody] MacNhanhVao? vao)
        {
            var (loi, congTy, mac, taiKhoan) = KiemDauVao(vao, true);
            if (loi != null) return Json(new { thanhCong = false, thongBao = loi });

            var hoSo = _wlc.DsHoSo(congTy).FirstOrDefault(h => h.Ma == vao!.HoSo);
            if (hoSo == null) return Json(new { thanhCong = false, thongBao = "Chọn WLAN profile." });
            var moTa = WlcMacService.ChuanHoaMoTa(vao!.MoTa);
            if (moTa.Length == 0) return Json(new { thanhCong = false, thongBao = "Nhập mô tả (description) cho thiết bị." });
            if (!string.IsNullOrWhiteSpace(vao.IpWlc) && _wlc.DsWlc(congTy).All(w => w.Ip != vao.IpWlc.Trim()))
                return Json(new { thanhCong = false, thongBao = "WLC không thuộc cấu hình của công ty." });

            var ds = await _wlc.ThemMacAsync(congTy, mac, hoSo, moTa, taiKhoan, vao.MatKhau!, HttpContext.RequestAborted, vao.IpWlc);

            // Mỗi WLC một dòng, ghi cả khi đã tồn tại để biết ai đã kiểm; lỗi đăng nhập/kết nối thì không ghi cho đỡ rác.
            var nguoiLam = NguoiLam(taiKhoan, "SSH bằng");
            foreach (var k in ds.Where(k => k.XongViec))
            {
                _context.LichSuFormIts.Add(new LichSuFormIt
                {
                    IdFormIt = null,
                    TieuDe = k.ThanhCong ? "Thêm MAC lên WLC (công cụ nhanh)" : "MAC đã có trên WLC (công cụ nhanh)",
                    Mota = $"{nguoiLam} — {congTy} — {k.Wlc}: " + (k.ThanhCong ? k.Lenh : k.HienCo?.Dong ?? k.ThongBao),
                    Time = DateTime.Now
                });
            }
            if (ds.Any(k => k.XongViec)) await _context.SaveChangesAsync();

            foreach (var k in ds)
            {
                if (k.DaTonTai) await _quet.GhiNhanAsync(k.Ip, mac, true, k.HienCo?.WlanProfile, k.HienCo?.AaaList, k.HienCo?.MoTa);
                else if (k.ThanhCong) await _quet.GhiNhanAsync(k.Ip, mac, true, hoSo.WlanProfile, hoSo.AaaList, moTa);
            }
            return TraKetQuaWlc(mac, ds);
        }

        private JsonResult TraKetQuaWlc(string mac, List<WlcMacService.KetQuaWlc> ds)
        {
            var xong = ds.Count > 0 && ds.All(k => k.XongViec);
            var thongBao = xong ? "Đã xong trên tất cả WLC." : string.Join(" · ", ds.Where(k => !k.XongViec).Select(k => $"{k.Wlc}: {k.ThongBao}"));
            return Json(new
            {
                thanhCong = xong,
                thongBao,
                duLieu = new
                {
                    mac,
                    ketQua = ds.Select(k => new { k.Wlc, k.Ip, k.ThanhCong, k.DaTonTai, k.ThongBao, hienCo = k.HienCo?.Dong, k.Lenh })
                }
            });
        }

        // ----- RADIUS (PDA / TV) -----

        /// <summary>App RADIUS chưa có API tra cứu: dòng lịch sử RADIUS mới nhất của MAC (mọi đơn + công cụ nhanh) quyết định có/không.</summary>
        private async Task<bool> CoTrenRadiusAsync(string mac)
        {
            var moiNhat = await _context.LichSuFormIts
                .Where(x => x.TieuDe != null && x.TieuDe.Contains("RADIUS") && x.Mota != null && x.Mota.Contains(mac))
                .OrderByDescending(x => x.Time).ThenByDescending(x => x.Id)
                .Select(x => x.TieuDe)
                .FirstOrDefaultAsync();
            return moiNhat != null && moiNhat != WifiMacController.TieuDeGoRadius;
        }

        /// <summary>RADIUS gọi bằng API key nên tự kiểm tài khoản domain với AD để lịch sử ghi đúng người làm.</summary>
        private (string? Loi, string CongTy, string Mac, string TaiKhoan) KiemDauVaoRadius(MacNhanhVao? vao)
        {
            var kq = KiemDauVao(vao, true);
            if (kq.Loi != null) return kq;
            if (!_radius.CoCauHinh(kq.CongTy)) return ($"Chưa cấu hình RADIUS cho {kq.CongTy}.", "", "", "");
            if (!WifiMacController.DungTaiKhoanDomain(kq.TaiKhoan, vao!.MatKhau!)) return ("Sai tài khoản hoặc mật khẩu domain.", "", "", "");
            return kq;
        }

        [HttpPost("/CongCuDaDung/MacRadius/KiemTra")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> KiemTraMacRadius([FromBody] MacNhanhVao? vao)
        {
            var (loi, _, mac, _) = KiemDauVaoRadius(vao);
            if (loi != null) return Json(new { thanhCong = false, thongBao = loi });

            var co = await CoTrenRadiusAsync(mac);
            return Json(new
            {
                thanhCong = true,
                thongBao = co ? "MAC đang có trên RADIUS (theo lịch sử E-Form)."
                    : "Chưa thấy MAC này trên RADIUS qua E-Form (có thể đã thêm tay trên DaloRADIUS — bấm Thêm, app tự báo nếu đã có).",
                duLieu = new { mac, coTrenRadius = co }
            });
        }

        [HttpPost("/CongCuDaDung/MacRadius/Them")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ThemMacRadius([FromBody] MacNhanhVao? vao)
        {
            var (loi, congTy, mac, taiKhoan) = KiemDauVaoRadius(vao);
            if (loi != null) return Json(new { thanhCong = false, thongBao = loi });

            var nhom = _radius.DsNhom(congTy).FirstOrDefault(n => n.Ma == vao!.Nhom);
            if (nhom == null) return Json(new { thanhCong = false, thongBao = "Chọn loại thiết bị." });
            var moTa = WlcMacService.ChuanHoaMoTa(vao!.MoTa);
            if (moTa.Length == 0) return Json(new { thanhCong = false, thongBao = "Nhập mô tả (firstname) cho thiết bị." });

            var maNv = User.FindFirst("MaNv")?.Value;
            var k = await _radius.ThemMacAsync(mac, nhom, moTa, $"E-Form cong cu nhanh {nhom.LoaiThietBi} - {maNv}", HttpContext.RequestAborted);
            if (k.XongViec)
            {
                _context.LichSuFormIts.Add(new LichSuFormIt
                {
                    IdFormIt = null,
                    // Tiêu đề phải chứa "RADIUS": trạng thái RADIUS (ở đây và ở WifiMacController) tra theo chữ này
                    TieuDe = k.ThanhCong ? $"Thêm MAC lên RADIUS ({nhom.LoaiThietBi}) (công cụ nhanh)" : "MAC đã có trên RADIUS (công cụ nhanh)",
                    Mota = $"{NguoiLam(taiKhoan, "xác thực domain")} — {mac} group {nhom.Group}, description {moTa}"
                           + (k.Usernames?.Length > 0 ? $" ({string.Join(", ", k.Usernames)})" : ""),
                    Time = DateTime.Now
                });
                await _context.SaveChangesAsync();
            }
            return Json(new { thanhCong = k.XongViec, thongBao = k.ThongBao, duLieu = new { mac, k.DaTonTai, k.Usernames } });
        }
    }
}
