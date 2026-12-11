using System.Security.Claims;
using System.Text.RegularExpressions;
using E_Form_Best.Areas.ITForm.Services;
using E_Form_Best.Context;
using E_Form_Best.Models.ITForm;
using Microsoft.AspNetCore.Mvc;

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

        public CongCuDaDungController(ITFormContext context, WlcMacService wlc, WlcMacQuetService quet)
        {
            _context = context;
            _wlc = wlc;
            _quet = quet;
        }

        public record CongCu(string Ten, string MoTa, string Url, string Icon, string Mau);

        // Thêm công cụ mới → thêm 1 dòng vào đây
        private static readonly List<CongCu> DsCongCu = new()
        {
            new("Thêm MAC Wi-Fi nhanh", "Đẩy MAC lên WLC không cần tạo đơn Wi-Fi", "/CongCuDaDung/ThemMacWifi", "fa-wifi", "#22c55e"),
            new("Quản lý CCDC", "Quản lý công cụ dụng cụ", "/QLCCDC", "fa-wrench", "#fb923c"),
        };

        private bool LaQuanTri() => User.IsInRole("All") || User.IsInRole("AdminIT");

        [HttpGet("/CongCuDaDung")]
        public IActionResult Index()
        {
            if (!LaQuanTri()) return Forbid();
            ViewBag.DsCongCu = DsCongCu;
            return View();
        }

        // ===== Thêm MAC Wi-Fi nhanh =====
        // Cùng luồng nút "Thêm lên WLC" ở chi tiết đơn Wi-Fi (WifiMacController.ThemMac) nhưng MAC/tên nhập tay:
        // dùng khi cần thêm gấp mà không có đơn. WlcMacService tự tra trước, MAC đã có thì giữ nguyên (không ghi đè)
        // nên bấm lại nhiều lần không sinh cấu hình trùng.

        public record CongTyWlc(string CongTy, List<WlcMacService.HoSoWlan> DsHoSo, List<string> DsWlc);

        [HttpGet("/CongCuDaDung/ThemMacWifi")]
        public IActionResult ThemMacWifi()
        {
            if (!LaQuanTri()) return Forbid();
            ViewBag.DsCongTy = _wlc.DsCongTyCoCauHinh()
                .Select(c => new CongTyWlc(c, _wlc.DsHoSo(c), _wlc.DsWlc(c).Select(w => w.Ten).ToList()))
                .ToList();
            return View();
        }

        public class ThemMacNhanhVao
        {
            public string? CongTy { get; set; }
            public string? HoSo { get; set; }
            public string? Ten { get; set; }
            public string? Mac { get; set; }
            public string? TaiKhoan { get; set; }
            public string? MatKhau { get; set; }
            /// <summary>true = chỉ tra MAC trên WLC, không ghi gì.</summary>
            public bool ChiKiemTra { get; set; }
        }

        [HttpPost("/CongCuDaDung/ThemMacWifi")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ThemMacWifi([FromBody] ThemMacNhanhVao? vao)
        {
            if (!LaQuanTri()) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền thêm MAC lên WLC." });
            if (vao == null) return Json(new { thanhCong = false, thongBao = "Dữ liệu gửi lên không hợp lệ." });

            var congTy = vao.CongTy?.Trim() ?? "";
            if (!_wlc.DsCongTyCoCauHinh().Contains(congTy)) return Json(new { thanhCong = false, thongBao = "Chọn công ty có cấu hình WLC." });

            var mac = WlcMacService.ChuanHoaMac(vao.Mac);
            if (mac == null) return Json(new { thanhCong = false, thongBao = "MAC sai định dạng (cần đủ 12 ký tự hex, vd AA:BB:CC:DD:EE:FF)." });

            // Tài khoản đi vào phiên SSH: chỉ nhận dạng tên đăng nhập AD (giống WifiMacController)
            var taiKhoan = vao.TaiKhoan?.Trim() ?? "";
            if (taiKhoan.Length == 0) return Json(new { thanhCong = false, thongBao = "Nhập tài khoản domain." });
            if (!Regex.IsMatch(taiKhoan, @"^[A-Za-z0-9._@\\-]{1,64}$")) return Json(new { thanhCong = false, thongBao = "Tài khoản domain không hợp lệ." });
            if (string.IsNullOrEmpty(vao.MatKhau)) return Json(new { thanhCong = false, thongBao = "Nhập mật khẩu tài khoản domain." });

            List<WlcMacService.KetQuaWlc> ds;
            if (vao.ChiKiemTra)
            {
                ds = await _wlc.KiemTraMacAsync(congTy, mac, taiKhoan, vao.MatKhau, HttpContext.RequestAborted);
                foreach (var k in ds)
                {
                    if (k.DaTonTai) await _quet.GhiNhanAsync(k.Ip, mac, true, k.HienCo?.WlanProfile, k.HienCo?.AaaList, k.HienCo?.MoTa);
                    else if (k.ThanhCong) await _quet.GhiNhanAsync(k.Ip, mac, false);
                }
                return TraKetQua(mac, ds);
            }

            var hoSo = _wlc.DsHoSo(congTy).FirstOrDefault(h => h.Ma == vao.HoSo);
            if (hoSo == null) return Json(new { thanhCong = false, thongBao = "Chọn WLAN profile." });
            var moTa = WlcMacService.ChuanHoaMoTa(vao.Ten);
            if (moTa.Length == 0) return Json(new { thanhCong = false, thongBao = "Nhập tên (mô tả) cho thiết bị." });

            ds = await _wlc.ThemMacAsync(congTy, mac, hoSo, moTa, taiKhoan, vao.MatKhau, HttpContext.RequestAborted);

            // Không có đơn nên lịch sử ghi với idFormIT = null; mỗi WLC một dòng, lỗi đăng nhập/kết nối không ghi cho đỡ rác.
            var nguoiLam = $"{User.FindFirst(ClaimTypes.Name)?.Value} ({User.FindFirst("MaNv")?.Value}), SSH bằng {taiKhoan}";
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
            return TraKetQua(mac, ds);
        }

        private JsonResult TraKetQua(string mac, List<WlcMacService.KetQuaWlc> ds)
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
                    ketQua = ds.Select(k => new { k.Wlc, k.ThanhCong, k.DaTonTai, k.ThongBao, hienCo = k.HienCo?.Dong })
                }
            });
        }
    }
}
