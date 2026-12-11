using System.Globalization;
using System.Text;

namespace CadAgent;

/// <summary>
/// Lưu kiểu "chỉ gửi phần đã sửa" (11/12/2026) — bản C# của CadDxfSuaLoi.ghepPhanSua (wwwroot/js/cad-dxf-sua-loi.js).
/// Trước đây trình duyệt ghép bản ghi đã sửa vào cả văn bản DXF gốc (vài trăm MB) rồi gửi nguyên file cho agent → chậm ở
/// khâu quét Blob + gửi. Nay DXF gốc (ODA đổi lúc mở) đã nằm trong bộ nhớ đệm agent theo mã băm file gốc, trang chỉ gửi
/// { handle → chữ DXF bản ghi } của đối tượng thêm/sửa + danh sách handle sửa/xoá/thêm; agent ghép ở đây rồi ODA ghi.
/// Bản ghi không đổi giữ nguyên byte gốc. Logic giữ y bản JS (đổi một bên thì đổi cả hai).
/// </summary>
internal static class GhepPhanSua
{
    public sealed record ThongKe(int Thay, int Xoa, int Them, bool Header);

    private sealed class BanGhi { public long Dau; public string Loai = ""; public string Handle = ""; public int SoCap; public string TenSec = ""; }

    /// <param name="goc">byte DXF gốc</param>
    /// <param name="doiTuong">handle (viết hoa) → chữ DXF bản ghi (đã qua suaDxf ở trang); không có = đã xoá</param>
    /// <param name="sua">handle bị sửa/xoá</param>
    /// <param name="them">handle được thêm (bộ xem nạp dần cũng phát "thêm" cho đối tượng có sẵn → có trong gốc thì giữ gốc)</param>
    public static ThongKe Ghep(byte[] goc, IReadOnlyDictionary<string, string> doiTuong, ISet<string> sua, ISet<string> them, Stream ra)
    {
        int thay = 0, xoa = 0, soThem = 0;
        var daDung = new HashSet<string>();
        var coTrongGoc = new HashSet<string>();
        var hanhDong = new List<(long Dau, long Cuoi, string? Chu, bool LaHeader)>();
        ulong handSeedToiThieu = 0;
        foreach (var h in doiTuong.Keys)
            if (ulong.TryParse(h, NumberStyles.HexNumber, null, out var so) && so + 1 > handSeedToiThieu) handSeedToiThieu = so + 1;

        var n = goc.Length;
        var nl0 = Array.IndexOf(goc, (byte)10);
        var crlf = nl0 > 0 && goc[nl0 - 1] == 13;
        var sec = "";
        BanGhi? rec = null;

        void KetThuc(long cuoi)
        {
            if (rec == null) return;
            var r = rec; rec = null;
            if (r.Loai == "SECTION") { sec = r.TenSec; if (sec == "HEADER") hanhDong.Add((r.Dau, cuoi, null, true)); return; }
            if (r.Loai == "ENDSEC")
            {
                if (sec == "ENTITIES")
                {
                    // Đối tượng mới (thêm vào không gian vẽ) đặt cuối mục ENTITIES
                    var chen = new StringBuilder();
                    foreach (var (h, chu) in doiTuong)
                    {
                        if (daDung.Contains(h) || coTrongGoc.Contains(h) || !them.Contains(h)) continue;
                        daDung.Add(h); chen.Append(chu); soThem++;
                    }
                    if (chen.Length > 0) hanhDong.Add((r.Dau, r.Dau, chen.ToString(), false));
                }
                sec = "";
                return;
            }
            var hd = r.Handle;
            if (hd.Length > 0 && them.Contains(hd)) coTrongGoc.Add(hd);
            if (hd.Length == 0 || !sua.Contains(hd)) return; // không sửa (kể cả "thêm" do nạp dần) → giữ bản gốc
            if (doiTuong.TryGetValue(hd, out var moi)) { daDung.Add(hd); hanhDong.Add((r.Dau, cuoi, moi, false)); thay++; }
            else { hanhDong.Add((r.Dau, cuoi, null, false)); xoa++; }
        }

        string Ascii(int a, int b) => Encoding.ASCII.GetString(goc, a, b - a).Trim();

        var pos = 0;
        while (pos < n)
        {
            var e1 = Array.IndexOf(goc, (byte)10, pos);
            if (e1 < 0) break;
            var e2 = Array.IndexOf(goc, (byte)10, e1 + 1);
            if (e2 < 0) e2 = n;
            // Mã nhóm: số nguyên ASCII, bỏ khoảng trắng / \r
            int k = pos, ma = 0; var coSo = false;
            while (k < e1 && goc[k] == 32) k++;
            while (k < e1 && goc[k] >= 48 && goc[k] <= 57) { ma = ma * 10 + goc[k] - 48; k++; coSo = true; }
            if (coSo && ma == 0)
            {
                KetThuc(pos);
                rec = new BanGhi { Dau = pos, Loai = Ascii(e1 + 1, e2) };
            }
            else if (rec != null)
            {
                rec.SoCap++;
                if (rec.Loai == "SECTION" && ma == 2 && rec.TenSec.Length == 0) rec.TenSec = Ascii(e1 + 1, e2);
                else if (ma == 5 && rec.Handle.Length == 0 && rec.SoCap <= 4 && rec.Loai != "SECTION") rec.Handle = Ascii(e1 + 1, e2).ToUpperInvariant();
            }
            pos = e2 + 1;
        }
        KetThuc(n);

        // Đối tượng sửa mà không thấy trong file gốc → báo, không lưu thiếu im lặng
        var thieu = sua.Where(h => doiTuong.ContainsKey(h) && !daDung.Contains(h) && !them.Contains(h)).ToList();
        if (thieu.Count > 0) throw new InvalidOperationException($"Không tìm thấy {thieu.Count} đối tượng đã sửa trong file gốc (vd. {thieu[0]}).");
        var con = doiTuong.Keys.Count(h => them.Contains(h) && !daDung.Contains(h) && !coTrongGoc.Contains(h));
        if (con > 0) throw new InvalidOperationException($"Có {con} đối tượng mới không ghép được vào bản vẽ.");

        string ChuanXuongDong(string s) { s = s.Replace("\r\n", "\n"); return crlf ? s.Replace("\n", "\r\n") : s; }
        var utf8 = new UTF8Encoding(false);
        long tu = 0; var doiHeader = false;
        foreach (var x in hanhDong)
        {
            if (x.Dau > tu) ra.Write(goc, (int)tu, (int)(x.Dau - tu));
            if (x.LaHeader)
            {
                // HEADER: nâng $HANDSEED vượt handle của đối tượng mới (thư viện cấp handle mới)
                var chu = utf8.GetString(goc, (int)x.Dau, (int)(x.Cuoi - x.Dau));
                var moi = NangHandSeed(chu, handSeedToiThieu);
                if (moi != null) { doiHeader = true; var b = utf8.GetBytes(ChuanXuongDong(moi)); ra.Write(b); }
                else ra.Write(goc, (int)x.Dau, (int)(x.Cuoi - x.Dau));
            }
            else if (x.Chu != null) ra.Write(utf8.GetBytes(ChuanXuongDong(x.Chu)));
            tu = Math.Max(tu, x.Cuoi);
        }
        if (tu < n) ra.Write(goc, (int)tu, (int)(n - tu));
        return new ThongKe(thay, xoa, soThem, doiHeader);
    }

    // Trả chữ HEADER đã nâng $HANDSEED, hoặc null nếu không cần đổi
    private static string? NangHandSeed(string chu, ulong toiThieu)
    {
        if (toiThieu == 0) return null;
        var dong = chu.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i + 3 < dong.Length; i += 2)
        {
            if (dong[i].Trim() != "9" || dong[i + 1].Trim() != "$HANDSEED") continue;
            if (ulong.TryParse(dong[i + 3].Trim(), NumberStyles.HexNumber, null, out var cu) && cu >= toiThieu) return null;
            dong[i + 3] = toiThieu.ToString("X");
            return string.Join("\n", dong);
        }
        return null;
    }
}
