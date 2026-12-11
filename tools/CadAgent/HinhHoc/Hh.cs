namespace CadAgent.HinhHoc;

/// <summary>Phép tính hình học dùng chung: rời rạc hoá cung/elip/spline, tô đặc, mẫu hatch, kiểu đường nét đứt.</summary>
internal static class Hh
{
    /// <summary>Sai số dây cung cho phép (đơn vị bản vẽ), đặt theo khung bản vẽ; 0 = chưa biết → số đoạn cố định.</summary>
    [ThreadStatic] public static double DungSai;

    public static int SoDoan(double r, double quet)
    {
        int toanVong = 64;
        r = Math.Abs(r);
        if (DungSai > 0 && r > 0)
        {
            var c = 1 - DungSai / r;
            toanVong = c <= 0 ? 24 : (int)Math.Ceiling(Math.PI / Math.Acos(c));
        }
        toanVong = Math.Clamp(toanVong, 24, 720);
        return Math.Max(2, (int)Math.Ceiling(toanVong * Math.Abs(quet) / (2 * Math.PI)));
    }

    /// <summary>Cung tròn từ a0 tới a1 (radian, đi theo chiều a0 → a1, có dấu).</summary>
    public static void Cung(List<double> ds, double cx, double cy, double r, double a0, double a1, bool coDau)
    {
        var n = SoDoan(r, a1 - a0);
        for (var i = coDau ? 0 : 1; i <= n; i++)
        {
            var a = a0 + (a1 - a0) * i / n;
            ds.Add(cx + r * Math.Cos(a));
            ds.Add(cy + r * Math.Sin(a));
        }
    }

    /// <summary>Elip tâm c, nửa trục lớn M, nửa trục nhỏ N, tham số t0 → t1.</summary>
    public static void Elip(List<double> ds, double cx, double cy, double mx, double my, double nx, double ny, double t0, double t1, bool coDau)
    {
        var r = Math.Max(Math.Sqrt(mx * mx + my * my), Math.Sqrt(nx * nx + ny * ny));
        var n = SoDoan(r, t1 - t0);
        for (var i = coDau ? 0 : 1; i <= n; i++)
        {
            var t = t0 + (t1 - t0) * i / n;
            double c = Math.Cos(t), s = Math.Sin(t);
            ds.Add(cx + mx * c + nx * s);
            ds.Add(cy + my * c + ny * s);
        }
    }

    /// <summary>Đoạn đa tuyến có bulge từ (x1,y1) tới (x2,y2): thêm các điểm sau điểm đầu (gồm điểm cuối).</summary>
    public static void Bulge(List<double> ds, double x1, double y1, double x2, double y2, double b)
    {
        double dx = x2 - x1, dy = y2 - y1, c = Math.Sqrt(dx * dx + dy * dy);
        if (Math.Abs(b) < 1e-9 || c < 1e-12) { ds.Add(x2); ds.Add(y2); return; }
        var theta = 4 * Math.Atan(b);               // góc ở tâm, dương = ngược chiều kim đồng hồ
        var r = c / (2 * Math.Sin(theta / 2));       // có dấu
        var h = r * Math.Cos(theta / 2);             // khoảng cách trung điểm → tâm, có dấu
        double cx = (x1 + x2) / 2 - dy / c * h, cy = (y1 + y2) / 2 + dx / c * h;
        var a0 = Math.Atan2(y1 - cy, x1 - cx);
        var rr = Math.Abs(r);
        var n = SoDoan(rr, theta);
        for (var i = 1; i < n; i++)
        {
            var a = a0 + theta * i / n;
            ds.Add(cx + rr * Math.Cos(a));
            ds.Add(cy + rr * Math.Sin(a));
        }
        ds.Add(x2); ds.Add(y2);
    }

    /// <summary>NURBS bậc p (de Boor). U = dãy nút, P = điểm điều khiển x,y, W = trọng số (null = đều).</summary>
    public static double[] Spline(int p, double[] u, double[] pts, double[]? w)
    {
        var n = pts.Length / 2;
        if (n < 2) return pts;
        if (p < 1 || u.Length != n + p + 1) return pts; // dữ liệu nút lệch: vẽ đa giác điều khiển
        double t0 = u[p], t1 = u[n];
        if (!(t1 > t0)) return pts;
        var mau = Math.Clamp(n * 10, 16, 2000);
        var ra = new double[(mau + 1) * 2];
        var dx = new double[p + 1]; var dy = new double[p + 1]; var dw = new double[p + 1];
        var k = p;
        for (var s = 0; s <= mau; s++)
        {
            var t = s == mau ? t1 : t0 + (t1 - t0) * s / mau;
            while (k < n - 1 && t >= u[k + 1]) k++;
            for (var j = 0; j <= p; j++)
            {
                var i = j + k - p;
                var wi = w != null && i < w.Length && w[i] > 0 ? w[i] : 1;
                dx[j] = pts[2 * i] * wi; dy[j] = pts[2 * i + 1] * wi; dw[j] = wi;
            }
            for (var r = 1; r <= p; r++)
                for (var j = p; j >= r; j--)
                {
                    var mauSo = u[j + 1 + k - r] - u[j + k - p];
                    var a = mauSo == 0 ? 0 : (t - u[j + k - p]) / mauSo;
                    dx[j] = (1 - a) * dx[j - 1] + a * dx[j];
                    dy[j] = (1 - a) * dy[j - 1] + a * dy[j];
                    dw[j] = (1 - a) * dw[j - 1] + a * dw[j];
                }
            var ww = dw[p] == 0 ? 1 : dw[p];
            ra[2 * s] = dx[p] / ww; ra[2 * s + 1] = dy[p] / ww;
        }
        return ra;
    }

    /// <summary>
    /// Spline chỉ có điểm khớp (DWG lưu kiểu "fit points" không kèm điểm điều khiển — ODA tự tính khi xuất DXF):
    /// nội suy bậc 3 qua các điểm khớp, tham số theo độ dài dây cung như AutoCAD. Tiếp tuyến đầu/cuối (vector đơn vị)
    /// có thì kẹp theo, không có thì biên tự nhiên. Không trùng tuyệt đối với AutoCAD nhưng đủ cho xem.
    /// </summary>
    public static double[] NoiSuyKhop(double[] khop, bool kin, double[]? tiepDau = null, double[]? tiepCuoi = null)
    {
        var ds = new List<double>(khop);
        if (kin && ds.Count >= 4 && (ds[0] != ds[^2] || ds[1] != ds[^1])) { ds.Add(ds[0]); ds.Add(ds[1]); }
        var n = ds.Count / 2;
        if (n < 3 && (tiepDau == null || tiepCuoi == null) || n < 2) return ds.ToArray();
        var t = new double[n];
        for (var i = 1; i < n; i++)
        {
            var d = Math.Sqrt(Math.Pow(ds[2 * i] - ds[2 * i - 2], 2) + Math.Pow(ds[2 * i + 1] - ds[2 * i - 1], 2));
            t[i] = t[i - 1] + Math.Max(d, 1e-12);
        }
        var mx = DaoHamHai(t, i => ds[2 * i], tiepDau?[0], tiepCuoi?[0]);
        var my = DaoHamHai(t, i => ds[2 * i + 1], tiepDau?[1], tiepCuoi?[1]);
        const int moiDoan = 12;
        var ra = new double[((n - 1) * moiDoan + 1) * 2];
        var k = 0;
        for (var i = 0; i < n - 1; i++)
        {
            var h = t[i + 1] - t[i];
            for (var s = 0; s < moiDoan; s++)
            {
                double a = (double)s / moiDoan, b = 1 - a;
                double c = (b * b * b - b) * h * h / 6, e = (a * a * a - a) * h * h / 6;
                ra[k++] = b * ds[2 * i] + a * ds[2 * i + 2] + c * mx[i] + e * mx[i + 1];
                ra[k++] = b * ds[2 * i + 1] + a * ds[2 * i + 3] + c * my[i] + e * my[i + 1];
            }
        }
        ra[k++] = ds[^2]; ra[k] = ds[^1];
        return ra;
    }

    /// <summary>Đạo hàm bậc hai tại các nút của spline bậc 3 nội suy (thuật toán Thomas); d0/dn = đạo hàm bậc một ở hai đầu, null = biên tự nhiên.</summary>
    private static double[] DaoHamHai(double[] t, Func<int, double> y, double? d0, double? dn)
    {
        var n = t.Length;
        var u = new double[n]; var m = new double[n];
        if (d0 is double a0)
        {
            var h0 = t[1] - t[0];
            m[0] = -0.5; u[0] = 3 / h0 * ((y(1) - y(0)) / h0 - a0);
        }
        for (var i = 1; i < n - 1; i++)
        {
            var sig = (t[i] - t[i - 1]) / (t[i + 1] - t[i - 1]);
            var p = sig * m[i - 1] + 2;
            m[i] = (sig - 1) / p;
            u[i] = (y(i + 1) - y(i)) / (t[i + 1] - t[i]) - (y(i) - y(i - 1)) / (t[i] - t[i - 1]);
            u[i] = (6 * u[i] / (t[i + 1] - t[i - 1]) - sig * u[i - 1]) / p;
        }
        double qn = 0, un = 0;
        if (dn is double an)
        {
            var hn = t[n - 1] - t[n - 2];
            qn = 0.5; un = 3 / hn * (an - (y(n - 1) - y(n - 2)) / hn);
        }
        m[n - 1] = (un - qn * u[n - 2]) / (qn * m[n - 2] + 1);
        for (var k = n - 2; k >= 0; k--) m[k] = m[k] * m[k + 1] + u[k];
        return m;
    }

    public static double DaiDuong(double[] xy, bool kin)
    {
        double d = 0; var n = xy.Length / 2;
        for (var i = 1; i < n; i++) d += Math.Sqrt(Sq(xy[2 * i] - xy[2 * i - 2]) + Sq(xy[2 * i + 1] - xy[2 * i - 1]));
        if (kin && n > 2) d += Math.Sqrt(Sq(xy[0] - xy[2 * n - 2]) + Sq(xy[1] - xy[2 * n - 1]));
        return d;
    }

    public static double DienTich(double[] xy)
    {
        double s = 0; var n = xy.Length / 2;
        for (var i = 0; i < n; i++)
        {
            var j = (i + 1) % n;
            s += xy[2 * i] * xy[2 * j + 1] - xy[2 * j] * xy[2 * i + 1];
        }
        return Math.Abs(s) / 2;
    }

    static double Sq(double v) => v * v;

    /// <summary>
    /// Tô đặc theo quy tắc chẵn-lẻ: cắt thành các dải ngang giữa các tung độ đỉnh, mỗi dải ghép cặp cạnh thành hình thang.
    /// Đơn giản, không cần thư viện tam giác hoá; vòng lồng nhau (lỗ) tự đúng nhờ chẵn-lẻ.
    /// </summary>
    public static void ToDac(List<double[]> dsVong, List<double> ra)
    {
        var canh = new List<(double X0, double Y0, double X1, double Y1)>();
        var ys = new List<double>();
        foreach (var v in dsVong)
        {
            var n = v.Length / 2;
            if (n < 3) continue;
            for (var i = 0; i < n; i++)
            {
                double x0 = v[2 * i], y0 = v[2 * i + 1];
                var j = (i + 1) % n;
                double x1 = v[2 * j], y1 = v[2 * j + 1];
                ys.Add(y0);
                if (y0 == y1) continue;
                canh.Add(y0 < y1 ? (x0, y0, x1, y1) : (x1, y1, x0, y0));
            }
        }
        if (canh.Count < 2 || canh.Count > 200_000) return;
        ys.Sort();
        canh.Sort((a, b) => a.Y0.CompareTo(b.Y0));
        var dangCat = new List<(double X0, double Y0, double X1, double Y1)>();
        var xs = new List<(double Xm, double Xa, double Xb)>();
        var vao = 0;
        for (var b = 0; b + 1 < ys.Count; b++)
        {
            double ya = ys[b], yb = ys[b + 1];
            if (yb - ya <= 0) continue;
            while (vao < canh.Count && canh[vao].Y0 <= ya) dangCat.Add(canh[vao++]);
            dangCat.RemoveAll(c => c.Y1 <= ya);
            if (dangCat.Count < 2) continue;
            var ym = (ya + yb) / 2;
            xs.Clear();
            foreach (var c in dangCat)
            {
                if (c.Y0 > ya || c.Y1 < yb) continue;
                var k = (c.X1 - c.X0) / (c.Y1 - c.Y0);
                xs.Add((c.X0 + k * (ym - c.Y0), c.X0 + k * (ya - c.Y0), c.X0 + k * (yb - c.Y0)));
            }
            xs.Sort((p, q) => p.Xm.CompareTo(q.Xm));
            for (var i = 0; i + 1 < xs.Count; i += 2)
            {
                var (_, a0, b0) = xs[i];
                var (_, a1, b1) = xs[i + 1];
                ra.AddRange(new[] { a0, ya, a1, ya, b1, yb, a0, ya, b1, yb, b0, yb });
            }
        }
    }

    /// <summary>Một họ đường của mẫu hatch (đã nhân tỉ lệ + xoay như DXF lưu).</summary>
    internal readonly record struct DongMau(double Goc, double Bx, double By, double Ox, double Oy, double[] NetDut);

    /// <summary>
    /// Sinh đoạn mẫu hatch (x1,y1,x2,y2 liên tiếp) cắt theo biên chẵn-lẻ. Trả false nếu mẫu quá dày (vượt giới hạn) —
    /// nơi gọi vẽ viền thay cho mẫu.
    /// </summary>
    public static bool MauHatch(List<double[]> dsVong, List<DongMau> dsDong, List<double> ra, int gioiHan)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var v in dsVong)
            for (var i = 0; i + 1 < v.Length; i += 2)
            {
                minX = Math.Min(minX, v[i]); maxX = Math.Max(maxX, v[i]);
                minY = Math.Min(minY, v[i + 1]); maxY = Math.Max(maxY, v[i + 1]);
            }
        if (minX > maxX) return true;
        var cat = new List<double>();
        var soDoan = 0;
        foreach (var d in dsDong)
        {
            double ux = Math.Cos(d.Goc), uy = Math.Sin(d.Goc), nx = -uy, ny = ux;
            var s = d.Ox * nx + d.Oy * ny;     // khoảng cách giữa 2 đường song song
            var dich = d.Ox * ux + d.Oy * uy;  // độ trượt dọc đường mỗi bước
            if (Math.Abs(s) < 1e-12) continue;
            // Chiếu 4 góc khung lên pháp tuyến để biết chỉ số đường đầu/cuối
            double hMin = double.MaxValue, hMax = double.MinValue;
            foreach (var (gx, gy) in new[] { (minX, minY), (maxX, minY), (maxX, maxY), (minX, maxY) })
            {
                var h = (gx - d.Bx) * nx + (gy - d.By) * ny;
                hMin = Math.Min(hMin, h); hMax = Math.Max(hMax, h);
            }
            long k0 = (long)Math.Ceiling(Math.Min(hMin / s, hMax / s)), k1 = (long)Math.Floor(Math.Max(hMin / s, hMax / s));
            if (k1 - k0 > 20_000) return false;
            double daiMau = 0;
            foreach (var e in d.NetDut) daiMau += Math.Abs(e);
            for (var k = k0; k <= k1; k++)
            {
                // Đường thứ k đi qua B + k·O, hướng u
                double lx = d.Bx + k * d.Ox, ly = d.By + k * d.Oy;
                cat.Clear();
                foreach (var v in dsVong)
                {
                    var n = v.Length / 2;
                    for (var i = 0; i < n; i++)
                    {
                        var j = (i + 1) % n;
                        double px = v[2 * i], py = v[2 * i + 1], qx = v[2 * j], qy = v[2 * j + 1];
                        double hp = (px - lx) * nx + (py - ly) * ny, hq = (qx - lx) * nx + (qy - ly) * ny;
                        if ((hp > 0) == (hq > 0)) continue;
                        var f = hp / (hp - hq);
                        double ix = px + (qx - px) * f, iy = py + (qy - py) * f;
                        cat.Add((ix - lx) * ux + (iy - ly) * uy);
                    }
                }
                if (cat.Count < 2) continue;
                cat.Sort();
                for (var i = 0; i + 1 < cat.Count; i += 2)
                {
                    double t0 = cat[i], t1 = cat[i + 1];
                    if (d.NetDut.Length == 0 || daiMau <= 1e-12)
                    {
                        ra.Add(lx + ux * t0); ra.Add(ly + uy * t0); ra.Add(lx + ux * t1); ra.Add(ly + uy * t1);
                        if (++soDoan > gioiHan) return false;
                        continue;
                    }
                    // Nét đứt: mẫu bắt đầu tại gốc đường (đã trượt k·dich)
                    var goc = k * dich;
                    var batDauMau = goc + Math.Floor((t0 - goc) / daiMau) * daiMau;
                    if ((t1 - batDauMau) / daiMau > 5000) return false;
                    var t = batDauMau;
                    while (t < t1)
                    {
                        foreach (var e in d.NetDut)
                        {
                            var dai = Math.Abs(e);
                            if (e > 0)
                            {
                                double a = Math.Max(t, t0), b = Math.Min(t + dai, t1);
                                if (b > a)
                                {
                                    ra.Add(lx + ux * a); ra.Add(ly + uy * a); ra.Add(lx + ux * b); ra.Add(ly + uy * b);
                                    if (++soDoan > gioiHan) return false;
                                }
                            }
                            t += dai;
                            if (t >= t1) break;
                        }
                    }
                }
            }
        }
        return true;
    }
}
