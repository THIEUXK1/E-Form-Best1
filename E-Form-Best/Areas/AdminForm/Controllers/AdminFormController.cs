using E_Form_Best.Context;
using E_Form_Best.Models.ITForm;
using E_Form_Best.Areas.ITForm.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace E_Form_Best.Areas.AdminForm.Controllers
{
    [Area("AdminForm")]
    public class AdminFormController : Controller
    {
        public ITFormContext _context;
        private readonly IConfiguration _cauHinh;
        public AdminFormController(IConfiguration cauHinh)
        {
            _context = new ITFormContext();
            _cauHinh = cauHinh;
        }

        /// <summary>Một ô trong bảng "Hệ thống liên quan" ở trang chủ (cấu hình HeThongLienQuan trong appsettings).</summary>
        public class HeThongLienQuanMuc
        {
            public string Ten { get; set; } = "";
            public string? MoTa { get; set; }
            public string Url { get; set; } = "";
            public string? Icon { get; set; }
            // Để trống = mọi người đã đăng nhập đều thấy; ghi tên vai trò (cách nhau dấu phẩy) = chỉ vai trò đó thấy.
            public string? VaiTro { get; set; }
        }

        // Chống path traversal / absolute path: chỉ cho đọc file NẰM TRONG thư mục gốc.
        // Người dùng gửi "..\..\appsettings.json" hay đường dẫn tuyệt đối sẽ bị loại,
        // vì file lưu lên đều có tên trần do hệ thống sinh ra (không chứa dấu phân tách).
        private static string? DuongDanFileAnToan(string thuMucGoc, string? tenFile)
        {
            if (string.IsNullOrEmpty(tenFile)) return null;

            string chiTenFile = Path.GetFileName(tenFile);
            if (string.IsNullOrEmpty(chiTenFile) || !string.Equals(chiTenFile, tenFile, StringComparison.Ordinal))
                return null;

            string goc = Path.GetFullPath(thuMucGoc);
            string duongDan = Path.GetFullPath(Path.Combine(goc, chiTenFile));
            string tienTo = goc.EndsWith(Path.DirectorySeparatorChar.ToString()) ? goc : goc + Path.DirectorySeparatorChar;
            return duongDan.StartsWith(tienTo, StringComparison.OrdinalIgnoreCase) ? duongDan : null;
        }

        /// <summary>
        /// Tải PDF hướng dẫn sử dụng. File để ngoài wwwroot vì UseStaticFiles chạy trước bước xác thực
        /// → để trong wwwroot thì ai chưa đăng nhập cũng tải được. Ở đây FallbackPolicy bắt đăng nhập.
        /// Chỉ nhận khoá cố định (IT/HR), không nhận tên file từ URL để khỏi lọt đường dẫn.
        /// </summary>
        [HttpGet("/HuongDanIT/{loai}")]
        [Authorize]
        public IActionResult HuongDan(string loai, [FromServices] IWebHostEnvironment moiTruong)
        {
            string? tenFile = loai?.ToUpperInvariant() switch
            {
                "IT" => "Hướng dẫn user sử dụng hệ thông E-Form IT.pdf",
                "HR" => "Hướng dẫn user sử dụng hệ thông E-Form HR.pdf",
                _ => null
            };
            if (tenFile == null) return NotFound();
            var duongDan = Path.Combine(moiTruong.ContentRootPath, "HuongDanIT", tenFile);
            if (!System.IO.File.Exists(duongDan)) return NotFound();
            return PhysicalFile(duongDan, "application/pdf", tenFile);
        }

        #region MenuA
        [HttpGet("/")]     // Trang chủ trỏ thẳng vào đây, không qua redirect trung gian
        [HttpGet("/MenuA")] // Hoặc đường dẫn tương ứng của bạn
        [Authorize]
        public async Task<IActionResult> MenuA()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (!string.IsNullOrEmpty(userIdClaim))
            {
                int userId = int.Parse(userIdClaim);
                var user = await _context.Users.FirstOrDefaultAsync(u => u.IdNguoiDung == userId);
                if (user != null)
                {
                    // Truyền ảnh mới nhất ra giao diện
                    ViewBag.AnhDaiDien = user.AnhDaiDien;
                }
            }

            // Lọc theo vai trò ở server: hệ thống nội bộ của IT không lộ link ra cho người dùng thường.
            // Cả bảng chỉ mở cho vai trò / tài khoản trong HeThongLienQuanQuyen; người khác không thấy nút.
            var vaiTroXem = (_cauHinh["HeThongLienQuanQuyen:VaiTro"] ?? "All")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var taiKhoanXem = (_cauHinh["HeThongLienQuanQuyen:TaiKhoan"] ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var maNv = User.FindFirst("MaNv")?.Value?.Trim() ?? "";
            bool duocXemHeThong = vaiTroXem.Any(User.IsInRole)
                || (maNv.Length > 0 && taiKhoanXem.Contains(maNv, StringComparer.OrdinalIgnoreCase));

            var dsHeThong = duocXemHeThong
                ? _cauHinh.GetSection("HeThongLienQuan").Get<List<HeThongLienQuanMuc>>() ?? new()
                : new List<HeThongLienQuanMuc>();
            ViewBag.HeThongLienQuan = dsHeThong
                .Where(h => !string.IsNullOrWhiteSpace(h.Ten) && !string.IsNullOrWhiteSpace(h.Url))
                .Where(h => string.IsNullOrWhiteSpace(h.VaiTro)
                         || h.VaiTro.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(User.IsInRole))
                .ToList();

            // Nút Nhà ăn không qua bộ lọc quyền ở trên: ai cũng cần đặt/xem suất ăn.
            ViewBag.NhaAnUrl = _cauHinh["NhaAn:Url"];
            ViewBag.NhaAnTen = _cauHinh["NhaAn:Ten"] ?? "Nhà ăn";

            return View();
        }
        #endregion

        #region Thông Tin Cá Nhân & Ảnh Đại Diện

        [HttpGet("/ThongTinTaiKhoan")]
        [Authorize]
        public async Task<IActionResult> ThongTinTaiKhoan()
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdClaim)) return RedirectToAction("Login");

            int userId = int.Parse(userIdClaim);
            var user = await _context.Users.FirstOrDefaultAsync(u => u.IdNguoiDung == userId);

            if (user == null) return NotFound();

            // [FIX 1] Gán trực tiếp ảnh từ DB vào ViewBag.
            // Điều này giúp View nhận được ảnh mới nhất thay vì dùng Claim cũ chưa được update.
            ViewBag.AnhDaiDien = user.AnhDaiDien;

            return View(user);
        }

        [HttpPost("/DonXetDuyet/CapNhatAnh")]
        [Authorize]
        public async Task<IActionResult> CapNhatAnh(IFormFile fileAnh)
        {
            // 1. Kiểm tra file hợp lệ và xác thực người dùng
            if (fileAnh == null || fileAnh.Length == 0)
                return Json(new { success = false, message = "File không hợp lệ." });

            if (User?.Identity == null || !User.Identity.IsAuthenticated)
                return Json(new { success = false, message = "Người dùng chưa đăng nhập." });

            try
            {
                var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (string.IsNullOrEmpty(userIdClaim))
                    return Json(new { success = false, message = "Không tìm thấy thông tin người dùng." });

                int userId = int.Parse(userIdClaim);
                var user = await _context.Users.FindAsync(userId);

                if (user == null)
                    return Json(new { success = false, message = "Người dùng không tồn tại." });

                // 2. Xóa ảnh cũ nếu có
                if (!string.IsNullOrEmpty(user.AnhDaiDien) && System.IO.File.Exists(user.AnhDaiDien))
                {
                    try { System.IO.File.Delete(user.AnhDaiDien); } catch { /* Bỏ qua nếu ko xóa đc ảnh cũ */ }
                }

                // 3. Lưu ảnh mới vào File Server
                string folderPath = @"\\10.0.60.30\BPVN-Fileserver\Public\IT-Information Technology Dept\5.E-Form\User";

                if (!Directory.Exists(folderPath))
                {
                    Directory.CreateDirectory(folderPath);
                }

                string fileName = $"Avatar_{userId}_{DateTime.Now:yyyyMMddHHmmss}{Path.GetExtension(fileAnh.FileName)}";
                string fullPath = Path.Combine(folderPath, fileName);

                using (var stream = new FileStream(fullPath, FileMode.Create))
                {
                    await fileAnh.CopyToAsync(stream);
                }

                // 4. Lưu đường dẫn mới vào DB
                user.AnhDaiDien = fullPath;
                _context.Users.Update(user);
                await _context.SaveChangesAsync();

                // Trả tên file để trang hồ sơ đổi ảnh tại chỗ, không phải tải lại trang
                return Json(new { success = true, tenFile = fileName });
            }
            catch (Exception ex)
            {
                // Trả về thông báo lỗi chi tiết để debug
                return Json(new { success = false, message = "Lỗi Server: " + ex.Message });
            }
        }

        [HttpPost("/DonXetDuyet/XoaAnhDaiDien")]
        [Authorize]
        public async Task<IActionResult> XoaAnhDaiDien()
        {
            // Kiểm tra xác thực người dùng
            if (User?.Identity == null || !User.Identity.IsAuthenticated)
                return Json(new { success = false, message = "Người dùng chưa đăng nhập." });

            try
            {
                var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (string.IsNullOrEmpty(userIdClaim) || !int.TryParse(userIdClaim, out int userId))
                    return Json(new { success = false, message = "Không tìm thấy thông tin định danh người dùng." });

                var user = await _context.Users.FindAsync(userId);

                // Kiểm tra user tồn tại trước khi thao tác
                if (user == null)
                    return Json(new { success = false, message = "Người dùng không tồn tại." });

                // Xóa file ảnh vật lý nếu có đường dẫn hợp lệ và file thực sự tồn tại
                if (!string.IsNullOrEmpty(user.AnhDaiDien) && System.IO.File.Exists(user.AnhDaiDien))
                {
                    try
                    {
                        System.IO.File.Delete(user.AnhDaiDien);
                    }
                    catch
                    {
                        // Bỏ qua nếu không xóa được ảnh cũ (ví dụ: file đang bị lock hoặc đã bị xóa thủ công)
                    }
                }

                // Cập nhật Database
                user.AnhDaiDien = null;
                _context.Users.Update(user);
                await _context.SaveChangesAsync();

                return Json(new { success = true });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
        }

        [HttpGet("/DonXetDuyet/GetAvatar")]
        [Authorize]
        public IActionResult GetAvatar(string path)
        {
            // BẢO MẬT: trước đây action mở thẳng bất kỳ đường dẫn nào client gửi lên, nên
            // /GetAvatar?path=C:\...\appsettings.json đọc được cả file cấu hình (lộ mật khẩu sa).
            // Ảnh đại diện chỉ nằm trong đúng một thư mục; chỉ lấy TÊN FILE và ghép lại với thư mục
            // đó, bỏ mọi thành phần đường dẫn client cố chèn vào.
            string thuMucAnh = @"\\10.0.60.30\BPVN-Fileserver\Public\IT-Information Technology Dept\5.E-Form\User";
            string? duongDanAnh = DuongDanFileAnToan(thuMucAnh, string.IsNullOrEmpty(path) ? null : Path.GetFileName(path));

            if (duongDanAnh == null || !System.IO.File.Exists(duongDanAnh))
            {
                // [FIX 2] Kiểm tra tồn tại file mặc định trước khi đọc để tránh sập (Lỗi 500).
                // Nếu không có, trả về NotFound() để View kích hoạt hàm "onerror" và hiện ảnh thay thế.
                var defaultPath = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "images", "default-avatar.png");
                if (System.IO.File.Exists(defaultPath))
                {
                    return File(System.IO.File.OpenRead(defaultPath), "image/png");
                }
                return NotFound();
            }

            path = duongDanAnh;
            var image = System.IO.File.OpenRead(path);

            // [FIX 3] Trả về đúng định dạng extension của ảnh thay vì fix cứng jpeg
            string ext = Path.GetExtension(path).ToLower();
            string contentType = ext switch
            {
                ".png" => "image/png",
                ".gif" => "image/gif",
                ".webp" => "image/webp",
                _ => "image/jpeg"
            };

            return File(image, contentType);
        }

        [HttpPost("/DonXetDuyet/DoiMatKhau")]
        [Authorize]
        public async Task<IActionResult> DoiMatKhau(string oldPassword, string newPassword, string confirmPassword)
        {
            try
            {
                var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (string.IsNullOrEmpty(userIdClaim))
                    return Json(new { success = false, message = "Phiên làm việc hết hạn." });

                int userId = int.Parse(userIdClaim);
                var user = await _context.Users.FindAsync(userId);

                if (user == null)
                    return Json(new { success = false, message = "Người dùng không tồn tại." });

                if (!MatKhauNguoiDung.KiemTra(user, oldPassword, out _))
                    return Json(new { success = false, message = "Mật khẩu hiện tại không đúng." });

                if (string.IsNullOrWhiteSpace(newPassword))
                    return Json(new { success = false, message = "Vui lòng nhập mật khẩu mới." });

                if (newPassword != confirmPassword)
                    return Json(new { success = false, message = "Mật khẩu xác nhận không khớp." });

                MatKhauNguoiDung.Dat(user, newPassword);
                // Đổi stamp để mọi phiên đang mở (kể cả cookie bị lộ) bị đá ra ở request kế tiếp
                user.SecurityStamp = Guid.NewGuid().ToString();
                user.NgayCapNhat = DateTime.Now;

                _context.Users.Update(user);
                await _context.SaveChangesAsync();

                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

                return Json(new { success = true, message = "Đổi mật khẩu thành công! Hệ thống sẽ yêu cầu đăng nhập lại." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Lỗi: " + ex.Message });
            }
        }
        #endregion

        #region Thống Kê Hệ Thống (Báo cáo tổng kết dự án)

        // Chỉ trả về số liệu tổng hợp (count), không lộ dữ liệu chi tiết/nhạy cảm.
        // Dùng cho báo cáo tổng kết giá trị doanh nghiệp - chỉ Admin/All mới xem được.
        [HttpGet("/AdminForm/ThongKeHeThong")]
        [Authorize]
        public async Task<IActionResult> ThongKeHeThong(string? tuNgay)
        {
            bool isAdmin = User.IsInRole("All") || User.IsInRole("AdminIT") || User.IsInRole("AdminCV")
                || User.IsInRole("AdminHR") || User.IsInRole("AdminSHD");
            if (!isAdmin)
                return Json(new { success = false, message = "Bạn không có quyền xem thống kê hệ thống." });

            DateTime tuNgayParsed = DateTime.TryParse(tuNgay, out var d) ? d : new DateTime(2026, 1, 1);

            try
            {
                // Đăng nhập vào E-Form chỉ phản ánh MỨC ĐỘ SỬ DỤNG phần mềm, không phải tình trạng nhân sự
                // (còn làm việc / đã nghỉ) - đó là dữ liệu HR, không liên quan. Vì vậy KHÔNG dùng nhãn "đang làm"/
                // "đã nghỉ" cho số liệu này, và cũng KHÔNG ghi ngược vào cột TrangThai của User.
                // Dùng COUNT(DISTINCT ...) thẳng ở tầng CSDL thay vì tải cả bảng User/LichSuTruyCap về rồi lọc ở app.
                var tongUsers = await _context.Users.CountAsync();
                var usersDaTungSuDung = await _context.LichSuTruyCaps.Select(x => x.IdNguoiDung).Distinct().CountAsync();
                var usersChuaTungSuDung = tongUsers - usersDaTungSuDung;

                var tongCongViec = await _context.FormCongViecs.CountAsync();
                var congViecTrongKy = await _context.FormCongViecs.CountAsync(x => x.TimeNguoiTao >= tuNgayParsed);
                var congViecHoanTat = await _context.FormCongViecs.CountAsync(x => x.IdAdmin != null);

                var tongIt = await _context.FormIts.CountAsync();
                var itTrongKy = await _context.FormIts.CountAsync(x => x.TimeNguoiTao >= tuNgayParsed);
                var itHoanTat = await _context.FormIts.CountAsync(x => x.IdAdmin != null);

                var tongHr = await _context.FormHrs.CountAsync();
                var hrTrongKy = await _context.FormHrs.CountAsync(x => x.TimeNguoiTao >= tuNgayParsed);
                var hrHoanTat = await _context.FormHrs.CountAsync(x => x.IdAdmin != null);

                var tongShd = await _context.FormShds.CountAsync();
                var shdTrongKy = await _context.FormShds.CountAsync(x => x.TimeNguoiTao >= tuNgayParsed);
                var shdHoanTat = await _context.FormShds.CountAsync(x => x.IdAdmin != null);

                var tongThietBiKiemKe = await _context.KkThietBis.CountAsync(x => x.NgayXoa == null);
                var tongMayDaQuetTscn = await _context.TscnThongTinMays.CountAsync();

                var tongBinhLuan = await _context.BinhLuanFormCongViecs.CountAsync()
                    + await _context.BinhLuanFormIts.CountAsync()
                    + await _context.BinhLuanFormHrs.CountAsync()
                    + await _context.BinhLuanFormShds.CountAsync();

                var tongLuotDangNhap = await _context.LichSuTruyCaps.CountAsync();
                var luotDangNhap30Ngay = await _context.LichSuTruyCaps.CountAsync(x => x.ThoiGianDangNhap >= DateTime.Now.AddDays(-30));
                var nguoiDungHoatDong30Ngay = await _context.LichSuTruyCaps
                    .Where(x => x.ThoiGianDangNhap >= DateTime.Now.AddDays(-30))
                    .Select(x => x.IdNguoiDung)
                    .Distinct()
                    .CountAsync();

                // Dung lượng database thực tế lấy trực tiếp từ SQL Server (qua kết nối cấu hình sẵn của app).
                // Dùng sys.database_files (mọi user trong DB đều xem được) thay sys.master_files: login app
                // quyền tối thiểu (không phải sa) không có VIEW ANY DEFINITION nên sys.master_files trả rỗng.
                var dbSizeRows = await _context.Database
                    // decimal? : SUM trả NULL khi không thấy dòng nào thì hiện trống, không làm hỏng cả API thống kê
                    .SqlQueryRaw<decimal?>("SELECT CAST(SUM(CAST(size AS BIGINT)) * 8.0 / 1024 AS DECIMAL(18,2)) AS Value FROM sys.database_files")
                    .ToListAsync();
                var dbSizeMb = dbSizeRows.FirstOrDefault();

                return Json(new
                {
                    success = true,
                    generatedAt = DateTime.Now,
                    tuNgay = tuNgayParsed,
                    users = new { tong = tongUsers, daTungSuDung = usersDaTungSuDung, chuaTungSuDung = usersChuaTungSuDung },
                    congViec = new { tong = tongCongViec, trongKy = congViecTrongKy, hoanTat = congViecHoanTat },
                    it = new { tong = tongIt, trongKy = itTrongKy, hoanTat = itHoanTat },
                    hr = new { tong = tongHr, trongKy = hrTrongKy, hoanTat = hrHoanTat },
                    shd = new { tong = tongShd, trongKy = shdTrongKy, hoanTat = shdHoanTat },
                    kiemKe = new { tongThietBi = tongThietBiKiemKe, tongMayDaQuetTscn = tongMayDaQuetTscn },
                    binhLuan = new { tong = tongBinhLuan },
                    dangNhap = new { tongLuot = tongLuotDangNhap, luot30Ngay = luotDangNhap30Ngay, nguoiDungHoatDong30Ngay = nguoiDungHoatDong30Ngay },
                    dbSizeMb = dbSizeMb
                });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Lỗi truy vấn thống kê: " + ex.Message });
            }
        }
        #endregion
    }

    }
