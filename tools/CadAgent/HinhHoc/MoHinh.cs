namespace CadAgent.HinhHoc;

// Mô hình bản vẽ sau khi đọc DXF (11/12/2026): mọi đường cong đã rời rạc hoá thành dãy điểm ngay lúc đọc, trong hệ toạ độ
// riêng của thực thể (OCS / toạ độ khối). Lúc dựng hình (DungHinh) chỉ còn nhân ma trận → không phải giữ dữ liệu thô DXF.

/// <summary>Một đường (dãy x,y) trong toạ độ riêng của thực thể.</summary>
internal sealed class Duong
{
    public required double[] Xy;
    /// <summary>Nối điểm cuối về điểm đầu.</summary>
    public bool Kin;
    /// <summary>Các cặp điểm là đoạn rời (mẫu hatch, lưới mesh): không nối liên tiếp, không áp kiểu đường.</summary>
    public bool Roi;
}

internal class ThucThe
{
    public string Loai = "";
    public ulong Handle;
    public string Lop = "0";
    /// <summary>Màu ACI: 0 = ByBlock, 256 = ByLayer.</summary>
    public int Aci = 256;
    /// <summary>Màu thật 24 bit (mã 420), -1 = không có.</summary>
    public int Rgb = -1;
    public string KieuDuong = "BYLAYER";
    public double TiLeKieu = 1;
    /// <summary>Extrusion (0,0,-1): OCS lật trục X so với WCS (gặp khi vẽ bằng MIRROR).</summary>
    public bool LatX;
    public bool An, GiayIn;
    public List<Duong>? DsDuong;
    /// <summary>Tô đặc: x,y × 3 mỗi tam giác.</summary>
    public List<double>? TamGiac;
    /// <summary>Thuộc tính số hiện ở bảng Thuộc tính; nghĩa từng ô theo Loai (xem NHAN_TT trong cad-xem-nhanh.js).</summary>
    public readonly double[] TT = new double[4];
    /// <summary>Tên khối / nội dung chữ / tên mẫu hatch.</summary>
    public string? Chuoi;
}

internal sealed class TtChu : ThucThe
{
    public double X, Y, Cao = 1, Goc, Rong, GianDong = 1;
    /// <summary>Hệ số rộng chữ; NaN = lấy theo kiểu chữ (STYLE).</summary>
    public double Wf = double.NaN;
    /// <summary>MTEXT: hướng dòng chữ (mã 11/21), NaN = dùng Goc.</summary>
    public double HuongX = double.NaN, HuongY;
    /// <summary>Căn ngang 0 trái · 1 giữa · 2 phải; căn dọc 0 chân chữ · 1 đáy · 2 giữa · 3 đỉnh.</summary>
    public int Ah, Av;
    public bool LaMText, DaoNgang, DaoDoc;
    public string Kieu = "STANDARD";
    public string Chu = "";
}

internal sealed class TtChen : ThucThe
{
    public string Khoi = "";
    public double X, Y, Sx = 1, Sy = 1, Goc;
    public int Cot = 1, Hang = 1;
    public double KcCot, KcHang;
    public List<TtChu>? ThuocTinh;
    /// <summary>DIMENSION: khối *D đã ở toạ độ WCS → vẽ nguyên, không dời/xoay/trừ điểm gốc khối.</summary>
    public bool Wcs;
}

internal sealed class LopCad
{
    public string Ten = "";
    public int Aci = 7;
    public int Rgb = -1;
    public bool Tat;
    /// <summary>Đóng băng (khác tắt): INSERT trên layer đóng băng thì AutoCAD ẩn CẢ khối, kể cả nét bên trong ở layer khác.</summary>
    public bool DongBang;
    public string KieuDuong = "CONTINUOUS";
}

internal sealed class KieuDuongCad
{
    public string Ten = "";
    /// <summary>Độ dài từng phần tử mẫu: dương = nét, âm = khoảng hở, 0 = chấm.</summary>
    public double[] Mau = Array.Empty<double>();
    public double Dai;
}

internal sealed class KhoiCad
{
    public string Ten = "";
    public double Bx, By;
    public readonly List<ThucThe> DsThucThe = new();
}

internal sealed class BanVeDxf
{
    public readonly Dictionary<string, LopCad> Lop = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, KieuDuongCad> KieuDuong = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, double> RongKieuChu = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, KhoiCad> Khoi = new(StringComparer.OrdinalIgnoreCase);
    public double LtScale = 1;
    /// <summary>Handle bản ghi bảng (STYLE, BLOCK_RECORD) → tên: MULTILEADER DXF chỉ trỏ kiểu chữ / khối mũi tên bằng handle.</summary>
    public readonly Dictionary<string, string> TenTheoHandle = new(StringComparer.OrdinalIgnoreCase);
    public int DonVi;
    public double ExMinX = double.NaN, ExMinY = double.NaN, ExMaxX = double.NaN, ExMaxY = double.NaN;
    /// <summary>Góc nhìn lưu trong file (VPORT *Active, WCS): bộ xem mở đúng chỗ AutoCAD mở. NaN = không có / không phải nhìn bằng.</summary>
    public double NhinX = double.NaN, NhinY = double.NaN, NhinCao = double.NaN, NhinTiLe = double.NaN;

    /// <summary>Chỉ nhận góc nhìn bằng (hướng nhìn +Z, không xoay): góc nhìn 3D/xoay không quy về khung 2D được.</summary>
    public void DatGocNhin(double cx, double cy, double cao, double tiLe, double hx, double hy, double hz, double tx, double ty, double xoay)
    {
        if (!double.IsNaN(NhinCao)) return; // nhiều khung *Active (chia ô): lấy khung đầu
        if (!(cao > 0) || !(tiLe > 0) || Math.Abs(hx) > 1e-9 || Math.Abs(hy) > 1e-9 || !(hz > 0) || Math.Abs(xoay) > 1e-9) return;
        NhinX = cx + tx; NhinY = cy + ty; NhinCao = cao; NhinTiLe = tiLe;
    }

    public bool CoKhung =>
        double.IsFinite(ExMinX) && double.IsFinite(ExMinY) && double.IsFinite(ExMaxX) && double.IsFinite(ExMaxY)
        && ExMaxX > ExMinX && ExMaxY > ExMinY && ExMaxX - ExMinX < 1e12 && ExMaxY - ExMinY < 1e12;
}
