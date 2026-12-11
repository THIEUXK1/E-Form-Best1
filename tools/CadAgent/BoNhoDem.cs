using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace CadAgent;

/// <summary>
/// Bộ nhớ đệm trên máy người dùng (11/12/2026): %LOCALAPPDATA%\EFormCadAgent\bo-nho-dem\&lt;sha256 file gốc&gt;.dxf / .hinh-&lt;phiên bản&gt;.
/// Khoá theo nội dung nên file sửa bằng AutoCAD (nội dung đổi) tự đọc lại; cùng file mở lại (F5, hôm sau, đổi tên) thì
/// trả ngay, không chạy lại ODA (~15 giây với bản vẽ 40 MB). Giữ tối đa SoBanToiDa file / DungLuongToiDa, xoá file cũ nhất.
/// </summary>
internal static class BoNhoDem
{
    private static readonly string ThuMuc = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EFormCadAgent", "bo-nho-dem");
    private const long DungLuongToiDa = 4L * 1024 * 1024 * 1024;
    private const int SoBanToiDa = 16;
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> DsKhoa = new();
    private static int _dangDon;

    public static string MaBam(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    public static string DuongDan(string ma, string duoi)
    {
        Directory.CreateDirectory(ThuMuc);
        return Path.Combine(ThuMuc, ma + "." + duoi);
    }

    /// <summary>Một bản vẽ chỉ dựng một lượt tại một thời điểm (trang gửi /hinh rồi /doi cùng file).</summary>
    public static async Task<IDisposable> GiuAsync(string ma, CancellationToken huy)
    {
        var s = DsKhoa.GetOrAdd(ma, _ => new SemaphoreSlim(1, 1));
        await s.WaitAsync(huy);
        return new Nha(s);
    }

    private sealed class Nha(SemaphoreSlim s) : IDisposable
    {
        private int _da;
        public void Dispose() { if (Interlocked.Exchange(ref _da, 1) == 0) s.Release(); }
    }

    public static void Cham(string f)
    {
        try { File.SetLastWriteTimeUtc(f, DateTime.UtcNow); } catch { /* chỉ ảnh hưởng thứ tự dọn */ }
    }

    /// <summary>Ghi byte vào bộ nhớ đệm qua file tạm rồi đổi tên (không để lại file dở khi lỗi giữa chừng).</summary>
    public static async Task GhiAsync(string f, byte[] b, CancellationToken huy)
    {
        var tam = f + "." + Guid.NewGuid().ToString("N") + ".tam";
        try
        {
            await File.WriteAllBytesAsync(tam, b, huy);
            File.Move(tam, f, true);
        }
        finally { XoaIm(tam); }
    }

    public static void XoaIm(string f)
    {
        try { if (File.Exists(f)) File.Delete(f); } catch { /* file đang mở: lần dọn sau xoá */ }
    }

    public static void Don()
    {
        if (Interlocked.Exchange(ref _dangDon, 1) == 1) return;
        try
        {
            if (!Directory.Exists(ThuMuc)) return;
            var ds = new DirectoryInfo(ThuMuc).GetFiles();
            foreach (var f in ds.Where(f => f.Name.EndsWith(".tam") && f.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1)))
                XoaIm(f.FullName);
            long tong = 0; var dem = 0;
            foreach (var f in ds.Where(f => !f.Name.EndsWith(".tam")).OrderByDescending(f => f.LastWriteTimeUtc))
            {
                tong += f.Length; dem++;
                if (dem > SoBanToiDa || tong > DungLuongToiDa) XoaIm(f.FullName);
            }
        }
        catch { /* dọn hỏng lần này thì lần sau dọn */ }
        finally { Interlocked.Exchange(ref _dangDon, 0); }
    }
}
