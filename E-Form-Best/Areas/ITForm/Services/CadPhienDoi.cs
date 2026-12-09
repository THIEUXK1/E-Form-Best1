using System.Collections.Concurrent;
using System.IO.Compression;

namespace E_Form_Best.Areas.ITForm.Services
{
    /// <summary>
    /// Phiên đổi định dạng bản vẽ cho Sửa/Lưu AutoCAD: nhận file theo từng phần → chạy ODA nền → trả kết quả nén gzip.
    /// Vì sao không gửi 1 lần (08/12/2026, đo trên e-form thật): nginx trả 413 với body từ khoảng 30 MB (bản vẽ 40 MB nén vẫn
    /// > 30 MB), WAF trả 403 với body nhị phân thô ~1 MB → trình duyệt gửi phần ~3 MB dạng base64 (WAF không chặn),
    /// và ODA đổi bản vẽ lớn có thể lâu hơn thời gian chờ của nginx → chạy nền, trình duyệt hỏi trạng thái.
    /// Phiên nằm trong bộ nhớ của 1 máy chủ: nginx giữ người dùng ở cùng máy (đã thấy trong log IIS); nếu lệch máy thì
    /// phiên "không tồn tại" và trang báo thử lại. File ở thư mục tạm, xoá khi tải kết quả xong hoặc sau 1 giờ.
    /// </summary>
    public static class CadPhienDoi
    {
        public const long PhanToiDa = 6L * 1024 * 1024;             // 1 phần sau giải base64
        private const long TongToiDa = 400L * 1024 * 1024;          // file gửi lên (đã nén)
        private const long GiaiNenToiDa = 800L * 1024 * 1024;
        private static readonly TimeSpan HetHan = TimeSpan.FromHours(1);
        private const int PhienMoiNguoi = 3;

        public sealed class Phien
        {
            public Guid Ma { get; init; }
            public int IdNguoiDung { get; init; }
            public string ThuMuc { get; init; } = "";
            public DateTime TaoLuc { get; init; }
            public long SoByte { get; set; }
            // thuTu → (vị trí byte, độ dài): trình duyệt gửi nhiều phần song song (09/12/2026) nên phần đến lệch thứ tự
            public readonly Dictionary<int, (long ViTri, int DoDai)> DaNhan = new();
            public string TrangThai { get; set; } = "nhan";   // nhan → dang → xong | loi
            public string? Loi { get; set; }
            public long DoDaiGoc { get; set; }                // kích thước kết quả trước nén — trình duyệt tính % khi tải về
            public string? KetQua { get; set; }               // đường dẫn file kết quả (gzip)
            public readonly SemaphoreSlim Khoa = new(1, 1);
            public string FileVao => Path.Combine(ThuMuc, "vao.bin");
        }

        private static readonly ConcurrentDictionary<Guid, Phien> DsPhien = new();
        private static string Goc => Path.Combine(Path.GetTempPath(), "eform-cad-phien");

        public static Phien Tao(int idNguoiDung)
        {
            DonCu();
            if (DsPhien.Values.Count(p => p.IdNguoiDung == idNguoiDung && p.TrangThai is "nhan" or "dang") >= PhienMoiNguoi)
                throw new InvalidOperationException("Bạn đang có nhiều bản vẽ chờ đổi định dạng, đợi xong rồi thử lại.");
            var ma = Guid.NewGuid();
            var p = new Phien { Ma = ma, IdNguoiDung = idNguoiDung, ThuMuc = Path.Combine(Goc, ma.ToString("N")), TaoLuc = DateTime.Now };
            Directory.CreateDirectory(p.ThuMuc);
            DsPhien[ma] = p;
            return p;
        }

        /// <summary>Phiên của đúng người này (chống người khác đoán mã); null = không có / hết hạn / ở máy chủ kia.</summary>
        public static Phien? Lay(Guid ma, int idNguoiDung) =>
            DsPhien.TryGetValue(ma, out var p) && p.IdNguoiDung == idNguoiDung ? p : null;

        /// <summary>Ghi nối 1 phần. Gửi lại phần đã nhận (mạng chập chờn, trình duyệt thử lại) thì bỏ qua, không ghi trùng.</summary>
        /// Phần ghi đúng vị trí byte trình duyệt báo (viTri), nên các phần gửi song song đến lệch thứ tự vẫn ghép đúng.
        public static async Task NhanPhanAsync(Phien p, int thuTu, long viTri, byte[] duLieu, CancellationToken huy)
        {
            if (thuTu < 0 || viTri < 0 || viTri + duLieu.Length > TongToiDa)
                throw new InvalidOperationException("Bản vẽ quá lớn (tối đa 400 MB sau khi nén).");
            await p.Khoa.WaitAsync(huy);
            try
            {
                if (p.TrangThai != "nhan") throw new InvalidOperationException("Phiên đã bắt đầu đổi, không nhận thêm dữ liệu.");
                if (p.DaNhan.ContainsKey(thuTu)) return;
                await using (var f = new FileStream(p.FileVao, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
                {
                    f.Seek(viTri, SeekOrigin.Begin);
                    await f.WriteAsync(duLieu, huy);
                }
                p.DaNhan[thuTu] = (viTri, duLieu.Length);
                p.SoByte += duLieu.Length;
            }
            finally { p.Khoa.Release(); }
        }

        /// <summary>Đủ phần 0..soPhan-1 và nối liền nhau (không hở, không chồng) thì mới cho đổi — thiếu phần là file hỏng.</summary>
        public static bool DuPhan(Phien p, int soPhan)
        {
            p.Khoa.Wait(); // cùng khoá với NhanPhanAsync: không đọc DaNhan khi phần khác đang ghi
            try
            {
                if (soPhan <= 0 || p.DaNhan.Count != soPhan) return false;
                long cuoi = 0;
                for (var i = 0; i < soPhan; i++)
                {
                    if (!p.DaNhan.TryGetValue(i, out var ph) || ph.ViTri != cuoi) return false;
                    cuoi += ph.DoDai;
                }
                return cuoi == p.SoByte;
            }
            finally { p.Khoa.Release(); }
        }

        /// <summary>Bắt đầu đổi nền. viec: DoiDxf (mở để sửa: dwg/dxf → DXF) | Luu (DXF → dinhDang dwg/dxf).</summary>
        public static void BatDau(Phien p, string exe, string viec, string duoiVao, string dinhDangRa, ILogger logger, string? nguoi, string? ten)
        {
            lock (p)
            {
                if (p.TrangThai != "nhan") throw new InvalidOperationException("Phiên đã chạy rồi.");
                if (p.SoByte == 0) throw new InvalidOperationException("Chưa nhận được dữ liệu bản vẽ.");
                p.TrangThai = "dang";
            }
            _ = Task.Run(async () =>
            {
                var dongHo = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    var vao = await DocVaoAsync(p.FileVao);
                    File.Delete(p.FileVao);
                    var ra = viec == "DoiDxf"
                        ? await OdaChuyenDoi.SangDxfAsync(exe, vao, duoiVao, CancellationToken.None)
                        : await OdaChuyenDoi.TuDxfAsync(exe, vao, dinhDangRa, CancellationToken.None);
                    var kq = Path.Combine(p.ThuMuc, "ket-qua.gz");
                    await using (var f = new FileStream(kq, FileMode.Create))
                    await using (var gz = new GZipStream(f, CompressionLevel.Fastest))
                        await gz.WriteAsync(ra);
                    p.DoDaiGoc = ra.Length;
                    p.KetQua = kq;
                    p.TrangThai = "xong";
                    logger.LogInformation("AutoCAD {Viec} {Nguoi} \"{Ten}\" {Vao} → {Ra} byte, {Ms} ms", viec, nguoi, ten, vao.Length, ra.Length, dongHo.ElapsedMilliseconds);
                }
                catch (Exception ex)
                {
                    p.Loi = ex.Message;
                    p.TrangThai = "loi";
                    logger.LogWarning(ex, "AutoCAD {Viec} lỗi {Nguoi} \"{Ten}\"", viec, nguoi, ten);
                }
            });
        }

        // File gửi lên: trình duyệt nén gzip (có CompressionStream) hoặc gửi thô
        private static async Task<byte[]> DocVaoAsync(string duongDan)
        {
            var b = await File.ReadAllBytesAsync(duongDan);
            if (b.Length < 2 || b[0] != 0x1F || b[1] != 0x8B) return b;
            using var giai = new GZipStream(new MemoryStream(b), CompressionMode.Decompress);
            using var ra = new MemoryStream();
            var dem = new byte[81920];
            int n;
            while ((n = await giai.ReadAsync(dem)) > 0)
            {
                if (ra.Length + n > GiaiNenToiDa) throw new InvalidOperationException("Bản vẽ quá lớn (tối đa 800 MB sau giải nén).");
                ra.Write(dem, 0, n);
            }
            return ra.ToArray();
        }

        public static void Xoa(Phien p)
        {
            DsPhien.TryRemove(p.Ma, out _);
            try { Directory.Delete(p.ThuMuc, true); } catch { /* còn bị giữ: để DonCu dọn lần sau */ }
        }

        // Phiên quá hạn (người dùng đóng trang giữa chừng) → xoá để thư mục tạm không đầy
        private static void DonCu()
        {
            var moc = DateTime.Now - HetHan;
            foreach (var p in DsPhien.Values.Where(x => x.TaoLuc < moc && x.TrangThai != "dang").ToList()) Xoa(p);
        }
    }
}
