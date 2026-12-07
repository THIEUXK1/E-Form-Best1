using System.Net;
using E_Form_Best.Areas.ITForm.Services;
using E_Form_Best.Context;
using E_Form_Best.Models.ITForm;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace E_Form_Best.Areas.ITForm.Controllers
{
    /// <summary>
    /// Quản lý camera giám sát của bộ phận IT (nhóm menu "Máy in & CCDC").
    /// Tách controller riêng như QLCCDC, không nhồi thêm vào ITFormController.
    /// </summary>
    [Area("ITform")]
    public class QLCameraController : Controller
    {
        private readonly ITFormContext _context;
        private readonly MayInQuetService _mayInQuetService;
        private readonly CameraGiamSatService _giamSat;

        // Danh mục cố định, đổi ở đây là view + lọc ăn theo
        public static readonly string[] DsTinhTrang = { "Đang hoạt động", "Hư hỏng", "Ngừng sử dụng", "Trong kho" };
        public static readonly string[] DsTrangThaiDauGhi = { "Đang dùng", "Đã tháo", "Ngừng dùng" };

        public QLCameraController(ITFormContext context, MayInQuetService mayInQuetService, CameraGiamSatService giamSat)
        {
            _context = context;
            _mayInQuetService = mayInQuetService;
            _giamSat = giamSat;
        }

        // "All" toàn quyền camera cả 3 công ty; "CamBPVN" / "CamPFVN" / "CamMEGA" chỉ được xem camera công ty đó.
        // AdminIT không còn tự có quyền camera. Ẩn nút ở UI không phải phân quyền nên mọi action đều phải gọi.
        private bool CoQuyenXem(string congTy) => User.IsInRole("All") || User.IsInRole("Cam" + congTy.ToUpperInvariant());
        private bool CoQuyenSua() => User.IsInRole("All");

        /// <summary>Công ty gửi lên từ trang camera; giá trị lạ / bỏ trống coi là BPVN.</summary>
        private static string CongTyHopLe(string? congTy)
            => CameraXemTrucTiepService.DsCongTyAnhLuu.FirstOrDefault(x => x.Equals(congTy, StringComparison.OrdinalIgnoreCase)) ?? "BPVN";

        #region View

        [HttpGet("/QLCamera")]
        public async Task<IActionResult> Index()
        {
            if (User?.Identity?.IsAuthenticated != true)
                return Redirect("/DonXetDuyet/DangNhap");

            if (!CoQuyenXem("BPVN"))
                return Forbid();

            await NapDanhMucTaiSanAsync();
            return View();
        }

        /// <summary>Danh mục cho tab "Tài sản camera" / "Đầu ghi chi nhánh" — dùng chung trang BPVN và PFVN/MEGA.</summary>
        private async Task NapDanhMucTaiSanAsync()
        {
            // Chiếu vào entity public, không dùng anonymous type (xem ghi chú ở QLCCDCController.Index)
            ViewBag.DsCongTy = await _context.KkCongTies
                .OrderBy(x => x.TenCongTy)
                .Select(x => new KkCongTy { IdcongTy = x.IdcongTy, TenCongTy = x.TenCongTy })
                .ToListAsync();

            ViewBag.DsBoPhan = await _context.KkBoPhans
                .OrderBy(x => x.TenBoPhan)
                .Select(x => new KkBoPhan { IdboPhan = x.IdboPhan, TenBoPhan = x.TenBoPhan, IdcongTy = x.IdcongTy })
                .ToListAsync();

            ViewBag.DsTinhTrang = DsTinhTrang;
            ViewBag.DsTrangThaiDauGhi = DsTrangThaiDauGhi;
            ViewBag.CoQuyenSua = CoQuyenSua();
        }

        /// <summary>
        /// Camera PFVN / MEGA: dùng chung giao diện trang BPVN (tab Giám sát) nhưng dữ liệu là danh sách kênh
        /// + ảnh lưu do script chụp ảnh bên đó đẩy về (không có hệ thống giám sát ISAPI, không xem trực tiếp
        /// được vì máy chủ không thông mạng đầu ghi). Công ty chưa có dữ liệu thì hiện khung chờ.
        /// </summary>
        [HttpGet("/QLCamera/{congTy:regex(^(PFVN|MEGA)$)}")]
        public async Task<IActionResult> CongTyKhac(string congTy, [FromServices] CameraXemTrucTiepService xem)
        {
            if (User?.Identity?.IsAuthenticated != true)
                return Redirect("/DonXetDuyet/DangNhap");

            if (!CoQuyenXem(congTy))
                return Forbid();

            var cty = CongTyHopLe(congTy);
            ViewBag.CongTy = cty;

            var (capNhat, kenh) = await xem.DanhSachKenhCongTyAsync(cty, HttpContext.RequestAborted);
            if (capNhat == null && kenh.Count == 0) return View("CongTyKhac");

            // Giao diện giống hệt trang BPVN (biểu đồ xu hướng, ô chú ý, tab Tài sản camera)
            await NapDanhMucTaiSanAsync();
            ViewBag.CoXemTrucTiep = xem.CoXemTrucTiepCongTy(cty);
            ViewBag.CoVideo = xem.CoVideoCongTy(cty);
            return View("Index");
        }

        #endregion

        #region Tổng quan 3 công ty (báo cáo định kỳ)

        /// <summary>
        /// Công ty có trong báo cáo, thứ tự cố định BPVN → PFVN → MEGA.
        ///  - Không chỉ định công ty (Tổng quan): AdminIT xem cả 3 (chỉ số liệu tổng hợp; trang chi tiết từng công ty
        ///    vẫn cần CamBPVN/CamPFVN/CamMEGA hoặc All), người khác xem các công ty mình có quyền.
        ///  - Báo cáo riêng 1 công ty (nút "Báo cáo" ở trang công ty): cần quyền xem công ty đó hoặc AdminIT.
        /// Trả null khi công ty gửi lên không hợp lệ.
        /// </summary>
        private List<string>? DsCongTyBaoCao(string? congTy)
        {
            // Quyền "BaoCaoDinhKy" xem tổng quan cả 3 công ty như AdminIT (tab Camera của /BaoCaoDinhKy)
            var laAdminIt = User.IsInRole("AdminIT") || User.IsInRole("BaoCaoDinhKy");
            if (string.IsNullOrWhiteSpace(congTy))
                return laAdminIt ? CameraBaoCaoService.DsCongTy.ToList() : CameraBaoCaoService.DsCongTy.Where(CoQuyenXem).ToList();

            var cty = CameraBaoCaoService.DsCongTy.FirstOrDefault(x => x.Equals(congTy.Trim(), StringComparison.OrdinalIgnoreCase));
            if (cty == null) return null;
            return laAdminIt || CoQuyenXem(cty) ? new List<string> { cty } : new List<string>();
        }

        /// <summary>Kỳ báo cáo: mặc định 7 ngày gần nhất; tối đa 366 ngày cho nhẹ truy vấn lịch sử.</summary>
        private static (DateTime tu, DateTime den) KyBaoCao(DateTime? tuNgay, DateTime? denNgay)
        {
            var den = (denNgay ?? DateTime.Today).Date;
            var tu = (tuNgay ?? den.AddDays(-6)).Date;
            if (tu > den) (tu, den) = (den, tu);
            if ((den - tu).TotalDays > 366) tu = den.AddDays(-366);
            return (tu, den);
        }

        /// <summary>Tổng quan 3 công ty, hoặc báo cáo riêng 1 công ty khi có ?congTy= (URL bookmark được).</summary>
        [HttpGet("/QLCamera/TongQuan")]
        public IActionResult TongQuan(string? congTy)
        {
            if (User?.Identity?.IsAuthenticated != true)
                return Redirect("/DonXetDuyet/DangNhap");

            var ds = DsCongTyBaoCao(congTy);
            if (ds == null) return NotFound();
            if (ds.Count == 0) return Forbid();

            ViewBag.CongTyBaoCao = string.IsNullOrWhiteSpace(congTy) ? null : ds[0];
            // Công ty chọn được trong ô "Phạm vi" (tổng hoặc 1 công ty); server vẫn kiểm lại ở DuLieu/XuatExcel
            ViewBag.DsCongTyChon = DsCongTyBaoCao(null) ?? new List<string>();
            // Trang "Báo cáo định kì" nạp phần thân làm 1 tab (fetch kèm X-Requested-With), không kèm layout
            if (Request.Headers.XRequestedWith == "XMLHttpRequest") return PartialView("_TongQuanNoiDung");
            return View();
        }

        [HttpGet("/QLCamera/TongQuan/DuLieu")]
        public async Task<IActionResult> TongQuanDuLieu(DateTime? tuNgay, DateTime? denNgay, string? congTy, [FromServices] CameraBaoCaoService baoCao)
        {
            var dsCongTy = DsCongTyBaoCao(congTy);
            if (dsCongTy == null || dsCongTy.Count == 0) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem dữ liệu này." });

            try
            {
                var (tu, den) = KyBaoCao(tuNgay, denNgay);
                var duLieu = await baoCao.TaoAsync(dsCongTy, tu, den, HttpContext.RequestAborted);
                // Công ty mở được trang chi tiết — thẻ công ty khác chỉ hiện số, không thành link
                var moDuoc = CameraBaoCaoService.DsCongTy.Where(CoQuyenXem).ToList();
                return Json(new { thanhCong = true, duLieu, moDuoc });
            }
            catch (Exception ex) when (ex is SqlException or InvalidOperationException)
            {
                return Json(new { thanhCong = false, thongBao = "Không tạo được báo cáo: " + ex.Message });
            }
        }

        [HttpGet("/QLCamera/TongQuan/XuatExcel")]
        public async Task<IActionResult> TongQuanXuatExcel(DateTime? tuNgay, DateTime? denNgay, string? congTy, [FromServices] CameraBaoCaoService baoCao)
        {
            var dsCongTy = DsCongTyBaoCao(congTy);
            if (dsCongTy == null) return NotFound();
            if (dsCongTy.Count == 0) return StatusCode(403);

            var (tu, den) = KyBaoCao(tuNgay, denNgay);
            try
            {
                var bc = await baoCao.TaoAsync(dsCongTy, tu, den, HttpContext.RequestAborted);
                var motCongTy = string.IsNullOrWhiteSpace(congTy) ? null : dsCongTy[0];
                var tenNguoiLap = User.Identity?.Name;
                var file = CameraBaoCaoExcel.Tao(bc, motCongTy, tenNguoiLap);
                return File(file, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    $"BaoCaoCamera_{motCongTy ?? "TongQuan"}_{tu:yyyyMMdd}-{den:yyyyMMdd}.xlsx");
            }
            catch (SqlException ex)
            {
                return Content("Không tạo được báo cáo: " + ex.Message);
            }
        }

        #endregion

        #region Dữ liệu PFVN/MEGA

        /// <summary>
        /// Dữ liệu tab Giám sát cho PFVN/MEGA, dựng từ "_kenh.json" theo đúng khuôn JSON của hệ thống giám sát
        /// BPVN (snake_case) để camera-giam-sat.js dùng lại nguyên cách vẽ. Trạng thái là lúc chụp ảnh gần nhất.
        /// </summary>
        [HttpGet("/QLCamera/{congTy:regex(^(PFVN|MEGA)$)}/GiamSat/{loai:regex(^(TongQuan|Camera|DauGhi|DsAnhLuu|DiaChiDauGhi|LichSu)$)}")]
        public async Task<IActionResult> CongTyKhacGiamSat(string congTy, string loai, [FromServices] CameraXemTrucTiepService xem,
            bool chiCanChuY = false, int soLan = 72)
        {
            var cty = CongTyHopLe(congTy);
            if (!CoQuyenXem(cty)) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem dữ liệu này." });

            try
            {
                var (capNhat, ds) = await xem.DanhSachKenhCongTyAsync(cty, HttpContext.RequestAborted);
                if (loai == "LichSu") return Json(new { thanhCong = true, duLieu = new { runs = await XuHuongCongTyAsync(ds, capNhat, soLan) } });
                // PFVN/MEGA không có danh sách "cần chú ý" như hệ thống ISAPI BPVN -> lọc chú ý ra rỗng
                if (chiCanChuY && loai == "Camera") ds = new List<CameraXemTrucTiepService.KenhCongTy>();
                // Mốc đổi trạng thái do job CameraLichSuWorker ghi (KK_CameraTrangThai), giống BPVN
                var dsIp = ds.Select(x => x.Nvr).Distinct().ToList();
                var doiLuc = loai == "Camera"
                    ? (await _context.KkCameraTrangThais.Where(x => dsIp.Contains(x.NvrIp))
                        .Select(x => new { x.NvrIp, x.Kenh, x.DoiLuc }).ToListAsync())
                        .ToDictionary(x => (x.NvrIp, x.Kenh), x => x.DoiLuc)
                    : new Dictionary<(string, int), DateTime?>();
                var dsDauGhi = ds.GroupBy(x => x.Nvr).Select(g => new
                {
                    nvr_ip = g.Key,
                    // Tên đầu ghi để mặc định "Network Video Recorder" thì đặt theo công ty + đuôi IP cho dễ phân biệt
                    nvr_name = CameraXemTrucTiepService.TenDauGhiCongTy(cty, g.Key, g.First().TenDauGhi),
                    zone = (string?)null,
                    channel_count = g.Count(),
                    readiness = "READY",
                    last_error = (string?)null,
                    last_poll_at = capNhat
                }).ToList();

                // Địa chỉ web đầu ghi theo đúng cổng/https (script bên đó gửi kèm trong file trạng thái)
                var diaChi = loai == "DiaChiDauGhi" ? await xem.DiaChiDauGhiCongTyAsync(cty, HttpContext.RequestAborted) : null;

                object duLieu = loai switch
                {
                    "TongQuan" => new
                    {
                        total = ds.Count,
                        up = ds.Count(x => x.Online),
                        down = ds.Count(x => !x.Online),
                        nvrs_ready = dsDauGhi.Count,
                        nvr_total = dsDauGhi.Count,
                        nvr_errors = 0,
                        excluded_count = 0,
                        watchlist_count = 0,
                        last_poll_at = capNhat,
                        last_poll_status = "ok"
                    },
                    "DauGhi" => new { nvrs = dsDauGhi },
                    "Camera" => new
                    {
                        cameras = ds.Select(x => new
                        {
                            nvr_ip = x.Nvr,
                            nvr_name = CameraXemTrucTiepService.TenDauGhiCongTy(cty, x.Nvr, x.TenDauGhi),
                            cam_id = x.Kenh,
                            name = string.IsNullOrWhiteSpace(x.Ten) ? $"Kênh {x.Kenh}" : x.Ten,
                            ip = x.IpCamera,
                            status = x.Online ? "UP" : "DOWN",
                            zone = (string?)null,
                            // Mốc rớt theo lần kiểm tra 5 phút; chưa có (job chưa thấy đổi) mà ảnh lấy từ bản ghi
                            // thì dùng giờ khung hình ghi cuối
                            down_since_at = x.Online ? null
                                : doiLuc.GetValueOrDefault((x.Nvr, x.Kenh)) ?? (x.KetQua is "PLAYBACK" or "BOQUA" ? x.AnhLuc : null),
                            status_changed_at = doiLuc.GetValueOrDefault((x.Nvr, x.Kenh)),
                            excluded = false,
                            is_watchlist = false,
                            // Switch / cổng camera cắm (dò SNMP bên công ty); BPVN không có trường này
                            sw = x.CongSwitch == null ? null : new
                            {
                                ten = x.CongSwitch.SwitchTen,
                                ip = x.CongSwitch.SwitchIp,
                                cong = x.CongSwitch.Cong,
                                vlan = x.CongSwitch.Vlan,
                                mac = x.CongSwitch.Mac,
                                chac_chan = x.CongSwitch.ChacChan,
                                so_mac = x.CongSwitch.SoMacTrenCong,
                                duong_di = x.CongSwitch.DuongDi.Select(d => (d.Ten ?? d.Ip) + " " + d.Cong).ToList(),
                                do_luc = x.CongSwitch.DoLuc
                            }
                        })
                    },
                    "DsAnhLuu" => ds.Where(x => x.AnhLuc != null).Select(x => x.Nvr + "|" + x.Kenh).ToList(),
                    _ => diaChi!
                };
                return Json(new { thanhCong = true, duLieu });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                return Json(new { thanhCong = false, thongBao = "Không đọc được dữ liệu camera " + cty + ": " + ex.Message });
            }
        }

        /// <summary>
        /// Xu hướng Hoạt động / Mất kết nối cho PFVN/MEGA theo mốc 5 phút (cùng nhịp kiểm tra của BPVN).
        /// Không có bản chụp từng lần kiểm tra như hệ thống ISAPI nên dựng ngược: lấy trạng thái hiện tại
        /// rồi hoàn tác dần các sự kiện đổi trạng thái trong KK_CameraLichSu (do CameraLichSuWorker ghi).
        /// </summary>
        private async Task<List<object>> XuHuongCongTyAsync(List<CameraXemTrucTiepService.KenhCongTy> ds, DateTime? capNhat, int soLan)
        {
            soLan = Math.Clamp(soLan, 12, 864);
            var moc = capNhat ?? DateTime.Now;
            var tu = moc.AddMinutes(-5 * (soLan - 1));
            var dsIp = ds.Select(x => x.Nvr).Distinct().ToList();
            var coKenh = ds.Select(x => (x.Nvr, x.Kenh)).ToHashSet();
            var dangMat = ds.Where(x => !x.Online).Select(x => (x.Nvr, x.Kenh)).ToHashSet();

            var suKien = (await _context.KkCameraLichSus
                    .Where(x => dsIp.Contains(x.NvrIp) && x.ThoiGian > tu)
                    .OrderByDescending(x => x.ThoiGian)
                    .Select(x => new { x.NvrIp, x.Kenh, x.ThoiGian, x.SangTrangThai })
                    .ToListAsync(HttpContext.RequestAborted))
                .Where(x => coKenh.Contains((x.NvrIp, x.Kenh)))
                .ToList();

            var runs = new List<object>(soLan);
            var j = 0;
            for (var i = 0; i < soLan; i++)
            {
                var t = moc.AddMinutes(-5 * i);
                // Sự kiện xảy ra sau mốc t: trước đó camera đang ở trạng thái ngược lại
                for (; j < suKien.Count && suKien[j].ThoiGian > t; j++)
                {
                    var khoa = (suKien[j].NvrIp, suKien[j].Kenh);
                    if (suKien[j].SangTrangThai == "DOWN") dangMat.Remove(khoa); else dangMat.Add(khoa);
                }
                runs.Add(new { finished_at = t, up_count = ds.Count - dangMat.Count, down_count = dangMat.Count });
            }
            return runs;
        }


        /// <summary>
        /// Xuất Excel danh sách camera tab Giám sát PFVN/MEGA kèm vị trí: switch/cổng dò SNMP, vị trí khai ở
        /// "Tài sản camera" (khớp IP, không có thì khớp đầu ghi + kênh) và ghi chú người dùng.
        /// </summary>
        [HttpGet("/QLCamera/{congTy:regex(^(PFVN|MEGA)$)}/GiamSat/XuatExcel")]
        public async Task<IActionResult> CongTyKhacXuatExcel(string congTy, [FromServices] CameraXemTrucTiepService xem)
        {
            var cty = CongTyHopLe(congTy);
            if (!CoQuyenXem(cty)) return StatusCode(403);

            try
            {
                var (capNhat, ds) = await xem.DanhSachKenhCongTyAsync(cty, HttpContext.RequestAborted);
                var dsIp = ds.Select(x => x.Nvr).Distinct().ToList();

                var doiLuc = (await _context.KkCameraTrangThais.Where(x => dsIp.Contains(x.NvrIp))
                        .Select(x => new { x.NvrIp, x.Kenh, x.DoiLuc }).ToListAsync())
                    .ToDictionary(x => (x.NvrIp, x.Kenh), x => x.DoiLuc);
                var ghiChu = (await _context.KkCameraGhiChus.Where(x => dsIp.Contains(x.NvrIp) && x.GhiChu != null)
                        .Select(x => new { x.NvrIp, x.Kenh, x.GhiChu }).ToListAsync())
                    .ToDictionary(x => (x.NvrIp, x.Kenh), x => x.GhiChu);

                var taiSan = await _context.KkCameras
                    .Where(x => x.NgayXoa == null && x.IdcongTyNavigation != null && x.IdcongTyNavigation.TenCongTy == cty)
                    .Select(x => new
                    {
                        x.DiaChiIp, x.DauGhi, x.Kenh, x.ViTri,
                        TenBoPhan = x.IdboPhanNavigation != null ? x.IdboPhanNavigation.TenBoPhan : null
                    })
                    .ToListAsync();
                var theoIp = taiSan.Where(x => !string.IsNullOrWhiteSpace(x.DiaChiIp))
                    .GroupBy(x => x.DiaChiIp!.Trim()).ToDictionary(g => g.Key, g => g.First());
                var theoKenh = taiSan.Where(x => !string.IsNullOrWhiteSpace(x.DauGhi) && x.Kenh != null)
                    .GroupBy(x => (x.DauGhi!.Trim(), x.Kenh!.Value)).ToDictionary(g => g.Key, g => g.First());

                using var wb = new ClosedXML.Excel.XLWorkbook();
                var ws = wb.AddWorksheet("Camera " + cty);
                string[] tieuDe =
                {
                    "#", "Trạng thái", "Tên camera", "IP camera", "Đầu ghi", "IP đầu ghi", "Kênh",
                    "Vị trí (tài sản)", "Bộ phận", "Switch", "IP switch", "Cổng", "VLAN", "MAC", "Chắc chắn",
                    "Đường đi", "Đổi trạng thái lúc", "Ghi chú"
                };
                ws.Cell(1, 1).Value = $"Danh sách camera {cty} — dữ liệu lúc {capNhat:dd/MM/yyyy HH:mm}, xuất {DateTime.Now:dd/MM/yyyy HH:mm}";
                ws.Cell(1, 1).Style.Font.Bold = true;
                for (var c = 0; c < tieuDe.Length; c++) ws.Cell(3, c + 1).Value = tieuDe[c];
                var hang = ws.Range(3, 1, 3, tieuDe.Length);
                hang.Style.Font.Bold = true;
                hang.Style.Fill.BackgroundColor = ClosedXML.Excel.XLColor.FromHtml("#E8EEF7");

                var r = 4;
                foreach (var (x, i) in ds.OrderBy(x => x.Nvr).ThenBy(x => x.Kenh).Select((x, i) => (x, i)))
                {
                    var ts = (!string.IsNullOrWhiteSpace(x.IpCamera) ? theoIp.GetValueOrDefault(x.IpCamera.Trim()) : null)
                             ?? theoKenh.GetValueOrDefault((x.Nvr, x.Kenh));
                    var sw = x.CongSwitch;
                    ws.Cell(r, 1).Value = i + 1;
                    ws.Cell(r, 2).Value = x.Online ? "Hoạt động" : "Mất kết nối";
                    ws.Cell(r, 3).Value = string.IsNullOrWhiteSpace(x.Ten) ? $"Kênh {x.Kenh}" : x.Ten;
                    ws.Cell(r, 4).Value = x.IpCamera;
                    ws.Cell(r, 5).Value = CameraXemTrucTiepService.TenDauGhiCongTy(cty, x.Nvr, x.TenDauGhi);
                    ws.Cell(r, 6).Value = x.Nvr;
                    ws.Cell(r, 7).Value = x.Kenh;
                    ws.Cell(r, 8).Value = ts?.ViTri;
                    ws.Cell(r, 9).Value = ts?.TenBoPhan;
                    ws.Cell(r, 10).Value = sw?.SwitchTen;
                    ws.Cell(r, 11).Value = sw?.SwitchIp;
                    ws.Cell(r, 12).Value = sw?.Cong;
                    if (sw?.Vlan != null) ws.Cell(r, 13).Value = sw.Vlan.Value;
                    ws.Cell(r, 14).Value = sw?.Mac;
                    ws.Cell(r, 15).Value = sw == null ? "" : sw.ChacChan ? "Có" : "Tham khảo";
                    ws.Cell(r, 16).Value = sw == null ? "" : string.Join(" → ", sw.DuongDi.Select(d => ((d.Ten ?? d.Ip) + " " + d.Cong).Trim()));
                    var luc = doiLuc.GetValueOrDefault((x.Nvr, x.Kenh));
                    if (luc != null) { ws.Cell(r, 17).Value = luc.Value; ws.Cell(r, 17).Style.DateFormat.Format = "dd/MM/yyyy HH:mm"; }
                    ws.Cell(r, 18).Value = ghiChu.GetValueOrDefault((x.Nvr, x.Kenh));
                    if (!x.Online) ws.Cell(r, 2).Style.Font.FontColor = ClosedXML.Excel.XLColor.Red;
                    r++;
                }

                if (r > 4) ws.Range(3, 1, r - 1, tieuDe.Length).SetAutoFilter();
                ws.SheetView.FreezeRows(3);
                ws.Columns().AdjustToContents(3, Math.Min(r, 500));
                foreach (var c in new[] { 8, 16, 18 }) if (ws.Column(c).Width > 50) ws.Column(c).Width = 50;

                using var ms = new MemoryStream();
                wb.SaveAs(ms);
                return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    $"Camera_{cty}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or SqlException)
            {
                return Content("Không xuất được danh sách camera " + cty + ": " + ex.Message);
            }
        }

        /// <summary>Danh sách kênh camera PFVN/MEGA kèm giờ ảnh lưu (đọc "_kenh.json" trong thư mục ảnh lưu của công ty).</summary>
        [HttpGet("/QLCamera/{congTy:regex(^(PFVN|MEGA)$)}/DanhSach")]
        public async Task<IActionResult> CongTyKhacDanhSach(string congTy, [FromServices] CameraXemTrucTiepService xem)
        {
            if (!CoQuyenXem(congTy)) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem dữ liệu này." });
            try
            {
                var (capNhat, kenh) = await xem.DanhSachKenhCongTyAsync(congTy, HttpContext.RequestAborted);
                return Json(new { thanhCong = true, duLieu = new { capNhat, kenh } });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                return Json(new { thanhCong = false, thongBao = "Không đọc được dữ liệu camera " + congTy.ToUpperInvariant() + ": " + ex.Message });
            }
        }

        /// <summary>Ảnh lưu sẵn của 1 kênh PFVN/MEGA; giờ chụp trả qua header X-Chup-Luc.</summary>
        [HttpGet("/QLCamera/{congTy:regex(^(PFVN|MEGA)$)}/AnhLuu")]
        public async Task<IActionResult> CongTyKhacAnhLuu(string congTy, string? nvrIp, int kenh, [FromServices] CameraXemTrucTiepService xem)
        {
            if (!CoQuyenXem(congTy)) return StatusCode(403);
            if (kenh < 1 || kenh > 512 || string.IsNullOrWhiteSpace(nvrIp)) return BadRequest();

            try
            {
                var ct = HttpContext.RequestAborted;
                // Chỉ phục vụ kênh có trong danh sách của công ty — không cho đoán tên file tuỳ ý
                var (_, ds) = await xem.DanhSachKenhCongTyAsync(congTy, ct);
                if (!ds.Any(x => x.Nvr == nvrIp.Trim() && x.Kenh == kenh)) return NotFound();

                var luu = await xem.LayAnhLuuAsync(nvrIp.Trim(), kenh, ct, congTy);
                if (luu == null) return NotFound();

                Response.Headers.CacheControl = "no-store";
                Response.Headers["X-Chup-Luc"] = luu.Value.chupLuc.ToString("yyyy-MM-ddTHH:mm:ss");
                return File(luu.Value.anh, "image/jpeg");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                return StatusCode(502);
            }
        }

        #endregion

        #region Giám sát (đọc từ hệ thống ISAPI 10.0.60.238:3005)

        [HttpGet("/QLCamera/GiamSat/TongQuan")]
        public Task<IActionResult> GiamSatTongQuan([FromServices] CameraXemTrucTiepService xem)
            => DocGiamSatAsync(ct => _giamSat.TongQuanAsync(ct), async (goc, ct) =>
            {
                var tt = await DauGhiBpvnTrucTiepAsync(xem, false, ct);
                if (tt.Kenh.Count == 0) return goc;
                var o = System.Text.Json.Nodes.JsonNode.Parse(goc.GetRawText())!.AsObject();
                var soDauGhi = tt.Kenh.Select(x => x.Nvr).Distinct().Count();
                CongSo(o, "total", tt.Kenh.Count);
                CongSo(o, "up", tt.Kenh.Count(x => x.Online));
                CongSo(o, "down", tt.Kenh.Count(x => !x.Online));
                CongSo(o, "nvr_total", soDauGhi);
                CongSo(o, "nvrs_ready", soDauGhi);
                return o;
            });

        [HttpGet("/QLCamera/GiamSat/DauGhi")]
        public Task<IActionResult> GiamSatDauGhi([FromServices] CameraXemTrucTiepService xem)
            => DocGiamSatAsync(ct => _giamSat.DanhSachDauGhiAsync(ct), async (goc, ct) =>
            {
                var tt = await DauGhiBpvnTrucTiepAsync(xem, false, ct);
                if (tt.Kenh.Count == 0) return goc;
                var o = System.Text.Json.Nodes.JsonNode.Parse(goc.GetRawText())!.AsObject();
                if (o["nvrs"] is not System.Text.Json.Nodes.JsonArray mang) o["nvrs"] = mang = new System.Text.Json.Nodes.JsonArray();
                foreach (var g in tt.Kenh.GroupBy(x => x.Nvr))
                    mang.Add(System.Text.Json.JsonSerializer.SerializeToNode(new
                    {
                        nvr_ip = g.Key,
                        nvr_name = tt.TenDauGhi(g.Key, g.First().TenDauGhi),
                        zone = tt.KhuVuc(g.Key),
                        channel_count = g.Count(),
                        readiness = "READY",
                        last_error = (string?)null,
                        last_poll_at = tt.CapNhat
                    }));
                return o;
            });

        [HttpGet("/QLCamera/GiamSat/Camera")]
        public Task<IActionResult> GiamSatCamera([FromServices] CameraXemTrucTiepService xem,
            string? trangThai, string? nvrIp, string? khuVuc, bool gomDaLoaiTru = false, bool chiCanChuY = false)
            => DocGiamSatAsync(ct => _giamSat.DanhSachCameraAsync(trangThai, nvrIp, khuVuc, gomDaLoaiTru, chiCanChuY, ct), async (goc, ct) =>
            {
                // Đầu ghi gọi thẳng không có danh sách "cần chú ý" như hệ thống ISAPI
                if (chiCanChuY) return goc;
                var tt = await DauGhiBpvnTrucTiepAsync(xem, true, ct);
                var them = tt.Kenh.Where(x =>
                    (string.IsNullOrWhiteSpace(trangThai) || string.Equals(trangThai, x.Online ? "UP" : "DOWN", StringComparison.OrdinalIgnoreCase))
                    && (string.IsNullOrWhiteSpace(nvrIp) || x.Nvr == nvrIp.Trim())
                    && (string.IsNullOrWhiteSpace(khuVuc) || string.Equals(khuVuc.Trim(), tt.KhuVuc(x.Nvr), StringComparison.OrdinalIgnoreCase)))
                    .ToList();
                if (them.Count == 0) return goc;

                var o = System.Text.Json.Nodes.JsonNode.Parse(goc.GetRawText())!.AsObject();
                if (o["cameras"] is not System.Text.Json.Nodes.JsonArray mang) o["cameras"] = mang = new System.Text.Json.Nodes.JsonArray();
                foreach (var x in them)
                {
                    var doiLuc = tt.DoiLuc.GetValueOrDefault((x.Nvr, x.Kenh));
                    mang.Add(System.Text.Json.JsonSerializer.SerializeToNode(new
                    {
                        nvr_ip = x.Nvr,
                        nvr_name = tt.TenDauGhi(x.Nvr, x.TenDauGhi),
                        cam_id = x.Kenh,
                        name = string.IsNullOrWhiteSpace(x.Ten) ? $"Kênh {x.Kenh}" : x.Ten,
                        ip = x.IpCamera,
                        status = x.Online ? "UP" : "DOWN",
                        zone = tt.KhuVuc(x.Nvr),
                        down_since_at = x.Online ? null : doiLuc,
                        status_changed_at = doiLuc,
                        excluded = false,
                        is_watchlist = false
                    }));
                }
                return o;
            });

        /// <summary>Địa chỉ trang web của từng đầu ghi (đúng cổng/https theo inventory) để mở ở tab mới.</summary>
        [HttpGet("/QLCamera/GiamSat/DiaChiDauGhi")]
        public async Task<IActionResult> GiamSatDiaChiDauGhi([FromServices] CameraXemTrucTiepService xem)
        {
            if (!CoQuyenXem("BPVN")) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem dữ liệu này." });
            var duLieu = await xem.BangDiaChiNvrAsync(HttpContext.RequestAborted);
            // Đầu ghi gọi thẳng: chỉ giao thức + IP + cổng lấy từ .env, không kèm tài khoản
            foreach (var (ip, goc) in xem.DiaChiDauGhiTrucTiep("BPVN")) duLieu[ip] = goc;
            return Json(new { thanhCong = true, duLieu });
        }

        /// <summary>Kênh nào đã có ảnh lưu sẵn (khoá "nvrIp|kênh"); null khi máy chủ chưa có thư mục ảnh lưu.</summary>
        [HttpGet("/QLCamera/GiamSat/DsAnhLuu")]
        public async Task<IActionResult> GiamSatDsAnhLuu([FromServices] CameraXemTrucTiepService xem)
        {
            if (!CoQuyenXem("BPVN")) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem dữ liệu này." });
            try
            {
                var duLieu = xem.DanhSachKenhCoAnhLuu();
                var tt = await DauGhiBpvnTrucTiepAsync(xem, false, HttpContext.RequestAborted);
                if (duLieu != null)
                    foreach (var x in tt.Kenh.Where(x => x.AnhLuc != null)) duLieu.Add(x.Nvr + "|" + x.Kenh);
                return Json(new { thanhCong = true, duLieu });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                return Json(new { thanhCong = false, thongBao = "Không đọc được thư mục ảnh lưu: " + ex.Message });
            }
        }

        [HttpGet("/QLCamera/GiamSat/LichSu")]
        public Task<IActionResult> GiamSatLichSu(int soLan = 72)
            => DocGiamSatAsync(ct => _giamSat.LichSuKiemTraAsync(soLan, ct));

        /// <summary>
        /// Bọc chung: kiểm quyền + đổi lỗi mạng/HTTP của hệ thống bên kia thành thông báo dễ hiểu,
        /// để trang vẫn hiện tab tài sản / đầu ghi chi nhánh khi hệ thống giám sát đang sập.
        /// </summary>
        private async Task<IActionResult> DocGiamSatAsync(Func<CancellationToken, Task<System.Text.Json.JsonElement>> doc,
            Func<System.Text.Json.JsonElement, CancellationToken, Task<object>>? gop = null)
        {
            if (!CoQuyenXem("BPVN")) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem dữ liệu này." });

            try
            {
                var goc = await doc(HttpContext.RequestAborted);
                object duLieu = goc;
                if (gop != null)
                {
                    // Lỗi đọc dữ liệu đầu ghi gọi thẳng không được làm hỏng phần của hệ thống ISAPI
                    try { duLieu = await gop(goc, HttpContext.RequestAborted); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
                    {
                        Console.WriteLine($"[QLCamera] Không đọc được dữ liệu đầu ghi BPVN gọi thẳng: {ex.Message}");
                    }
                }
                return Json(new { thanhCong = true, duLieu });
            }
            catch (HttpRequestException)
            {
                return Json(new { thanhCong = false, thongBao = "Không kết nối được hệ thống giám sát camera (10.0.60.238:3005)." });
            }
            catch (TaskCanceledException) when (!HttpContext.RequestAborted.IsCancellationRequested)
            {
                return Json(new { thanhCong = false, thongBao = "Hệ thống giám sát camera không phản hồi (quá thời gian chờ)." });
            }
            catch (InvalidOperationException ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        /// <summary>Kênh của đầu ghi BPVN gọi thẳng kèm tên hiển thị / khu vực / mốc đổi trạng thái để gộp vào dữ liệu ISAPI.</summary>
        private sealed class DuLieuDauGhiTrucTiep
        {
            public DateTime? CapNhat { get; init; }
            public List<CameraXemTrucTiepService.KenhCongTy> Kenh { get; init; } = new();
            public Dictionary<string, string> DiaDiem { get; init; } = new();
            public Dictionary<(string, int), DateTime?> DoiLuc { get; init; } = new();

            /// <summary>Tên theo tab "Đầu ghi chi nhánh" (khớp IP public) — dễ nhận hơn tên mặc định của đầu ghi.</summary>
            public string TenDauGhi(string ip, string? tenThietBi)
                => DiaDiem.GetValueOrDefault(ip) ?? CameraXemTrucTiepService.TenDauGhiCongTy("BPVN", ip, tenThietBi);

            public string? KhuVuc(string ip) => DiaDiem.GetValueOrDefault(ip);
        }

        /// <summary>
        /// Đầu ghi BPVN ngoài hệ thống ISAPI (CameraBPVN__DauGhi__N trong .env): kênh + online đọc từ thư mục con "BPVN"
        /// do CameraLichSuWorker / CameraAnhLuuWorker ghi. Chỉ lấy đầu ghi còn khai trong .env; chưa khai thì rỗng.
        /// </summary>
        private async Task<DuLieuDauGhiTrucTiep> DauGhiBpvnTrucTiepAsync(CameraXemTrucTiepService xem, bool layDoiLuc, CancellationToken ct)
        {
            var dsKhai = xem.DiaChiDauGhiTrucTiep("BPVN");
            if (dsKhai.Count == 0) return new DuLieuDauGhiTrucTiep();

            var (capNhat, ds) = await xem.DanhSachKenhCongTyAsync("BPVN", ct);
            ds = ds.Where(x => dsKhai.ContainsKey(x.Nvr)).ToList();
            var dsIp = ds.Select(x => x.Nvr).Distinct().ToList();

            var diaDiem = (await _context.KkDauGhis
                    .Where(x => x.NgayXoa == null && x.IpPublic != null && dsIp.Contains(x.IpPublic))
                    .Select(x => new { x.IpPublic, x.DiaDiem }).ToListAsync(ct))
                .GroupBy(x => x.IpPublic!).ToDictionary(g => g.Key, g => g.First().DiaDiem);

            var doiLuc = layDoiLuc
                ? (await _context.KkCameraTrangThais.Where(x => dsIp.Contains(x.NvrIp))
                    .Select(x => new { x.NvrIp, x.Kenh, x.DoiLuc }).ToListAsync(ct))
                    .ToDictionary(x => (x.NvrIp, x.Kenh), x => x.DoiLuc)
                : new Dictionary<(string, int), DateTime?>();

            return new DuLieuDauGhiTrucTiep { CapNhat = capNhat, Kenh = ds, DiaDiem = diaDiem, DoiLuc = doiLuc };
        }

        /// <summary>Cộng thêm vào một trường số của tổng quan ISAPI (trường không có / không phải số thì bỏ qua).</summary>
        private static void CongSo(System.Text.Json.Nodes.JsonObject o, string ten, int them)
        {
            if (o[ten] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<int>(out var so)) o[ten] = so + them;
        }

        #endregion

        #region Ghi chú camera (KK_CameraGhiChu, khoá đầu ghi + kênh)

        /// <summary>Toàn bộ ghi chú đang có, JS ghép vào danh sách camera theo "nvrIp|kenh".</summary>
        [HttpGet("/QLCamera/GhiChu/DanhSach")]
        public async Task<IActionResult> GhiChuDanhSach(string? congTy)
        {
            // Ghi chú dùng chung bảng cho mọi công ty (khoá nvrIp|kênh, IP đầu ghi các công ty không trùng nhau)
            if (!CoQuyenXem(CongTyHopLe(congTy))) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem dữ liệu này." });

            try
            {
                var duLieu = await _context.KkCameraGhiChus
                    .Where(x => x.GhiChu != null)
                    .Select(x => new { x.NvrIp, x.Kenh, x.GhiChu, x.NguoiCapNhat, x.NgayCapNhat })
                    .ToListAsync();
                return Json(new { thanhCong = true, duLieu });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        [HttpPost("/QLCamera/GhiChu/Luu")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GhiChuLuu(string? nvrIp, int kenh, string? tenCamera, string? ghiChu,
            [FromServices] CameraXemTrucTiepService xem, string? congTy = null)
        {
            var cty = CongTyHopLe(congTy);
            if (!CoQuyenSua()) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền thao tác." });
            if (kenh < 1 || kenh > 512) return Json(new { thanhCong = false, thongBao = "Kênh không hợp lệ." });

            ghiChu = string.IsNullOrWhiteSpace(ghiChu) ? null : ghiChu.Trim();
            if (ghiChu?.Length > 1000) return Json(new { thanhCong = false, thongBao = "Ghi chú tối đa 1000 ký tự." });

            try
            {
                // Chỉ nhận đầu ghi có thật (BPVN: hệ thống giám sát hoặc đầu ghi gọi thẳng đã khai; PFVN/MEGA:
                // danh sách kênh của công ty), không cho ghi rác theo IP tuỳ ý
                var hopLe = cty == "BPVN"
                    ? xem.LaDauGhiTrucTiep("BPVN", nvrIp) || await xem.LaDauGhiHopLeAsync(nvrIp, HttpContext.RequestAborted)
                    : !string.IsNullOrWhiteSpace(nvrIp) && (await xem.DanhSachKenhCongTyAsync(cty, HttpContext.RequestAborted)).kenh
                        .Any(x => x.Nvr == nvrIp.Trim() && x.Kenh == kenh);
                if (!hopLe)
                    return Json(new { thanhCong = false, thongBao = "Đầu ghi không có trong hệ thống giám sát." });
                nvrIp = nvrIp!.Trim();

                var db = await _context.KkCameraGhiChus.FirstOrDefaultAsync(x => x.NvrIp == nvrIp && x.Kenh == kenh);
                var truoc = db?.GhiChu;
                if (truoc == ghiChu)
                    return Json(new { thanhCong = true, thongBao = "Không có thay đổi.", duLieu = new { ghiChu } });

                if (db == null)
                {
                    db = new KkCameraGhiChu { NvrIp = nvrIp, Kenh = kenh };
                    _context.KkCameraGhiChus.Add(db);
                }
                db.TenCamera = string.IsNullOrWhiteSpace(tenCamera) ? db.TenCamera : tenCamera.Trim()[..Math.Min(tenCamera.Trim().Length, 255)];
                db.GhiChu = ghiChu;
                db.NguoiCapNhat = User.Identity?.Name;
                db.NgayCapNhat = DateTime.Now;

                await _context.SaveChangesAsync();
                await GhiLichSuAsync("Cập nhật ghi chú", db.IdGhiChu,
                    $"Camera {db.TenCamera} ({nvrIp} kênh {kenh}): \"{truoc ?? ""}\" → \"{ghiChu ?? ""}\"", "Ghi chú camera");

                return Json(new { thanhCong = true, thongBao = "Đã lưu ghi chú.", duLieu = new { ghiChu, db.NguoiCapNhat, db.NgayCapNhat } });
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && (sql.Number == 2601 || sql.Number == 2627))
            {
                // Hai người cùng ghi chú lần đầu cho một kênh: người sau trúng unique index
                return Json(new { thanhCong = false, thongBao = "Có người vừa ghi chú camera này, tải lại rồi thử lại." });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        #endregion

        #region Lịch sử đổi trạng thái (KK_CameraLichSu, do CameraLichSuWorker ghi)

        [HttpGet("/QLCamera/LichSu/DanhSach")]
        public async Task<IActionResult> LichSuDanhSach(DateTime? tuNgay, DateTime? denNgay, string? loai, string? nvrIp, string? tuKhoa,
            string? congTy, [FromServices] CameraXemTrucTiepService xem)
        {
            var cty = CongTyHopLe(congTy);
            if (!CoQuyenXem(cty)) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem dữ liệu này." });

            const int toiDa = 2000;
            try
            {
                var tu = (tuNgay ?? DateTime.Today.AddDays(-6)).Date;
                var den = (denNgay ?? DateTime.Today).Date.AddDays(1);   // gồm trọn ngày cuối

                // KK_CameraLichSu dùng chung mọi công ty, tách theo IP đầu ghi: PFVN/MEGA lấy đúng đầu ghi của mình,
                // BPVN thì bỏ đầu ghi của các công ty kia
                var ipCongTy = new Dictionary<string, List<string>>();
                foreach (var c in CameraXemTrucTiepService.DsCongTyAnhLuu)
                    ipCongTy[c] = (await xem.DanhSachKenhCongTyAsync(c, HttpContext.RequestAborted)).kenh.Select(x => x.Nvr).Distinct().ToList();
                var ipKhac = ipCongTy.Where(x => x.Key != cty).SelectMany(x => x.Value).ToList();
                var ipCuaCongTy = cty == "BPVN" ? new List<string>() : ipCongTy[cty];

                var goc = cty == "BPVN"
                    ? _context.KkCameraLichSus.Where(x => !ipKhac.Contains(x.NvrIp))
                    : _context.KkCameraLichSus.Where(x => ipCuaCongTy.Contains(x.NvrIp));
                var query = goc.Where(x => x.ThoiGian >= tu && x.ThoiGian < den);
                if (!string.IsNullOrWhiteSpace(loai)) query = query.Where(x => x.SangTrangThai == loai);
                if (!string.IsNullOrWhiteSpace(nvrIp)) query = query.Where(x => x.NvrIp == nvrIp);
                if (!string.IsNullOrWhiteSpace(tuKhoa))
                {
                    var kw = tuKhoa.Trim();
                    query = query.Where(x =>
                        (x.TenCamera != null && x.TenCamera.Contains(kw)) ||
                        (x.IpCamera != null && x.IpCamera.Contains(kw)) ||
                        (x.TenDauGhi != null && x.TenDauGhi.Contains(kw)) ||
                        x.NvrIp.Contains(kw) ||
                        (x.KhuVuc != null && x.KhuVuc.Contains(kw)));
                }

                // Truy vấn đếm riêng từng cái: GroupBy + Distinct lồng nhau dễ không dịch được sang SQL
                var tongHop = new
                {
                    tong = await query.CountAsync(),
                    matKetNoi = await query.CountAsync(x => x.SangTrangThai == "DOWN"),
                    hoatDongLai = await query.CountAsync(x => x.SangTrangThai == "UP"),
                    soCamera = await query.Select(x => new { x.NvrIp, x.Kenh }).Distinct().CountAsync()
                };

                var duLieu = await query
                    .OrderByDescending(x => x.ThoiGian).ThenByDescending(x => x.IdLichSu)
                    .Take(toiDa)
                    .Select(x => new
                    {
                        x.ThoiGian, x.NvrIp, x.TenDauGhi, x.KhuVuc, x.Kenh, x.TenCamera, x.IpCamera,
                        x.TuTrangThai, x.SangTrangThai, x.ThoiLuongGiay
                    })
                    .ToListAsync();

                // Mốc sự kiện sớm nhất: lịch sử chỉ có từ lúc job nền bắt đầu chạy, không có quá khứ
                var dauTien = await goc.MinAsync(x => (DateTime?)x.ThoiGian);

                return Json(new
                {
                    thanhCong = true,
                    duLieu,
                    tongHop,
                    biCat = tongHop.tong > toiDa,
                    toiDa,
                    batDauGhi = dauTien
                });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        #endregion

        #region Ghi chú có sẵn (KK_CameraGhiChuMau, dùng chung)

        [HttpGet("/QLCamera/GhiChuMau/DanhSach")]
        public async Task<IActionResult> GhiChuMauDanhSach(string? congTy)
        {
            if (!CoQuyenXem(CongTyHopLe(congTy))) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem dữ liệu này." });

            try
            {
                var duLieu = await _context.KkCameraGhiChuMaus
                    .Where(x => x.NgayXoa == null)
                    .OrderBy(x => x.NoiDung)
                    .Select(x => new { x.IdMau, x.NoiDung })
                    .ToListAsync();
                return Json(new { thanhCong = true, duLieu });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        [HttpPost("/QLCamera/GhiChuMau/Them")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GhiChuMauThem(string? noiDung)
        {
            if (!CoQuyenSua()) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền thao tác." });

            noiDung = noiDung?.Trim();
            if (string.IsNullOrEmpty(noiDung)) return Json(new { thanhCong = false, thongBao = "Gõ nội dung ghi chú trước rồi bấm +." });
            if (noiDung.Length > 200) return Json(new { thanhCong = false, thongBao = "Ghi chú có sẵn tối đa 200 ký tự." });

            try
            {
                // Đã có thì coi như thành công (bấm + hai lần không sinh lỗi, không nhân đôi)
                var daCo = await _context.KkCameraGhiChuMaus.FirstOrDefaultAsync(x => x.NgayXoa == null && x.NoiDung == noiDung);
                if (daCo != null)
                    return Json(new { thanhCong = true, thongBao = "Ghi chú này đã có trong danh sách.", duLieu = new { daCo.IdMau, daCo.NoiDung } });

                var mau = new KkCameraGhiChuMau { NoiDung = noiDung, NguoiTao = User.Identity?.Name, NgayTao = DateTime.Now };
                _context.KkCameraGhiChuMaus.Add(mau);
                await _context.SaveChangesAsync();
                await GhiLichSuAsync("Thêm mới", mau.IdMau, $"Ghi chú có sẵn: \"{noiDung}\"", "Ghi chú camera có sẵn");

                return Json(new { thanhCong = true, thongBao = "Đã thêm vào ghi chú có sẵn.", duLieu = new { mau.IdMau, mau.NoiDung } });
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && (sql.Number == 2601 || sql.Number == 2627))
            {
                return Json(new { thanhCong = true, thongBao = "Ghi chú này vừa được người khác thêm." });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        [HttpPost("/QLCamera/GhiChuMau/Xoa")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GhiChuMauXoa(int id)
        {
            if (!CoQuyenSua()) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền thao tác." });

            try
            {
                var mau = await _context.KkCameraGhiChuMaus.FirstOrDefaultAsync(x => x.IdMau == id && x.NgayXoa == null);
                if (mau == null) return Json(new { thanhCong = false, thongBao = "Không tìm thấy ghi chú có sẵn." });

                // Xoá mềm: chỉ bỏ khỏi danh sách chọn, ghi chú đã gán cho camera vẫn giữ nguyên
                mau.NgayXoa = DateTime.Now;
                mau.NguoiXoa = User.Identity?.Name;
                await _context.SaveChangesAsync();
                await GhiLichSuAsync("Xóa", id, $"Ghi chú có sẵn: \"{mau.NoiDung}\"", "Ghi chú camera có sẵn");

                return Json(new { thanhCong = true, thongBao = "Đã bỏ khỏi danh sách có sẵn." });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        #endregion

        #region Xem trực tiếp (ảnh chụp từ đầu ghi, video qua go2rtc cùng máy)

        [HttpGet("/QLCamera/Xem/AnhChup")]
        public async Task<IActionResult> XemAnhChup(string? nvrIp, int kenh, [FromServices] CameraXemTrucTiepService xem)
        {
            if (!CoQuyenXem("BPVN")) return StatusCode(403);
            if (kenh < 1 || kenh > 512) return BadRequest();

            try
            {
                var ct = HttpContext.RequestAborted;
                byte[]? anh;
                // Đầu ghi BPVN gọi thẳng (khai .env): ISAPI bằng tài khoản riêng của nó, không qua hệ thống giám sát
                if (xem.LaDauGhiTrucTiep("BPVN", nvrIp))
                    anh = await xem.LayAnhChupCongTyAsync("BPVN", nvrIp!.Trim(), kenh, ct);
                else
                {
                    if (!await xem.LaDauGhiHopLeAsync(nvrIp, ct)) return NotFound();
                    anh = await xem.LayAnhChupAsync(nvrIp!.Trim(), kenh, ct);
                }
                if (anh == null) return StatusCode(502);

                // Ảnh trực tiếp: không cho trình duyệt/nginx giữ cache, mỗi lần tải là một ảnh mới
                Response.Headers.CacheControl = "no-store";
                return File(anh, "image/jpeg");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                return StatusCode(502);
            }
        }

        /// <summary>
        /// Ảnh lưu sẵn — dùng khi máy chủ không gọi thẳng được đầu ghi. Thời điểm chụp trả qua header
        /// X-Chup-Luc để giao diện ghi rõ đây là ảnh cũ, không phải hình trực tiếp.
        /// </summary>
        [HttpGet("/QLCamera/Xem/AnhLuu")]
        public async Task<IActionResult> XemAnhLuu(string? nvrIp, int kenh, [FromServices] CameraXemTrucTiepService xem)
        {
            if (!CoQuyenXem("BPVN")) return StatusCode(403);
            if (kenh < 1 || kenh > 512) return BadRequest();

            try
            {
                var ct = HttpContext.RequestAborted;
                // Ảnh của đầu ghi BPVN gọi thẳng nằm ở thư mục con "BPVN"
                var trucTiep = xem.LaDauGhiTrucTiep("BPVN", nvrIp);
                if (!trucTiep && !await xem.LaDauGhiHopLeAsync(nvrIp, ct)) return NotFound();

                var luu = await xem.LayAnhLuuAsync(nvrIp!.Trim(), kenh, ct, trucTiep ? "BPVN" : null);
                if (luu == null) return NotFound();

                Response.Headers.CacheControl = "no-store";
                Response.Headers["X-Chup-Luc"] = luu.Value.chupLuc.ToString("yyyy-MM-ddTHH:mm:ss");
                return File(luu.Value.anh, "image/jpeg");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or IOException)
            {
                return StatusCode(502);
            }
        }

        /// <summary>
        /// Chụp lại ảnh lưu sẵn của một camera ngay (ảnh lượt định kỳ hỏng/cũ). BPVN: qua đầu ghi; PFVN/MEGA: qua
        /// go2rtc / ISAPI bên công ty. Không được thì giữ ảnh cũ và báo lại.
        /// </summary>
        [HttpPost("/QLCamera/Xem/ChupLaiAnhLuu")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ChupLaiAnhLuu(string? nvrIp, int kenh, [FromServices] CameraXemTrucTiepService xem,
            [FromServices] IConfiguration configuration, string? congTy = null)
        {
            var cty = CongTyHopLe(congTy);
            if (!CoQuyenSua()) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền thao tác." });
            if (kenh < 1 || kenh > 512) return Json(new { thanhCong = false, thongBao = "Kênh không hợp lệ." });

            try
            {
                var ct = HttpContext.RequestAborted;
                string? thuMuc;
                string? chupQuaCongTy;   // null = BPVN qua hệ thống ISAPI
                if (cty == "BPVN")
                {
                    var trucTiep = xem.LaDauGhiTrucTiep("BPVN", nvrIp);
                    if (!trucTiep && !await xem.LaDauGhiHopLeAsync(nvrIp, ct))
                        return Json(new { thanhCong = false, thongBao = "Đầu ghi không có trong hệ thống giám sát." });
                    thuMuc = trucTiep ? xem.ThuMucAnhLuuCongTy("BPVN") : configuration["CameraNvr:ThuMucAnhLuu"];
                    chupQuaCongTy = trucTiep ? "BPVN" : null;
                }
                else
                {
                    if (!await LaKenhCongTyAsync(xem, cty, nvrIp, kenh, ct))
                        return Json(new { thanhCong = false, thongBao = "Kênh không có trong danh sách camera " + cty + "." });
                    thuMuc = xem.ThuMucAnhLuuCongTy(cty);
                    chupQuaCongTy = cty;
                }
                if (string.IsNullOrWhiteSpace(thuMuc))
                    return Json(new { thanhCong = false, thongBao = "Máy chủ chưa cấu hình thư mục ảnh lưu." });

                // nvrIp đã kiểm có trong danh sách đầu ghi -> tên file chỉ là IP + kênh
                var duoc = await CameraAnhLuuWorker.ChupLaiMotKenhAsync(xem, thuMuc, nvrIp!.Trim(), kenh, chupQuaCongTy, ct);
                return Json(duoc
                    ? new { thanhCong = true, thongBao = "Đã chụp lại ảnh lưu." }
                    : new { thanhCong = false, thongBao = "Không lấy được ảnh mới từ đầu ghi (camera mất kết nối hoặc máy chủ không thông mạng tới đầu ghi). Giữ ảnh cũ." });
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or IOException)
            {
                return Json(new { thanhCong = false, thongBao = "Không chụp được: " + ex.Message });
            }
        }

        /// <summary>
        /// Chuyển tiếp luồng fMP4 của go2rtc cho thẻ &lt;video&gt;. Luồng chạy tới khi người dùng đóng
        /// cửa sổ xem (RequestAborted) — go2rtc tự ngắt RTSP khi không còn ai xem.
        /// </summary>
        [HttpGet("/QLCamera/Xem/Video")]
        public async Task XemVideo(string? nvrIp, int kenh, [FromServices] CameraXemTrucTiepService xem)
        {
            var ct = HttpContext.RequestAborted;

            if (!CoQuyenXem("BPVN")) { Response.StatusCode = 403; return; }
            if (kenh < 1 || kenh > 512) { Response.StatusCode = 400; return; }

            // Đầu ghi BPVN gọi thẳng qua internet không mở RTSP -> không có video, giao diện tự lùi về ảnh
            if (xem.LaDauGhiTrucTiep("BPVN", nvrIp)) { Response.StatusCode = 502; return; }

            HttpResponseMessage? luong = null;
            try
            {
                if (!await xem.LaDauGhiHopLeAsync(nvrIp, ct)) { Response.StatusCode = 404; return; }

                luong = await xem.MoLuongVideoAsync(nvrIp!.Trim(), kenh, ct);
                if (luong == null) { Response.StatusCode = 502; return; }

                await ChuyenTiepVideoAsync(luong, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Người dùng đóng cửa sổ xem — kết thúc bình thường
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
            {
                if (!Response.HasStarted) Response.StatusCode = 502;
            }
            finally
            {
                luong?.Dispose();
            }
        }

        /// <summary>Đẩy nguyên luồng fMP4 của go2rtc xuống trình duyệt tới khi người dùng đóng cửa sổ xem.</summary>
        private async Task ChuyenTiepVideoAsync(HttpResponseMessage luong, CancellationToken ct)
        {
            Response.ContentType = luong.Content.Headers.ContentType?.ToString() ?? "video/mp4";
            Response.Headers.CacheControl = "no-store";
            // nginx mặc định gom đệm response -> video đứng hình; header này bảo nginx đẩy thẳng
            Response.Headers["X-Accel-Buffering"] = "no";
            HttpContext.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>()?.DisableBuffering();

            await using var nguon = await luong.Content.ReadAsStreamAsync(ct);
            await nguon.CopyToAsync(Response.Body, ct);
        }

        /// <summary>Kênh có trong danh sách camera của công ty không — chặn gọi go2rtc bên đó với kênh tuỳ ý.</summary>
        private static async Task<bool> LaKenhCongTyAsync(CameraXemTrucTiepService xem, string congTy, string? nvrIp, int kenh, CancellationToken ct)
            => !string.IsNullOrWhiteSpace(nvrIp) && kenh >= 1 && kenh <= 512
               && (await xem.DanhSachKenhCongTyAsync(congTy, ct)).kenh.Any(x => x.Nvr == nvrIp.Trim() && x.Kenh == kenh);

        /// <summary>Ảnh trực tiếp camera PFVN/MEGA qua go2rtc đặt ở máy bên công ty đó.</summary>
        [HttpGet("/QLCamera/{congTy:regex(^(PFVN|MEGA)$)}/Xem/AnhChup")]
        public async Task<IActionResult> CongTyKhacAnhChup(string congTy, string? nvrIp, int kenh, [FromServices] CameraXemTrucTiepService xem)
        {
            var cty = CongTyHopLe(congTy);
            if (!CoQuyenXem(cty)) return StatusCode(403);
            var ct = HttpContext.RequestAborted;

            try
            {
                if (!await LaKenhCongTyAsync(xem, cty, nvrIp, kenh, ct)) return NotFound();
                var anh = await xem.LayAnhChupCongTyAsync(cty, nvrIp!.Trim(), kenh, ct);
                if (anh == null) return StatusCode(502);

                Response.Headers.CacheControl = "no-store";
                return File(anh, "image/jpeg");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or IOException)
            {
                return StatusCode(502);
            }
        }

        /// <summary>Video trực tiếp camera PFVN/MEGA (fMP4) qua go2rtc đặt ở máy bên công ty đó.</summary>
        [HttpGet("/QLCamera/{congTy:regex(^(PFVN|MEGA)$)}/Xem/Video")]
        public async Task CongTyKhacVideo(string congTy, string? nvrIp, int kenh, [FromServices] CameraXemTrucTiepService xem)
        {
            var cty = CongTyHopLe(congTy);
            var ct = HttpContext.RequestAborted;
            if (!CoQuyenXem(cty)) { Response.StatusCode = 403; return; }

            HttpResponseMessage? luong = null;
            try
            {
                if (!await LaKenhCongTyAsync(xem, cty, nvrIp, kenh, ct)) { Response.StatusCode = 404; return; }

                luong = await xem.MoLuongVideoCongTyAsync(cty, nvrIp!.Trim(), kenh, ct);
                if (luong == null) { Response.StatusCode = 502; return; }

                await ChuyenTiepVideoAsync(luong, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Người dùng đóng cửa sổ xem — kết thúc bình thường
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or IOException)
            {
                if (!Response.HasStarted) Response.StatusCode = 502;
            }
            finally
            {
                luong?.Dispose();
            }
        }

        #endregion

        #region Đầu ghi chi nhánh (KK_DauGhi, nhập tay — không lưu mật khẩu)

        [HttpGet("/QLCamera/DauGhi/GetDanhSach")]
        public async Task<IActionResult> DauGhiGetDanhSach(string? tuKhoa, string? trangThai, string? congTy)
        {
            var cty = CongTyHopLe(congTy);
            if (!CoQuyenXem(cty)) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem dữ liệu này." });

            try
            {
                var query = await LocDauGhiCongTyAsync(_context.KkDauGhis.Where(x => x.NgayXoa == null), cty);

                if (!string.IsNullOrWhiteSpace(tuKhoa))
                {
                    var kw = tuKhoa.Trim();
                    query = query.Where(x =>
                        x.DiaDiem.Contains(kw) ||
                        (x.IpPublic != null && x.IpPublic.Contains(kw)) ||
                        (x.IpLocal != null && x.IpLocal.Contains(kw)) ||
                        (x.GhiChu != null && x.GhiChu.Contains(kw)));
                }
                if (!string.IsNullOrWhiteSpace(trangThai)) query = query.Where(x => x.TrangThai == trangThai);

                var duLieu = await query
                    .OrderBy(x => x.DiaDiem).ThenBy(x => x.IpLocal)
                    .Select(x => new
                    {
                        x.IdDauGhi, x.DiaDiem, x.IpPublic, x.IpLocal, x.PortSv, x.PortWeb,
                        x.TongCamera, x.Raid, x.TrangThai, x.GhiChu, x.NgayCapNhat
                    })
                    .ToListAsync();

                return Json(new { thanhCong = true, duLieu, tongDong = duLieu.Count, tongCamera = duLieu.Sum(x => x.TongCamera ?? 0) });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        [HttpPost("/QLCamera/DauGhi/Save")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DauGhiSave(KkDauGhi model, string? congTy)
        {
            var cty = CongTyHopLe(congTy);
            if (!CoQuyenSua()) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền thao tác." });

            model.DiaDiem = model.DiaDiem?.Trim() ?? "";
            if (model.DiaDiem.Length == 0)
                return Json(new { thanhCong = false, thongBao = "Vui lòng nhập địa điểm." });

            model.IpLocal = string.IsNullOrWhiteSpace(model.IpLocal) ? null : model.IpLocal.Trim();
            if (model.IpLocal != null && !IPAddress.TryParse(model.IpLocal, out _))
                return Json(new { thanhCong = false, thongBao = $"IP local \"{model.IpLocal}\" không hợp lệ." });

            // IP public có thể là tên miền DDNS nên chỉ cắt khoảng trắng, không ép định dạng IP
            model.IpPublic = string.IsNullOrWhiteSpace(model.IpPublic) ? null : model.IpPublic.Trim();

            if (model.PortSv is < 1 or > 65535 || model.PortWeb is < 1 or > 65535)
                return Json(new { thanhCong = false, thongBao = "Cổng phải nằm trong khoảng 1–65535." });
            if (model.TongCamera < 0)
                return Json(new { thanhCong = false, thongBao = "Tổng camera không được âm." });
            if (model.TrangThai != null && !DsTrangThaiDauGhi.Contains(model.TrangThai))
                return Json(new { thanhCong = false, thongBao = "Trạng thái không hợp lệ." });

            try
            {
                string hanhDong = model.IdDauGhi == 0 ? "Thêm mới" : "Cập nhật";

                if (model.IdDauGhi == 0)
                {
                    // Chặn bấm Lưu 2 lần tạo 2 dòng giống hệt nhau
                    var trung = await _context.KkDauGhis.AnyAsync(x => x.NgayXoa == null
                        && x.DiaDiem == model.DiaDiem && x.IpLocal == model.IpLocal && x.IpPublic == model.IpPublic);
                    if (trung)
                        return Json(new { thanhCong = false, thongBao = "Đầu ghi này (cùng địa điểm + IP) đã có trong danh sách." });

                    model.NgayTao = DateTime.Now;
                    model.NguoiTao = User.Identity?.Name;
                    model.NgayXoa = null;
                    model.LyDoXoa = null;
                    // Công ty lấy theo trang đang mở, không nhận giá trị client gửi lên
                    model.IdcongTy = await _context.KkCongTies.Where(x => x.TenCongTy == cty)
                        .Select(x => (int?)x.IdcongTy).FirstOrDefaultAsync();
                    _context.KkDauGhis.Add(model);
                }
                else
                {
                    // Chỉ sửa được đầu ghi thuộc công ty của trang đang mở (id lấy từ client)
                    var db = await (await LocDauGhiCongTyAsync(_context.KkDauGhis, cty))
                        .FirstOrDefaultAsync(x => x.IdDauGhi == model.IdDauGhi && x.NgayXoa == null);
                    if (db == null)
                        return Json(new { thanhCong = false, thongBao = "Không tìm thấy đầu ghi cần cập nhật." });

                    db.DiaDiem = model.DiaDiem;
                    db.IpPublic = model.IpPublic;
                    db.IpLocal = model.IpLocal;
                    db.PortSv = model.PortSv;
                    db.PortWeb = model.PortWeb;
                    db.TongCamera = model.TongCamera;
                    db.Raid = model.Raid;
                    db.TrangThai = model.TrangThai;
                    db.GhiChu = model.GhiChu;
                    db.NgayCapNhat = DateTime.Now;
                }

                await _context.SaveChangesAsync();
                await GhiLichSuAsync(hanhDong, model.IdDauGhi,
                    $"Đầu ghi: {model.DiaDiem} (local: {model.IpLocal ?? "-"}, public: {model.IpPublic ?? "-"})", "Đầu ghi camera");

                return Json(new { thanhCong = true, thongBao = $"{hanhDong} đầu ghi thành công!" });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        [HttpPost("/QLCamera/DauGhi/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DauGhiDelete(int id, string? lyDo, string? congTy)
        {
            if (!CoQuyenSua()) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền thao tác." });

            try
            {
                // Chỉ xoá được đầu ghi thuộc công ty của trang đang mở (id lấy từ client)
                var item = await (await LocDauGhiCongTyAsync(_context.KkDauGhis, CongTyHopLe(congTy)))
                    .FirstOrDefaultAsync(x => x.IdDauGhi == id && x.NgayXoa == null);
                if (item == null)
                    return Json(new { thanhCong = false, thongBao = "Không tìm thấy đầu ghi cần xoá." });

                item.NgayXoa = DateTime.Now;
                item.LyDoXoa = string.IsNullOrWhiteSpace(lyDo) ? "Không ghi lý do" : lyDo.Trim();
                await _context.SaveChangesAsync();

                await GhiLichSuAsync("Xóa", id, $"Đã xoá đầu ghi: {item.DiaDiem} ({item.IpLocal ?? item.IpPublic}). Lý do: {item.LyDoXoa}", "Đầu ghi camera");
                return Json(new { thanhCong = true, thongBao = "Đã xoá đầu ghi!" });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        #endregion

        /// <summary>
        /// Đầu ghi chi nhánh của một công ty (cột IDCongTy). BPVN gồm cả dòng chưa gán (NULL) — dữ liệu
        /// trước khi tách công ty và dòng thêm tay ngoài web.
        /// </summary>
        private async Task<IQueryable<KkDauGhi>> LocDauGhiCongTyAsync(IQueryable<KkDauGhi> query, string congTy)
        {
            var idCongTy = await _context.KkCongTies.Where(x => x.TenCongTy == congTy)
                .Select(x => (int?)x.IdcongTy).FirstOrDefaultAsync();
            return congTy == "BPVN"
                ? query.Where(x => x.IdcongTy == null || x.IdcongTy == idCongTy)
                : query.Where(x => x.IdcongTy != null && x.IdcongTy == idCongTy);
        }

        #region API danh sách

        [HttpGet("/QLCamera/GetDanhSach")]
        public async Task<IActionResult> GetDanhSach(string? tuKhoa, int? idCongTy, int? idBoPhan, string? tinhTrang, string? trucTuyen, string? congTy)
        {
            // Trang PFVN/MEGA dùng chung tab này, gửi kèm congTy để kiểm đúng quyền công ty đó
            var cty = CongTyHopLe(congTy);
            if (!CoQuyenXem(cty)) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền xem dữ liệu này." });

            try
            {
                var query = _context.KkCameras.Where(x => x.NgayXoa == null);

                if (!string.IsNullOrWhiteSpace(tuKhoa))
                {
                    var kw = tuKhoa.Trim();
                    query = query.Where(x =>
                        x.TenCamera.Contains(kw) ||
                        (x.MaCamera != null && x.MaCamera.Contains(kw)) ||
                        (x.DiaChiIp != null && x.DiaChiIp.Contains(kw)) ||
                        (x.HangSanXuat != null && x.HangSanXuat.Contains(kw)) ||
                        (x.Model != null && x.Model.Contains(kw)) ||
                        (x.Serial != null && x.Serial.Contains(kw)) ||
                        (x.DauGhi != null && x.DauGhi.Contains(kw)) ||
                        (x.ViTri != null && x.ViTri.Contains(kw)));
                }

                if (idCongTy.HasValue && idCongTy > 0) query = query.Where(x => x.IdcongTy == idCongTy);
                // Người chỉ có CamBPVN/CamPFVN/CamMEGA không được thấy tài sản camera của công ty khác
                if (!CoQuyenSua()) query = query.Where(x => x.IdcongTyNavigation != null && x.IdcongTyNavigation.TenCongTy == cty);
                if (idBoPhan.HasValue && idBoPhan > 0) query = query.Where(x => x.IdboPhan == idBoPhan);
                if (!string.IsNullOrWhiteSpace(tinhTrang)) query = query.Where(x => x.TinhTrang == tinhTrang);

                var data = await query
                    .OrderBy(x => x.DauGhi).ThenBy(x => x.Kenh).ThenBy(x => x.TenCamera)
                    .Select(x => new
                    {
                        x.IdCamera,
                        x.MaCamera,
                        x.TenCamera,
                        x.DiaChiIp,
                        x.HangSanXuat,
                        x.Model,
                        x.Serial,
                        x.DauGhi,
                        x.Kenh,
                        x.IdcongTy,
                        TenCongTy = x.IdcongTyNavigation != null ? x.IdcongTyNavigation.TenCongTy : "",
                        x.IdboPhan,
                        TenBoPhan = x.IdboPhanNavigation != null ? x.IdboPhanNavigation.TenBoPhan : "",
                        x.ViTri,
                        x.TinhTrang,
                        x.NgayLapDat,
                        x.HanBaoHanh,
                        x.GhiChu
                    })
                    .ToListAsync();

                // Ping một lượt (cache 60 giây, khoá riêng với máy in) để biết camera nào đang mất kết nối
                var dsIp = data.Where(x => !string.IsNullOrWhiteSpace(x.DiaChiIp)).Select(x => x.DiaChiIp!).Distinct().ToList();
                var trangThaiPing = dsIp.Count == 0
                    ? new Dictionary<string, bool>()
                    : await _mayInQuetService.PingNhieuAsync(dsIp, HttpContext.RequestAborted, "Camera:TrangThaiPing");

                var ketQua = data.Select(x => new
                {
                    x.IdCamera, x.MaCamera, x.TenCamera, x.DiaChiIp, x.HangSanXuat, x.Model, x.Serial,
                    x.DauGhi, x.Kenh, x.IdcongTy, x.TenCongTy, x.IdboPhan, x.TenBoPhan,
                    x.ViTri, x.TinhTrang, x.NgayLapDat, x.HanBaoHanh, x.GhiChu,
                    // null = chưa khai IP nên không kiểm được
                    Online = string.IsNullOrWhiteSpace(x.DiaChiIp)
                        ? (bool?)null
                        : trangThaiPing.TryGetValue(x.DiaChiIp, out var song) && song
                }).ToList();

                if (trucTuyen == "online") ketQua = ketQua.Where(x => x.Online == true).ToList();
                else if (trucTuyen == "offline") ketQua = ketQua.Where(x => x.Online == false).ToList();

                return Json(new
                {
                    thanhCong = true,
                    duLieu = ketQua,
                    tongDong = ketQua.Count,
                    tongOnline = ketQua.Count(x => x.Online == true),
                    tongOffline = ketQua.Count(x => x.Online == false)
                });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        #endregion

        #region Thêm / Sửa / Xoá

        // Tham số KHÔNG được đặt tên "model": KkCamera có thuộc tính Model, binder sẽ coi ô "Model" của form
        // là tiền tố "model." và bỏ trống mọi trường còn lại.
        [HttpPost("/QLCamera/Save")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Save(KkCamera camera)
        {
            if (!CoQuyenSua()) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền thao tác." });

            camera.TenCamera = camera.TenCamera?.Trim() ?? "";
            if (camera.TenCamera.Length == 0)
                return Json(new { thanhCong = false, thongBao = "Vui lòng nhập tên camera." });

            camera.DiaChiIp = string.IsNullOrWhiteSpace(camera.DiaChiIp) ? null : camera.DiaChiIp.Trim();
            if (camera.DiaChiIp != null && !IPAddress.TryParse(camera.DiaChiIp, out _))
                return Json(new { thanhCong = false, thongBao = $"Địa chỉ IP \"{camera.DiaChiIp}\" không hợp lệ." });

            if (camera.Kenh.HasValue && camera.Kenh < 0)
                return Json(new { thanhCong = false, thongBao = "Kênh đầu ghi không được âm." });

            if (camera.TinhTrang != null && !DsTinhTrang.Contains(camera.TinhTrang))
                return Json(new { thanhCong = false, thongBao = "Tình trạng không hợp lệ." });

            try
            {
                // Báo trùng IP rõ ràng trước; unique index ở DB vẫn là chốt cuối khi hai người lưu cùng lúc
                if (camera.DiaChiIp != null)
                {
                    var trung = await _context.KkCameras
                        .Where(x => x.NgayXoa == null && x.DiaChiIp == camera.DiaChiIp && x.IdCamera != camera.IdCamera)
                        .Select(x => x.TenCamera)
                        .FirstOrDefaultAsync();
                    if (trung != null)
                        return Json(new { thanhCong = false, thongBao = $"IP {camera.DiaChiIp} đã được gán cho camera \"{trung}\"." });
                }

                string hanhDong = camera.IdCamera == 0 ? "Thêm mới" : "Cập nhật";

                if (camera.IdCamera == 0)
                {
                    camera.NgayTao = DateTime.Now;
                    camera.NguoiTao = User.Identity?.Name;
                    camera.NgayXoa = null;
                    camera.LyDoXoa = null;
                    _context.KkCameras.Add(camera);
                }
                else
                {
                    // Chỉ cho sửa bản ghi chưa bị xoá mềm (chặn IDOR qua id gửi lên)
                    var db = await _context.KkCameras
                        .FirstOrDefaultAsync(x => x.IdCamera == camera.IdCamera && x.NgayXoa == null);
                    if (db == null)
                        return Json(new { thanhCong = false, thongBao = "Không tìm thấy camera cần cập nhật." });

                    db.MaCamera = camera.MaCamera;
                    db.TenCamera = camera.TenCamera;
                    db.DiaChiIp = camera.DiaChiIp;
                    db.HangSanXuat = camera.HangSanXuat;
                    db.Model = camera.Model;
                    db.Serial = camera.Serial;
                    db.DauGhi = camera.DauGhi;
                    db.Kenh = camera.Kenh;
                    db.IdcongTy = camera.IdcongTy;
                    db.IdboPhan = camera.IdboPhan;
                    db.ViTri = camera.ViTri;
                    db.TinhTrang = camera.TinhTrang;
                    db.NgayLapDat = camera.NgayLapDat;
                    db.HanBaoHanh = camera.HanBaoHanh;
                    db.GhiChu = camera.GhiChu;
                    db.NgayCapNhat = DateTime.Now;
                }

                await _context.SaveChangesAsync();
                await GhiLichSuAsync(hanhDong, camera.IdCamera, $"Camera: {camera.TenCamera} (IP: {camera.DiaChiIp ?? "chưa khai"})");

                return Json(new { thanhCong = true, thongBao = $"{hanhDong} camera thành công!" });
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException sql && (sql.Number == 2601 || sql.Number == 2627))
            {
                return Json(new { thanhCong = false, thongBao = $"IP {camera.DiaChiIp} vừa được gán cho camera khác." });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        [HttpPost("/QLCamera/Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id, string? lyDo)
        {
            if (!CoQuyenSua()) return Json(new { thanhCong = false, thongBao = "Bạn không có quyền thao tác." });

            try
            {
                var item = await _context.KkCameras.FirstOrDefaultAsync(x => x.IdCamera == id && x.NgayXoa == null);
                if (item == null)
                    return Json(new { thanhCong = false, thongBao = "Không tìm thấy camera cần xoá." });

                // Xoá mềm để còn truy vết
                item.NgayXoa = DateTime.Now;
                item.LyDoXoa = string.IsNullOrWhiteSpace(lyDo) ? "Không ghi lý do" : lyDo.Trim();
                await _context.SaveChangesAsync();

                await GhiLichSuAsync("Xóa", id, $"Đã xoá camera: {item.TenCamera} (IP: {item.DiaChiIp ?? "chưa khai"}). Lý do: {item.LyDoXoa}");
                return Json(new { thanhCong = true, thongBao = "Đã xoá camera!" });
            }
            catch (Exception ex) { return Json(new { thanhCong = false, thongBao = ex.Message }); }
        }

        #endregion

        /// <summary>Ghi vào KK_LichSuThaoTac để mọi thao tác thêm/sửa/xoá camera, đầu ghi đều có vết.</summary>
        private async Task GhiLichSuAsync(string hanhDong, int idDoiTuong, string chiTiet, string doiTuong = "Camera")
        {
            try
            {
                _context.KkLichSuThaoTacs.Add(new KkLichSuThaoTac
                {
                    HanhDong = hanhDong,
                    DoiTuong = doiTuong,
                    IdDoiTuong = idDoiTuong,
                    ChiTiet = chiTiet,
                    ThoiGian = DateTime.Now,
                    NguoiThaoTac = User.Identity?.Name ?? "Hệ thống"
                });
                await _context.SaveChangesAsync();
            }
            catch { /* Bỏ qua lỗi ghi log để không làm gián đoạn luồng chính (cùng cách QLCCDC) */ }
        }
    }
}
