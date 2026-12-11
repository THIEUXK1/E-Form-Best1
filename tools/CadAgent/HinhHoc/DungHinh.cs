using System.Buffers.Binary;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CadAgent.HinhHoc;

/// <summary>Biến đổi affine 2D: x' = A·x + C·y + E; y' = B·x + D·y + F.</summary>
internal readonly struct MaTran
{
    public readonly double A, B, C, D, E, F;
    public MaTran(double a, double b, double c, double d, double e, double f) { A = a; B = b; C = c; D = d; E = e; F = f; }
    public static readonly MaTran DonVi = new(1, 0, 0, 1, 0, 0);
    public static readonly MaTran LatTrucX = new(-1, 0, 0, 1, 0, 0);
    public static MaTran Doi(double x, double y) => new(1, 0, 0, 1, x, y);
    public static MaTran Xoay(double rad) { double c = Math.Cos(rad), s = Math.Sin(rad); return new(c, s, -s, c, 0, 0); }
    public static MaTran TiLe(double sx, double sy) => new(sx, 0, 0, sy, 0, 0);
    /// <summary>this · o (áp o trước, rồi this).</summary>
    public MaTran Nhan(in MaTran o) => new(
        A * o.A + C * o.B, B * o.A + D * o.B,
        A * o.C + C * o.D, B * o.C + D * o.D,
        A * o.E + C * o.F + E, B * o.E + D * o.F + F);
    public double X(double x, double y) => A * x + C * y + E;
    public double Y(double x, double y) => B * x + D * y + F;
    public double VX(double x, double y) => A * x + C * y;
    public double VY(double x, double y) => B * x + D * y;
}

/// <summary>Mảng byte tự nới, ghi số little-endian (đúng thứ tự byte WebGL đọc).</summary>
internal sealed class BoDem
{
    private byte[] _b;
    public int Dai;
    public BoDem(int dauTien = 1 << 16) { _b = new byte[dauTien]; }
    private void Dam(int them)
    {
        if (Dai + them <= _b.Length) return;
        var moi = (long)_b.Length * 2;
        while (moi < Dai + them) moi *= 2;
        Array.Resize(ref _b, (int)Math.Min(moi, Array.MaxLength));
    }
    public void F(float v) { Dam(4); BinaryPrimitives.WriteSingleLittleEndian(_b.AsSpan(Dai), v); Dai += 4; }
    public void U(uint v) { Dam(4); BinaryPrimitives.WriteUInt32LittleEndian(_b.AsSpan(Dai), v); Dai += 4; }
    public void I(int v) { Dam(4); BinaryPrimitives.WriteInt32LittleEndian(_b.AsSpan(Dai), v); Dai += 4; }
    public void GhiVao(Stream s) => s.Write(_b, 0, Dai);
}

/// <summary>
/// Dựng gói hình cho bộ xem nhanh (wwwroot/js/cad-xem-nhanh.js) — 11/12/2026.
/// Gói = "EFCH" + u32 phiên bản + u32 độ dài JSON + JSON (lớp, chữ, bảng chuỗi…) + đệm tới bội 4 + 3 vùng nhị phân:
///   đoạn thẳng   24 byte: f32 x1,y1,x2,y2 · u32 màu RGBA (A=0: màu nền trước ACI 7) · u32 chỉ số lớp
///   tam giác     32 byte: f32 x1,y1,x2,y2,x3,y3 · u32 màu · u32 lớp
///   đối tượng    68 byte: u32 handle thấp, cao · u32 loại · u32 lớp · u32 đoạn đầu, số đoạn · u32 tam giác đầu, số ·
///                         f32 khung minx,miny,maxx,maxy · f32 thuộc tính ×4 · i32 chỉ số chuỗi (-1 = không)
/// Toạ độ trừ đi điểm gốc (JSON "goc") để float32 không mất chính xác với toạ độ lớn (bản vẽ đặt theo VN-2000…).
/// Mỗi đối tượng = 1 thực thể gốc trong model (cả khối INSERT là 1 đối tượng) → chọn/thuộc tính theo đối tượng.
/// </summary>
internal sealed class DungHinh
{
    public const int PhienBanGoi = 1;
    const int MaxDoan = 16_000_000, MaxTam = 6_000_000, MaxChu = 600_000, MaxDoiTuong = 4_000_000, SauToiDa = 16;
    const uint MauNen = 0x00FFFFFF; // A=0 → bộ xem thay bằng màu nét theo nền (trắng trên nền tối, đen trên nền sáng)

    private readonly BanVeDxf _bv;
    private readonly BoDem _doan = new(1 << 22), _tam = new(1 << 16), _dt = new(1 << 18);
    private int _soDoan, _soTam, _soDt;
    private readonly List<ChuRa> _chu = new();
    private readonly List<LopCad> _dsLop = new();
    private readonly Dictionary<string, int> _chiSoLop = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _dsLoai = new();
    private readonly Dictionary<string, int> _chiSoLoai = new();
    private readonly List<string> _chuoi = new();
    private readonly Dictionary<string, int> _chiSoChuoi = new();
    private bool _coGoc;
    private double _gx, _gy;
    private float _minX = float.MaxValue, _minY = float.MaxValue, _maxX = float.MinValue, _maxY = float.MinValue;
    private float _oMinX, _oMinY, _oMaxX, _oMaxY;
    private bool _vuot;

    private sealed class NguCanh
    {
        public int Lop;
        public uint Mau;
        public KieuDuongCad? Kd;
        /// <summary>Layer đóng băng của INSERT tổ tiên gần nhất (-1 nếu không có): mọi nét bên trong gán vào layer đó để
        /// ẩn/hiện theo nó như AutoCAD (file MEGA BP3: 6,5 triệu nét layer "0 - DA - Pur" nằm trong khối đặt trên STR đóng băng).</summary>
        public int LopDongBang = -1;
    }

    private readonly record struct ChuRa(float X, float Y, float Ux, float Uy, float Vx, float Vy, float Wf, int Ah, int Av, bool Mt,
        float Gc, float Rong, uint Mau, int Lop, int Dt, string Chu);

    private static readonly uint[] BangAci = TaoBangAci();

    public DungHinh(BanVeDxf bv)
    {
        _bv = bv;
        foreach (var l in bv.Lop.Values) ChiSoLop(l.Ten);
        if (bv.CoKhung) { _gx = (bv.ExMinX + bv.ExMaxX) / 2; _gy = (bv.ExMinY + bv.ExMaxY) / 2; _coGoc = true; }
    }

    /// <summary>Đọc DXF (bản ODA viết lại) → ghi gói hình ra file.</summary>
    public static void Tao(string fDxf, string fRa, CancellationToken huy)
    {
        using var fs = new FileStream(fDxf, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
        var doc = new DocDxf(fs);
        DungHinh? dung = null;
        doc.Chay(() => dung = new DungHinh(doc.BanVe), tt => dung!.ThemDoiTuong(tt), huy);
        dung ??= new DungHinh(doc.BanVe);
        dung.DungPhanHoan();
        dung.Ghi(fRa, doc.Thieu, doc.SoLoi, "ODA");
    }

    /// <summary>
    /// Đọc thẳng DWG bằng ACadSharp → ghi gói hình. Trả false khi không có đối tượng nào vẽ được (nghi đọc sai) — nơi gọi
    /// chuyển sang ODA. ACadSharp ném lỗi (phiên bản chưa hỗ trợ, file hỏng) thì để lỗi bay lên, nơi gọi cũng chuyển ODA.
    /// </summary>
    public static bool TaoTuDwg(byte[] dwg, string fRa, CancellationToken huy)
    {
        var doc = new DocDwg(dwg);
        DungHinh? dung = null;
        doc.Chay(() => dung = new DungHinh(doc.BanVe), tt => dung!.ThemDoiTuong(tt), huy);
        dung?.DungPhanHoan();
        if (dung == null || dung._soDt == 0) return false;
        dung.Ghi(fRa, doc.Thieu, doc.SoLoi, "ACadSharp");
        return true;
    }

    private int ChiSoLop(string ten)
    {
        if (_chiSoLop.TryGetValue(ten, out var i)) return i;
        var l = _bv.Lop.TryGetValue(ten, out var co) ? co : new LopCad { Ten = ten };
        i = _dsLop.Count;
        _dsLop.Add(l);
        _chiSoLop[ten] = i;
        return i;
    }

    private int ChiSoLoai(string ten)
    {
        if (_chiSoLoai.TryGetValue(ten, out var i)) return i;
        i = _dsLoai.Count; _dsLoai.Add(ten); _chiSoLoai[ten] = i;
        return i;
    }

    private int ChiSoChuoi(string? s)
    {
        if (string.IsNullOrEmpty(s)) return -1;
        if (s.Length > 300) s = s[..300];
        if (_chiSoChuoi.TryGetValue(s, out var i)) return i;
        i = _chuoi.Count; _chuoi.Add(s); _chiSoChuoi[s] = i;
        return i;
    }

    private static uint Rgb(int rgb) => (uint)((rgb >> 16) & 255) | (uint)((rgb >> 8) & 255) << 8 | (uint)(rgb & 255) << 16 | 0xFF000000u;

    private static uint MauAci(int aci) => aci is >= 1 and <= 255 ? BangAci[aci] : MauNen;

    private uint MauLop(int lop)
    {
        var l = _dsLop[lop];
        return l.Rgb >= 0 ? Rgb(l.Rgb) : MauAci(l.Aci);
    }

    private uint Mau(ThucThe t, int lop, NguCanh? cha)
    {
        if (t.Rgb >= 0) return Rgb(t.Rgb);
        if (t.Aci == 0) return cha?.Mau ?? MauNen;      // ByBlock
        if (t.Aci == 256 || t.Aci < 0) return MauLop(lop); // ByLayer
        return MauAci(t.Aci);
    }

    private KieuDuongCad? KieuDuong(ThucThe t, int lop, NguCanh? cha)
    {
        var ten = t.KieuDuong;
        if (ten.Equals("BYBLOCK", StringComparison.OrdinalIgnoreCase)) return cha?.Kd;
        if (ten.Equals("BYLAYER", StringComparison.OrdinalIgnoreCase)) ten = _dsLop[lop].KieuDuong;
        return _bv.KieuDuong.TryGetValue(ten, out var k) && k.Mau.Length > 1 && k.Dai > 0 ? k : null;
    }

    // Đối tượng gốc nằm trên layer đang tắt/đóng băng: để dựng SAU CÙNG. File MEGA BP3 (11/12/2026) có 1 khối trên layer STR
    // (đang tắt) bung ra 14 triệu nét, ăn gần hết trần MaxDoan → phần đang hiện bị cắt, bản vẽ mở ra vỡ.
    private readonly List<ThucThe> _hoanLopTat = new();
    private bool _dangDungHoan;

    public void ThemDoiTuong(ThucThe t)
    {
        if (!_dangDungHoan && _dsLop[ChiSoLop(t.Lop)].Tat) { _hoanLopTat.Add(t); return; }
        if (_soDt >= MaxDoiTuong) { _vuot = true; return; }
        int d0 = _soDoan, t0 = _soTam, c0 = _chu.Count;
        _oMinX = _oMinY = float.MaxValue; _oMaxX = _oMaxY = float.MinValue;
        Ve(t, MaTran.DonVi, null, 0);
        if (_soDoan == d0 && _soTam == t0 && _chu.Count == c0) return; // không có gì để vẽ / để chọn

        _minX = Math.Min(_minX, _oMinX); _minY = Math.Min(_minY, _oMinY);
        _maxX = Math.Max(_maxX, _oMaxX); _maxY = Math.Max(_maxY, _oMaxY);
        _dt.U((uint)(t.Handle & 0xFFFFFFFF)); _dt.U((uint)(t.Handle >> 32));
        _dt.U((uint)ChiSoLoai(t.Loai)); _dt.U((uint)ChiSoLop(t.Lop));
        _dt.U((uint)d0); _dt.U((uint)(_soDoan - d0));
        _dt.U((uint)t0); _dt.U((uint)(_soTam - t0));
        _dt.F(_oMinX); _dt.F(_oMinY); _dt.F(_oMaxX); _dt.F(_oMaxY);
        for (var i = 0; i < 4; i++) _dt.F((float)t.TT[i]);
        _dt.I(ChiSoChuoi(t.Chuoi));
        _soDt++;
    }

    /// <summary>Dựng nốt các đối tượng trên layer tắt đã hoãn — gọi sau khi đọc xong, trước Ghi.</summary>
    public void DungPhanHoan()
    {
        _dangDungHoan = true;
        var vuotTruoc = _vuot;
        foreach (var t in _hoanLopTat)
        {
            if (_vuot) break;
            ThemDoiTuong(t);
        }
        _hoanLopTat.Clear();
        // Phần đang hiện đã đủ, chỉ layer tắt bị cắt: báo riêng, không để bộ xem cảnh báo "bản vẽ đã bỏ bớt" gây hiểu nhầm
        if (!vuotTruoc && _vuot) { _vuot = false; _vuotLopTat = true; }
    }

    private bool _vuotLopTat;

    private void Ve(ThucThe t, in MaTran m, NguCanh? cha, int sau)
    {
        var lopThat = cha != null && t.Lop == "0" ? cha.Lop : ChiSoLop(t.Lop);
        var mau = Mau(t, lopThat, cha);
        var kd = KieuDuong(t, lopThat, cha);
        // Màu / kiểu đường theo layer thật; còn layer để ẩn/hiện thì theo layer đóng băng của khối cha nếu có
        var lop = cha != null && cha.LopDongBang >= 0 ? cha.LopDongBang : lopThat;
        var mt = t.LatX ? m.Nhan(MaTran.LatTrucX) : m;

        if (t.DsDuong != null)
        {
            var tiLe = t.TiLeKieu * _bv.LtScale;
            foreach (var d in t.DsDuong) VeDuong(d, mt, mau, lop, kd, tiLe);
        }
        if (t.TamGiac != null)
        {
            var g = t.TamGiac;
            for (var i = 0; i + 5 < g.Count; i += 6)
                PhatTam(mt.X(g[i], g[i + 1]), mt.Y(g[i], g[i + 1]), mt.X(g[i + 2], g[i + 3]), mt.Y(g[i + 2], g[i + 3]),
                        mt.X(g[i + 4], g[i + 5]), mt.Y(g[i + 4], g[i + 5]), mau, lop);
        }
        if (t is TtChu chu) VeChu(chu, mt, mau, lop);
        if (t is TtChen ch)
        {
            var nc = new NguCanh { Lop = lopThat, Mau = mau, Kd = kd, LopDongBang = lop != lopThat ? lop : _dsLop[lopThat].DongBang ? lopThat : -1 };
            if (sau < SauToiDa && _bv.Khoi.TryGetValue(ch.Khoi, out var k) && ch.Sx != 0 && ch.Sy != 0)
            {
                if (ch.Wcs)
                    foreach (var con in k.DsThucThe) Ve(con, m, nc, sau + 1);
                else
                {
                    var goc = mt.Nhan(MaTran.Doi(ch.X, ch.Y)).Nhan(MaTran.Xoay(ch.Goc * Math.PI / 180));
                    var tiLeGoc = MaTran.TiLe(ch.Sx, ch.Sy).Nhan(MaTran.Doi(-k.Bx, -k.By));
                    for (var h = 0; h < ch.Hang; h++)
                        for (var c = 0; c < ch.Cot; c++)
                        {
                            // MINSERT: khoảng cách hàng/cột theo hướng xoay của khối, không nhân tỉ lệ
                            var mi = goc.Nhan(MaTran.Doi(c * ch.KcCot, h * ch.KcHang)).Nhan(tiLeGoc);
                            foreach (var con in k.DsThucThe) Ve(con, mi, nc, sau + 1);
                        }
                }
            }
            // Thuộc tính (ATTRIB) đã ở toạ độ của không gian chứa khối, không qua ma trận khối
            if (ch.ThuocTinh != null) foreach (var a in ch.ThuocTinh) Ve(a, m, nc, sau + 1);
        }
    }

    private double[] _xy = new double[1024];

    private void VeDuong(Duong d, in MaTran m, uint mau, int lop, KieuDuongCad? kd, double tiLe)
    {
        var src = d.Xy;
        var n = src.Length / 2;
        if (n < 2) return;
        if (_xy.Length < src.Length) _xy = new double[Math.Max(src.Length, _xy.Length * 2)];
        var w = _xy;
        for (var i = 0; i < n; i++)
        {
            w[2 * i] = m.X(src[2 * i], src[2 * i + 1]);
            w[2 * i + 1] = m.Y(src[2 * i], src[2 * i + 1]);
        }
        if (d.Roi)
        {
            for (var i = 0; i + 1 < n; i += 2) PhatDoan(w[2 * i], w[2 * i + 1], w[2 * i + 2], w[2 * i + 3], mau, lop);
            return;
        }
        if (kd != null && tiLe > 0 && NetDut(w, n, d.Kin, kd, tiLe, mau, lop)) return;
        for (var i = 0; i + 1 < n; i++) PhatDoan(w[2 * i], w[2 * i + 1], w[2 * i + 2], w[2 * i + 3], mau, lop);
        if (d.Kin && n > 2) PhatDoan(w[2 * n - 2], w[2 * n - 1], w[0], w[1], mau, lop);
    }

    /// <summary>Kiểu đường nét đứt, mẫu chạy liền qua các đỉnh. Trả false nếu mẫu quá dày → vẽ nét liền.</summary>
    private bool NetDut(double[] w, int n, bool kin, KieuDuongCad kd, double tiLe, uint mau, int lop)
    {
        var daiMau = kd.Dai * tiLe;
        var soCanh = kin && n > 2 ? n : n - 1;
        double tong = 0;
        for (var i = 0; i < soCanh; i++)
        {
            var j = (i + 1) % n;
            tong += Math.Sqrt(Sq(w[2 * j] - w[2 * i]) + Sq(w[2 * j + 1] - w[2 * i + 1]));
        }
        if (daiMau <= 0 || tong / daiMau > 20_000 || tong / daiMau < 0.5) return false;

        var mau0 = kd.Mau;
        int phanTu = 0;
        var conLai = Math.Abs(mau0[0]) * tiLe;
        for (var i = 0; i < soCanh; i++)
        {
            var j = (i + 1) % n;
            double x0 = w[2 * i], y0 = w[2 * i + 1], dx = w[2 * j] - x0, dy = w[2 * j + 1] - y0;
            var dai = Math.Sqrt(dx * dx + dy * dy);
            if (dai <= 0) continue;
            double vt = 0;
            while (vt < dai)
            {
                var buoc = Math.Min(conLai, dai - vt);
                if (mau0[phanTu] > 0 && buoc > 0)
                {
                    double a = vt / dai, b = (vt + buoc) / dai;
                    PhatDoan(x0 + dx * a, y0 + dy * a, x0 + dx * b, y0 + dy * b, mau, lop);
                }
                vt += buoc;
                conLai -= buoc;
                if (conLai <= 1e-12)
                {
                    phanTu = (phanTu + 1) % mau0.Length;
                    conLai = Math.Abs(mau0[phanTu]) * tiLe;
                    if (conLai <= 0) conLai = 1e-12; // chấm (độ dài 0): bỏ qua
                }
            }
        }
        return true;
    }

    private static double Sq(double v) => v * v;

    private void VeChu(TtChu c, in MaTran m, uint mau, int lop)
    {
        if (_chu.Count >= MaxChu) { _vuot = true; return; }
        double ux = Math.Cos(c.Goc), uy = Math.Sin(c.Goc), h = c.Cao;
        if (c.LaMText && !double.IsNaN(c.HuongX))
        {
            var l = Math.Sqrt(c.HuongX * c.HuongX + c.HuongY * c.HuongY);
            if (l > 0) { ux = c.HuongX / l; uy = c.HuongY / l; }
        }
        double px = m.X(c.X, c.Y), py = m.Y(c.X, c.Y);
        double Ux = m.VX(ux * h, uy * h), Uy = m.VY(ux * h, uy * h);
        double Vx = m.VX(-uy * h, ux * h), Vy = m.VY(-uy * h, ux * h);
        if (c.DaoNgang) { Ux = -Ux; Uy = -Uy; }
        if (c.DaoDoc) { Vx = -Vx; Vy = -Vy; }
        var wf = double.IsNaN(c.Wf) || c.Wf <= 0 ? (_bv.RongKieuChu.TryGetValue(c.Kieu, out var r) ? r : 1) : c.Wf;
        if (!_coGoc) { _gx = px; _gy = py; _coGoc = true; }
        float x = (float)(px - _gx), y = (float)(py - _gy);
        if (!float.IsFinite(x) || !float.IsFinite(y)) return;

        // Khung gần đúng để chọn/vừa khung: dòng dài nhất × 0,7 chiều cao/ký tự
        var dong = c.Chu.Split('\n');
        var dai = 0;
        foreach (var s in dong) dai = Math.Max(dai, s.Length);
        double rongChu = dai * 0.7 * wf, caoChu = dong.Length * 1.7 * (c.LaMText ? c.GianDong : 1);
        for (var i = -1; i <= 1; i += 2)
            for (var j = -1; j <= 1; j += 2)
                Mo((float)(x + i * Ux * rongChu + j * Vx * caoChu), (float)(y + i * Uy * rongChu + j * Vy * caoChu));

        _chu.Add(new ChuRa(x, y, (float)Ux, (float)Uy, (float)Vx, (float)Vy, (float)wf, c.Ah, c.Av, c.LaMText,
            (float)c.GianDong, (float)(c.LaMText && c.Rong > 0 ? c.Rong / h : 0), mau, lop, _soDt, c.Chu));
    }

    private void Mo(float x, float y)
    {
        if (x < _oMinX) _oMinX = x; if (x > _oMaxX) _oMaxX = x;
        if (y < _oMinY) _oMinY = y; if (y > _oMaxY) _oMaxY = y;
    }

    private void PhatDoan(double x1, double y1, double x2, double y2, uint mau, int lop)
    {
        if (_soDoan >= MaxDoan) { _vuot = true; return; }
        if (!_coGoc) { _gx = x1; _gy = y1; _coGoc = true; }
        float a = (float)(x1 - _gx), b = (float)(y1 - _gy), c = (float)(x2 - _gx), d = (float)(y2 - _gy);
        if (!float.IsFinite(a) || !float.IsFinite(b) || !float.IsFinite(c) || !float.IsFinite(d)) return;
        _doan.F(a); _doan.F(b); _doan.F(c); _doan.F(d); _doan.U(mau); _doan.U((uint)lop);
        Mo(a, b); Mo(c, d);
        _soDoan++;
    }

    private void PhatTam(double x1, double y1, double x2, double y2, double x3, double y3, uint mau, int lop)
    {
        if (_soTam >= MaxTam) { _vuot = true; return; }
        if (!_coGoc) { _gx = x1; _gy = y1; _coGoc = true; }
        float a = (float)(x1 - _gx), b = (float)(y1 - _gy), c = (float)(x2 - _gx), d = (float)(y2 - _gy), e = (float)(x3 - _gx), f = (float)(y3 - _gy);
        if (!float.IsFinite(a + b + c + d + e + f)) return;
        _tam.F(a); _tam.F(b); _tam.F(c); _tam.F(d); _tam.F(e); _tam.F(f); _tam.U(mau); _tam.U((uint)lop);
        Mo(a, b); Mo(c, d); Mo(e, f);
        _soTam++;
    }

    public void Ghi(string duongDan, Dictionary<string, int> thieu, int soLoi, string nguon)
    {
        var json = new MemoryStream();
        using (var w = new Utf8JsonWriter(json, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            var coKhung = _minX <= _maxX;
            w.WriteStartObject();
            w.WriteNumber("phienBan", PhienBanGoi);
            w.WriteStartArray("goc"); w.WriteNumberValue(_gx); w.WriteNumberValue(_gy); w.WriteEndArray();
            w.WriteNumber("donVi", _bv.DonVi);
            w.WriteStartArray("khung");
            w.WriteNumberValue(coKhung ? _minX : 0); w.WriteNumberValue(coKhung ? _minY : 0);
            w.WriteNumberValue(coKhung ? _maxX : 1); w.WriteNumberValue(coKhung ? _maxY : 1);
            w.WriteEndArray();
            w.WriteNumber("soDoan", _soDoan);
            w.WriteNumber("soTam", _soTam);
            w.WriteNumber("soDoiTuong", _soDt);
            w.WriteNumber("byteTam", (long)_soDoan * 24);
            w.WriteNumber("byteDoiTuong", (long)_soDoan * 24 + (long)_soTam * 32);
            w.WriteBoolean("vuotGioiHan", _vuot);
            w.WriteBoolean("vuotLopTat", _vuotLopTat);
            if (!double.IsNaN(_bv.NhinCao))
            {
                // Toạ độ gói (trừ gốc) như "khung"; bộ xem dùng khi mở file, nút Vừa khung vẫn vừa theo nội dung
                double nua = _bv.NhinCao / 2, nuaRong = nua * _bv.NhinTiLe;
                w.WriteStartArray("khungMo");
                w.WriteNumberValue(_bv.NhinX - nuaRong - _gx); w.WriteNumberValue(_bv.NhinY - nua - _gy);
                w.WriteNumberValue(_bv.NhinX + nuaRong - _gx); w.WriteNumberValue(_bv.NhinY + nua - _gy);
                w.WriteEndArray();
            }
            w.WriteNumber("soLoi", soLoi);
            w.WriteString("nguon", nguon); // ACadSharp (đọc thẳng DWG) | ODA (DWG → DXF → đọc DXF)

            w.WriteStartArray("lop");
            for (var i = 0; i < _dsLop.Count; i++)
            {
                var l = _dsLop[i];
                w.WriteStartObject();
                w.WriteString("ten", l.Ten);
                w.WriteNumber("mau", MauLop(i));
                w.WriteBoolean("an", l.Tat);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("loai");
            foreach (var s in _dsLoai) w.WriteStringValue(s);
            w.WriteEndArray();

            w.WriteStartArray("chuoi");
            foreach (var s in _chuoi) w.WriteStringValue(s);
            w.WriteEndArray();

            w.WriteStartObject("thieu");
            foreach (var (k, v) in thieu) w.WriteNumber(k, v);
            w.WriteEndObject();

            // Chữ: [x,y,ux,uy,vx,vy,wf,ah,av,mt,gc,rong,mau,lop,doiTuong,"nội dung (\n ngăn dòng)"]
            w.WriteStartArray("chu");
            foreach (var c in _chu)
            {
                w.WriteStartArray();
                w.WriteNumberValue(c.X); w.WriteNumberValue(c.Y);
                w.WriteNumberValue(c.Ux); w.WriteNumberValue(c.Uy); w.WriteNumberValue(c.Vx); w.WriteNumberValue(c.Vy);
                w.WriteNumberValue(c.Wf); w.WriteNumberValue(c.Ah); w.WriteNumberValue(c.Av); w.WriteNumberValue(c.Mt ? 1 : 0);
                w.WriteNumberValue(c.Gc); w.WriteNumberValue(c.Rong);
                w.WriteNumberValue(c.Mau); w.WriteNumberValue(c.Lop); w.WriteNumberValue(c.Dt);
                w.WriteStringValue(c.Chu);
                w.WriteEndArray();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }

        using var fs = new FileStream(duongDan, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20);
        Span<byte> dau = stackalloc byte[12];
        "EFCH"u8.CopyTo(dau);
        BinaryPrimitives.WriteUInt32LittleEndian(dau[4..], PhienBanGoi);
        BinaryPrimitives.WriteUInt32LittleEndian(dau[8..], (uint)json.Length);
        fs.Write(dau);
        json.Position = 0;
        json.CopyTo(fs);
        var dem = (int)((4 - (12 + json.Length) % 4) % 4);
        for (var i = 0; i < dem; i++) fs.WriteByte(0);
        _doan.GhiVao(fs);
        _tam.GhiVao(fs);
        _dt.GhiVao(fs);
    }

    /// <summary>Bảng 255 màu ACI chuẩn AutoCAD (24 sắc × 5 độ sáng × 2 độ bão hoà + màu cơ bản + xám).</summary>
    private static uint[] TaoBangAci()
    {
        var b = new uint[256];
        static uint R(int r, int g, int bl) => (uint)r | (uint)g << 8 | (uint)bl << 16 | 0xFF000000u;
        b[1] = R(255, 0, 0); b[2] = R(255, 255, 0); b[3] = R(0, 255, 0); b[4] = R(0, 255, 255);
        b[5] = R(0, 0, 255); b[6] = R(255, 0, 255); b[7] = MauNen; b[8] = R(128, 128, 128); b[9] = R(192, 192, 192);
        int[] sang = { 255, 165, 127, 76, 38 };
        for (var i = 10; i <= 249; i++)
        {
            var sac = (i / 10 - 1) * 15.0; // độ
            var (r, g, bl) = SacDo(sac);
            if (i % 2 == 1) { r += (255 - r) / 2; g += (255 - g) / 2; bl += (255 - bl) / 2; }
            var v = sang[(i % 10) / 2];
            b[i] = R((int)Math.Round(r * v / 255.0), (int)Math.Round(g * v / 255.0), (int)Math.Round(bl * v / 255.0));
        }
        int[] xam = { 51, 80, 105, 130, 190, 255 };
        for (var i = 0; i < 6; i++) b[250 + i] = R(xam[i], xam[i], xam[i]);
        return b;
    }

    private static (int, int, int) SacDo(double h)
    {
        // Bánh xe màu ACI: mỗi 60° một kênh tăng/giảm tuyến tính 0 → 255
        static int K(double x) => (int)Math.Round(Math.Clamp(x, 0, 1) * 255);
        h %= 360;
        var p = h / 60.0;
        return p switch
        {
            < 1 => (255, K(p), 0),
            < 2 => (K(2 - p), 255, 0),
            < 3 => (0, 255, K(p - 2)),
            < 4 => (0, K(4 - p), 255),
            < 5 => (K(p - 4), 0, 255),
            _ => (255, 0, K(6 - p)),
        };
    }
}
