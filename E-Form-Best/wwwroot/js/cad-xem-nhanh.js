// Bộ xem nhanh AutoCAD (/ThietKeSoDo/AutoCad, 11/12/2026): vẽ gói hình do E-Form CAD Agent dựng sẵn trên máy người dùng
// (tools/CadAgent/HinhHoc: ODA đổi DWG → DXF, agent đọc DXF → đoạn thẳng, tam giác tô, chữ, bảng đối tượng).
// Trang không phải phân tích bản vẽ: nhận ArrayBuffer rồi đẩy thẳng lên GPU (WebGL2, vẽ theo instance), nên bản vẽ hàng
// triệu nét vẫn kéo/zoom mượt. Có: chọn đối tượng xem thuộc tính, đo khoảng cách (bắt điểm đầu mút/trung điểm), tìm chữ,
// bật/tắt layer, nền sáng/tối. Sửa vẫn ở bộ xem web cũ (mlightcad) — thiet-ke-so-do-autocad.js chuyển qua khi cần.
// Định dạng gói: xem DungHinh.cs (đoạn 24 byte, tam giác 32 byte, đối tượng 68 byte = 17 ô 4 byte).
(function () {
    'use strict';

    var NHAN_LOAI = {
        LINE: 'Đường thẳng', LWPOLYLINE: 'Đa tuyến', POLYLINE: 'Đa tuyến', CIRCLE: 'Hình tròn', ARC: 'Cung tròn',
        ELLIPSE: 'Elip', SPLINE: 'Spline', HELIX: 'Xoắn ốc', TEXT: 'Chữ', MTEXT: 'Chữ nhiều dòng', INSERT: 'Khối (Block)',
        DIMENSION: 'Kích thước', ARC_DIMENSION: 'Kích thước cung', LARGE_RADIAL_DIMENSION: 'Kích thước bán kính',
        ACAD_TABLE: 'Bảng', LEADER: 'Đường dẫn', SOLID: 'Vùng đặc', TRACE: 'Vùng đặc', '3DFACE': 'Mặt 3D',
        MLINE: 'Đường đôi', HATCH: 'Mặt cắt (Hatch)'
    };
    var TT_DA_TUYEN = ['Chiều dài', 'Diện tích', 'Số đỉnh', 'Kín'];
    var NHAN_TT = {
        LINE: ['Chiều dài', 'Góc (°)', 'ΔX', 'ΔY'], CIRCLE: ['Bán kính', 'Chu vi', 'Diện tích'],
        ARC: ['Bán kính', 'Chiều dài cung', 'Góc đầu (°)', 'Góc cuối (°)'], ELLIPSE: ['Bán trục lớn', 'Tỉ lệ trục'],
        LWPOLYLINE: TT_DA_TUYEN, POLYLINE: TT_DA_TUYEN, SPLINE: ['Chiều dài', 'Bậc', 'Số điểm điều khiển'],
        HELIX: ['Chiều dài', 'Bậc', 'Số điểm điều khiển'], INSERT: ['Tỉ lệ X', 'Tỉ lệ Y', 'Góc (°)'],
        TEXT: ['Chiều cao chữ', 'Góc (°)'], MTEXT: ['Chiều cao chữ', 'Góc (°)'], DIMENSION: ['Giá trị đo'],
        ARC_DIMENSION: ['Giá trị đo'], LARGE_RADIAL_DIMENSION: ['Giá trị đo'], LEADER: ['Chiều dài'], HATCH: ['Số vòng biên']
    };
    var NHAN_CHUOI = { INSERT: 'Tên khối', TEXT: 'Nội dung', MTEXT: 'Nội dung', DIMENSION: 'Chữ ghi đè', HATCH: 'Mẫu', ACAD_TABLE: 'Khối bảng' };
    var DON_VI = { 1: 'inch', 2: 'feet', 4: 'mm', 5: 'cm', 6: 'm', 14: 'dm' };
    var NEN = {
        toi: { nen: [0.13, 0.145, 0.17], net: [1, 1, 1, 1], chon: [1, 0.69, 0, 1], phu: '#ffb000' },
        sang: { nen: [1, 1, 1], net: [0, 0, 0, 1], chon: [1, 0.4, 0, 1], phu: '#ff6600' }
    };
    var DT = 17; // số ô 4 byte mỗi đối tượng

    var vung = document.getElementById('tksd-cxn');
    if (!vung) return;
    var canvas = document.getElementById('tksd-cxn-canvas');
    var phu = document.getElementById('tksd-cxn-phu');
    var ctxPhu = phu.getContext('2d');
    var oToaDo = document.getElementById('tksd-cxn-toa-do');
    var oThongKe = document.getElementById('tksd-cxn-thong-ke');
    var bangLop = document.getElementById('tksd-cxn-lop');
    var dsLopEl = document.getElementById('tksd-cxn-ds-lop');
    var locLop = document.getElementById('tksd-cxn-loc-lop');
    var bangTim = document.getElementById('tksd-cxn-tim');
    var oTim = document.getElementById('tksd-cxn-o-tim');
    var kqTim = document.getElementById('tksd-cxn-kq-tim');
    var bangTT = document.getElementById('tksd-cxn-thuoc-tinh');
    var thanTT = document.getElementById('tksd-cxn-tt');
    var oDo = document.getElementById('tksd-cxn-ket-qua-do');

    var gl = null, ct = null; // ct: chương trình + bộ đệm GPU
    var du = null;            // dữ liệu bản vẽ đang mở
    var nen = 'toi';
    try { if (localStorage.getItem('eform-cad-nen') === 'sang') nen = 'sang'; } catch (e) { }
    var cheDo = 'chon';
    var tam = { x: 0, y: 0 }, tl = 1; // tâm khung nhìn (toạ độ gói) · số điểm ảnh thiết bị trên 1 đơn vị bản vẽ
    var dpr = 1, rongPx = 1, caoPx = 1;
    var chon = -1;            // đối tượng đang chọn
    var doA = null, doB = null, diemBat = null, chuotTg = null;
    var henVe = 0;

    // ---------------- WebGL ----------------
    var VS_DOAN = '#version 300 es\n' +
        'precision highp float; precision highp int;\n' +
        'layout(location=0) in vec4 a_p; layout(location=1) in vec4 a_mau; layout(location=2) in uint a_lop;\n' +
        'uniform vec2 u_tam; uniform vec2 u_tl; uniform highp usampler2D u_lop; uniform vec4 u_net; uniform bool u_to; uniform vec4 u_mauTo;\n' +
        'out vec4 v_mau;\n' +
        'void main(){\n' +
        '  uint h = texelFetch(u_lop, ivec2(int(a_lop & 255u), int(a_lop >> 8u)), 0).r;\n' +
        '  if (h == 0u) { gl_Position = vec4(2.0,2.0,2.0,1.0); v_mau = vec4(0.0); return; }\n' +
        '  vec2 p = gl_VertexID == 0 ? a_p.xy : a_p.zw;\n' +
        '  gl_Position = vec4((p - u_tam) * u_tl, 0.0, 1.0);\n' +
        '  v_mau = u_to ? u_mauTo : (a_mau.a < 0.5 ? u_net : vec4(a_mau.rgb, 1.0));\n' +
        '}';
    var VS_TAM = '#version 300 es\n' +
        'precision highp float; precision highp int;\n' +
        'layout(location=0) in vec4 a_ab; layout(location=1) in vec2 a_c; layout(location=2) in vec4 a_mau; layout(location=3) in uint a_lop;\n' +
        'uniform vec2 u_tam; uniform vec2 u_tl; uniform highp usampler2D u_lop; uniform vec4 u_net; uniform bool u_to; uniform vec4 u_mauTo;\n' +
        'out vec4 v_mau;\n' +
        'void main(){\n' +
        '  uint h = texelFetch(u_lop, ivec2(int(a_lop & 255u), int(a_lop >> 8u)), 0).r;\n' +
        '  if (h == 0u) { gl_Position = vec4(2.0,2.0,2.0,1.0); v_mau = vec4(0.0); return; }\n' +
        '  vec2 p = gl_VertexID == 0 ? a_ab.xy : (gl_VertexID == 1 ? a_ab.zw : a_c);\n' +
        '  gl_Position = vec4((p - u_tam) * u_tl, 0.0, 1.0);\n' +
        '  v_mau = u_to ? u_mauTo : (a_mau.a < 0.5 ? u_net : vec4(a_mau.rgb, 1.0));\n' +
        '}';
    var FS_MAU = '#version 300 es\nprecision mediump float; in vec4 v_mau; out vec4 o; void main(){ o = v_mau; }';
    var VS_CHU = '#version 300 es\n' +
        'precision highp float; precision highp int;\n' +
        'layout(location=0) in vec2 a_o; layout(location=1) in vec2 a_u; layout(location=2) in vec2 a_v; layout(location=3) in vec4 a_uv;\n' +
        'layout(location=4) in vec4 a_mau; layout(location=5) in uint a_lop;\n' +
        'uniform vec2 u_tam; uniform vec2 u_tl; uniform vec2 u_nua; uniform highp usampler2D u_lop; uniform vec4 u_net;\n' +
        'out vec4 v_mau; out vec2 v_uv;\n' +
        'const vec2 G[6] = vec2[6](vec2(0,0), vec2(1,0), vec2(1,1), vec2(0,0), vec2(1,1), vec2(0,1));\n' +
        'void main(){\n' +
        '  uint h = texelFetch(u_lop, ivec2(int(a_lop & 255u), int(a_lop >> 8u)), 0).r;\n' +
        // Chữ nhỏ hơn ~3 điểm ảnh không đọc được: bỏ hẳn cho nhẹ GPU và đỡ rối
        '  if (h == 0u || length(a_v * u_tl * u_nua) < 3.0) { gl_Position = vec4(2.0,2.0,2.0,1.0); v_mau = vec4(0.0); v_uv = vec2(0.0); return; }\n' +
        '  vec2 c = G[gl_VertexID];\n' +
        '  vec2 p = a_o + a_u * c.x + a_v * c.y;\n' +
        '  gl_Position = vec4((p - u_tam) * u_tl, 0.0, 1.0);\n' +
        '  v_uv = mix(a_uv.xy, a_uv.zw, c);\n' +
        '  v_mau = a_mau.a < 0.5 ? u_net : vec4(a_mau.rgb, 1.0);\n' +
        '}';
    var FS_CHU = '#version 300 es\nprecision mediump float; in vec4 v_mau; in vec2 v_uv; uniform sampler2D u_anh; out vec4 o;\n' +
        'void main(){ float a = texture(u_anh, v_uv).a; if (a < 0.02) discard; o = vec4(v_mau.rgb, v_mau.a * a); }';

    function bienDich(vs, fs) {
        function sh(loai, nguon) {
            var s = gl.createShader(loai);
            gl.shaderSource(s, nguon);
            gl.compileShader(s);
            if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error('Lỗi shader: ' + gl.getShaderInfoLog(s));
            return s;
        }
        var p = gl.createProgram();
        gl.attachShader(p, sh(gl.VERTEX_SHADER, vs));
        gl.attachShader(p, sh(gl.FRAGMENT_SHADER, fs));
        gl.linkProgram(p);
        if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error('Lỗi chương trình WebGL: ' + gl.getProgramInfoLog(p));
        var u = {};
        ['u_tam', 'u_tl', 'u_lop', 'u_net', 'u_to', 'u_mauTo', 'u_nua', 'u_anh'].forEach(function (k) { u[k] = gl.getUniformLocation(p, k); });
        return { p: p, u: u };
    }

    function khoiTaoGl() {
        if (gl) return;
        gl = canvas.getContext('webgl2', { antialias: true, alpha: false, preserveDrawingBuffer: false });
        if (!gl) throw new Error('Trình duyệt không hỗ trợ WebGL2 — cập nhật Chrome/Edge hoặc bật tăng tốc phần cứng.');
        ct = {
            doan: bienDich(VS_DOAN, FS_MAU),
            tam: bienDich(VS_TAM, FS_MAU),
            chu: bienDich(VS_CHU, FS_CHU)
        };
        canvas.addEventListener('webglcontextlost', function (e) {
            e.preventDefault();
            baoTrangThai('Card đồ hoạ bị reset — bấm Đóng rồi mở lại bản vẽ.');
        });
    }

    // VAO cho dữ liệu dạng instance (mỗi đoạn / tam giác / ký tự là 1 instance)
    function taoVao(bo, thuocTinh, buocByte) {
        var vao = gl.createVertexArray();
        gl.bindVertexArray(vao);
        gl.bindBuffer(gl.ARRAY_BUFFER, bo);
        thuocTinh.forEach(function (t) {
            gl.enableVertexAttribArray(t.vt);
            if (t.nguyen) gl.vertexAttribIPointer(t.vt, t.so, gl.UNSIGNED_INT, buocByte, t.lech);
            else if (t.byte) gl.vertexAttribPointer(t.vt, 4, gl.UNSIGNED_BYTE, true, buocByte, t.lech);
            else gl.vertexAttribPointer(t.vt, t.so, gl.FLOAT, false, buocByte, t.lech);
            gl.vertexAttribDivisor(t.vt, 1);
        });
        gl.bindVertexArray(null);
        return vao;
    }
    var TT_DOAN = [{ vt: 0, so: 4, lech: 0 }, { vt: 1, byte: true, lech: 16 }, { vt: 2, so: 1, nguyen: true, lech: 20 }];
    var TT_TAM = [{ vt: 0, so: 4, lech: 0 }, { vt: 1, so: 2, lech: 16 }, { vt: 2, byte: true, lech: 24 }, { vt: 3, so: 1, nguyen: true, lech: 28 }];
    var TT_CHU = [{ vt: 0, so: 2, lech: 0 }, { vt: 1, so: 2, lech: 8 }, { vt: 2, so: 2, lech: 16 }, { vt: 3, so: 4, lech: 24 },
        { vt: 4, byte: true, lech: 40 }, { vt: 5, so: 1, nguyen: true, lech: 44 }];

    function boGpu(duLieu) {
        var b = gl.createBuffer();
        gl.bindBuffer(gl.ARRAY_BUFFER, b);
        gl.bufferData(gl.ARRAY_BUFFER, duLieu, gl.STATIC_DRAW);
        return b;
    }

    function giaiPhongGpu() {
        if (!gl || !du || !du.gpu) return;
        var g = du.gpu;
        ['boDoan', 'boTam', 'boChu', 'boToDoan', 'boToTam'].forEach(function (k) { if (g[k]) gl.deleteBuffer(g[k]); });
        ['vaoDoan', 'vaoTam', 'vaoChu', 'vaoToDoan', 'vaoToTam'].forEach(function (k) { if (g[k]) gl.deleteVertexArray(g[k]); });
        if (g.texLop) gl.deleteTexture(g.texLop);
        if (g.texChu) gl.deleteTexture(g.texChu);
        du.gpu = null;
    }

    // Bảng hiện/ẩn layer: texture số nguyên 256 × n, shader tra theo chỉ số lớp của từng nét
    function capNhatTexLop() {
        var g = du.gpu, n = du.j.lop.length, hang = Math.max(1, Math.ceil(n / 256));
        var d = new Uint8Array(256 * hang);
        for (var i = 0; i < n; i++) d[i] = du.lopAn[i] ? 0 : 1;
        if (!g.texLop) {
            g.texLop = gl.createTexture();
            gl.bindTexture(gl.TEXTURE_2D, g.texLop);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.NEAREST);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.NEAREST);
        } else gl.bindTexture(gl.TEXTURE_2D, g.texLop);
        gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.R8UI, 256, hang, 0, gl.RED_INTEGER, gl.UNSIGNED_BYTE, d);
    }

    // ---------------- Đọc gói ----------------
    function docGoi(buf) {
        var dv = new DataView(buf);
        if (buf.byteLength < 12 || String.fromCharCode(dv.getUint8(0), dv.getUint8(1), dv.getUint8(2), dv.getUint8(3)) !== 'EFCH')
            throw new Error('Dữ liệu từ CAD Agent không đúng định dạng.');
        var dai = dv.getUint32(8, true);
        var j = JSON.parse(new TextDecoder('utf-8').decode(new Uint8Array(buf, 12, dai)));
        if (j.phienBan !== 1) throw new Error('CAD Agent tạo gói phiên bản ' + j.phienBan + ', trang chưa đọc được — tải lại trang.');
        var goc = 12 + dai; goc += (4 - goc % 4) % 4;
        var d = {
            j: j, buf: buf,
            doanByte: goc, tamByte: goc + j.byteTam, dtByte: goc + j.byteDoiTuong,
            soDoan: j.soDoan, soTam: j.soTam, soDt: j.soDoiTuong
        };
        d.doanF = new Float32Array(buf, d.doanByte, j.soDoan * 6);
        d.doanU = new Uint32Array(buf, d.doanByte, j.soDoan * 6);
        d.tamF = new Float32Array(buf, d.tamByte, j.soTam * 8);
        d.tamU = new Uint32Array(buf, d.tamByte, j.soTam * 8);
        d.dtU = new Uint32Array(buf, d.dtByte, j.soDoiTuong * DT);
        d.dtF = new Float32Array(buf, d.dtByte, j.soDoiTuong * DT);
        d.dtI = new Int32Array(buf, d.dtByte, j.soDoiTuong * DT);
        d.lopAn = j.lop.map(function (l) { return !!l.an; });
        return d;
    }

    // ---------------- Chữ: bảng ký tự (atlas) vẽ bằng canvas 2D, mỗi ký tự 1 instance ----------------
    var CO = 48, O = 64, CHAN = 50, RONG_ATLAS = 2048, CAO_TOI_DA = 8192, MAX_KY_TU = 4000000;
    var FONT = CO + 'px Arial, "Microsoft YaHei", "SimSun", "Segoe UI", sans-serif';

    function dungChu(d) {
        var ds = d.j.chu || [];
        d.hopChu = new Float32Array(ds.length * 6);  // khung từng chữ: gốc + 2 cạnh (để chọn bằng chuột / tìm)
        d.chuCuaDt = new Map();
        if (!ds.length) { d.soKyTu = 0; return null; }

        var tap = new Map();
        ds.forEach(function (r) { for (var ch of r[15]) if (ch !== '\n' && ch !== ' ' && !tap.has(ch)) tap.set(ch, null); });

        var tmp = document.createElement('canvas').getContext('2d');
        tmp.font = FONT;
        var hoa = tmp.measureText('H').actualBoundingBoxAscent || CO * 0.716;
        var dvi = 1 / hoa; // đổi điểm ảnh atlas → đơn vị "chiều cao chữ"
        var cach = tmp.measureText(' ').width * dvi;
        var x = 0, y = 0, viTri = [];
        tap.forEach(function (_, ch) {
            var w = tmp.measureText(ch).width, cw = Math.ceil(w) + 4;
            if (x + cw > RONG_ATLAS) { x = 0; y += O; }
            if (y + O > CAO_TOI_DA) return; // atlas đầy: ký tự hiếm còn lại không vẽ
            viTri.push([ch, x, y, cw, w]);
            x += cw;
        });
        var cao = y + O;
        var atlas = document.createElement('canvas');
        atlas.width = RONG_ATLAS; atlas.height = cao;
        var c2 = atlas.getContext('2d');
        c2.font = FONT; c2.fillStyle = '#fff'; c2.textBaseline = 'alphabetic';
        viTri.forEach(function (v) {
            c2.fillText(v[0], v[1] + 2, v[2] + CHAN);
            tap.set(v[0], {
                tien: v[4] * dvi, trai: -2 * dvi, rong: v[3] * dvi, duoi: -(O - CHAN) * dvi, cao: O * dvi,
                u0: v[1] / RONG_ATLAS, u1: (v[1] + v[3]) / RONG_ATLAS, vTren: v[2] / cao, vDuoi: (v[2] + O) / cao
            });
        });

        function rongDong(s) {
            var w = 0;
            for (var ch of s) { var g = ch === ' ' ? null : tap.get(ch); w += g ? g.tien : cach; }
            return w;
        }
        function ngatDong(s, gioiHan) {
            if (!(gioiHan > 0) || rongDong(s) <= gioiHan) return [s];
            var tu = s.split(' '), ra = [], dong = '';
            tu.forEach(function (t) {
                var thu = dong ? dong + ' ' + t : t;
                if (dong && rongDong(thu) > gioiHan) { ra.push(dong); dong = t; } else dong = thu;
            });
            if (dong) ra.push(dong);
            return ra;
        }

        // Đếm ký tự trước để cấp đúng 1 mảng
        var tong = 0;
        ds.forEach(function (r) { tong += r[15].length; });
        tong = Math.min(tong, MAX_KY_TU);
        var ab = new ArrayBuffer(tong * 48), f = new Float32Array(ab), u = new Uint32Array(ab), n = 0;

        ds.forEach(function (r, i) {
            var px = r[0], py = r[1], ux = r[2], uy = r[3], vx = r[4], vy = r[5], wf = r[6] || 1;
            var ah = r[7], av = r[8], mt = r[9] === 1, buocDong = 1.6667 * (mt ? (r[10] || 1) : 1), gioiHan = r[11] / wf;
            var dong = [];
            r[15].split('\n').forEach(function (s) { dong = dong.concat(mt ? ngatDong(s, gioiHan) : [s]); });
            var soDong = dong.length, tongCao = (soDong - 1) * buocDong + 1;
            var dau = mt ? (av === 3 ? -1 : av === 2 ? -1 + tongCao / 2 : (soDong - 1) * buocDong)
                : (av === 0 ? 0 : av === 1 ? 0.3 : av === 2 ? -0.5 : -1);
            var minX = Infinity, maxX = -Infinity;
            dong.forEach(function (s, k) {
                var by = dau - k * buocDong, w = rongDong(s);
                var cx = ah === 0 ? 0 : ah === 1 ? -w / 2 : -w;
                minX = Math.min(minX, cx); maxX = Math.max(maxX, cx + w);
                for (var ch of s) {
                    var g = ch === ' ' ? null : tap.get(ch);
                    if (!g) { cx += cach; continue; }
                    if (n < tong) {
                        var lx = (cx + g.trai) * wf, ly = by + g.duoi, o = n * 12;
                        f[o] = px + ux * lx + vx * ly; f[o + 1] = py + uy * lx + vy * ly;
                        f[o + 2] = ux * g.rong * wf; f[o + 3] = uy * g.rong * wf;
                        f[o + 4] = vx * g.cao; f[o + 5] = vy * g.cao;
                        f[o + 6] = g.u0; f[o + 7] = g.vDuoi; f[o + 8] = g.u1; f[o + 9] = g.vTren;
                        u[o + 10] = r[12]; u[o + 11] = r[13];
                        n++;
                    }
                    cx += g.tien;
                }
            });
            if (!(minX < maxX)) { minX = 0; maxX = 0.1; }
            var y0 = dau - (soDong - 1) * buocDong - 0.35, y1 = dau + 1;
            var h = i * 6;
            d.hopChu[h] = px + ux * minX * wf + vx * y0; d.hopChu[h + 1] = py + uy * minX * wf + vy * y0;
            d.hopChu[h + 2] = ux * (maxX - minX) * wf; d.hopChu[h + 3] = uy * (maxX - minX) * wf;
            d.hopChu[h + 4] = vx * (y1 - y0); d.hopChu[h + 5] = vy * (y1 - y0);
            var dt = r[14], dsCuaDt = d.chuCuaDt.get(dt);
            if (dsCuaDt) dsCuaDt.push(i); else d.chuCuaDt.set(dt, [i]);
        });
        d.soKyTu = n;
        return { anh: atlas, duLieu: new Uint8Array(ab, 0, n * 48) };
    }

    // ---------------- Khung nhìn ----------------
    function doKichThuoc() {
        dpr = Math.min(window.devicePixelRatio || 1, 2);
        var r = vung.getBoundingClientRect();
        rongPx = Math.max(1, Math.round(r.width * dpr));
        caoPx = Math.max(1, Math.round(r.height * dpr));
        if (canvas.width !== rongPx || canvas.height !== caoPx) {
            canvas.width = rongPx; canvas.height = caoPx;
            phu.width = rongPx; phu.height = caoPx;
        }
    }

    // Vừa khung: bỏ các đối tượng lạc rất xa (hay gặp: vài nét rác cách bản vẽ hàng km) bằng phân vị 0,5% – 99,5%
    function khungVua() {
        var k = du.j.khung;
        if (du.soDt < 50) return k;
        var buoc = Math.max(1, Math.floor(du.soDt / 20000)), xs = [], ys = [];
        for (var i = 0; i < du.soDt; i += buoc) {
            var o = i * DT;
            if (du.lopAn[du.dtU[o + 3]]) continue; // layer đang tắt không tính vào khung nhìn ban đầu
            xs.push((du.dtF[o + 8] + du.dtF[o + 10]) / 2); ys.push((du.dtF[o + 9] + du.dtF[o + 11]) / 2);
        }
        if (xs.length < 50) return k;
        xs.sort(function (a, b) { return a - b; }); ys.sort(function (a, b) { return a - b; });
        // Lõi = 10%–90% tâm đối tượng; nới ra hai phía chừng nào khoảng hở giữa 2 tâm liền nhau ≤ nửa bề rộng lõi
        // (lấy trục rộng hơn cho cả hai trục: bản vẽ nhiều mặt bằng xếp dọc có lõi Y hẹp, ngưỡng riêng sẽ bỏ oan).
        // Cắt theo phân vị cố định bỏ oan khung tên / mặt bằng phụ ở mép; cắt theo khoảng hở chỉ bỏ thứ lạc thật xa.
        var loi = function (a) { return [Math.floor(a.length * 0.1), Math.min(a.length - 1, Math.floor(a.length * 0.9))]; };
        var lx = loi(xs), ly = loi(ys);
        var hoMax = Math.max(xs[lx[1]] - xs[lx[0]], ys[ly[1]] - ys[ly[0]]) * 0.5 + 1e-6;
        var vung = function (a, l) {
            var i0 = l[0], i1 = l[1];
            while (i0 > 0 && a[i0] - a[i0 - 1] <= hoMax) i0--;
            while (i1 < a.length - 1 && a[i1 + 1] - a[i1] <= hoMax) i1++;
            return [a[i0], a[i1]];
        };
        var vx = vung(xs, lx), vy = vung(ys, ly), x0 = vx[0], x1 = vx[1], y0 = vy[0], y1 = vy[1];
        // Lấy trọn khung của các đối tượng có tâm trong vùng phân vị: chỉ lấy tâm thì khung tên / vòng trục ở mép bị cắt nửa
        var a = [Infinity, Infinity, -Infinity, -Infinity];
        for (var j = 0; j < du.soDt; j++) {
            var p = j * DT;
            if (du.lopAn[du.dtU[p + 3]]) continue;
            var cx = (du.dtF[p + 8] + du.dtF[p + 10]) / 2, cy = (du.dtF[p + 9] + du.dtF[p + 11]) / 2;
            if (cx < x0 || cx > x1 || cy < y0 || cy > y1) continue;
            a[0] = Math.min(a[0], du.dtF[p + 8]); a[1] = Math.min(a[1], du.dtF[p + 9]);
            a[2] = Math.max(a[2], du.dtF[p + 10]); a[3] = Math.max(a[3], du.dtF[p + 11]);
        }
        if (!(a[0] <= a[2] && a[1] <= a[3])) return k;
        var mx = (a[2] - a[0]) * 0.03 + 1e-6, my = (a[3] - a[1]) * 0.03 + 1e-6;
        return [a[0] - mx, a[1] - my, a[2] + mx, a[3] + my];
    }

    // Góc nhìn lưu trong file (agent ≥ 1.4.2): mở đúng chỗ AutoCAD mở. Bỏ qua nếu nằm ngoài bản vẽ hoặc quá nhỏ/quá to
    // so với phần nội dung (file lưu lúc đang phóng to một góc / đang ở chỗ trống) → về vừa khung như cũ.
    function khungMoFile() {
        var m = du.j.khungMo, k = du.j.khung;
        if (!m || m.length !== 4 || !(m[2] > m[0]) || !(m[3] > m[1])) return null;
        var v = khungVua(), cx = (m[0] + m[2]) / 2, cy = (m[1] + m[3]) / 2;
        if (cx < k[0] || cx > k[2] || cy < k[1] || cy > k[3]) return null;
        var ty = Math.max(m[2] - m[0], m[3] - m[1]) / Math.max(v[2] - v[0], v[3] - v[1], 1e-9);
        if (ty < 0.05 || ty > 20) return null;
        // khung mở phải chạm phần nội dung chính
        if (m[2] < v[0] || m[0] > v[2] || m[3] < v[1] || m[1] > v[3]) return null;
        return m;
    }

    function vuaKhung(k) {
        doKichThuoc();
        k = k || khungVua();
        var w = Math.max(k[2] - k[0], 1e-9), h = Math.max(k[3] - k[1], 1e-9);
        tam.x = (k[0] + k[2]) / 2; tam.y = (k[1] + k[3]) / 2;
        tl = Math.min(rongPx / w, caoPx / h) * 0.92;
        yeuCauVe();
    }

    function veThe(clientX, clientY) {
        var r = canvas.getBoundingClientRect();
        var mx = (clientX - r.left) * dpr, my = (clientY - r.top) * dpr;
        return { x: tam.x + (mx - rongPx / 2) / tl, y: tam.y - (my - caoPx / 2) / tl, px: mx, py: my };
    }
    function raManHinh(x, y) { return { x: (x - tam.x) * tl + rongPx / 2, y: caoPx / 2 - (y - tam.y) * tl }; }

    function yeuCauVe() {
        if (henVe) return;
        henVe = requestAnimationFrame(function () { henVe = 0; ve(); });
    }

    function datUniform(c, toMau) {
        var m = NEN[nen];
        gl.useProgram(c.p);
        gl.uniform2f(c.u.u_tam, tam.x, tam.y);
        gl.uniform2f(c.u.u_tl, 2 * tl / rongPx, 2 * tl / caoPx);
        gl.uniform4fv(c.u.u_net, m.net);
        if (c.u.u_to) gl.uniform1i(c.u.u_to, toMau ? 1 : 0);
        if (c.u.u_mauTo) gl.uniform4fv(c.u.u_mauTo, m.chon);
        if (c.u.u_nua) gl.uniform2f(c.u.u_nua, rongPx / 2, caoPx / 2);
        gl.activeTexture(gl.TEXTURE0);
        gl.bindTexture(gl.TEXTURE_2D, du.gpu.texLop);
        gl.uniform1i(c.u.u_lop, 0);
    }

    function ve() {
        if (!gl || !du || !du.gpu || vung.hidden) return;
        doKichThuoc();
        var m = NEN[nen], g = du.gpu;
        gl.viewport(0, 0, rongPx, caoPx);
        gl.clearColor(m.nen[0], m.nen[1], m.nen[2], 1);
        gl.clear(gl.COLOR_BUFFER_BIT);
        gl.disable(gl.DEPTH_TEST);
        if (du.soTam) { datUniform(ct.tam, false); gl.bindVertexArray(g.vaoTam); gl.drawArraysInstanced(gl.TRIANGLES, 0, 3, du.soTam); }
        if (du.soDoan) { datUniform(ct.doan, false); gl.bindVertexArray(g.vaoDoan); gl.drawArraysInstanced(gl.LINES, 0, 2, du.soDoan); }
        if (du.soKyTu) {
            gl.enable(gl.BLEND);
            gl.blendFunc(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
            datUniform(ct.chu, false);
            gl.activeTexture(gl.TEXTURE1);
            gl.bindTexture(gl.TEXTURE_2D, g.texChu);
            gl.uniform1i(ct.chu.u.u_anh, 1);
            gl.bindVertexArray(g.vaoChu);
            gl.drawArraysInstanced(gl.TRIANGLES, 0, 6, du.soKyTu);
            gl.disable(gl.BLEND);
        }
        if (g.soToTam) { datUniform(ct.tam, true); gl.bindVertexArray(g.vaoToTam); gl.drawArraysInstanced(gl.TRIANGLES, 0, 3, g.soToTam); }
        if (g.soToDoan) { datUniform(ct.doan, true); gl.bindVertexArray(g.vaoToDoan); gl.drawArraysInstanced(gl.LINES, 0, 2, g.soToDoan); }
        gl.bindVertexArray(null);
        vePhu();
    }

    // Lớp phủ 2D: khung đối tượng đang chọn, đường đo, điểm bắt
    function vePhu() {
        var c = ctxPhu, m = NEN[nen];
        c.clearRect(0, 0, phu.width, phu.height);
        c.lineWidth = Math.max(1, dpr);
        if (chon >= 0) {
            var o = chon * DT, a = raManHinh(du.dtF[o + 8], du.dtF[o + 9]), b = raManHinh(du.dtF[o + 10], du.dtF[o + 11]);
            c.strokeStyle = m.phu; c.setLineDash([5 * dpr, 4 * dpr]);
            c.strokeRect(Math.min(a.x, b.x) - 3, Math.min(a.y, b.y) - 3, Math.abs(b.x - a.x) + 6, Math.abs(b.y - a.y) + 6);
            c.setLineDash([]);
        }
        if (cheDo === 'do') {
            var cuoi = doB || (doA && chuotTg);
            if (doA && cuoi) {
                var p = raManHinh(doA.x, doA.y), q = raManHinh(cuoi.x, cuoi.y);
                c.strokeStyle = '#00b4ff'; c.lineWidth = 2 * dpr;
                c.beginPath(); c.moveTo(p.x, p.y); c.lineTo(q.x, q.y); c.stroke();
                var dx = cuoi.x - doA.x, dy = cuoi.y - doA.y;
                c.font = (13 * dpr) + 'px Segoe UI, Arial, sans-serif';
                var chu = so(Math.sqrt(dx * dx + dy * dy), 3);
                var tx = (p.x + q.x) / 2 + 8 * dpr, ty = (p.y + q.y) / 2 - 8 * dpr, w = c.measureText(chu).width;
                c.fillStyle = 'rgba(0,0,0,.72)'; c.fillRect(tx - 4 * dpr, ty - 14 * dpr, w + 8 * dpr, 19 * dpr);
                c.fillStyle = '#fff'; c.fillText(chu, tx, ty);
            }
            [doA, doB].forEach(function (d) { if (d) { var s = raManHinh(d.x, d.y); c.fillStyle = '#00b4ff'; c.fillRect(s.x - 3 * dpr, s.y - 3 * dpr, 6 * dpr, 6 * dpr); } });
            if (diemBat) {
                var s = raManHinh(diemBat.x, diemBat.y), r = 6 * dpr;
                c.strokeStyle = '#00e676'; c.lineWidth = 2 * dpr;
                c.strokeRect(s.x - r, s.y - r, 2 * r, 2 * r);
            }
        }
    }

    // ---------------- Lưới không gian để chọn / bắt điểm ----------------
    var LUOI = 256;
    function dungLuoi() {
        if (du.luoi) return du.luoi;
        var k = du.j.khung, w = (k[2] - k[0]) / LUOI || 1, h = (k[3] - k[1]) / LUOI || 1;
        var dem = new Uint32Array(LUOI * LUOI + 1), lon = [];
        function o(i) {
            var b = i * DT, f = du.dtF;
            var c0 = Math.max(0, Math.min(LUOI - 1, Math.floor((f[b + 8] - k[0]) / w))), c1 = Math.max(0, Math.min(LUOI - 1, Math.floor((f[b + 10] - k[0]) / w)));
            var r0 = Math.max(0, Math.min(LUOI - 1, Math.floor((f[b + 9] - k[1]) / h))), r1 = Math.max(0, Math.min(LUOI - 1, Math.floor((f[b + 11] - k[1]) / h)));
            return [c0, c1, r0, r1];
        }
        var i, c, r, oo;
        for (i = 0; i < du.soDt; i++) {
            oo = o(i);
            if ((oo[1] - oo[0] + 1) * (oo[3] - oo[2] + 1) > 256) { lon.push(i); continue; }
            for (r = oo[2]; r <= oo[3]; r++) for (c = oo[0]; c <= oo[1]; c++) dem[r * LUOI + c + 1]++;
        }
        for (i = 1; i <= LUOI * LUOI; i++) dem[i] += dem[i - 1];
        var ds = new Uint32Array(dem[LUOI * LUOI]), vt = dem.slice(0, LUOI * LUOI);
        for (i = 0; i < du.soDt; i++) {
            oo = o(i);
            if ((oo[1] - oo[0] + 1) * (oo[3] - oo[2] + 1) > 256) continue;
            for (r = oo[2]; r <= oo[3]; r++) for (c = oo[0]; c <= oo[1]; c++) ds[vt[r * LUOI + c]++] = i;
        }
        du.luoi = { dem: dem, ds: ds, lon: lon, w: w, h: h, dau: new Uint32Array(du.soDt), lan: 0 };
        return du.luoi;
    }

    // Đối tượng có khung giao vùng (x ± tol, y ± tol)
    function ungVien(x, y, tol, moi) {
        var L = dungLuoi(), k = du.j.khung, f = du.dtF;
        L.lan++;
        if (L.lan === 0xFFFFFFFF) { L.dau.fill(0); L.lan = 1; }
        function xet(i) {
            if (L.dau[i] === L.lan) return;
            L.dau[i] = L.lan;
            var b = i * DT;
            if (x + tol < f[b + 8] || x - tol > f[b + 10] || y + tol < f[b + 9] || y - tol > f[b + 11]) return;
            moi(i);
        }
        L.lon.forEach(xet);
        var c0 = Math.max(0, Math.floor((x - tol - k[0]) / L.w)), c1 = Math.min(LUOI - 1, Math.floor((x + tol - k[0]) / L.w));
        var r0 = Math.max(0, Math.floor((y - tol - k[1]) / L.h)), r1 = Math.min(LUOI - 1, Math.floor((y + tol - k[1]) / L.h));
        for (var r = r0; r <= r1; r++)
            for (var c = c0; c <= c1; c++) {
                var o = r * LUOI + c;
                for (var t = L.dem[o]; t < L.dem[o + 1]; t++) xet(L.ds[t]);
            }
    }

    function kcDoan(px, py, x1, y1, x2, y2) {
        var dx = x2 - x1, dy = y2 - y1, l = dx * dx + dy * dy, t = l > 0 ? ((px - x1) * dx + (py - y1) * dy) / l : 0;
        t = t < 0 ? 0 : t > 1 ? 1 : t;
        var ex = x1 + dx * t - px, ey = y1 + dy * t - py;
        return Math.sqrt(ex * ex + ey * ey);
    }
    function trongTamGiac(px, py, f, o) {
        var ax = f[o], ay = f[o + 1], bx = f[o + 2], by = f[o + 3], cx = f[o + 4], cy = f[o + 5];
        var d1 = (px - bx) * (ay - by) - (ax - bx) * (py - by), d2 = (px - cx) * (by - cy) - (bx - cx) * (py - cy), d3 = (px - ax) * (cy - ay) - (cx - ax) * (py - ay);
        return !(((d1 < 0) || (d2 < 0) || (d3 < 0)) && ((d1 > 0) || (d2 > 0) || (d3 > 0)));
    }
    function trongHopChu(px, py, i) {
        var h = du.hopChu, o = i * 6, ox = px - h[o], oy = py - h[o + 1], ax = h[o + 2], ay = h[o + 3], bx = h[o + 4], by = h[o + 5];
        var det = ax * by - ay * bx;
        if (!det) return false;
        var s = (ox * by - oy * bx) / det, t = (ax * oy - ay * ox) / det;
        return s >= 0 && s <= 1 && t >= 0 && t <= 1;
    }

    function chonTai(x, y) {
        var tol = 6 * dpr / tl, tot = -1, kcTot = Infinity, dtTot = Infinity, dU = du.doanU, dF = du.doanF, an = du.lopAn;
        ungVien(x, y, tol, function (i) {
            var b = i * DT, kc = Infinity, k, o;
            var s0 = du.dtU[b + 4], sn = du.dtU[b + 5], t0 = du.dtU[b + 6], tn = du.dtU[b + 7];
            for (k = s0; k < s0 + sn && kc > 0; k++) {
                o = k * 6;
                if (an[dU[o + 5]]) continue;
                var d = kcDoan(x, y, dF[o], dF[o + 1], dF[o + 2], dF[o + 3]);
                if (d < kc) kc = d;
            }
            for (k = t0; k < t0 + tn && kc > 0; k++) {
                o = k * 8;
                if (!an[du.tamU[o + 7]] && trongTamGiac(x, y, du.tamF, o)) kc = 0;
            }
            var dsChu = du.chuCuaDt.get(i);
            if (dsChu && kc > 0) for (k = 0; k < dsChu.length; k++) {
                var r = du.j.chu[dsChu[k]];
                if (!an[r[13]] && trongHopChu(x, y, dsChu[k])) { kc = 0; break; }
            }
            if (kc > tol) return;
            var dt = (du.dtF[b + 10] - du.dtF[b + 8]) * (du.dtF[b + 11] - du.dtF[b + 9]);
            if (kc < kcTot - 1e-12 || (Math.abs(kc - kcTot) <= 1e-12 && dt < dtTot)) { tot = i; kcTot = kc; dtTot = dt; }
        });
        return tot;
    }

    // Bắt điểm đầu mút / trung điểm gần con trỏ nhất (trong 10 điểm ảnh)
    function batDiem(x, y) {
        var tol = 10 * dpr / tl, tot = null, kcTot = tol, dU = du.doanU, dF = du.doanF, an = du.lopAn, xet = 0;
        function thu(px, py) {
            var d = Math.sqrt((px - x) * (px - x) + (py - y) * (py - y));
            if (d < kcTot) { kcTot = d; tot = { x: px, y: py }; }
        }
        ungVien(x, y, tol, function (i) {
            var b = i * DT, s0 = du.dtU[b + 4], sn = du.dtU[b + 5];
            for (var k = s0; k < s0 + sn && xet < 300000; k++, xet++) {
                var o = k * 6;
                if (an[dU[o + 5]]) continue;
                var x1 = dF[o], y1 = dF[o + 1], x2 = dF[o + 2], y2 = dF[o + 3];
                if (kcDoan(x, y, x1, y1, x2, y2) > tol) continue;
                thu(x1, y1); thu(x2, y2); thu((x1 + x2) / 2, (y1 + y2) / 2);
            }
        });
        return tot;
    }

    // ---------------- Chọn đối tượng ----------------
    function datChon(i) {
        chon = i;
        var g = du.gpu;
        ['boToDoan', 'boToTam'].forEach(function (k) { if (g[k]) { gl.deleteBuffer(g[k]); g[k] = null; } });
        ['vaoToDoan', 'vaoToTam'].forEach(function (k) { if (g[k]) { gl.deleteVertexArray(g[k]); g[k] = null; } });
        g.soToDoan = g.soToTam = 0;
        if (i < 0) { bangTT.hidden = true; yeuCauVe(); return; }
        var b = i * DT, s0 = du.dtU[b + 4], sn = du.dtU[b + 5], t0 = du.dtU[b + 6], tn = du.dtU[b + 7];
        if (sn) {
            g.boToDoan = boGpu(new Uint8Array(du.buf, du.doanByte + s0 * 24, sn * 24));
            g.vaoToDoan = taoVao(g.boToDoan, TT_DOAN, 24); g.soToDoan = sn;
        }
        if (tn) {
            g.boToTam = boGpu(new Uint8Array(du.buf, du.tamByte + t0 * 32, tn * 32));
            g.vaoToTam = taoVao(g.boToTam, TT_TAM, 32); g.soToTam = tn;
        }
        hienThuocTinh(i);
        yeuCauVe();
    }

    function so(v, chuSo) {
        if (typeof v !== 'number' || !isFinite(v)) return '—';
        return v.toLocaleString('vi-VN', { maximumFractionDigits: chuSo == null ? 4 : chuSo });
    }

    function themDong(nhan, giaTri) {
        var tr = document.createElement('tr'), th = document.createElement('th'), td = document.createElement('td');
        th.textContent = nhan; td.textContent = giaTri;
        tr.appendChild(th); tr.appendChild(td); thanTT.appendChild(tr);
    }

    function hienThuocTinh(i) {
        var b = i * DT, loai = du.j.loai[du.dtU[b + 2]] || '?', lop = du.j.lop[du.dtU[b + 3]];
        var h = (du.dtU[b + 1] * 4294967296 + du.dtU[b]).toString(16).toUpperCase();
        thanTT.textContent = '';
        themDong('Loại', NHAN_LOAI[loai] ? NHAN_LOAI[loai] + ' · ' + loai : loai);
        themDong('Layer', lop ? lop.ten : '');
        themDong('Handle', h);
        var nhan = NHAN_TT[loai] || [];
        nhan.forEach(function (n, k) {
            var v = du.dtF[b + 12 + k];
            if (n === 'Kín') themDong(n, v ? 'Có' : 'Không');
            else if (n === 'Số đỉnh' || n === 'Bậc' || n === 'Số điểm điều khiển' || n === 'Số vòng biên') themDong(n, so(v, 0));
            else if (!(n === 'Diện tích' && !v)) themDong(n, so(v));
        });
        var ci = du.dtI[b + 16];
        if (ci >= 0) themDong(NHAN_CHUOI[loai] || 'Nội dung', du.j.chuoi[ci]);
        var dv = DON_VI[du.j.donVi];
        themDong('Khung', so(du.dtF[b + 10] - du.dtF[b + 8], 3) + ' × ' + so(du.dtF[b + 11] - du.dtF[b + 9], 3) + (dv ? ' ' + dv : ''));
        bangTT.hidden = false;
    }

    // ---------------- Layer ----------------
    function mauCss(m) {
        if ((m >>> 24) === 0) return nen === 'toi' ? '#fff' : '#000';
        return 'rgb(' + (m & 255) + ',' + ((m >>> 8) & 255) + ',' + ((m >>> 16) & 255) + ')';
    }

    function dungDsLop() {
        dsLopEl.textContent = '';
        var thuTu = du.j.lop.map(function (_, i) { return i; }).sort(function (a, b) {
            return du.j.lop[a].ten.localeCompare(du.j.lop[b].ten, 'vi', { numeric: true });
        });
        thuTu.forEach(function (i) {
            var l = du.j.lop[i], nhan = document.createElement('label'), o = document.createElement('input'), mau = document.createElement('span'), ten = document.createElement('span');
            nhan.className = 'tksd-cxn-dong-lop';
            nhan.dataset.ten = l.ten.toLowerCase();
            o.type = 'checkbox'; o.checked = !du.lopAn[i]; o.dataset.lop = i;
            mau.className = 'tksd-cxn-mau-lop'; mau.style.background = mauCss(l.mau);
            ten.textContent = l.ten;
            nhan.appendChild(o); nhan.appendChild(mau); nhan.appendChild(ten);
            dsLopEl.appendChild(nhan);
        });
    }

    dsLopEl.addEventListener('change', function (e) {
        var o = e.target;
        if (!du || !o.dataset || o.dataset.lop == null) return;
        du.lopAn[+o.dataset.lop] = !o.checked;
        capNhatTexLop();
        yeuCauVe();
    });
    locLop.addEventListener('input', function () {
        var q = locLop.value.trim().toLowerCase();
        Array.prototype.forEach.call(dsLopEl.children, function (n) { n.hidden = q && n.dataset.ten.indexOf(q) < 0; });
    });
    bangLop.addEventListener('click', function (e) {
        var nut = e.target.closest('[data-tat-ca]');
        if (!nut || !du) return;
        var bat = nut.dataset.tatCa === '1';
        Array.prototype.forEach.call(dsLopEl.children, function (n) {
            if (n.hidden) return; // chỉ các lớp đang lọc
            var o = n.querySelector('input');
            o.checked = bat;
            du.lopAn[+o.dataset.lop] = !bat;
        });
        capNhatTexLop();
        yeuCauVe();
    });

    // ---------------- Tìm chữ ----------------
    var henTim = 0;
    function tim() {
        kqTim.textContent = '';
        var q = oTim.value.trim().toLowerCase();
        if (!du || q.length < 1) return;
        var ds = du.j.chu || [], soKq = 0;
        if (!du.chuThuong) du.chuThuong = ds.map(function (r) { return r[15].toLowerCase(); });
        for (var i = 0; i < ds.length && soKq < 200; i++) {
            if (du.chuThuong[i].indexOf(q) < 0) continue;
            var nut = document.createElement('button');
            nut.type = 'button'; nut.className = 'tksd-cxn-kq'; nut.dataset.chu = i;
            nut.textContent = ds[i][15].replace(/\n/g, ' ').slice(0, 120);
            kqTim.appendChild(nut);
            soKq++;
        }
        if (!soKq) { var p = document.createElement('div'); p.className = 'tksd-cxn-trong'; p.textContent = 'Không thấy chữ nào khớp.'; kqTim.appendChild(p); }
        else if (soKq >= 200) { var p2 = document.createElement('div'); p2.className = 'tksd-cxn-trong'; p2.textContent = 'Hiện 200 kết quả đầu — gõ cụ thể hơn.'; kqTim.appendChild(p2); }
    }
    oTim.addEventListener('input', function () { clearTimeout(henTim); henTim = setTimeout(tim, 200); });
    kqTim.addEventListener('click', function (e) {
        var nut = e.target.closest('[data-chu]');
        if (!nut || !du) return;
        var i = +nut.dataset.chu, h = du.hopChu, o = i * 6;
        var xs = [h[o], h[o] + h[o + 2], h[o] + h[o + 4], h[o] + h[o + 2] + h[o + 4]];
        var ys = [h[o + 1], h[o + 1] + h[o + 3], h[o + 1] + h[o + 5], h[o + 1] + h[o + 3] + h[o + 5]];
        var x0 = Math.min.apply(null, xs), x1 = Math.max.apply(null, xs), y0 = Math.min.apply(null, ys), y1 = Math.max.apply(null, ys);
        var le = Math.max(x1 - x0, y1 - y0) * 4;
        vuaKhung([x0 - le, y0 - le, x1 + le, y1 + le]);
        datChon(du.j.chu[i][14]);
    });

    // ---------------- Công cụ ----------------
    function datCheDo(c) {
        cheDo = c;
        doA = doB = diemBat = null;
        oDo.hidden = true;
        vung.classList.toggle('dang-do', c === 'do');
        vung.querySelectorAll('[data-cxn="chon"],[data-cxn="do"]').forEach(function (n) { n.classList.toggle('active', n.dataset.cxn === c); });
        yeuCauVe();
    }
    function bat(bang, nut) {
        var hien = bang.hidden;
        [bangLop, bangTim].forEach(function (b) { b.hidden = true; });
        vung.querySelectorAll('[data-cxn="lop"],[data-cxn="tim"]').forEach(function (n) { n.classList.remove('active'); });
        bang.hidden = !hien;
        if (nut) nut.classList.toggle('active', hien);
        if (hien && bang === bangTim) oTim.focus();
    }

    vung.addEventListener('click', function (e) {
        var nut = e.target.closest('[data-cxn]');
        if (!nut || !du) return;
        switch (nut.dataset.cxn) {
            case 'vua': vuaKhung(); break;
            case 'chon': datCheDo('chon'); break;
            case 'do': datCheDo(cheDo === 'do' ? 'chon' : 'do'); break;
            case 'lop': bat(bangLop, nut); break;
            case 'tim': bat(bangTim, nut); break;
            case 'nen':
                nen = nen === 'toi' ? 'sang' : 'toi';
                try { localStorage.setItem('eform-cad-nen', nen); } catch (er) { }
                vung.classList.toggle('nen-sang', nen === 'sang');
                dungDsLop();
                yeuCauVe();
                break;
            case 'dong-tt': datChon(-1); break;
            case 'cu': if (typeof api.khiChuyenBoXemCu === 'function') api.khiChuyenBoXemCu(); break;
        }
    });

    // ---------------- Chuột ----------------
    var giu = null, lanGiuaTruoc = 0;
    canvas.addEventListener('pointerdown', function (e) {
        if (!du) return;
        if (e.button === 1) {
            e.preventDefault();
            if (Date.now() - lanGiuaTruoc < 350) { vuaKhung(); lanGiuaTruoc = 0; return; }
            lanGiuaTruoc = Date.now();
        }
        canvas.setPointerCapture(e.pointerId);
        giu = { x: e.clientX, y: e.clientY, tx: tam.x, ty: tam.y, nut: e.button, keo: false };
    });
    canvas.addEventListener('pointermove', function (e) {
        if (!du) return;
        if (giu) {
            var dx = e.clientX - giu.x, dy = e.clientY - giu.y;
            if (!giu.keo && (giu.nut !== 0 || dx * dx + dy * dy > 16)) giu.keo = true;
            if (giu.keo) {
                tam.x = giu.tx - dx * dpr / tl;
                tam.y = giu.ty + dy * dpr / tl;
                canvas.style.cursor = 'grabbing';
                yeuCauVe();
                return;
            }
        }
        var w = veThe(e.clientX, e.clientY);
        oToaDo.textContent = 'X ' + so(w.x + du.j.goc[0], 3) + '  Y ' + so(w.y + du.j.goc[1], 3);
        if (cheDo === 'do') {
            diemBat = batDiem(w.x, w.y);
            chuotTg = diemBat || { x: w.x, y: w.y };
            yeuCauVe();
        }
    });
    function thaChuot(e) {
        if (!giu) return;
        var g = giu;
        giu = null;
        canvas.style.cursor = '';
        if (g.keo || g.nut !== 0 || e.type === 'pointercancel') return;
        var w = veThe(e.clientX, e.clientY);
        if (cheDo === 'chon') { datChon(chonTai(w.x, w.y)); return; }
        var p = batDiem(w.x, w.y) || { x: w.x, y: w.y };
        if (!doA || doB) { doA = p; doB = null; oDo.hidden = true; }
        else {
            doB = p;
            var dx = doB.x - doA.x, dy = doB.y - doA.y, goc = Math.atan2(dy, dx) * 180 / Math.PI;
            if (goc < 0) goc += 360;
            var dv = DON_VI[du.j.donVi] ? ' ' + DON_VI[du.j.donVi] : '';
            oDo.textContent = 'Khoảng cách ' + so(Math.sqrt(dx * dx + dy * dy), 4) + dv + ' · ΔX ' + so(dx, 4) + ' · ΔY ' + so(dy, 4) + ' · Góc ' + so(goc, 2) + '°';
            oDo.hidden = false;
        }
        yeuCauVe();
    }
    canvas.addEventListener('pointerup', thaChuot);
    canvas.addEventListener('pointercancel', thaChuot);
    canvas.addEventListener('wheel', function (e) {
        if (!du) return;
        e.preventDefault();
        var dy = e.deltaMode === 1 ? e.deltaY * 33 : e.deltaMode === 2 ? e.deltaY * 400 : e.deltaY;
        var w = veThe(e.clientX, e.clientY), heSo = Math.pow(1.0015, -dy);
        tl = Math.min(1e8, Math.max(1e-9, tl * heSo));
        tam.x = w.x - (w.px - rongPx / 2) / tl;
        tam.y = w.y + (w.py - caoPx / 2) / tl;
        yeuCauVe();
    }, { passive: false });
    canvas.addEventListener('auxclick', function (e) { if (e.button === 1) e.preventDefault(); });

    document.addEventListener('keydown', function (e) {
        if (!du || vung.hidden) return;
        var dangGo = /^(INPUT|TEXTAREA|SELECT)$/.test((document.activeElement || {}).tagName || '');
        if ((e.ctrlKey || e.metaKey) && (e.key === 'f' || e.key === 'F')) { e.preventDefault(); if (bangTim.hidden) bat(bangTim, vung.querySelector('[data-cxn="tim"]')); else oTim.focus(); return; }
        if (dangGo) return;
        if (e.key === 'Escape') { if (cheDo === 'do' && (doA || doB)) { doA = doB = null; oDo.hidden = true; yeuCauVe(); } else datChon(-1); }
        else if (e.key === 'f' || e.key === 'F') vuaKhung();
        else if (e.key === 'm' || e.key === 'M') datCheDo(cheDo === 'do' ? 'chon' : 'do');
    });

    if (typeof ResizeObserver === 'function') new ResizeObserver(function () { if (du) yeuCauVe(); }).observe(vung);

    var baoTrangThai = function () { };

    // ---------------- API ----------------
    var api = {
        khiChuyenBoXemCu: null,
        datBaoTrangThai: function (fn) { baoTrangThai = fn || function () { }; },
        /** Nạp gói hình (ArrayBuffer từ agent /hinh). Trả { tomTat, canhBao }. Lỗi → throw. */
        nap: function (buf) {
            khoiTaoGl();
            var dMoi = docGoi(buf);
            api.dong();
            du = dMoi;
            vung.hidden = false;
            vung.classList.toggle('nen-sang', nen === 'sang');
            doKichThuoc();
            var g = du.gpu = { soToDoan: 0, soToTam: 0 };
            if (du.soDoan) { g.boDoan = boGpu(new Uint8Array(buf, du.doanByte, du.soDoan * 24)); g.vaoDoan = taoVao(g.boDoan, TT_DOAN, 24); }
            if (du.soTam) { g.boTam = boGpu(new Uint8Array(buf, du.tamByte, du.soTam * 32)); g.vaoTam = taoVao(g.boTam, TT_TAM, 32); }
            var chu = dungChu(du);
            if (chu && du.soKyTu) {
                g.boChu = boGpu(chu.duLieu); g.vaoChu = taoVao(g.boChu, TT_CHU, 48);
                g.texChu = gl.createTexture();
                gl.bindTexture(gl.TEXTURE_2D, g.texChu);
                gl.pixelStorei(gl.UNPACK_ALIGNMENT, 4);
                gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, chu.anh);
                gl.generateMipmap(gl.TEXTURE_2D);
                gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
                gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
            }
            capNhatTexLop();
            dungDsLop();
            locLop.value = ''; oTim.value = ''; kqTim.textContent = '';
            [bangLop, bangTim, bangTT].forEach(function (b) { b.hidden = true; });
            vung.querySelectorAll('[data-cxn="lop"],[data-cxn="tim"]').forEach(function (n) { n.classList.remove('active'); });
            datCheDo('chon');
            vuaKhung(khungMoFile());

            var dv = DON_VI[du.j.donVi];
            var tomTat = so(du.soDt, 0) + ' đối tượng · ' + so(du.soDoan, 0) + ' nét · ' + so((du.j.chu || []).length, 0) + ' chữ · ' + so(du.j.lop.length, 0) + ' layer' + (dv ? ' · đơn vị ' + dv : '');
            var canhBao = [];
            if (du.j.vuotGioiHan) canhBao.push('bản vẽ quá lớn, đã bỏ bớt phần vượt giới hạn');
            else if (du.j.vuotLopTat) canhBao.push('một phần layer đang tắt quá lớn nên không nạp, bật lên sẽ thiếu');
            var thieu = Object.keys(du.j.thieu || {});
            if (thieu.length) canhBao.push('chưa vẽ: ' + thieu.map(function (k) { return k + ' ×' + du.j.thieu[k]; }).join(', '));
            if (du.j.soLoi) canhBao.push(du.j.soLoi + ' đối tượng lỗi bị bỏ qua');
            oThongKe.textContent = tomTat + (canhBao.length ? ' · ⚠ ' + canhBao.join('; ') : '');
            return { tomTat: tomTat, canhBao: canhBao.join('; ') };
        },
        /** Đóng bản vẽ: trả bộ nhớ GPU, ẩn vùng xem. */
        dong: function () {
            giaiPhongGpu();
            du = null;
            chon = -1;
            doA = doB = diemBat = null;
            vung.hidden = true;
        },
        dangMo: function () { return !!du; }
    };
    window.CadXemNhanh = api;
})();
