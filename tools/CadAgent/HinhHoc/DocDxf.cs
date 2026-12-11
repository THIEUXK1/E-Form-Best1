using System.Globalization;
using System.Text;

namespace CadAgent.HinhHoc;

/// <summary>
/// Đọc DXF ASCII theo luồng (bản ODA viết lại: AutoCAD 2018, UTF-8). HEADER/TABLES/BLOCKS giữ trong bộ nhớ;
/// thực thể ENTITIES đọc tới đâu giao cho nơi gọi tới đó (BLOCKS luôn đứng trước ENTITIES) → DXF vài trăm MB không
/// phải nạp cả vào bộ nhớ.
/// </summary>
internal sealed class DocDxf
{
    private readonly StreamReader _r;
    private bool _coTra;
    private int _maTra;
    private string _gtTra = "";
    public readonly BanVeDxf BanVe = new();
    /// <summary>Loại thực thể chưa vẽ được → số lượng (báo cho người xem biết bản vẽ thiếu gì).</summary>
    public readonly Dictionary<string, int> Thieu = new(StringComparer.OrdinalIgnoreCase);
    public int SoLoi;

    public DocDxf(Stream s) { _r = new StreamReader(s, new UTF8Encoding(false), true, 1 << 20); }

    private bool Doc(out int ma, out string gt)
    {
        if (_coTra) { _coTra = false; ma = _maTra; gt = _gtTra; return true; }
        var dongMa = _r.ReadLine();
        if (dongMa == null) { ma = -1; gt = ""; return false; }
        gt = _r.ReadLine() ?? "";
        if (!int.TryParse(dongMa.AsSpan().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ma)) ma = -9999;
        return true;
    }

    private void TraLai(int ma, string gt) { _coTra = true; _maTra = ma; _gtTra = gt; }

    private List<(int Ma, string Gt)> DocCaps()
    {
        var ds = new List<(int, string)>(16);
        while (Doc(out var ma, out var gt))
        {
            if (ma == 0) { TraLai(ma, gt); break; }
            ds.Add((ma, gt));
        }
        return ds;
    }

    /// <param name="truocThucThe">gọi một lần khi bắt đầu ENTITIES (bảng + khối đã đọc xong)</param>
    public void Chay(Action truocThucThe, Action<ThucThe> moiThucThe, CancellationToken huy)
    {
        var daBao = false;
        Hh.DungSai = 0;
        while (Doc(out var ma, out var gt))
        {
            if (ma != 0) continue;
            if (gt == "EOF") break;
            if (gt != "SECTION") continue;
            if (!Doc(out _, out var ten)) break;
            switch (ten.Trim())
            {
                case "HEADER":
                    DocHeader();
                    // Sai số dây cung = 1/100.000 đường chéo bản vẽ: cung nhỏ vài chục đoạn, cung lớn vài trăm đoạn
                    if (BanVe.CoKhung)
                        Hh.DungSai = Math.Sqrt(Math.Pow(BanVe.ExMaxX - BanVe.ExMinX, 2) + Math.Pow(BanVe.ExMaxY - BanVe.ExMinY, 2)) * 1e-5;
                    break;
                case "TABLES": DocBang(); break;
                case "BLOCKS": DocKhoi(huy); break;
                case "ENTITIES":
                    if (!daBao) { daBao = true; truocThucThe(); }
                    var dem = 0;
                    while (Doc(out ma, out gt))
                    {
                        if (ma != 0) continue;
                        if (gt == "ENDSEC") break;
                        var tt = DocMot(gt, false);
                        if (tt != null && !tt.GiayIn) moiThucThe(tt);
                        if ((++dem & 0x3FFF) == 0) huy.ThrowIfCancellationRequested();
                    }
                    break;
                default:
                    while (Doc(out ma, out gt)) if (ma == 0 && gt == "ENDSEC") break;
                    break;
            }
        }
        if (!daBao) truocThucThe();
    }

    private void DocHeader()
    {
        var bien = "";
        while (Doc(out var ma, out var gt))
        {
            if (ma == 0) { if (gt == "ENDSEC") break; continue; }
            if (ma == 9) { bien = gt.Trim(); continue; }
            var bv = BanVe;
            switch (bien)
            {
                case "$EXTMIN": if (ma == 10) bv.ExMinX = Tt.D(gt); else if (ma == 20) bv.ExMinY = Tt.D(gt); break;
                case "$EXTMAX": if (ma == 10) bv.ExMaxX = Tt.D(gt); else if (ma == 20) bv.ExMaxY = Tt.D(gt); break;
                case "$LTSCALE": if (ma == 40) { var v = Tt.D(gt); if (v > 0) bv.LtScale = v; } break;
                case "$INSUNITS": if (ma == 70) bv.DonVi = Tt.I(gt); break;
            }
        }
    }

    private void DocBang()
    {
        while (Doc(out var ma, out var gt))
        {
            if (ma != 0) continue;
            if (gt == "ENDSEC") break;
            var caps = DocCaps();
            switch (gt)
            {
                case "LAYER":
                {
                    var l = new LopCad();
                    var co70 = 0;
                    foreach (var (m, g) in caps)
                        switch (m)
                        {
                            case 2: l.Ten = g; break;
                            case 62: var a = Tt.I(g); l.Aci = Math.Abs(a); if (a < 0) l.Tat = true; break;
                            case 420: l.Rgb = Tt.I(g) & 0xFFFFFF; break;
                            case 70: co70 = Tt.I(g); break;
                            case 6: l.KieuDuong = g; break;
                        }
                    if ((co70 & 1) != 0) l.Tat = l.DongBang = true; // đóng băng
                    if (l.Ten.Length > 0) BanVe.Lop[l.Ten] = l;
                    break;
                }
                case "VPORT":
                {
                    string ten = ""; double cx = 0, cy = 0, cao = 0, tl = 0, hx = 0, hy = 0, hz = 1, tx = 0, ty = 0, xoay = 0;
                    foreach (var (m, g) in caps)
                        switch (m)
                        {
                            case 2: ten = g; break;
                            case 12: cx = Tt.D(g); break; case 22: cy = Tt.D(g); break;
                            case 40: cao = Tt.D(g); break; case 41: tl = Tt.D(g); break;
                            case 16: hx = Tt.D(g); break; case 26: hy = Tt.D(g); break; case 36: hz = Tt.D(g); break;
                            case 17: tx = Tt.D(g); break; case 27: ty = Tt.D(g); break;
                            case 51: xoay = Tt.D(g); break;
                        }
                    if (ten.Equals("*Active", StringComparison.OrdinalIgnoreCase)) BanVe.DatGocNhin(cx, cy, cao, tl, hx, hy, hz, tx, ty, xoay);
                    break;
                }
                case "LTYPE":
                {
                    var k = new KieuDuongCad();
                    var mau = new List<double>();
                    foreach (var (m, g) in caps)
                    {
                        if (m == 2) k.Ten = g;
                        else if (m == 49) mau.Add(Tt.D(g));
                    }
                    k.Mau = mau.ToArray();
                    k.Dai = mau.Sum(Math.Abs);
                    if (k.Ten.Length > 0) BanVe.KieuDuong[k.Ten] = k;
                    break;
                }
                case "STYLE":
                {
                    string ten = "", hd = ""; double wf = 1;
                    foreach (var (m, g) in caps)
                    {
                        if (m == 2) ten = g;
                        else if (m == 41) wf = Tt.D(g);
                        else if (m == 5) hd = g.Trim();
                    }
                    if (ten.Length > 0) BanVe.RongKieuChu[ten] = wf > 0 ? wf : 1;
                    if (ten.Length > 0 && hd.Length > 0) BanVe.TenTheoHandle[hd] = ten;
                    break;
                }
                case "BLOCK_RECORD":
                {
                    string ten = "", hd = "";
                    foreach (var (m, g) in caps)
                        if (m == 2) ten = g; else if (m == 5) hd = g.Trim();
                    if (ten.Length > 0 && hd.Length > 0) BanVe.TenTheoHandle[hd] = ten;
                    break;
                }
            }
        }
    }

    private void DocKhoi(CancellationToken huy)
    {
        KhoiCad? hien = null;
        var boQua = false;
        var dem = 0;
        while (Doc(out var ma, out var gt))
        {
            if (ma != 0) continue;
            if (gt == "ENDSEC") break;
            if (gt == "BLOCK")
            {
                var caps = DocCaps();
                hien = new KhoiCad();
                foreach (var (m, g) in caps)
                    switch (m)
                    {
                        case 2: hien.Ten = g; break;
                        case 10: hien.Bx = Tt.D(g); break;
                        case 20: hien.By = Tt.D(g); break;
                    }
                // Khối không gian giấy không bao giờ được chèn vào model: đọc lướt cho nhanh
                boQua = hien.Ten.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase)
                     || hien.Ten.StartsWith("*Model_Space", StringComparison.OrdinalIgnoreCase);
                if (!boQua) BanVe.Khoi[hien.Ten] = hien;
                continue;
            }
            if (gt == "ENDBLK") { DocCaps(); hien = null; continue; }
            var tt = DocMot(gt, boQua || hien == null);
            if (tt != null && hien != null) hien.DsThucThe.Add(tt);
            if ((++dem & 0x3FFF) == 0) huy.ThrowIfCancellationRequested();
        }
    }

    private ThucThe? DocMot(string loai, bool boQua)
    {
        var caps = DocCaps();
        List<List<(int, string)>>? con = null;
        var coCon = loai == "POLYLINE";
        if (loai == "INSERT")
            foreach (var (m, g) in caps) if (m == 66 && Tt.I(g) == 1) { coCon = true; break; }
        if (coCon)
        {
            con = new();
            while (Doc(out var ma, out var gt))
            {
                if (ma != 0) continue;
                if (gt == "VERTEX" || gt == "ATTRIB") { con.Add(DocCaps()); continue; }
                if (gt == "SEQEND") { DocCaps(); break; }
                TraLai(ma, gt);
                break;
            }
        }
        if (boQua) return null;
        try
        {
            var tt = TaoThucThe.Tao(loai, caps, con, BanVe);
            if (tt == null && !TaoThucThe.BoQuaImLang(loai) && !TaoThucThe.HoTro(loai))
                Thieu[loai] = Thieu.TryGetValue(loai, out var n) ? n + 1 : 1;
            return tt != null && !tt.An ? tt : null;
        }
        catch (Exception)
        {
            // Một thực thể hỏng không được làm hỏng cả bản vẽ
            SoLoi++;
            return null;
        }
    }
}

/// <summary>Đọc số từ giá trị DXF (luôn dấu chấm thập phân).</summary>
internal static class Tt
{
    public static double D(string s) =>
        double.TryParse(s.AsSpan().Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v) ? v : 0;

    public static int I(string s)
    {
        var sp = s.AsSpan().Trim();
        if (int.TryParse(sp, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) return v;
        return long.TryParse(sp, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? (int)l : 0;
    }
}
