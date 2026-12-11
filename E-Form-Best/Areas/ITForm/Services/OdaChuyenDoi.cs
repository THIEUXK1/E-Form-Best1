using System.Diagnostics;

namespace E_Form_Best.Areas.ITForm.Services
{
    /// <summary>
    /// Đổi định dạng bản vẽ bằng ODA File Converter (cài sẵn trên 2 máy chủ 08/12/2026) cho Sửa/Lưu AutoCAD.
    /// Vì sao cần: bộ xem trên trình duyệt không ghi được DWG, còn DXF nó ghi ra AutoCAD từ chối; đọc thẳng DWG thì
    /// mất dữ liệu (kích thước, wipeout). Nên: mở = DWG → DXF (ODA), lưu = DXF của bộ xem → ODA DXF → DXF → DWG
    /// (đi thẳng DXF → DWG một bước thì AutoCAD không mở được — đã thử trên máy dev).
    /// Mỗi lần đổi dùng thư mục tạm riêng, xong là xoá; không giữ file nào trên máy chủ.
    /// </summary>
    public static class OdaChuyenDoi
    {
        public const string KhoaExe = "Oda:Exe";
        private const string ExeMacDinh = @"C:\Program Files\ODA\ODAFileConverter 27.10.0\ODAFileConverter.exe";
        // ODA ăn nhiều RAM/CPU với bản vẽ lớn: chỉ cho 2 lượt chạy cùng lúc, lượt sau chờ
        private static readonly SemaphoreSlim LuotChay = new(2, 2);
        private static readonly TimeSpan ThoiGianToiDa = TimeSpan.FromMinutes(4);
        private const string LoiKhongDoi = "ODA không đổi được bản vẽ";

        public static string? DuongDanExe(IConfiguration config)
        {
            var exe = config[KhoaExe];
            if (string.IsNullOrWhiteSpace(exe)) exe = ExeMacDinh;
            return File.Exists(exe) ? exe : null;
        }

        /// <summary>DWG (hoặc DXF bất kỳ) → DXF 2018 ODA viết lại (bộ xem đọc DXF này giữ đủ dữ liệu để ghi ngược).</summary>
        public static async Task<byte[]> SangDxfAsync(string exe, byte[] vao, string duoiVao, CancellationToken huy)
        {
            // Mở để sửa: bỏ audit trước (bản vẽ 38 MB: 23,7 s → 14,5 s, đo 09/12/2026, DXF ra giống hệt); ODA không ra
            // được file (bản vẽ có lỗi cần audit sửa) thì chạy lại có audit như cũ.
            try { return await ChayCacBuocAsync(exe, vao, duoiVao, new[] { "DXF" }, huy, audit: false); }
            catch (InvalidOperationException ex) when (ex.Message.StartsWith(LoiKhongDoi)) { }
            return await ChayCacBuocAsync(exe, vao, duoiVao, new[] { "DXF" }, huy, audit: true);
        }

        /// <summary>DXF bộ xem xuất (đã qua cad-dxf-sua-loi.js) → DXF chuẩn → <paramref name="dinhDangRa"/> (DWG hoặc DXF).</summary>
        /// <param name="motBuoc">
        /// CAD Agent /luu-sua (11/12/2026): DXF là bản ODA gốc chỉ thay vài bản ghi đã sửa (không phải cả file bộ xem ghi) →
        /// đi thẳng DXF → DWG một lượt, không audit (bản vẽ 37 MB: 19 s thay vì ~50–80 s; AutoCAD 2023 AUDIT 0 lỗi trên bản thử).
        /// </param>
        public static async Task<byte[]> TuDxfAsync(string exe, byte[] dxf, string dinhDangRa, CancellationToken huy, bool motBuoc = false)
        {
            if (motBuoc) return await ChayCacBuocAsync(exe, dxf, "dxf", new[] { dinhDangRa }, huy, audit: false);
            var buoc = dinhDangRa == "DWG" ? new[] { "DXF", "DWG" } : new[] { "DXF" };
            return await ChayCacBuocAsync(exe, dxf, "dxf", buoc, huy);
        }

        private static async Task<byte[]> ChayCacBuocAsync(string exe, byte[] vao, string duoiVao, string[] cacBuoc, CancellationToken huy, bool audit = true)
        {
            if (!await LuotChay.WaitAsync(TimeSpan.FromMinutes(2), huy))
                throw new InvalidOperationException("Máy chủ đang đổi bản vẽ khác, thử lại sau ít phút.");
            var goc = Path.Combine(Path.GetTempPath(), "eform-oda", Guid.NewGuid().ToString("N"));
            try
            {
                var thuMuc = Path.Combine(goc, "0");
                Directory.CreateDirectory(thuMuc);
                var duoi = duoiVao.ToLowerInvariant();
                await File.WriteAllBytesAsync(Path.Combine(thuMuc, "ban-ve." + duoi), vao, huy);

                for (var i = 0; i < cacBuoc.Length; i++)
                {
                    var ra = Path.Combine(goc, (i + 1).ToString());
                    Directory.CreateDirectory(ra);
                    await ChayOdaAsync(exe, thuMuc, ra, cacBuoc[i], duoi, audit, huy);
                    thuMuc = ra;
                    duoi = cacBuoc[i].ToLowerInvariant();
                }

                var kq = Path.Combine(thuMuc, "ban-ve." + duoi);
                if (!File.Exists(kq) || new FileInfo(kq).Length == 0)
                {
                    // ODA không trả mã lỗi; lý do nằm trong file .err cạnh file ra (nếu có)
                    var err = Directory.GetFiles(goc, "*.err", SearchOption.AllDirectories).FirstOrDefault();
                    var chiTiet = err != null ? (await File.ReadAllTextAsync(err, huy)).Trim() : "";
                    if (chiTiet.Length > 300) chiTiet = chiTiet[..300];
                    throw new InvalidOperationException(LoiKhongDoi + (chiTiet.Length > 0 ? ": " + chiTiet : " (file hỏng hoặc không phải bản vẽ AutoCAD)."));
                }
                return await File.ReadAllBytesAsync(kq, huy);
            }
            finally
            {
                LuotChay.Release();
                try { Directory.Delete(goc, true); } catch { /* ODA còn giữ file: để thư mục tạm, không chặn kết quả */ }
            }
        }

        private static async Task ChayOdaAsync(string exe, string vao, string ra, string loaiRa, string duoiVao, bool audit, CancellationToken huy)
        {
            // ODAFileConverter "vào" "ra" phiên_bản loại_ra đệ_quy audit bộ_lọc — audit=1 để ODA tự sửa lỗi nhỏ trong file
            // WindowStyle Hidden: ODA là ứng dụng Qt có cửa sổ — CreateNoWindow chỉ ẩn console; trên máy chủ chạy ngầm nên không
            // ai thấy, nhưng CAD Agent chạy trong phiên đăng nhập của người dùng thì cửa sổ ODA bật lên giữa màn hình.
            var tt = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            foreach (var a in new[] { vao, ra, "ACAD2018", loaiRa, "0", audit ? "1" : "0", "*." + duoiVao }) tt.ArgumentList.Add(a);
            using var p = Process.Start(tt) ?? throw new InvalidOperationException("Không chạy được ODA File Converter.");
            using var hetGio = CancellationTokenSource.CreateLinkedTokenSource(huy);
            hetGio.CancelAfter(ThoiGianToiDa);
            try { await p.WaitForExitAsync(hetGio.Token); }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                if (huy.IsCancellationRequested) throw;
                throw new InvalidOperationException("ODA đổi bản vẽ quá " + (int)ThoiGianToiDa.TotalMinutes + " phút — bản vẽ quá lớn hoặc hỏng.");
            }
        }
    }
}
