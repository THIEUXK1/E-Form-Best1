using System.Globalization;
using System.Text;

namespace CadAgent.HinhHoc;

/// <summary>Chuyển cặp mã DXF của một thực thể thành ThucThe (đường cong đã rời rạc hoá). Trả null = không vẽ được.</summary>
internal static class TaoThucThe
{
    // Không vẽ và cũng không cần báo thiếu: vô hình trong model, hoặc vô hạn (RAY/XLINE), hoặc chỉ là định nghĩa
    private static readonly HashSet<string> ImLang = new(StringComparer.OrdinalIgnoreCase)
    {
        "VIEWPORT", "ATTDEF", "RAY", "XLINE", "POINT", "WIPEOUT", "LIGHT", "SUN", "SEQEND", "VERTEX", "ATTRIB"
    };

    public static bool BoQuaImLang(string loai) => ImLang.Contains(loai);

    // Loại đã vẽ được: trả null chỉ vì rỗng (chữ trống, khối không tên) — không tính là "thiếu"
    private static readonly HashSet<string> DsHoTro = new(StringComparer.OrdinalIgnoreCase)
    {
        "LINE", "LWPOLYLINE", "POLYLINE", "CIRCLE", "ARC", "ELLIPSE", "SPLINE", "HELIX", "TEXT", "MTEXT", "INSERT",
        "DIMENSION", "ARC_DIMENSION", "LARGE_RADIAL_DIMENSION", "ACAD_TABLE", "LEADER", "SOLID", "TRACE", "3DFACE", "MLINE", "HATCH",
        "MULTILEADER", "MLEADER"
    };

    public static bool HoTro(string loai) => DsHoTro.Contains(loai);

    const double DoRad = Math.PI / 180;

    public static ThucThe? Tao(string loai, List<(int Ma, string Gt)> c, List<List<(int, string)>>? con, BanVeDxf bv)
    {
        switch (loai)
        {
            case "LINE": return Line(c);
            case "LWPOLYLINE": return LwPolyline(c);
            case "POLYLINE": return Polyline(c, con);
            case "CIRCLE": return Tron(c, false);
            case "ARC": return Tron(c, true);
            case "ELLIPSE": return Elip(c);
            case "SPLINE": case "HELIX": return Spline(c, loai);
            case "TEXT": return Chu(c, loai, false);
            case "MTEXT": return MText(c);
            case "INSERT": return Chen(c, con, loai);
            case "DIMENSION": case "ARC_DIMENSION": case "LARGE_RADIAL_DIMENSION": return KichThuoc(c, loai);
            case "ACAD_TABLE": return Bang(c);
            case "LEADER": return Leader(c);
            case "MULTILEADER": case "MLEADER": return MLeader(c, bv);
            case "SOLID": case "TRACE": return Dac(c, loai);
            case "3DFACE": return Mat3D(c);
            case "MLINE": return MLine(c);
            case "HATCH": return Hatch(c);
            default: return null;
        }
    }

    /// <summary>Thuộc tính chung; mỗi mã chỉ lấy lần gặp đầu (ACAD_TABLE còn mã 62/420 của từng ô phía sau).</summary>
    private static T Chung<T>(T t, string loai, List<(int Ma, string Gt)> c, bool coOcs) where T : ThucThe
    {
        t.Loai = loai;
        var da = 0;
        foreach (var (ma, gt) in c)
        {
            var bit = ma switch { 5 => 1, 8 => 2, 62 => 4, 420 => 8, 6 => 16, 48 => 32, 60 => 64, 67 => 128, 230 => 256, _ => 0 };
            if (bit == 0 || (da & bit) != 0) continue;
            da |= bit;
            switch (ma)
            {
                case 5: ulong.TryParse(gt.AsSpan().Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out t.Handle); break;
                case 8: t.Lop = gt; break;
                case 62: t.Aci = Tt.I(gt); break;
                case 420: t.Rgb = Tt.I(gt) & 0xFFFFFF; break;
                case 6: t.KieuDuong = gt; break;
                case 48: var s = Tt.D(gt); if (s > 0) t.TiLeKieu = s; break;
                case 60: t.An = Tt.I(gt) == 1; break;
                case 67: t.GiayIn = Tt.I(gt) == 1; break;
                case 230: if (coOcs) t.LatX = Tt.D(gt) < 0; break;
            }
        }
        return t;
    }

    private static ThucThe Line(List<(int Ma, string Gt)> c)
    {
        var t = Chung(new ThucThe(), "LINE", c, false);
        double x1 = 0, y1 = 0, x2 = 0, y2 = 0;
        foreach (var (m, g) in c)
            switch (m) { case 10: x1 = Tt.D(g); break; case 20: y1 = Tt.D(g); break; case 11: x2 = Tt.D(g); break; case 21: y2 = Tt.D(g); break; }
        t.DsDuong = new() { new Duong { Xy = new[] { x1, y1, x2, y2 } } };
        double dx = x2 - x1, dy = y2 - y1;
        t.TT[0] = Math.Sqrt(dx * dx + dy * dy);
        t.TT[1] = GocDo(Math.Atan2(dy, dx));
        t.TT[2] = dx; t.TT[3] = dy;
        return t;
    }

    internal static double GocDo(double rad) { var d = rad / DoRad; d %= 360; if (d < 0) d += 360; return d; }

    /// <summary>Dãy đỉnh có bulge → dãy điểm; kin = đa tuyến kín.</summary>
    internal static Duong DaTuyen(List<double> xy, List<double> bulge, bool kin)
    {
        var n = xy.Count / 2;
        var ds = new List<double>(n * 2 + 8);
        if (n == 0) return new Duong { Xy = Array.Empty<double>() };
        ds.Add(xy[0]); ds.Add(xy[1]);
        for (var i = 0; i + 1 < n; i++) Hh.Bulge(ds, xy[2 * i], xy[2 * i + 1], xy[2 * i + 2], xy[2 * i + 3], bulge[i]);
        var duongKin = kin;
        if (kin && n > 1 && Math.Abs(bulge[n - 1]) > 1e-9)
        {
            Hh.Bulge(ds, xy[2 * n - 2], xy[2 * n - 1], xy[0], xy[1], bulge[n - 1]);
            duongKin = false; // cung đóng đã về điểm đầu
        }
        return new Duong { Xy = ds.ToArray(), Kin = duongKin };
    }

    internal static void ThuocTinhDaTuyen(ThucThe t, Duong d, int soDinh, bool kin)
    {
        t.TT[0] = Hh.DaiDuong(d.Xy, d.Kin);
        t.TT[1] = kin ? Hh.DienTich(d.Xy) : 0;
        t.TT[2] = soDinh;
        t.TT[3] = kin ? 1 : 0;
    }

    private static ThucThe LwPolyline(List<(int Ma, string Gt)> c)
    {
        var t = Chung(new ThucThe(), "LWPOLYLINE", c, true);
        var xy = new List<double>(); var bulge = new List<double>();
        var co = 0;
        foreach (var (m, g) in c)
            switch (m)
            {
                case 70: co = Tt.I(g); break;
                case 10: xy.Add(Tt.D(g)); xy.Add(0); bulge.Add(0); break;
                case 20: if (xy.Count > 0) xy[^1] = Tt.D(g); break;
                case 42: if (bulge.Count > 0) bulge[^1] = Tt.D(g); break;
            }
        var kin = (co & 1) != 0;
        var d = DaTuyen(xy, bulge, kin);
        t.DsDuong = new() { d };
        ThuocTinhDaTuyen(t, d, bulge.Count, kin);
        return t;
    }

    private static ThucThe? Polyline(List<(int Ma, string Gt)> c, List<List<(int, string)>>? con)
    {
        var co = 0; int soM = 0, soN = 0;
        foreach (var (m, g) in c)
            switch (m) { case 70: co = Tt.I(g); break; case 71: soM = Tt.I(g); break; case 72: soN = Tt.I(g); break; }
        bool laMesh = (co & 16) != 0, laMat = (co & 64) != 0, la3D = (co & 8) != 0;
        var t = Chung(new ThucThe(), "POLYLINE", c, !(laMesh || laMat || la3D));
        if (con == null || con.Count == 0) return null;

        var xy = new List<double>(); var bulge = new List<double>();
        var mat = new List<int[]>();
        foreach (var v in con)
        {
            double x = 0, y = 0, b = 0; var f = 0; var chiSo = new int[4];
            foreach (var (m, g) in v)
                switch (m)
                {
                    case 10: x = Tt.D(g); break;
                    case 20: y = Tt.D(g); break;
                    case 42: b = Tt.D(g); break;
                    case 70: f = Tt.I(g); break;
                    case 71: chiSo[0] = Tt.I(g); break;
                    case 72: chiSo[1] = Tt.I(g); break;
                    case 73: chiSo[2] = Tt.I(g); break;
                    case 74: chiSo[3] = Tt.I(g); break;
                }
            if (laMat)
            {
                if ((f & 128) != 0 && (f & 64) == 0) mat.Add(chiSo);
                else { xy.Add(x); xy.Add(y); }
                continue;
            }
            if ((f & 16) != 0) continue; // điểm khung spline, không thuộc đường
            xy.Add(x); xy.Add(y); bulge.Add(b);
        }

        if (laMat || laMesh)
        {
            var doan = new List<double>();
            void Noi(int a, int b2)
            {
                if (a < 0 || b2 < 0 || 2 * a + 1 >= xy.Count || 2 * b2 + 1 >= xy.Count) return;
                doan.Add(xy[2 * a]); doan.Add(xy[2 * a + 1]); doan.Add(xy[2 * b2]); doan.Add(xy[2 * b2 + 1]);
            }
            if (laMat)
                foreach (var f in mat)
                {
                    var soCanh = f[3] != 0 ? 4 : 3;
                    for (var i = 0; i < soCanh; i++)
                    {
                        var a = f[i]; var b2 = f[(i + 1) % soCanh];
                        if (a > 0) Noi(a - 1, Math.Abs(b2) - 1); // chỉ số âm = cạnh ẩn
                    }
                }
            else if (soM > 0 && soN > 0)
                for (var i = 0; i < soM; i++)
                    for (var j = 0; j < soN; j++)
                    {
                        if (j + 1 < soN) Noi(i * soN + j, i * soN + j + 1);
                        if (i + 1 < soM) Noi(i * soN + j, (i + 1) * soN + j);
                    }
            t.DsDuong = new() { new Duong { Xy = doan.ToArray(), Roi = true } };
            return t;
        }

        var kin = (co & 1) != 0;
        if (la3D) for (var i = 0; i < bulge.Count; i++) bulge[i] = 0;
        var d = DaTuyen(xy, bulge, kin);
        t.DsDuong = new() { d };
        ThuocTinhDaTuyen(t, d, bulge.Count, kin);
        return t;
    }

    private static ThucThe Tron(List<(int Ma, string Gt)> c, bool laCung)
    {
        var t = Chung(new ThucThe(), laCung ? "ARC" : "CIRCLE", c, true);
        double x = 0, y = 0, r = 0, a0 = 0, a1 = 360;
        foreach (var (m, g) in c)
            switch (m)
            {
                case 10: x = Tt.D(g); break; case 20: y = Tt.D(g); break; case 40: r = Tt.D(g); break;
                case 50: a0 = Tt.D(g); break; case 51: a1 = Tt.D(g); break;
            }
        var ds = new List<double>();
        if (laCung)
        {
            double r0 = a0 * DoRad, r1 = a1 * DoRad;
            while (r1 <= r0) r1 += 2 * Math.PI;
            Hh.Cung(ds, x, y, r, r0, r1, true);
            t.TT[0] = r; t.TT[1] = r * (r1 - r0); t.TT[2] = GocDo(r0); t.TT[3] = GocDo(r1);
        }
        else
        {
            Hh.Cung(ds, x, y, r, 0, 2 * Math.PI, true);
            t.TT[0] = r; t.TT[1] = 2 * Math.PI * r; t.TT[2] = Math.PI * r * r;
        }
        t.DsDuong = new() { new Duong { Xy = ds.ToArray() } };
        return t;
    }

    private static ThucThe Elip(List<(int Ma, string Gt)> c)
    {
        var t = Chung(new ThucThe(), "ELLIPSE", c, false);
        double x = 0, y = 0, mx = 1, my = 0, tl = 1, t0 = 0, t1 = 2 * Math.PI, ez = 1;
        foreach (var (m, g) in c)
            switch (m)
            {
                case 10: x = Tt.D(g); break; case 20: y = Tt.D(g); break;
                case 11: mx = Tt.D(g); break; case 21: my = Tt.D(g); break;
                case 40: tl = Tt.D(g); break; case 41: t0 = Tt.D(g); break; case 42: t1 = Tt.D(g); break;
                case 230: ez = Tt.D(g); break;
            }
        while (t1 <= t0) t1 += 2 * Math.PI;
        // Trục nhỏ = tl · (N × M): N=(0,0,1) → (-my, mx); N=(0,0,-1) → (my, -mx)
        double nx = ez < 0 ? my * tl : -my * tl, ny = ez < 0 ? -mx * tl : mx * tl;
        var ds = new List<double>();
        Hh.Elip(ds, x, y, mx, my, nx, ny, t0, t1, true);
        t.DsDuong = new() { new Duong { Xy = ds.ToArray() } };
        t.TT[0] = Math.Sqrt(mx * mx + my * my); t.TT[1] = tl;
        return t;
    }

    private static ThucThe Spline(List<(int Ma, string Gt)> c, string loai)
    {
        var t = Chung(new ThucThe(), loai, c, false);
        var bac = 3; var co = 0;
        var nut = new List<double>(); var tr = new List<double>(); var dk = new List<double>(); var khop = new List<double>();
        foreach (var (m, g) in c)
            switch (m)
            {
                case 70: co = Tt.I(g); break;
                case 71: bac = Tt.I(g); break;
                case 40: nut.Add(Tt.D(g)); break;
                case 41: tr.Add(Tt.D(g)); break;
                case 10: dk.Add(Tt.D(g)); dk.Add(0); break;
                case 20: if (dk.Count > 0) dk[^1] = Tt.D(g); break;
                case 11: khop.Add(Tt.D(g)); khop.Add(0); break;
                case 21: if (khop.Count > 0) khop[^1] = Tt.D(g); break;
            }
        double[] xy;
        var kin = false;
        if (dk.Count >= 4) xy = Hh.Spline(bac, nut.ToArray(), dk.ToArray(), tr.Count > 0 ? tr.ToArray() : null);
        else { kin = (co & 1) != 0; xy = Hh.NoiSuyKhop(khop.ToArray(), kin); }
        t.DsDuong = new() { new Duong { Xy = xy, Kin = kin } };
        t.TT[0] = Hh.DaiDuong(xy, kin); t.TT[1] = bac; t.TT[2] = dk.Count / 2;
        return t;
    }

    /// <summary>TEXT, và ATTRIB của INSERT (laThuocTinh: căn dọc ở mã 74, cờ ẩn ở mã 70, dừng ở MTEXT nhúng mã 101).</summary>
    private static TtChu? Chu(List<(int Ma, string Gt)> c, string loai, bool laThuocTinh)
    {
        var t = Chung(new TtChu(), loai, c, true);
        double x1 = 0, y1 = 0, x2 = 0, y2 = 0, gocDo = 0;
        bool co11 = false;
        int hj = 0, vj = 0, gen = 0;
        foreach (var (m, g) in c)
        {
            if (laThuocTinh && m == 101) break;
            switch (m)
            {
                case 10: x1 = Tt.D(g); break; case 20: y1 = Tt.D(g); break;
                case 11: x2 = Tt.D(g); co11 = true; break; case 21: y2 = Tt.D(g); break;
                case 40: t.Cao = Tt.D(g); break;
                case 1: t.Chu = GiaiMa(g, false); break;
                case 50: gocDo = Tt.D(g); break;
                case 41: t.Wf = Tt.D(g); break;
                case 7: t.Kieu = g; break;
                case 71: gen = Tt.I(g); break;
                case 72: hj = Tt.I(g); break;
                case 73: if (!laThuocTinh) vj = Tt.I(g); break;
                case 74: if (laThuocTinh) vj = Tt.I(g); break;
                case 70: if (laThuocTinh && (Tt.I(g) & 1) != 0) t.An = true; break;
            }
        }
        if (t.Chu.Length == 0 || t.Cao <= 0) return null;
        t.Goc = gocDo * DoRad;
        t.DaoNgang = (gen & 2) != 0; t.DaoDoc = (gen & 4) != 0;
        if (hj == 3 || hj == 5)
        {
            // Aligned / Fit: chữ nằm giữa 2 điểm → lấy điểm đầu + hướng của 2 điểm
            t.X = x1; t.Y = y1;
            if (co11 && (x2 != x1 || y2 != y1)) t.Goc = Math.Atan2(y2 - y1, x2 - x1);
        }
        else
        {
            var dungDiem2 = (hj != 0 || vj != 0) && co11;
            t.X = dungDiem2 ? x2 : x1; t.Y = dungDiem2 ? y2 : y1;
            t.Ah = hj == 4 ? 1 : Math.Clamp(hj, 0, 2);
            t.Av = hj == 4 ? 2 : Math.Clamp(vj, 0, 3);
        }
        t.TT[0] = t.Cao; t.TT[1] = GocDo(t.Goc);
        t.Chuoi = t.Chu;
        return t;
    }

    private static ThucThe? MText(List<(int Ma, string Gt)> c)
    {
        var t = Chung(new TtChu(), "MTEXT", c, false);
        t.LaMText = true;
        var dau = new StringBuilder(); string cuoi = "";
        var dinh = 1;
        double goc = 0;
        foreach (var (m, g) in c)
        {
            // DXF 2018+: sau mã 101 "Embedded Object" là khối cột MTEXT dùng lại mã 10/11/40… — đọc tiếp sẽ ghi đè vị trí/hướng
            if (m == 101) break;
            switch (m)
            {
                case 10: t.X = Tt.D(g); break; case 20: t.Y = Tt.D(g); break;
                case 11: t.HuongX = Tt.D(g); break; case 21: t.HuongY = Tt.D(g); break;
                case 40: t.Cao = Tt.D(g); break;
                case 41: t.Rong = Tt.D(g); break;
                case 44: var gd = Tt.D(g); if (gd > 0) t.GianDong = gd; break;
                case 50: goc = Tt.D(g); break;
                case 71: dinh = Tt.I(g); break;
                case 7: t.Kieu = g; break;
                case 3: dau.Append(g); break;
                case 1: cuoi = g; break;
            }
        }
        t.Chu = BoDinhDangMText(dau + cuoi);
        if (t.Chu.Trim().Length == 0 || t.Cao <= 0) return null;
        // Mã 50 của MTEXT là radian; có vector hướng 11/21 thì dùng vector
        t.Goc = double.IsNaN(t.HuongX) ? goc : Math.Atan2(t.HuongY, t.HuongX);
        dinh = Math.Clamp(dinh, 1, 9);
        t.Ah = (dinh - 1) % 3;
        var hang = (dinh - 1) / 3;
        t.Av = hang == 0 ? 3 : hang == 1 ? 2 : 1;
        t.TT[0] = t.Cao; t.TT[1] = GocDo(t.Goc);
        t.Chuoi = t.Chu;
        return t;
    }

    private static TtChen? Chen(List<(int Ma, string Gt)> c, List<List<(int, string)>>? con, string loai)
    {
        var t = Chung(new TtChen(), loai, c, true);
        foreach (var (m, g) in c)
            switch (m)
            {
                case 2: t.Khoi = g; break;
                case 10: t.X = Tt.D(g); break; case 20: t.Y = Tt.D(g); break;
                case 41: t.Sx = Tt.D(g); break; case 42: t.Sy = Tt.D(g); break;
                case 50: t.Goc = Tt.D(g); break;
                case 70: t.Cot = Math.Max(1, Tt.I(g)); break;
                case 71: t.Hang = Math.Max(1, Tt.I(g)); break;
                case 44: t.KcCot = Tt.D(g); break;
                case 45: t.KcHang = Tt.D(g); break;
            }
        if (t.Khoi.Length == 0) return null;
        if (t.Cot * t.Hang > 10_000) { t.Cot = Math.Min(t.Cot, 100); t.Hang = Math.Min(t.Hang, 100); }
        if (con != null)
            foreach (var a in con)
            {
                var chu = Chu(a, "ATTRIB", true);
                if (chu != null && !chu.An) (t.ThuocTinh ??= new()).Add(chu);
            }
        t.TT[0] = t.Sx; t.TT[1] = t.Sy; t.TT[2] = GocDo(t.Goc * DoRad);
        t.Chuoi = t.Khoi;
        return t;
    }

    /// <summary>DIMENSION: hình đã có sẵn trong khối *D (toạ độ WCS) → vẽ khối đó, không dời/xoay.</summary>
    private static TtChen? KichThuoc(List<(int Ma, string Gt)> c, string loai)
    {
        var t = Chung(new TtChen(), loai, c, false);
        t.Wcs = true;
        t.TT[0] = double.NaN;
        foreach (var (m, g) in c)
            switch (m)
            {
                case 2: if (t.Khoi.Length == 0) t.Khoi = g; break;
                case 42: t.TT[0] = Tt.D(g); break;
                case 1: var s = GiaiMa(g, true); if (s.Length > 0 && s != "<>") t.Chuoi = s; break;
            }
        return t.Khoi.Length == 0 ? null : t;
    }

    private static TtChen? Bang(List<(int Ma, string Gt)> c)
    {
        var t = Chung(new TtChen(), "ACAD_TABLE", c, false);
        var da = 0;
        foreach (var (m, g) in c)
            switch (m)
            {
                case 2: if ((da & 1) == 0) { t.Khoi = g; da |= 1; } break;
                case 10: if ((da & 2) == 0) { t.X = Tt.D(g); da |= 2; } break;
                case 20: if ((da & 4) == 0) { t.Y = Tt.D(g); da |= 4; } break;
            }
        t.Chuoi = t.Khoi;
        return t.Khoi.Length == 0 ? null : t;
    }

    private static ThucThe Leader(List<(int Ma, string Gt)> c)
    {
        var t = Chung(new ThucThe(), "LEADER", c, false);
        var xy = new List<double>();
        foreach (var (m, g) in c)
            if (m == 10) { xy.Add(Tt.D(g)); xy.Add(0); }
            else if (m == 20 && xy.Count > 0) xy[^1] = Tt.D(g);
        t.DsDuong = new() { new Duong { Xy = xy.ToArray() } };
        t.TT[0] = Hh.DaiDuong(t.DsDuong[0].Xy, false);
        return t;
    }

    /// <summary>
    /// MULTILEADER DXF: CONTEXT_DATA{ (300) … LEADER{ (302) … LEADER_LINE{ (304) … } (305) … } (303) … } (301). Mã 10 mang
    /// nghĩa khác nhau theo tầng nên đọc theo trạng thái. Kiểu chữ (340/343), khối mũi tên (342), khối nội dung (341) chỉ có
    /// handle → tra BanVeDxf.TenTheoHandle (bảng STYLE / BLOCK_RECORD); không tra được thì STANDARD / tam giác đặc / bỏ khối.
    /// </summary>
    private static TtChen? MLeader(List<(int Ma, string Gt)> c, BanVeDxf bv)
    {
        var t = Chung(new TtChen(), "MULTILEADER", c, false);
        var d = new MlDuLieu();
        var tang = 0;
        MlNhanh? nh = null;
        var nhanhGoc = new List<MlNhanh>();
        double noiX = double.NaN, noiY = double.NaN, hx = 0, hy = 0, daiGay = 0;
        bool coChu = true, batNoi = true, batGay = true;
        double coNgoai = 0;
        string? kieuNgoai = null;
        string Ten(string hd) => bv.TenTheoHandle.TryGetValue(hd.Trim(), out var ten) ? ten : "";
        foreach (var (m, g) in c)
        {
            if (m == 300 && g.StartsWith("CONTEXT_DATA", StringComparison.Ordinal)) { tang = 1; continue; }
            if (m == 302 && g.StartsWith("LEADER{", StringComparison.Ordinal)) { tang = 2; nhanhGoc.Clear(); noiX = noiY = double.NaN; hx = hy = daiGay = 0; continue; }
            if (m == 304 && tang == 2 && g.StartsWith("LEADER_LINE", StringComparison.Ordinal)) { tang = 3; nh = new MlNhanh(); continue; }
            if (m == 305 && tang == 3) { if (nh != null) nhanhGoc.Add(nh); nh = null; tang = 2; continue; }
            if (m == 303 && tang == 2)
            {
                foreach (var x in nhanhGoc) { x.NoiX = noiX; x.NoiY = noiY; x.HuongX = hx; x.HuongY = hy; x.DaiGay = daiGay; d.Nhanh.Add(x); }
                nhanhGoc.Clear(); tang = 1; continue;
            }
            if (m == 301 && tang == 1) { tang = 0; continue; }
            switch (tang)
            {
                case 3:
                    if (m == 10) { nh!.Xy.Add(Tt.D(g)); nh.Xy.Add(0); }
                    else if (m == 20 && nh!.Xy.Count > 0) nh.Xy[^1] = Tt.D(g);
                    break;
                case 2:
                    switch (m)
                    {
                        case 10: noiX = Tt.D(g); break; case 20: noiY = Tt.D(g); break;
                        case 11: hx = Tt.D(g); break; case 21: hy = Tt.D(g); break;
                        case 40: daiGay = Tt.D(g); break;
                    }
                    break;
                case 1:
                    switch (m)
                    {
                        case 41: d.ChuCao = Tt.D(g); break;
                        case 140: d.CoMuiTen = Tt.D(g); break;
                        case 290: coChu = Tt.I(g) != 0; break;
                        case 304: d.Chu = (d.Chu ?? "") + g; break;
                        case 12: d.ChuX = Tt.D(g); break; case 22: d.ChuY = Tt.D(g); break;
                        case 42: d.ChuGoc = Tt.D(g); break;
                        case 43: d.ChuRong = Tt.D(g); break;
                        case 45: d.ChuGianDong = Tt.D(g); break;
                        case 90: (d.AciChu, d.RgbChu) = DungMLeader.MauTho(Tt.I(g)); break;
                        case 171: d.ChuCanNgang = Math.Clamp(Tt.I(g) - 1, 0, 2); break;
                        case 340: var kc = Ten(g); if (kc.Length > 0) d.KieuChu = kc; break;
                        case 341: var kn = Ten(g); if (kn.Length > 0) d.KhoiNoiDung = kn; break;
                        case 15: d.KhoiX = Tt.D(g); break; case 25: d.KhoiY = Tt.D(g); break;
                        case 16: d.KhoiSx = Tt.D(g); break; case 26: d.KhoiSy = Tt.D(g); break;
                        case 46: d.KhoiGoc = Tt.D(g) * 180 / Math.PI; break;
                        case 93: (d.AciKhoi, d.RgbKhoi) = DungMLeader.MauTho(Tt.I(g)); break;
                    }
                    break;
                default:
                    switch (m)
                    {
                        case 91: (d.AciDuong, d.RgbDuong) = DungMLeader.MauTho(Tt.I(g)); break;
                        case 290: batNoi = Tt.I(g) != 0; break;
                        case 291: batGay = Tt.I(g) != 0; break;
                        case 42: coNgoai = Tt.D(g); break;
                        case 342: var km = Ten(g); d.KhoiMuiTen = km.Length > 0 ? km : null; break;
                        case 343: var kn2 = Ten(g); if (kn2.Length > 0) kieuNgoai = kn2; break;
                    }
                    break;
            }
        }
        if (d.CoMuiTen <= 0) d.CoMuiTen = coNgoai;
        if (d.KieuChu == "STANDARD" && kieuNgoai != null) d.KieuChu = kieuNgoai;
        if (!batNoi) foreach (var x in d.Nhanh) x.NoiX = x.NoiY = double.NaN;
        else if (!batGay) foreach (var x in d.Nhanh) x.DaiGay = 0;
        d.Chu = coChu && d.Chu != null ? BoDinhDangMText(d.Chu) : null;
        return DungMLeader.Dung(t, d, bv);
    }

    private static double[] BonDiem(List<(int Ma, string Gt)> c)
    {
        var p = new double[8];
        foreach (var (m, g) in c)
            if (m >= 10 && m <= 13) p[2 * (m - 10)] = Tt.D(g);
            else if (m >= 20 && m <= 23) p[2 * (m - 20) + 1] = Tt.D(g);
        return p;
    }

    private static ThucThe Dac(List<(int Ma, string Gt)> c, string loai)
    {
        var t = Chung(new ThucThe(), loai, c, true);
        var p = BonDiem(c);
        // Thứ tự đỉnh SOLID: 1-2-4-3
        t.TamGiac = new() { p[0], p[1], p[2], p[3], p[4], p[5], p[2], p[3], p[6], p[7], p[4], p[5] };
        return t;
    }

    private static ThucThe Mat3D(List<(int Ma, string Gt)> c)
    {
        var t = Chung(new ThucThe(), "3DFACE", c, false);
        var p = BonDiem(c);
        var an = 0;
        foreach (var (m, g) in c) if (m == 70) an = Tt.I(g);
        var doan = new List<double>();
        for (var i = 0; i < 4; i++)
        {
            if ((an & (1 << i)) != 0) continue;
            var j = (i + 1) % 4;
            doan.Add(p[2 * i]); doan.Add(p[2 * i + 1]); doan.Add(p[2 * j]); doan.Add(p[2 * j + 1]);
        }
        t.DsDuong = new() { new Duong { Xy = doan.ToArray(), Roi = true } };
        return t;
    }

    private static ThucThe MLine(List<(int Ma, string Gt)> c)
    {
        var t = Chung(new ThucThe(), "MLINE", c, false);
        var xy = new List<double>();
        var co = 0;
        foreach (var (m, g) in c)
            if (m == 11) { xy.Add(Tt.D(g)); xy.Add(0); }
            else if (m == 21 && xy.Count > 0) xy[^1] = Tt.D(g);
            else if (m == 71) co = Tt.I(g);
        t.DsDuong = new() { new Duong { Xy = xy.ToArray(), Kin = (co & 2) != 0 } };
        return t;
    }

    /// <summary>Đọc tuần tự cặp mã của HATCH (cùng mã 10/20/42/97 dùng lại ở nhiều chỗ nên phải đi đúng thứ tự).</summary>
    private sealed class Con
    {
        private readonly List<(int Ma, string Gt)> _c;
        private int _i;
        public Con(List<(int Ma, string Gt)> c) { _c = c; }
        public bool Het => _i >= _c.Count;
        public bool La(int ma) => _i < _c.Count && _c[_i].Ma == ma;
        public (int Ma, string Gt) Hien => _c[_i];
        public void Bo() => _i++;
        public double D(int ma, double md = 0) => La(ma) ? Tt.D(_c[_i++].Gt) : md;
        public int I(int ma, int md = 0) => La(ma) ? Tt.I(_c[_i++].Gt) : md;
    }

    private static ThucThe? Hatch(List<(int Ma, string Gt)> c)
    {
        var t = Chung(new ThucThe(), "HATCH", c, true);
        var k = new Con(c);
        string ten = ""; var dac = 0;
        while (!k.Het && !k.La(91))
        {
            var (m, g) = k.Hien;
            if (m == 2) ten = g; else if (m == 70) dac = Tt.I(g);
            k.Bo();
        }
        var soVong = k.I(91);
        var dsVong = new List<double[]>();
        for (var v = 0; v < soVong && k.La(92); v++)
        {
            var f = k.I(92);
            var ds = new List<double>();
            if ((f & 2) != 0)
            {
                var coBulge = k.I(72); var kin = k.I(73); var n = k.I(93);
                var xy = new List<double>(n * 2); var bulge = new List<double>(n);
                for (var i = 0; i < n; i++)
                {
                    xy.Add(k.D(10)); xy.Add(k.D(20));
                    bulge.Add(coBulge != 0 && k.La(42) ? k.D(42) : 0);
                }
                var d = DaTuyen(xy, bulge, true);
                ds.AddRange(d.Xy);
                _ = kin;
            }
            else
            {
                var soCanh = k.I(93);
                for (var e = 0; e < soCanh; e++)
                {
                    var loaiCanh = k.I(72);
                    switch (loaiCanh)
                    {
                        case 1:
                        {
                            double x1 = k.D(10), y1 = k.D(20), x2 = k.D(11), y2 = k.D(21);
                            ds.Add(x1); ds.Add(y1); ds.Add(x2); ds.Add(y2);
                            break;
                        }
                        case 2:
                        {
                            double cx = k.D(10), cy = k.D(20), r = k.D(40), s = k.D(50) * DoRad, en = k.D(51) * DoRad;
                            var ccw = k.I(73, 1) != 0;
                            if (ccw) { while (en <= s) en += 2 * Math.PI; Hh.Cung(ds, cx, cy, r, s, en, true); }
                            else { double a0 = -s, a1 = -en; while (a1 >= a0) a1 -= 2 * Math.PI; Hh.Cung(ds, cx, cy, r, a0, a1, true); }
                            break;
                        }
                        case 3:
                        {
                            double cx = k.D(10), cy = k.D(20), mx = k.D(11), my = k.D(21), tl = k.D(40, 1);
                            double s = k.D(50) * DoRad, en = k.D(51) * DoRad;
                            var ccw = k.I(73, 1) != 0;
                            // Góc → tham số elip
                            double ts = Math.Atan2(Math.Sin(s) / (tl == 0 ? 1 : tl), Math.Cos(s));
                            double te = Math.Atan2(Math.Sin(en) / (tl == 0 ? 1 : tl), Math.Cos(en));
                            double nx = -my * tl, ny = mx * tl;
                            if (ccw) { while (te <= ts) te += 2 * Math.PI; Hh.Elip(ds, cx, cy, mx, my, nx, ny, ts, te, true); }
                            else { double a0 = -ts, a1 = -te; while (a1 >= a0) a1 -= 2 * Math.PI; Hh.Elip(ds, cx, cy, mx, my, nx, ny, a0, a1, true); }
                            break;
                        }
                        case 4:
                        {
                            var bac = k.I(94, 3); var huuTi = k.I(73); k.I(74);
                            var soNut = k.I(95); var soDk = k.I(96);
                            var nut = new double[soNut];
                            for (var i = 0; i < soNut; i++) nut[i] = k.D(40);
                            var dk = new double[soDk * 2]; var tr = huuTi != 0 ? new double[soDk] : null;
                            for (var i = 0; i < soDk; i++)
                            {
                                dk[2 * i] = k.D(10); dk[2 * i + 1] = k.D(20);
                                if (k.La(42)) { var w = k.D(42); if (tr != null) tr[i] = w; }
                            }
                            var khop = new List<double>();
                            if (k.La(97))
                            {
                                var soKhop = k.I(97);
                                for (var i = 0; i < soKhop; i++) { khop.Add(k.D(11)); khop.Add(k.D(21)); }
                                if (k.La(12)) { k.D(12); k.D(22); }
                                if (k.La(13)) { k.D(13); k.D(23); }
                            }
                            ds.AddRange(soDk >= 2 ? Hh.Spline(bac, nut, dk, tr) : Hh.NoiSuyKhop(khop.ToArray(), false));
                            break;
                        }
                        default: break;
                    }
                }
            }
            if (k.La(97)) { var soNguon = k.I(97); for (var i = 0; i < soNguon && k.La(330); i++) k.Bo(); }
            if (ds.Count >= 6) dsVong.Add(ds.ToArray());
        }

        var dsDong = new List<Hh.DongMau>();
        var gradient = false;
        while (!k.Het)
        {
            if (k.La(78))
            {
                var soDong = k.I(78);
                for (var i = 0; i < soDong; i++)
                {
                    double g = k.D(53) * DoRad, bx = k.D(43), by = k.D(44), ox = k.D(45), oy = k.D(46);
                    var soNet = k.I(79);
                    var net = new double[soNet];
                    for (var j = 0; j < soNet; j++) net[j] = k.D(49);
                    dsDong.Add(new Hh.DongMau(g, bx, by, ox, oy, net));
                }
                continue;
            }
            if (k.La(450)) { gradient = k.I(450) == 1; continue; }
            k.Bo();
        }
        return HoanTatHatch(t, dsVong, dac == 1 || gradient, dsDong, ten);
    }

    /// <summary>Phần chung của HATCH (đọc từ DXF hoặc DWG/ACadSharp): biên đã rời rạc hoá → tô đặc hoặc sinh mẫu.</summary>
    internal static ThucThe? HoanTatHatch(ThucThe t, List<double[]> dsVong, bool dac, List<Hh.DongMau> dsDong, string ten)
    {
        if (dsVong.Count == 0) return null;
        if (dac)
        {
            t.TamGiac = new();
            Hh.ToDac(dsVong, t.TamGiac);
        }
        else
        {
            var doan = new List<double>();
            if (dsDong.Count > 0 && Hh.MauHatch(dsVong, dsDong, doan, 300_000))
                t.DsDuong = new() { new Duong { Xy = doan.ToArray(), Roi = true } };
            else
                t.DsDuong = dsVong.Select(v => new Duong { Xy = v, Kin = true }).ToList(); // mẫu quá dày: vẽ biên
        }
        t.KieuDuong = "CONTINUOUS";
        t.TT[0] = dsVong.Count;
        t.Chuoi = ten;
        return t;
    }

    /// <summary>Mã đặc biệt trong chữ: \U+XXXX, %%c %%d %%p, %%nnn; %%u/%%o (gạch chân/trên) bỏ đi.</summary>
    public static string GiaiMa(string s, bool laMText)
    {
        if (s.IndexOf('%') < 0 && s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (ch == '\\' && i + 6 < s.Length && (s[i + 1] == 'U' || s[i + 1] == 'u') && s[i + 2] == '+'
                && int.TryParse(s.AsSpan(i + 3, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var ma))
            {
                sb.Append((char)ma); i += 6; continue;
            }
            if (ch == '%' && i + 2 < s.Length && s[i + 1] == '%')
            {
                var k = char.ToLowerInvariant(s[i + 2]);
                switch (k)
                {
                    case 'c': sb.Append('Ø'); i += 2; continue;
                    case 'd': sb.Append('°'); i += 2; continue;
                    case 'p': sb.Append('±'); i += 2; continue;
                    case 'u': case 'o': case 'k': i += 2; continue;
                    case '%': sb.Append('%'); i += 2; continue;
                }
                if (char.IsDigit(s[i + 2]))
                {
                    var j = i + 2; var so = 0;
                    while (j < s.Length && j < i + 5 && char.IsDigit(s[j])) so = so * 10 + (s[j++] - '0');
                    sb.Append((char)so); i = j - 1; continue;
                }
            }
            sb.Append(ch);
        }
        _ = laMText;
        return sb.ToString();
    }

    /// <summary>Bỏ mã định dạng MTEXT (\P xuống dòng, {\f..;}, \H..;, \S a^b; …) → chữ thuần, dòng ngăn bằng \n.</summary>
    public static string BoDinhDangMText(string s)
    {
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (ch == '{' || ch == '}') continue;
            if (ch == '\\' && i + 1 < s.Length)
            {
                var k = s[i + 1];
                switch (k)
                {
                    case 'P': case 'N': sb.Append('\n'); i++; continue;
                    case '~': sb.Append(' '); i++; continue;
                    case '\\': case '{': case '}': sb.Append(k); i++; continue;
                    case 'L': case 'l': case 'O': case 'o': case 'K': case 'k': i++; continue;
                    case 'U': case 'u':
                        sb.Append(ch); continue; // \U+XXXX để GiaiMa xử lý
                    case 'S':
                    {
                        var e = s.IndexOf(';', i + 2);
                        if (e < 0) e = s.Length;
                        sb.Append(s.Substring(i + 2, e - i - 2).Replace('^', '/').Replace('#', '/'));
                        i = e; continue;
                    }
                    case 'A': case 'C': case 'c': case 'f': case 'F': case 'H': case 'Q': case 'T': case 'W': case 'p': case 'X':
                    {
                        var e = s.IndexOf(';', i + 2);
                        i = e < 0 ? s.Length : e;
                        continue;
                    }
                }
            }
            sb.Append(ch);
        }
        return GiaiMa(sb.ToString(), true);
    }
}
