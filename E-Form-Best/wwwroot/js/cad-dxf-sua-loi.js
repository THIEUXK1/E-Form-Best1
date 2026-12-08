// Sửa các lỗi của bộ ghi DXF trong thư viện xem CAD (wwwroot/cad-viewer, database.dxfOut) trước khi gửi lên máy chủ
// cho ODA File Converter đổi sang DWG. Sửa trên chữ DXF (không vá thư viện) để nâng cấp thư viện không mất bản sửa,
// và chạy thử được bằng node trên file mẫu. Lỗi nào phải sửa lúc ĐỌC (dữ liệu mất ngay khi mở) thì vá trong thư viện:
// DIMENSION thẳng/xoay — xem ghi chú "vá" trong memory/cad-viewer, chunk-XRNTQIIA.js.
// Lỗi đã thấy (kiểm 08/12/2026 bằng ODA 27.10 + AutoCAD 2023, so với DXFOUT của AutoCAD):
//  1. Biến header chuỗi rỗng ($UCSBASE, $UCSNAME…) ghi "9/$TEN" mà không có cặp giá trị → ODA "Invalid group code".
//  2. WIPEOUT ghi y như IMAGE: subclass AcDbRasterImage, thiếu 340, đa giác cắt không khép kín → ODA bỏ vị trí/kích thước.
//  3. TABLE (UCS, STYLE, DIMSTYLE, VPORT…) mang handle cố định của thư viện, trùng handle đối tượng trong OBJECTS
//     (bản vẽ đọc từ DXF) → ODA crash (access violation) khi audit. Cấp handle mới cho TABLE trùng.
//  4. ACAD_PLOTSTYLENAME ghi thành DICTIONARY thường (mất ACDBDICTIONARYWDFLT) → ODA dồn mọi đối tượng sang $AUDIT-BAD-LAYER.
//  5. Đối tượng biên của HATCH liên kết thiếu reactor trỏ về HATCH → ODA cắt liên kết biên.
//
// Bộ nhớ: bản vẽ lớn ra DXF vài trăm MB (~80 triệu dòng) → KHÔNG tách cả file thành mảng cặp (tràn bộ nhớ trình duyệt,
// gặp 08/12/2026 với file DWG 40 MB). Đầu vào là mảng ĐOẠN (dxfOut format "parts", mỗi đoạn chứa trọn bản ghi) hoặc 1 chuỗi;
// quét mã nhóm theo ký tự không tạo chuỗi, chỉ tách cặp cho bản ghi cần đọc/sửa; bản ghi không đổi giữ nguyên lát cắt.
(function (goc) {
    'use strict';

    // Duyệt bản ghi của 1 đoạn: goi(viTriDau, viTriCuoi) — bản ghi bắt đầu ở cặp mã 0, kết thúc trước cặp mã 0 kế tiếp
    function duyetBanGhi(p, goi) {
        var n = p.length, pos = 0, dau = -1;
        while (pos < n) {
            var e1 = p.indexOf('\n', pos);
            if (e1 < 0) break;
            var k = pos;
            while (p.charCodeAt(k) === 32) k++;
            var laMa0 = p.charCodeAt(k) === 48 && (k + 1 === e1 || p.charCodeAt(k + 1) === 13 || p.charCodeAt(k + 1) === 32);
            if (laMa0) { if (dau >= 0) goi(dau, pos); dau = pos; }
            else if (dau < 0) dau = pos; // đầu đoạn không phải mã 0 (không xảy ra với dxfOut) → coi như bản ghi
            var e2 = p.indexOf('\n', e1 + 1);
            pos = e2 < 0 ? n : e2 + 1;
        }
        if (dau >= 0) goi(dau, n);
    }

    // Tách 1 bản ghi thành mảng cặp [mã, giá trị] (giá trị giữ nguyên, bỏ \r)
    function tachCap(chu) {
        var dong = chu.split('\n'), cap = [];
        for (var i = 0; i + 1 < dong.length; i += 2) cap.push([dong[i].trim(), dong[i + 1].replace(/\r$/, '')]);
        return cap;
    }
    function ghepCap(cap) {
        var ra = new Array(cap.length * 2);
        for (var i = 0; i < cap.length; i++) { ra[2 * i] = cap[i][0]; ra[2 * i + 1] = cap[i][1]; }
        return ra.join('\n') + '\n';
    }

    // Giá trị mã 0 (loại bản ghi) và handle (mã 5, DIMSTYLE mã 105) trong vài cặp đầu — không tách cả bản ghi
    function docDau(p, a, b) {
        var loai = '', handle = '', pos = a, soCap = 0;
        while (pos < b && soCap < 5) {
            var e1 = p.indexOf('\n', pos); if (e1 < 0 || e1 >= b) break;
            var e2 = p.indexOf('\n', e1 + 1); if (e2 < 0 || e2 > b) e2 = b;
            var ma = p.slice(pos, e1).trim(), gt = p.slice(e1 + 1, e2).trim();
            if (soCap === 0) { if (ma !== '0') return { loai: '', handle: '' }; loai = gt; }
            else if ((ma === '5' && loai !== 'DIMSTYLE') || (ma === '105' && loai === 'DIMSTYLE')) { handle = gt.toUpperCase(); break; }
            soCap++;
            pos = e2 + 1;
        }
        // Cả HEADER nằm trong bản ghi SECTION, mã 5 ở đó là giá trị $HANDSEED chứ không phải handle
        if (loai === 'SECTION') handle = '';
        return { loai: loai, handle: handle };
    }

    // 1. Header: biến không có cặp giá trị nào phía sau → bỏ biến (AutoCAD/ODA dùng giá trị mặc định); $HANDSEED nâng nếu cần
    function suaHeader(bg, handSeedMoi, thongKe) {
        var ra = [];
        for (var i = 0; i < bg.length; i++) {
            if (bg[i][0] === '9' && (i + 1 >= bg.length || bg[i + 1][0] === '9')) { thongKe.header++; continue; }
            ra.push(bg[i]);
            if (handSeedMoi && bg[i][0] === '9' && bg[i][1].trim() === '$HANDSEED' && i + 1 < bg.length
                && parseInt(bg[i + 1][1], 16) < handSeedMoi) {
                ra.push([bg[i + 1][0], handSeedMoi.toString(16).toUpperCase()]);
                i++;
            }
        }
        return ra;
    }

    // 2. WIPEOUT
    function suaWipeout(bg) {
        var ra = [], co340 = bg.some(function (c) { return c[0] === '340'; });
        var dinh = [], i91 = -1, loaiCat = null, mo290 = null;
        for (var i = 0; i < bg.length; i++) {
            var c = bg[i];
            if (c[0] === '100' && c[1].trim() === 'AcDbRasterImage') { ra.push(['100', 'AcDbWipeout']); continue; }
            if (c[0] === '290') { mo290 = c; continue; } // đưa về đúng chỗ (sau 283) bên dưới
            ra.push(c);
            if (c[0] === '23' && !co340 && i > 0 && bg[i - 1][0] === '13') ra.push(['340', '0']);
            if (c[0] === '283') { ra.push(mo290 || ['290', '0']); mo290 = 'da-ghi'; }
            if (c[0] === '71') loaiCat = c[1].trim();
            if (c[0] === '91') i91 = ra.length - 1;
            if (c[0] === '14') dinh.push([c[1], null]);
            if (c[0] === '24' && dinh.length) dinh[dinh.length - 1][1] = c[1];
        }
        if (mo290 && mo290 !== 'da-ghi') ra.push(mo290);
        // Đa giác cắt (71=2): AutoCAD lặp lại đỉnh đầu ở cuối để khép kín
        if (loaiCat === '2' && i91 >= 0 && dinh.length >= 3) {
            var dau = dinh[0], cuoi = dinh[dinh.length - 1];
            if (parseFloat(dau[0]) !== parseFloat(cuoi[0]) || parseFloat(dau[1]) !== parseFloat(cuoi[1])) {
                var viTri = -1;
                for (var k = ra.length - 1; k >= 0; k--) if (ra[k][0] === '24') { viTri = k; break; }
                if (viTri >= 0) {
                    ra.splice(viTri + 1, 0, ['14', dau[0]], ['24', dau[1]]);
                    ra[i91] = ['91', String(dinh.length + 1)];
                }
            }
        }
        return ra;
    }

    // 5. Gắn reactor trỏ về HATCH vào đối tượng biên
    function ganReactor(bg, hatch) {
        var moKhoi = -1, dongKhoi = -1;
        for (var i = 0; i < bg.length; i++) {
            if (bg[i][0] === '102' && bg[i][1].trim() === '{ACAD_REACTORS') moKhoi = i;
            else if (moKhoi >= 0 && dongKhoi < 0 && bg[i][0] === '102' && bg[i][1].trim() === '}') dongKhoi = i;
        }
        if (moKhoi >= 0 && dongKhoi > moKhoi) {
            for (var j = moKhoi + 1; j < dongKhoi; j++) if (bg[j][0] === '330' && bg[j][1].trim().toUpperCase() === hatch) return null;
            return bg.slice(0, dongKhoi).concat([['330', hatch]], bg.slice(dongKhoi));
        }
        var loai = bg[0][1].trim(), ma = loai === 'DIMSTYLE' ? '105' : '5', i5 = -1;
        for (var k = 1; k < bg.length; k++) if (bg[k][0] === ma) { i5 = k; break; }
        if (i5 < 0) return null;
        // AutoCAD đặt khối reactor ngay sau handle, trước {ACAD_XDICTIONARY và 330 chủ sở hữu
        return bg.slice(0, i5 + 1).concat([['102', '{ACAD_REACTORS'], ['330', hatch], ['102', '}']], bg.slice(i5 + 1));
    }

    function suaDxf(dauVao) {
        var laChuoi = typeof dauVao === 'string';
        var phan = laChuoi ? [dauVao] : dauVao;
        var thongKe = { header: 0, wipeout: 0, handleTrung: 0, plotStyle: 0, reactorHatch: 0 };

        // ---- Lượt 1: thu thông tin toàn bản vẽ ----
        var bangHandle = {};      // handle của TABLE → số lần xuất hiện ở mọi bản ghi
        var dsBang = [];          // [thứ tự bản ghi, handle] của các TABLE
        var lonNhat = 0, dichPlot = null;
        var bienHatch = {};       // handle đối tượng biên → [handle HATCH]
        var thuTu = 0;
        phan.forEach(function (p) {
            duyetBanGhi(p, function (a, b) {
                var d = docDau(p, a, b), so = thuTu++;
                if (d.handle) {
                    var gt = parseInt(d.handle, 16);
                    if (gt > lonNhat) lonNhat = gt;
                    if (d.loai === 'TABLE') { dsBang.push([so, d.handle]); bangHandle[d.handle] = (bangHandle[d.handle] || 0) + 1; }
                    else if (bangHandle[d.handle]) bangHandle[d.handle]++;
                }
                if (d.loai === 'DICTIONARY' && !dichPlot) {
                    var bg = tachCap(p.slice(a, b));
                    for (var i = 0; i + 1 < bg.length; i++) {
                        if (bg[i][0] === '3' && bg[i][1].trim() === 'ACAD_PLOTSTYLENAME' && /^35[05]$/.test(bg[i + 1][0])) dichPlot = bg[i + 1][1].trim().toUpperCase();
                    }
                } else if (d.loai === 'HATCH' && d.handle) {
                    var h = tachCap(p.slice(a, b));
                    for (var j = 0; j < h.length; j++) {
                        if (h[j][0] !== '97') continue;
                        var n = parseInt(h[j][1], 10) || 0;
                        for (var m = 1; m <= n && j + m < h.length && h[j + m][0] === '330'; m++) {
                            var bien = h[j + m][1].trim().toUpperCase();
                            (bienHatch[bien] || (bienHatch[bien] = [])).push(d.handle);
                        }
                    }
                }
            });
        });

        // 3. TABLE trùng handle → handle mới lớn hơn mọi handle (TABLE đứng trước trong file giữ handle nếu chỉ trùng nhau)
        var doiBang = {}, tiep = lonNhat + 1;
        dsBang.forEach(function (x) {
            if (bangHandle[x[1]] < 2) return;
            bangHandle[x[1]]--;
            doiBang[x[0]] = { cu: x[1], moi: (tiep++).toString(16).toUpperCase() };
            thongKe.handleTrung++;
        });
        var handSeedMoi = thongKe.handleTrung ? tiep : 0;

        // ---- Lượt 2: ghi lại, bản ghi không đổi giữ nguyên lát cắt ----
        var ra = [], thuTu2 = 0, dangBang = null, daSuaPlot = false;
        phan.forEach(function (p) {
            var tu = 0; // đầu đoạn chưa chép
            duyetBanGhi(p, function (a, b) {
                var so = thuTu2++, d = docDau(p, a, b), bg = null, doi = false;
                function lay() { return bg || (bg = tachCap(p.slice(a, b))); }

                if (d.loai === 'ENDTAB') dangBang = null;
                if (d.loai === 'SECTION') {
                    var c = lay();
                    if (c.some(function (x) { return x[0] === '2' && x[1].trim() === 'HEADER'; })) {
                        var truoc = thongKe.header;
                        bg = suaHeader(c, handSeedMoi, thongKe);
                        doi = thongKe.header !== truoc || !!handSeedMoi;
                    }
                }
                if (doiBang[so]) {
                    var x = doiBang[so], c2 = lay(), ma = d.loai === 'DIMSTYLE' ? '105' : '5';
                    for (var i = 1; i < c2.length; i++) if (c2[i][0] === ma) { c2[i] = [ma, x.moi]; break; }
                    dangBang = x; doi = true;
                } else if (dangBang && d.loai !== 'TABLE') {
                    // Bản ghi con nằm sau TABLE tới ENDTAB: chủ (330) trỏ về handle bảng
                    var c3 = lay(), co = false;
                    for (var j = 0; j < c3.length; j++) if (c3[j][0] === '330' && c3[j][1].trim().toUpperCase() === dangBang.cu) { c3[j] = ['330', dangBang.moi]; co = true; }
                    if (co) doi = true;
                }
                if (d.loai === 'WIPEOUT') { bg = suaWipeout(lay()); thongKe.wipeout++; doi = true; }
                if (d.loai === 'DICTIONARY' && dichPlot && !daSuaPlot && d.handle === dichPlot) {
                    // 4. ACAD_PLOTSTYLENAME → ACDBDICTIONARYWDFLT, mục mặc định "Normal" (hoặc mục đầu)
                    var c4 = lay(), macDinh = null;
                    for (var k = 0; k + 1 < c4.length; k++) {
                        if (c4[k][0] === '3' && /^35[05]$/.test(c4[k + 1][0]) && (!macDinh || c4[k][1].trim() === 'Normal')) macDinh = c4[k + 1][1].trim();
                    }
                    if (macDinh) {
                        bg = [['0', 'ACDBDICTIONARYWDFLT']].concat(c4.slice(1), [['100', 'AcDbDictionaryWithDefault'], ['340', macDinh]]);
                        thongKe.plotStyle = 1; daSuaPlot = true; doi = true;
                    }
                }
                if (d.handle && bienHatch[d.handle]) {
                    bienHatch[d.handle].forEach(function (hatch) {
                        var moi = ganReactor(lay(), hatch);
                        if (moi) { bg = moi; thongKe.reactorHatch++; doi = true; }
                    });
                }

                if (!doi) return;
                if (a > tu) ra.push(p.slice(tu, a));
                ra.push(ghepCap(bg));
                tu = b;
            });
            if (tu === 0) ra.push(p);
            else if (tu < p.length) ra.push(p.slice(tu));
        });

        var kq = { phan: ra, thongKe: thongKe };
        if (laChuoi) kq.dxf = ra.join('');
        return kq;
    }

    // ---- Lưu kiểu "chỉ ghi phần đã sửa" (08/12/2026) ----
    // Ghi lại cả bản vẽ bằng thư viện làm hỏng đối tượng người dùng không đụng tới (ATTRIB mất căn dọc, MTEXT mất màu nền,
    // HATCH mất điểm seed...). Nên giữ nguyên văn bản DXF gốc (ODA đổi từ file gốc lúc mở), chỉ thay/xoá/chèn bản ghi của
    // đối tượng đã sửa. Quét theo BYTE trên Blob: đoạn không đổi là Blob.slice (không chép, không vào bộ nhớ JS),
    // DXF vài trăm MB vẫn nhẹ.
    //   goc      : Blob DXF gốc
    //   doiTuong : { handle: chữ DXF bản ghi } — CadXem.xuatDoiTuong(handle đã theo dõi), không có = đã xoá
    //   sua      : Set handle bị sửa/xoá;  them: Set handle được thêm (bộ xem còn nạp dần cũng phát "thêm" cho đối tượng
    //              có sẵn → handle đã có trong file gốc mà chỉ nằm trong "them" thì giữ bản gốc)
    var CUA_SO = 16 * 1024 * 1024;

    function ghepPhanSua(goc, doiTuong, sua, them) {
        var thongKe = { thay: 0, xoa: 0, them: 0, header: 0 };
        var daDung = {};
        var coTrongGoc = {}; // handle đang theo dõi "thêm" mà đã có sẵn trong file gốc (bộ xem nạp dần)
        var hanhDong = [];     // [đầu, cuối, chữ thay thế | null = bỏ | undefined = giữ]
        var crlf = null, sec = '', handSeedToiThieu = 0;
        Object.keys(doiTuong).forEach(function (h) { var so = parseInt(h, 16) + 1; if (so > handSeedToiThieu) handSeedToiThieu = so; });

        var rec = null; // bản ghi đang đọc: {dau, loai, handle, soCap, tenSec}
        function ketThuc(cuoi) {
            if (!rec) return;
            var r = rec; rec = null;
            if (r.loai === 'SECTION') { sec = r.tenSec || ''; if (sec === 'HEADER') hanhDong.push([r.dau, cuoi, 'HEADER']); return; }
            if (r.loai === 'ENDSEC') {
                if (sec === 'ENTITIES') {
                    // Đối tượng mới (thêm vào không gian vẽ) đặt cuối mục ENTITIES
                    var chen = [];
                    Object.keys(doiTuong).forEach(function (h) {
                        if (daDung[h] || coTrongGoc[h] || !them.has(h)) return;
                        daDung[h] = true; chen.push(doiTuong[h]); thongKe.them++;
                    });
                    if (chen.length) hanhDong.push([r.dau, r.dau, chen.join('')]);
                }
                sec = '';
                return;
            }
            var h = r.handle;
            if (h && them.has(h)) coTrongGoc[h] = true;
            if (!h || !sua.has(h)) return; // không sửa (kể cả "thêm" do nạp dần) → giữ bản gốc
            if (doiTuong[h] !== undefined) { daDung[h] = true; hanhDong.push([r.dau, cuoi, doiTuong[h]]); thongKe.thay++; }
            else { hanhDong.push([r.dau, cuoi, null]); thongKe.xoa++; }
        }

        function docAscii(u8, a, b) {
            var s = '';
            for (var i = a; i < b; i++) s += String.fromCharCode(u8[i]);
            return s.trim();
        }

        var tong = goc.size;
        function quet(tu) {
            if (tu >= tong) { ketThuc(tong); return Promise.resolve(); }
            return goc.slice(tu, Math.min(tong, tu + CUA_SO)).arrayBuffer().then(function (buf) {
                var u8 = new Uint8Array(buf), n = u8.length, pos = 0, cuoiFile = tu + n >= tong;
                if (crlf === null) { var nl0 = u8.indexOf(10); crlf = nl0 > 0 && u8[nl0 - 1] === 13; }
                while (pos < n) {
                    var e1 = u8.indexOf(10, pos);
                    var e2 = e1 < 0 ? -1 : u8.indexOf(10, e1 + 1);
                    if (e2 < 0) {
                        if (!cuoiFile) break;               // cặp cuối bị cắt ngang cửa sổ → đọc lại từ đầu cặp
                        if (e1 < 0) { pos = n; break; }
                        e2 = n;
                    }
                    // Mã nhóm: số nguyên ASCII, bỏ khoảng trắng / \r
                    var k = pos, ma = 0, coSo = false;
                    while (k < e1 && u8[k] === 32) k++;
                    while (k < e1 && u8[k] >= 48 && u8[k] <= 57) { ma = ma * 10 + u8[k] - 48; k++; coSo = true; }
                    var dau = tu + pos;
                    if (coSo && ma === 0) {
                        ketThuc(dau);
                        rec = { dau: dau, loai: docAscii(u8, e1 + 1, e2), handle: '', soCap: 0, tenSec: '' };
                    } else if (rec) {
                        rec.soCap++;
                        if (rec.loai === 'SECTION' && ma === 2 && !rec.tenSec) rec.tenSec = docAscii(u8, e1 + 1, e2);
                        else if (ma === 5 && !rec.handle && rec.soCap <= 4 && rec.loai !== 'SECTION') rec.handle = docAscii(u8, e1 + 1, e2).toUpperCase();
                    }
                    pos = e2 + 1;
                }
                if (pos === 0 && !cuoiFile) throw new Error('Dòng DXF dài bất thường (> 16 MB).');
                return quet(tu + Math.min(pos, n));
            });
        }

        function chuanXuongDong(s) { return crlf ? s.replace(/\r?\n/g, '\r\n') : s; }

        return quet(0).then(function () {
            // Đối tượng sửa mà không thấy trong file gốc (không nên xảy ra) → báo, không lưu thiếu im lặng
            var thieu = [];
            sua.forEach(function (h) { if (doiTuong[h] !== undefined && !daDung[h] && !them.has(h)) thieu.push(h); });
            if (thieu.length) throw new Error('Không tìm thấy ' + thieu.length + ' đối tượng đã sửa trong file gốc (vd. ' + thieu[0] + ').');
            // Đối tượng mới chưa chèn được (file gốc không có mục ENTITIES) → báo, không lưu thiếu im lặng
            var con = Object.keys(doiTuong).filter(function (h) { return them.has(h) && !daDung[h] && !coTrongGoc[h]; });
            if (con.length) throw new Error('Có ' + con.length + ' đối tượng mới không ghép được vào bản vẽ.');

            var phan = [], tu = 0, cho = [];
            hanhDong.forEach(function (x) {
                if (x[0] > tu) phan.push(goc.slice(tu, x[0]));
                if (x[2] === 'HEADER') { var viTri = phan.length; phan.push(null); cho.push([viTri, x[0], x[1]]); }
                else if (typeof x[2] === 'string') phan.push(chuanXuongDong(suaDxf(x[2]).dxf));
                tu = Math.max(tu, x[1]);
            });
            if (tu < tong) phan.push(goc.slice(tu, tong));
            // HEADER: nâng $HANDSEED vượt handle của đối tượng mới (thư viện cấp handle mới)
            return Promise.all(cho.map(function (c) {
                return goc.slice(c[1], c[2]).text().then(function (chu) {
                    var cap = tachCap(chu), doi = false;
                    for (var i = 0; i + 1 < cap.length; i++) {
                        if (cap[i][0] === '9' && cap[i][1].trim() === '$HANDSEED' && parseInt(cap[i + 1][1], 16) < handSeedToiThieu) {
                            cap[i + 1] = [cap[i + 1][0], handSeedToiThieu.toString(16).toUpperCase()]; doi = true;
                        }
                    }
                    if (doi) thongKe.header++;
                    phan[c[0]] = doi ? chuanXuongDong(ghepCap(cap)) : goc.slice(c[1], c[2]);
                });
            })).then(function () { return { phan: phan, thongKe: thongKe }; });
        });
    }

    var api = { suaDxf: suaDxf, ghepPhanSua: ghepPhanSua };
    if (typeof module === 'object' && module.exports) module.exports = api;
    else goc.CadDxfSuaLoi = api;
})(typeof window !== 'undefined' ? window : this);
