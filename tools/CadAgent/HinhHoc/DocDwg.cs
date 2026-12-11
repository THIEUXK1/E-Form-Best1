using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;

namespace CadAgent.HinhHoc;

/// <summary>
/// Đọc thẳng DWG bằng ACadSharp (MIT, 11/12/2026) → cùng mô hình ThucThe như đường DXF, không phải chạy ODA.
/// ODA vẫn là đường dự phòng: ACadSharp ném lỗi (phiên bản lạ, file hỏng) hay đọc ra rỗng thì nơi gọi chuyển sang ODA.
/// Góc trong ACadSharp tính bằng radian (DXF tính bằng độ).
/// </summary>
internal sealed class DocDwg
{
    public readonly BanVeDxf BanVe = new();
    public readonly Dictionary<string, int> Thieu = new(StringComparer.OrdinalIgnoreCase);
    public int SoLoi;
    private readonly CadDocument _doc;
    const double DoRad = Math.PI / 180;

    public DocDwg(byte[] dwg)
    {
        using var ms = new MemoryStream(dwg, false);
        _doc = DwgReader.Read(ms, new DwgReaderConfiguration { CrcCheck = false, ReadSummaryInfo = false }, null);
    }

    public void Chay(Action truocThucThe, Action<ThucThe> moiThucThe, CancellationToken huy)
    {
        Hh.DungSai = 0;
        var h = _doc.Header;
        BanVe.ExMinX = h.ModelSpaceExtMin.X; BanVe.ExMinY = h.ModelSpaceExtMin.Y;
        BanVe.ExMaxX = h.ModelSpaceExtMax.X; BanVe.ExMaxY = h.ModelSpaceExtMax.Y;
        if (h.LineTypeScale > 0) BanVe.LtScale = h.LineTypeScale;
        BanVe.DonVi = (int)h.InsUnits;
        if (BanVe.CoKhung)
            Hh.DungSai = Math.Sqrt(Math.Pow(BanVe.ExMaxX - BanVe.ExMinX, 2) + Math.Pow(BanVe.ExMaxY - BanVe.ExMinY, 2)) * 1e-5;

        foreach (var l in _doc.Layers)
        {
            var lop = new LopCad
            {
                Ten = l.Name,
                Aci = Math.Abs((int)l.Color.Index),
                Tat = !l.IsOn || (l.Flags & LayerFlags.Frozen) != 0,
                DongBang = (l.Flags & LayerFlags.Frozen) != 0,
                KieuDuong = l.LineType?.Name ?? "CONTINUOUS"
            };
            if (l.Color.IsTrueColor) lop.Rgb = l.Color.R << 16 | l.Color.G << 8 | l.Color.B;
            if (lop.Aci is < 1 or > 255) lop.Aci = 7;
            BanVe.Lop[lop.Ten] = lop;
        }
        foreach (var v in _doc.VPorts)
            if (v.Name.Equals("*Active", StringComparison.OrdinalIgnoreCase))
                BanVe.DatGocNhin(v.Center.X, v.Center.Y, v.ViewHeight, v.AspectRatio, v.Direction.X, v.Direction.Y, v.Direction.Z,
                    v.Target.X, v.Target.Y, v.TwistAngle);
        foreach (var lt in _doc.LineTypes)
        {
            var mau = lt.Segments.Select(s => s.IsSpace && s.Length > 0 ? -s.Length : s.Length).ToArray();
            BanVe.KieuDuong[lt.Name] = new KieuDuongCad { Ten = lt.Name, Mau = mau, Dai = mau.Sum(Math.Abs) };
        }
        foreach (var s in _doc.TextStyles) BanVe.RongKieuChu[s.Name] = s.Width > 0 ? s.Width : 1;

        foreach (var br in _doc.BlockRecords)
        {
            if (br.Name.StartsWith("*Model_Space", StringComparison.OrdinalIgnoreCase)
                || br.Name.StartsWith("*Paper_Space", StringComparison.OrdinalIgnoreCase)) continue;
            var k = new KhoiCad { Ten = br.Name };
            if (br.BlockEntity != null) { k.Bx = br.BlockEntity.BasePoint.X; k.By = br.BlockEntity.BasePoint.Y; }
            foreach (var e in br.Entities)
            {
                var t = Chuyen(e);
                if (t != null) k.DsThucThe.Add(t);
            }
            BanVe.Khoi[k.Ten] = k;
            huy.ThrowIfCancellationRequested();
        }
        truocThucThe();

        var dem = 0;
        foreach (var e in _doc.ModelSpace.Entities)
        {
            var t = Chuyen(e);
            if (t != null) moiThucThe(t);
            if ((++dem & 0x3FFF) == 0) huy.ThrowIfCancellationRequested();
        }
    }

    private ThucThe? Chuyen(Entity e)
    {
        try
        {
            ThucThe? t = e switch
            {
                Line l => Line(l),
                LwPolyline p => LwPolyline(p),
                Arc a => Tron(a, true),
                Circle c => Tron(c, false),
                Ellipse el => Elip(el),
                Spline s => Spline(s),
                TableEntity tb => Chen(tb, "ACAD_TABLE"),
                Insert i => Chen(i, "INSERT"),
                MText m => MText(m),
                AttributeDefinition => null,
                TextEntity tx => Chu(tx, "TEXT"),
                Dimension d => KichThuoc(d),
                Leader ld => Leader(ld),
                MultiLeader ml => MLeader(ml),
                Solid so => Dac(so),
                Face3D f => Mat3D(f),
                MLine ml => MLine(ml),
                Hatch ha => Hatch(ha),
                PolyfaceMesh pf => MatLuoi(pf),
                PolygonMesh pm => Luoi(pm),
                Polyline2D p2 => Polyline(p2, p2.Vertices.Select(v => (v.Location, v.Bulge, v.Flags)), true),
                Polyline3D p3 => Polyline(p3, p3.Vertices.Select(v => (v.Location, 0.0, v.Flags)), false),
                _ => BoQua(e)
            };
            return t != null && !t.An ? t : null;
        }
        catch (Exception)
        {
            SoLoi++; // một thực thể hỏng không làm hỏng cả bản vẽ
            return null;
        }
    }

    private ThucThe? BoQua(Entity e)
    {
        var ten = e.ObjectName ?? e.GetType().Name;
        if (!TaoThucThe.BoQuaImLang(ten) && e is not (Point or Viewport or XLine or Ray or Seqend or Vertex or CadWipeoutBase))
            Thieu[ten] = Thieu.TryGetValue(ten, out var n) ? n + 1 : 1;
        return null;
    }

    private static T Chung<T>(T t, Entity e, string loai, XYZ? phapTuyen = null) where T : ThucThe
    {
        t.Loai = loai;
        t.Handle = e.Handle;
        t.Lop = e.Layer?.Name ?? "0";
        var c = e.Color;
        if (c.IsByLayer) t.Aci = 256;
        else if (c.IsByBlock) t.Aci = 0;
        else if (c.IsTrueColor) t.Rgb = c.R << 16 | c.G << 8 | c.B;
        else t.Aci = c.Index;
        t.KieuDuong = e.LineType?.Name ?? "BYLAYER";
        if (e.LineTypeScale > 0) t.TiLeKieu = e.LineTypeScale;
        t.An = e.IsInvisible;
        t.LatX = phapTuyen.HasValue && phapTuyen.Value.Z < 0;
        return t;
    }

    private static ThucThe Line(Line l)
    {
        var t = Chung(new ThucThe(), l, "LINE");
        double x1 = l.StartPoint.X, y1 = l.StartPoint.Y, x2 = l.EndPoint.X, y2 = l.EndPoint.Y;
        t.DsDuong = new() { new Duong { Xy = new[] { x1, y1, x2, y2 } } };
        double dx = x2 - x1, dy = y2 - y1;
        t.TT[0] = Math.Sqrt(dx * dx + dy * dy); t.TT[1] = TaoThucThe.GocDo(Math.Atan2(dy, dx)); t.TT[2] = dx; t.TT[3] = dy;
        return t;
    }

    private static ThucThe LwPolyline(LwPolyline p)
    {
        var t = Chung(new ThucThe(), p, "LWPOLYLINE", p.Normal);
        var xy = new List<double>(p.Vertices.Count * 2); var bulge = new List<double>(p.Vertices.Count);
        foreach (var v in p.Vertices) { xy.Add(v.Location.X); xy.Add(v.Location.Y); bulge.Add(v.Bulge); }
        var d = TaoThucThe.DaTuyen(xy, bulge, p.IsClosed);
        t.DsDuong = new() { d };
        TaoThucThe.ThuocTinhDaTuyen(t, d, bulge.Count, p.IsClosed);
        return t;
    }

    private static ThucThe? Polyline(Entity p, IEnumerable<(XYZ Diem, double Bulge, VertexFlags Co)> dsDinh, bool la2D)
    {
        var kin = p switch { Polyline2D a => a.IsClosed, Polyline3D b => b.IsClosed, _ => false };
        var phapTuyen = p is Polyline2D p2 ? p2.Normal : (XYZ?)null;
        var t = Chung(new ThucThe(), p, "POLYLINE", phapTuyen);
        var xy = new List<double>(); var bulge = new List<double>();
        foreach (var (diem, b, co) in dsDinh)
        {
            if ((co & VertexFlags.SplineFrameControlPoint) != 0) continue;
            xy.Add(diem.X); xy.Add(diem.Y); bulge.Add(la2D ? b : 0);
        }
        if (bulge.Count < 2) return null;
        var d = TaoThucThe.DaTuyen(xy, bulge, kin);
        t.DsDuong = new() { d };
        TaoThucThe.ThuocTinhDaTuyen(t, d, bulge.Count, kin);
        return t;
    }

    private static ThucThe? MatLuoi(PolyfaceMesh pf)
    {
        var t = Chung(new ThucThe(), pf, "POLYLINE");
        var dinh = pf.Vertices.Select(v => v.Location).ToList();
        var doan = new List<double>();
        foreach (var f in pf.Faces)
        {
            var ds = new int[] { f.Index1, f.Index2, f.Index3, f.Index4 };
            var soCanh = ds[3] != 0 ? 4 : 3;
            for (var i = 0; i < soCanh; i++)
            {
                int a = ds[i], b = Math.Abs(ds[(i + 1) % soCanh]) - 1;
                if (a <= 0 || a - 1 >= dinh.Count || b < 0 || b >= dinh.Count) continue; // chỉ số âm = cạnh ẩn
                doan.Add(dinh[a - 1].X); doan.Add(dinh[a - 1].Y); doan.Add(dinh[b].X); doan.Add(dinh[b].Y);
            }
        }
        if (doan.Count == 0) return null;
        t.DsDuong = new() { new Duong { Xy = doan.ToArray(), Roi = true } };
        return t;
    }

    private static ThucThe? Luoi(PolygonMesh pm)
    {
        var t = Chung(new ThucThe(), pm, "POLYLINE");
        var dinh = pm.Vertices.Select(v => v.Location).ToList();
        int m = pm.MVertexCount, n = pm.NVertexCount;
        if (m <= 0 || n <= 0 || m * n > dinh.Count) return null;
        var doan = new List<double>();
        void Noi(int a, int b) { doan.Add(dinh[a].X); doan.Add(dinh[a].Y); doan.Add(dinh[b].X); doan.Add(dinh[b].Y); }
        for (var i = 0; i < m; i++)
            for (var j = 0; j < n; j++)
            {
                if (j + 1 < n) Noi(i * n + j, i * n + j + 1);
                if (i + 1 < m) Noi(i * n + j, (i + 1) * n + j);
            }
        t.DsDuong = new() { new Duong { Xy = doan.ToArray(), Roi = true } };
        return t;
    }

    private static ThucThe Tron(Circle c, bool laCung)
    {
        var t = Chung(new ThucThe(), c, laCung ? "ARC" : "CIRCLE", c.Normal);
        double x = c.Center.X, y = c.Center.Y, r = c.Radius;
        var ds = new List<double>();
        if (laCung && c is Arc a)
        {
            double r0 = a.StartAngle, r1 = a.EndAngle;
            while (r1 <= r0) r1 += 2 * Math.PI;
            Hh.Cung(ds, x, y, r, r0, r1, true);
            t.TT[0] = r; t.TT[1] = r * (r1 - r0); t.TT[2] = TaoThucThe.GocDo(r0); t.TT[3] = TaoThucThe.GocDo(r1);
        }
        else
        {
            Hh.Cung(ds, x, y, r, 0, 2 * Math.PI, true);
            t.TT[0] = r; t.TT[1] = 2 * Math.PI * r; t.TT[2] = Math.PI * r * r;
        }
        t.DsDuong = new() { new Duong { Xy = ds.ToArray() } };
        return t;
    }

    private static ThucThe Elip(Ellipse el)
    {
        var t = Chung(new ThucThe(), el, "ELLIPSE");
        double mx = el.MajorAxisEndPoint.X, my = el.MajorAxisEndPoint.Y, tl = el.RadiusRatio;
        double t0 = el.StartParameter, t1 = el.EndParameter;
        if (el.IsFullEllipse || Math.Abs(t1 - t0) < 1e-12) { t0 = 0; t1 = 2 * Math.PI; }
        while (t1 <= t0) t1 += 2 * Math.PI;
        var lat = el.Normal.Z < 0;
        double nx = lat ? my * tl : -my * tl, ny = lat ? -mx * tl : mx * tl;
        var ds = new List<double>();
        Hh.Elip(ds, el.Center.X, el.Center.Y, mx, my, nx, ny, t0, t1, true);
        t.DsDuong = new() { new Duong { Xy = ds.ToArray() } };
        t.TT[0] = Math.Sqrt(mx * mx + my * my); t.TT[1] = tl;
        return t;
    }

    private static ThucThe Spline(Spline s)
    {
        var t = Chung(new ThucThe(), s, "SPLINE");
        var dk = new List<double>();
        foreach (var p in s.ControlPoints) { dk.Add(p.X); dk.Add(p.Y); }
        double[] xy;
        var kin = false;
        if (dk.Count >= 4)
            xy = Hh.Spline(s.Degree, s.Knots.ToArray(), dk.ToArray(), s.Weights.Count > 0 ? s.Weights.ToArray() : null);
        else
        {
            var khop = new List<double>();
            foreach (var p in s.FitPoints) { khop.Add(p.X); khop.Add(p.Y); }
            kin = s.IsClosed;
            // DWG kiểu "fit points" chỉ lưu điểm khớp + tiếp tuyến hai đầu (vector 0 = không đặt)
            static double[]? Tiep(CSMath.XYZ v) { var d = Math.Sqrt(v.X * v.X + v.Y * v.Y); return d > 1e-12 ? new[] { v.X / d, v.Y / d } : null; }
            xy = Hh.NoiSuyKhop(khop.ToArray(), kin, Tiep(s.StartTangent), Tiep(s.EndTangent));
        }
        t.DsDuong = new() { new Duong { Xy = xy, Kin = kin } };
        t.TT[0] = Hh.DaiDuong(xy, kin); t.TT[1] = s.Degree; t.TT[2] = dk.Count / 2;
        return t;
    }

    private static TtChu? Chu(TextEntity tx, string loai)
    {
        var t = Chung(new TtChu(), tx, loai, tx.Normal);
        if (tx is AttributeBase ab && (ab.Flags & AttributeFlags.Hidden) != 0) return null;
        t.Chu = TaoThucThe.GiaiMa(tx.Value ?? "", false);
        t.Cao = tx.Height;
        if (t.Chu.Length == 0 || t.Cao <= 0) return null;
        t.Goc = tx.Rotation;
        t.Wf = tx.WidthFactor > 0 ? tx.WidthFactor : double.NaN;
        t.Kieu = tx.Style?.Name ?? "STANDARD";
        t.DaoNgang = (tx.Mirror & TextMirrorFlag.Backward) != 0;
        t.DaoDoc = (tx.Mirror & TextMirrorFlag.UpsideDown) != 0;
        var hj = (int)tx.HorizontalAlignment;
        var vj = (int)(tx is AttributeBase a2 ? a2.VerticalAlignment : tx.VerticalAlignment);
        double x1 = tx.InsertPoint.X, y1 = tx.InsertPoint.Y, x2 = tx.AlignmentPoint.X, y2 = tx.AlignmentPoint.Y;
        if (hj == 3 || hj == 5)
        {
            t.X = x1; t.Y = y1;
            if (x2 != x1 || y2 != y1) t.Goc = Math.Atan2(y2 - y1, x2 - x1);
        }
        else
        {
            var dungDiem2 = hj != 0 || vj != 0;
            t.X = dungDiem2 ? x2 : x1; t.Y = dungDiem2 ? y2 : y1;
            t.Ah = hj == 4 ? 1 : Math.Clamp(hj, 0, 2);
            t.Av = hj == 4 ? 2 : Math.Clamp(vj, 0, 3);
        }
        t.TT[0] = t.Cao; t.TT[1] = TaoThucThe.GocDo(t.Goc);
        t.Chuoi = t.Chu;
        return t;
    }

    private static TtChu? MText(MText m)
    {
        var t = Chung(new TtChu(), m, "MTEXT");
        t.LaMText = true;
        t.Chu = TaoThucThe.BoDinhDangMText(m.Value ?? "");
        t.Cao = m.Height;
        if (t.Chu.Trim().Length == 0 || t.Cao <= 0) return null;
        t.X = m.InsertPoint.X; t.Y = m.InsertPoint.Y;
        t.Rong = m.RectangleWidth;
        if (m.LineSpacing > 0) t.GianDong = m.LineSpacing;
        t.Kieu = m.Style?.Name ?? "STANDARD";
        var huong = m.AlignmentPoint;
        if (Math.Abs(huong.X) + Math.Abs(huong.Y) > 1e-12) { t.HuongX = huong.X; t.HuongY = huong.Y; t.Goc = Math.Atan2(huong.Y, huong.X); }
        else t.Goc = m.Rotation;
        var dinh = Math.Clamp((int)m.AttachmentPoint, 1, 9);
        t.Ah = (dinh - 1) % 3;
        var hang = (dinh - 1) / 3;
        t.Av = hang == 0 ? 3 : hang == 1 ? 2 : 1;
        t.TT[0] = t.Cao; t.TT[1] = TaoThucThe.GocDo(t.Goc);
        t.Chuoi = t.Chu;
        return t;
    }

    private TtChen? Chen(Insert i, string loai)
    {
        if (i.Block == null) return null;
        var t = Chung(new TtChen(), i, loai, i.Normal);
        t.Khoi = i.Block.Name;
        t.X = i.InsertPoint.X; t.Y = i.InsertPoint.Y;
        t.Sx = i.XScale; t.Sy = i.YScale;
        t.Goc = i.Rotation / DoRad; // TtChen.Goc tính bằng độ (như DXF)
        t.Cot = Math.Max((ushort)1, i.ColumnCount); t.Hang = Math.Max((ushort)1, i.RowCount);
        t.KcCot = i.ColumnSpacing; t.KcHang = i.RowSpacing;
        if (t.Cot * t.Hang > 10_000) { t.Cot = Math.Min(t.Cot, 100); t.Hang = Math.Min(t.Hang, 100); }
        if (i.HasAttributes)
            foreach (var a in i.Attributes)
            {
                if (Chuyen(a) is TtChu chu) (t.ThuocTinh ??= new()).Add(chu);
            }
        t.TT[0] = t.Sx; t.TT[1] = t.Sy; t.TT[2] = TaoThucThe.GocDo(i.Rotation);
        t.Chuoi = t.Khoi;
        return t;
    }

    private static TtChen? KichThuoc(Dimension d)
    {
        if (d.Block == null) return null;
        var t = Chung(new TtChen(), d, "DIMENSION");
        t.Wcs = true;
        t.Khoi = d.Block.Name;
        t.TT[0] = d.Measurement;
        var s = TaoThucThe.GiaiMa(d.Text ?? "", true);
        if (s.Length > 0 && s != "<>") t.Chuoi = s;
        return t;
    }

    private static ThucThe? Leader(Leader ld)
    {
        if (ld.Vertices.Count < 2) return null;
        var t = Chung(new ThucThe(), ld, "LEADER");
        var xy = ld.Vertices.SelectMany(v => new[] { v.X, v.Y }).ToArray();
        t.DsDuong = new() { new Duong { Xy = xy } };
        t.TT[0] = Hh.DaiDuong(xy, false);
        return t;
    }

    private static (int Aci, int Rgb) MauAc(Color c) =>
        c.IsByLayer ? (256, -1) : c.IsByBlock ? (0, -1) : c.IsTrueColor ? (7, c.R << 16 | c.G << 8 | c.B) : (c.Index, -1);

    /// <summary>MULTILEADER: lấy hình từ ContextData (bản đã tính sẵn của AutoCAD) → DungMLeader dựng khối ẩn danh.</summary>
    private TtChen? MLeader(MultiLeader ml)
    {
        var c = ml.ContextData;
        if (c == null) return null;
        var t = Chung(new TtChen(), ml, "MULTILEADER");
        var d = new MlDuLieu { CoMuiTen = c.ArrowheadSize > 0 ? c.ArrowheadSize : ml.ArrowheadSize, KhoiMuiTen = ml.Arrowhead?.Name };
        (d.AciDuong, d.RgbDuong) = MauAc(ml.LineColor);
        var gay = ml.EnableLanding && ml.EnableDogleg;
        foreach (var goc in c.LeaderRoots)
            foreach (var dg in goc.Lines)
            {
                var nh = new MlNhanh { CoMuiTen = dg.ArrowheadSize };
                foreach (var p in dg.Points) { nh.Xy.Add(p.X); nh.Xy.Add(p.Y); }
                if (ml.EnableLanding)
                {
                    nh.NoiX = goc.ConnectionPoint.X; nh.NoiY = goc.ConnectionPoint.Y;
                    if (gay) { nh.HuongX = goc.Direction.X; nh.HuongY = goc.Direction.Y; nh.DaiGay = goc.LandingDistance; }
                }
                d.Nhanh.Add(nh);
            }
        if (c.HasTextContents && !string.IsNullOrWhiteSpace(c.TextLabel))
        {
            d.Chu = TaoThucThe.BoDinhDangMText(c.TextLabel);
            d.ChuX = c.TextLocation.X; d.ChuY = c.TextLocation.Y;
            d.ChuCao = c.TextHeight; d.ChuRong = c.BoundaryWidth; d.ChuGoc = c.TextRotation;
            if (c.LineSpacingFactor > 0) d.ChuGianDong = c.LineSpacingFactor;
            d.ChuCanNgang = c.TextAlignment.ToString() switch { "Center" => 1, "Right" => 2, _ => 0 };
            d.KieuChu = c.TextStyle?.Name ?? ml.TextStyle?.Name ?? "STANDARD";
            (d.AciChu, d.RgbChu) = MauAc(c.TextColor);
        }
        if (c.HasContentsBlock && c.BlockContent != null)
        {
            d.KhoiNoiDung = c.BlockContent.Name;
            d.KhoiX = c.BlockContentLocation.X; d.KhoiY = c.BlockContentLocation.Y;
            d.KhoiSx = c.BlockContentScale.X; d.KhoiSy = c.BlockContentScale.Y;
            d.KhoiGoc = c.BlockContentRotation * 180 / Math.PI;
            (d.AciKhoi, d.RgbKhoi) = MauAc(c.BlockContentColor);
        }
        return DungMLeader.Dung(t, d, BanVe);
    }

    private static ThucThe Dac(Solid s)
    {
        var t = Chung(new ThucThe(), s, "SOLID", s.Normal);
        XYZ a = s.FirstCorner, b = s.SecondCorner, c = s.ThirdCorner, d = s.FourthCorner;
        t.TamGiac = new() { a.X, a.Y, b.X, b.Y, c.X, c.Y, b.X, b.Y, d.X, d.Y, c.X, c.Y };
        return t;
    }

    private static ThucThe Mat3D(Face3D f)
    {
        var t = Chung(new ThucThe(), f, "3DFACE");
        var p = new[] { f.FirstCorner, f.SecondCorner, f.ThirdCorner, f.FourthCorner };
        var doan = new List<double>();
        for (var i = 0; i < 4; i++)
        {
            if (((int)f.Flags & (1 << i)) != 0) continue;
            var j = (i + 1) % 4;
            doan.Add(p[i].X); doan.Add(p[i].Y); doan.Add(p[j].X); doan.Add(p[j].Y);
        }
        t.DsDuong = new() { new Duong { Xy = doan.ToArray(), Roi = true } };
        return t;
    }

    private static ThucThe? MLine(MLine ml)
    {
        if (ml.Vertices.Count < 2) return null;
        var t = Chung(new ThucThe(), ml, "MLINE");
        var xy = ml.Vertices.SelectMany(v => new[] { v.Position.X, v.Position.Y }).ToArray();
        t.DsDuong = new() { new Duong { Xy = xy, Kin = (ml.Flags & MLineFlags.Closed) != 0 } };
        return t;
    }

    private static ThucThe? Hatch(Hatch ha)
    {
        var t = Chung(new ThucThe(), ha, "HATCH", ha.Normal);
        var dsVong = new List<double[]>();
        foreach (var p in ha.Paths)
        {
            var ds = new List<double>();
            foreach (var e in p.Edges)
                switch (e)
                {
                    case Hatch.BoundaryPath.Polyline pl:
                    {
                        var xy = new List<double>(); var bulge = new List<double>();
                        var dsB = pl.HasBulge ? pl.Bulges.ToList() : null;
                        for (var i = 0; i < pl.Vertices.Count; i++)
                        {
                            xy.Add(pl.Vertices[i].X); xy.Add(pl.Vertices[i].Y);
                            bulge.Add(dsB != null && i < dsB.Count ? dsB[i] : 0);
                        }
                        ds.AddRange(TaoThucThe.DaTuyen(xy, bulge, true).Xy);
                        break;
                    }
                    case Hatch.BoundaryPath.Line ln:
                        ds.Add(ln.Start.X); ds.Add(ln.Start.Y); ds.Add(ln.End.X); ds.Add(ln.End.Y);
                        break;
                    case Hatch.BoundaryPath.Arc a:
                    {
                        double s = a.StartAngle, en = a.EndAngle;
                        if (a.CounterClockWise) { while (en <= s) en += 2 * Math.PI; Hh.Cung(ds, a.Center.X, a.Center.Y, a.Radius, s, en, true); }
                        else { double a0 = -s, a1 = -en; while (a1 >= a0) a1 -= 2 * Math.PI; Hh.Cung(ds, a.Center.X, a.Center.Y, a.Radius, a0, a1, true); }
                        break;
                    }
                    case Hatch.BoundaryPath.Ellipse el:
                    {
                        double mx = el.MajorAxisEndPoint.X, my = el.MajorAxisEndPoint.Y, tl = el.RadiusRatio == 0 ? 1 : el.RadiusRatio;
                        double ts = Math.Atan2(Math.Sin(el.StartAngle) / tl, Math.Cos(el.StartAngle));
                        double te = Math.Atan2(Math.Sin(el.EndAngle) / tl, Math.Cos(el.EndAngle));
                        double nx = -my * tl, ny = mx * tl;
                        if (el.CounterClockWise) { while (te <= ts) te += 2 * Math.PI; Hh.Elip(ds, el.Center.X, el.Center.Y, mx, my, nx, ny, ts, te, true); }
                        else { double a0 = -ts, a1 = -te; while (a1 >= a0) a1 -= 2 * Math.PI; Hh.Elip(ds, el.Center.X, el.Center.Y, mx, my, nx, ny, a0, a1, true); }
                        break;
                    }
                    case Hatch.BoundaryPath.Spline sp:
                    {
                        var dk = new List<double>();
                        foreach (var c in sp.ControlPoints) { dk.Add(c.X); dk.Add(c.Y); }
                        var w = sp.IsRational ? sp.Weights.ToArray() : null;
                        if (dk.Count >= 4) ds.AddRange(Hh.Spline(sp.Degree, sp.Knots.ToArray(), dk.ToArray(), w));
                        else
                        {
                            var khop = new List<double>();
                            foreach (var f in sp.FitPoints) { khop.Add(f.X); khop.Add(f.Y); }
                            ds.AddRange(Hh.NoiSuyKhop(khop.ToArray(), false));
                        }
                        break;
                    }
                }
            if (ds.Count >= 6) dsVong.Add(ds.ToArray());
        }
        var dsDong = new List<Hh.DongMau>();
        if (ha.Pattern != null)
            foreach (var l in ha.Pattern.Lines)
                dsDong.Add(new Hh.DongMau(l.Angle, l.BasePoint.X, l.BasePoint.Y, l.Offset.X, l.Offset.Y, l.DashLengths.ToArray()));
        var dac = ha.IsSolid || (ha.GradientColor != null && ha.GradientColor.Enabled);
        return TaoThucThe.HoanTatHatch(t, dsVong, dac, dsDong, ha.Pattern?.Name ?? "");
    }
}
