namespace CadAgent.HinhHoc;

/// <summary>Một nhánh đường dẫn của MULTILEADER: dãy đỉnh từ mũi tên tới điểm cuối (WCS) + điểm nối với phần nội dung.</summary>
internal sealed class MlNhanh
{
    public readonly List<double> Xy = new();
    /// <summary>Điểm nối (ConnectionPoint / "last leader line point"); NaN = không có.</summary>
    public double NoiX = double.NaN, NoiY = double.NaN;
    /// <summary>Hướng đoạn gãy (dogleg vector) và độ dài — chỉ dùng khi điểm cuối trùng điểm nối.</summary>
    public double HuongX, HuongY, DaiGay;
    /// <summary>Cỡ mũi tên riêng của nhánh (0 = theo cả MULTILEADER).</summary>
    public double CoMuiTen;
}

/// <summary>Dữ liệu MULTILEADER đã chuẩn hoá — DocDwg (ACadSharp) và TaoThucThe (DXF qua ODA) cùng đổ vào đây.</summary>
internal sealed class MlDuLieu
{
    public readonly List<MlNhanh> Nhanh = new();
    public double CoMuiTen;
    /// <summary>Khối mũi tên (_Open, _Dot…); null = mặc định "closed filled" (tam giác đặc); "_NONE" = không vẽ.</summary>
    public string? KhoiMuiTen;
    public int AciDuong = 256, RgbDuong = -1;

    public string? Chu;
    public double ChuX, ChuY, ChuCao, ChuRong, ChuGoc, ChuGianDong = 1;
    /// <summary>Căn ngang chữ: 0 trái · 1 giữa · 2 phải (chữ MULTILEADER luôn neo ở mép trên).</summary>
    public int ChuCanNgang;
    public string KieuChu = "STANDARD";
    public int AciChu = 256, RgbChu = -1;

    public string? KhoiNoiDung;
    public double KhoiX, KhoiY, KhoiSx = 1, KhoiSy = 1, KhoiGoc;
    public int AciKhoi = 0, RgbKhoi = -1;
}

/// <summary>
/// MULTILEADER → một khối ẩn danh "*EFML&lt;handle&gt;" (đường dẫn + mũi tên + chữ/khối) rồi vẽ như DIMENSION (khối toạ độ
/// WCS). Thêm 11/12/2026 (agent 1.4.3): file MEGA BP3 có 325 nhãn tủ/cáp dạng MULTILEADER mà bộ xem nhanh bỏ trống.
/// Đường và chữ có màu riêng nên không gói được vào một ThucThe; con trên layer "0" ăn layer của MULTILEADER.
/// </summary>
internal static class DungMLeader
{
    public static TtChen? Dung(TtChen t, MlDuLieu d, BanVeDxf bv)
    {
        var k = new KhoiCad { Ten = "*EFML" + t.Handle.ToString("X") };
        foreach (var nh in d.Nhanh) ThemNhanh(k, nh, d, t.Handle);

        if (!string.IsNullOrWhiteSpace(d.Chu) && d.ChuCao > 0)
        {
            var chu = new TtChu
            {
                Loai = "MTEXT", Handle = t.Handle, Lop = "0", Aci = d.AciChu, Rgb = d.RgbChu, LaMText = true,
                Chu = d.Chu, X = d.ChuX, Y = d.ChuY, Cao = d.ChuCao, Rong = d.ChuRong, Goc = d.ChuGoc,
                GianDong = d.ChuGianDong > 0 ? d.ChuGianDong : 1, Kieu = d.KieuChu, Ah = Math.Clamp(d.ChuCanNgang, 0, 2), Av = 3
            };
            k.DsThucThe.Add(chu);
            t.Chuoi = d.Chu;
        }
        if (!string.IsNullOrEmpty(d.KhoiNoiDung))
        {
            k.DsThucThe.Add(new TtChen
            {
                Loai = "INSERT", Handle = t.Handle, Lop = "0", Aci = d.AciKhoi, Rgb = d.RgbKhoi, Khoi = d.KhoiNoiDung,
                X = d.KhoiX, Y = d.KhoiY, Sx = d.KhoiSx == 0 ? 1 : d.KhoiSx, Sy = d.KhoiSy == 0 ? 1 : d.KhoiSy, Goc = d.KhoiGoc
            });
            t.Chuoi ??= d.KhoiNoiDung;
        }
        if (k.DsThucThe.Count == 0) return null;

        bv.Khoi[k.Ten] = k;
        t.Khoi = k.Ten;
        t.Wcs = true;
        t.TT[0] = d.ChuCao;
        return t;
    }

    private static void ThemNhanh(KhoiCad k, MlNhanh nh, MlDuLieu d, ulong handle)
    {
        var xy = new List<double>(nh.Xy);
        if (!double.IsNaN(nh.NoiX) && xy.Count >= 2)
        {
            double cx = xy[^2], cy = xy[^1];
            var trung = Math.Abs(cx - nh.NoiX) + Math.Abs(cy - nh.NoiY) < 1e-9;
            if (!trung) { xy.Add(nh.NoiX); xy.Add(nh.NoiY); }
            else if (nh.DaiGay > 0 && Math.Abs(nh.HuongX) + Math.Abs(nh.HuongY) > 1e-12)
            {
                // Điểm cuối đã nằm ở điểm nối: đoạn gãy kéo ngược hướng nội dung một đoạn DaiGay
                var l = Math.Sqrt(nh.HuongX * nh.HuongX + nh.HuongY * nh.HuongY);
                xy.Insert(xy.Count - 2, cx - nh.HuongX / l * nh.DaiGay);
                xy.Insert(xy.Count - 2, cy - nh.HuongY / l * nh.DaiGay);
            }
        }
        if (xy.Count < 4) return;

        k.DsThucThe.Add(new ThucThe
        {
            Loai = "LINE", Handle = handle, Lop = "0", Aci = d.AciDuong, Rgb = d.RgbDuong,
            DsDuong = new() { new Duong { Xy = xy.ToArray() } }
        });

        // Mũi tên ở đỉnh đầu, quay theo hướng từ đỉnh kế tiếp (khác đỉnh đầu) tới đỉnh đầu
        var co = nh.CoMuiTen > 0 ? nh.CoMuiTen : d.CoMuiTen;
        if (co <= 0 || string.Equals(d.KhoiMuiTen, "_NONE", StringComparison.OrdinalIgnoreCase)) return;
        double tx = xy[0], ty = xy[1], hx = 0, hy = 0;
        for (var i = 2; i + 1 < xy.Count; i += 2)
        {
            hx = tx - xy[i]; hy = ty - xy[i + 1];
            if (Math.Abs(hx) + Math.Abs(hy) > 1e-9) break;
        }
        var dai = Math.Sqrt(hx * hx + hy * hy);
        if (dai < 1e-9) return;
        if (!string.IsNullOrEmpty(d.KhoiMuiTen))
        {
            k.DsThucThe.Add(new TtChen
            {
                Loai = "INSERT", Handle = handle, Lop = "0", Aci = d.AciDuong, Rgb = d.RgbDuong, Khoi = d.KhoiMuiTen,
                X = tx, Y = ty, Sx = co, Sy = co, Goc = Math.Atan2(hy, hx) * 180 / Math.PI
            });
            return;
        }
        // Mặc định "closed filled": tam giác đặc dài = cỡ, rộng = cỡ/3 (như khối mũi tên chuẩn của AutoCAD)
        double ux = hx / dai, uy = hy / dai, bx = tx - ux * co, by = ty - uy * co, px = -uy * co / 6, py = ux * co / 6;
        k.DsThucThe.Add(new ThucThe
        {
            Loai = "SOLID", Handle = handle, Lop = "0", Aci = d.AciDuong, Rgb = d.RgbDuong,
            TamGiac = new() { tx, ty, bx + px, by + py, bx - px, by - py }
        });
    }

    /// <summary>Màu dạng AcCmColor thô của DXF (mã 90/91/92 trong MULTILEADER): byte cao C0 ByLayer · C1 ByBlock · C2 RGB · C3 ACI.</summary>
    public static (int Aci, int Rgb) MauTho(int v)
    {
        var loai = (v >> 24) & 0xFF;
        return loai switch
        {
            0xC0 => (256, -1),
            0xC1 => (0, -1),
            0xC2 => (7, v & 0xFFFFFF),
            0xC3 => ((v & 0xFF) is >= 1 and <= 255 ? v & 0xFF : 7, -1),
            _ => (256, -1)
        };
    }
}
