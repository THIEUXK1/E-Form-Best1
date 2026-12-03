using System.Text;

namespace E_Form_Best.Areas.ITForm.Services
{
    /// <summary>
    /// Thao tác file trên thư mục chia sẻ BanVeIT dùng chung cho /ThietKeSoDo (sơ đồ) và /TaiLieuOffice (Word/Excel/PowerPoint).
    /// </summary>
    public static class BanVeFile
    {
        public const string KhoaThuMuc = "ThietKeSoDo:ThuMucBanVe";

        private static readonly HashSet<string> TenCamWindows = new(StringComparer.OrdinalIgnoreCase)
            { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
              "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

        public static string? ThuMucGoc(IConfiguration config)
        {
            var g = config[KhoaThuMuc];
            return string.IsNullOrWhiteSpace(g) ? null : g;
        }

        /// <summary>Tên sơ đồ/mã NV → 1 đoạn tên file Windows hợp lệ (không thể chứa \ / .. nên không thoát ra ngoài BanVeIT).</summary>
        public static string TenFileAnToan(string? s, int max)
        {
            var cam = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (var c in (s ?? "").Trim()) sb.Append(char.IsControl(c) || Array.IndexOf(cam, c) >= 0 ? '_' : c);
            var kq = sb.ToString();
            if (kq.Length > max) kq = kq[..max];
            kq = kq.Trim().TrimEnd('.', ' ');
            if (kq.Length == 0) return "So do";
            return TenCamWindows.Contains(kq) ? "_" + kq : kq;
        }

        /// <summary>Thư mục con theo mã NV (User.Tk); không có mã thì User_{id}.</summary>
        public static string ThuMucNguoi(string? tk, int idNguoiDung) =>
            TenFileAnToan(string.IsNullOrWhiteSpace(tk) ? $"User_{idNguoiDung}" : tk, 50);

        /// <summary>Ghi ra file tạm rồi đổi tên: người đang mở file trên share không bao giờ thấy file ghi dở.</summary>
        public static async Task GhiNguyenTuAsync(string duongDan, byte[] duLieu)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(duongDan)!);
            var tam = duongDan + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
            await File.WriteAllBytesAsync(tam, duLieu);
            File.Move(tam, duongDan, true);
        }
    }
}
