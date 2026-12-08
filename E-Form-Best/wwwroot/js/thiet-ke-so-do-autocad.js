// Chế độ AutoCAD (/ThietKeSoDo/AutoCad): xem file .dwg/.dxf chọn từ máy, đọc ngay trên trình duyệt.
// Bộ xem tự host ở wwwroot/cad-viewer (mlightcad cad-simple-viewer đóng gói sẵn, DWG đọc bằng LibreDWG WebAssembly,
// font CAD ở cad-viewer/data/fonts) → không gọi ra Internet. Bộ xem nặng (~6 MB JS + 8 MB wasm) nên chỉ nạp khi mở file đầu.
//
// Sửa/Lưu (quyền All / SuaAutoCad, view gắn data-duoc-sua="1") — 08/12/2026:
//   Mở: file gốc gửi lên máy chủ, ODA đổi sang DXF (/ThietKeSoDo/AutoCad/DoiDxf) rồi bộ xem mở DXF đó ở chế độ ghi.
//       Đọc thẳng DWG thì thư viện làm mất kích thước/wipeout ngay lúc mở, lưu lại sẽ hỏng bản vẽ.
//   Lưu: bộ xem xuất DXF → cad-dxf-sua-loi.js sửa lỗi bộ ghi → máy chủ ODA đổi về đúng định dạng file gốc
//       (/ThietKeSoDo/AutoCad/Luu) → ghi đè file gốc trên máy (File System Access API: Chrome/Edge, HTTPS hoặc localhost).
//       Lần lưu đầu mỗi lần mở giữ bản trước khi lưu trong trình duyệt (nút "Bản trước khi lưu" tải lại được).
//   Máy chủ không giữ file nào. Người không có quyền: chỉ xem như cũ, file không rời máy.
(function () {
    'use strict';

    var DUNG_LUONG_TOI_DA = 500 * 1024 * 1024;
    var script = document.currentScript;
    var goc = (script && script.dataset.goc) || '/cad-viewer/';
    var duocSua = !!(script && script.dataset.duocSua === '1') && !!document.getElementById('tksd-nut-luu-cad');
    var coApiFile = typeof window.showOpenFilePicker === 'function' && typeof window.showSaveFilePicker === 'function';
    var KIEU_CAD = [{ description: 'Bản vẽ CAD', accept: { 'application/acad': ['.dwg', '.dxf'] } }];

    var khung = document.getElementById('tksd-cad-khung');
    var batDau = document.getElementById('tksd-cad-bat-dau');
    var vungTha = document.getElementById('tksd-cad-tha');
    var vungCad = document.getElementById('tksd-vung-cad');
    var oFile = document.getElementById('tksd-file-cad');
    var oLoi = document.getElementById('tksd-cad-loi');
    var oTen = document.getElementById('tksd-ten');
    var oTrangThai = document.getElementById('tksd-trang-thai');
    var nutDong = document.getElementById('tksd-nut-dong-cad');
    var nutLuu = document.getElementById('tksd-nut-luu-cad');
    var nutBanTruoc = document.getElementById('tksd-nut-ban-truoc-cad');
    var thanhSua = document.getElementById('tksd-cad-sua');
    var nhanCheDo = document.getElementById('tksd-nhan-che-do-cad');

    var boXem = null;      // Promise<window.CadXem> sau lần khởi tạo đầu
    var dangMo = false;
    var lanMo = 0;         // tăng mỗi lần mở/đóng: kết quả của lần mở đã bị Đóng giữa chừng thì bỏ qua
    var dangSua = false;   // bản vẽ đang mở ở chế độ sửa (đã qua ODA)
    var dangLuu = false;
    var tenFile = '';      // tên file gốc (.dwg/.dxf) — Lưu ghi đúng định dạng này
    var tayCam = null;     // FileSystemFileHandle của file gốc (để ghi đè)
    var daGiuBanTruoc = false;
    var chuaLuu = false;
    var dxfGoc = null;      // Blob DXF ODA đổi từ file gốc lúc mở — nền để ghép khi Lưu
    var dsSua = new Set();  // handle bị sửa / xoá
    var dsThem = new Set(); // handle được thêm
    // Bộ xem còn nạp thực thể dần sau khi mở xong (cũng phát sự kiện thêm thực thể) → chỉ coi là "đã sửa" sau khi người dùng bấm/gõ
    var daThaoTac = false;

    function baoTrangThai(chu, loai) {
        oTrangThai.textContent = chu;
        oTrangThai.className = 'tksd-trang-thai' + (loai ? ' ' + loai : '');
    }

    function baoLoi(chu) {
        oLoi.textContent = chu;
        oLoi.hidden = !chu;
        if (chu) baoTrangThai(chu, 'loi');
    }

    function duoiFile(ten) { var m = /\.([^.]+)$/.exec(ten || ''); return m ? m[1].toLowerCase() : ''; }
    function tenKhongDuoi(ten) { return String(ten || 'ban-ve').replace(/\.[^.]+$/, '') || 'ban-ve'; }

    function layToken() {
        var o = document.querySelector('input[name="__RequestVerificationToken"]');
        return o ? o.value : '';
    }

    function capNhatGiaoDienSua() {
        if (!duocSua) return;
        var hien = !!khung.dataset.daMo && dangSua;
        nutLuu.hidden = !hien;
        nutLuu.disabled = dangLuu || dangMo;
        nutLuu.classList.toggle('co-thay-doi', chuaLuu);
        nutLuu.querySelector('span').textContent = dangLuu ? 'Đang lưu...' : 'Lưu';
        nutLuu.title = tayCam
            ? 'Ghi đè vào file ' + tenFile + ' trên máy (Ctrl+S)'
            : 'Lưu thành ' + tenFile + ' — chọn nơi lưu (Ctrl+S)';
        thanhSua.hidden = !hien;
        nutBanTruoc.hidden = !(hien && daGiuBanTruoc);
        if (nhanCheDo) nhanCheDo.innerHTML = hien ? '<i class="fa fa-pencil"></i> Sửa' : '<i class="fa fa-eye"></i> Chỉ xem';
    }

    function danhDauDaSua() {
        if (chuaLuu || dangMo || !daThaoTac || !dangSua) return;
        chuaLuu = true;
        oTen.textContent = '● ' + tenFile;
        baoTrangThai('Có thay đổi chưa lưu — bấm Lưu hoặc Ctrl+S', 'dang');
        capNhatGiaoDienSua();
    }

    // Ghi nhận handle đối tượng bị thêm / sửa / xoá để Lưu chỉ ghi lại các đối tượng đó (xem ghepPhanSua).
    // Giữ suốt phiên mở (không xoá khi Lưu): mỗi lần Lưu đều ghép vào bản DXF gốc lúc mở.
    function ghiNhanSua(loai, ids) {
        if (!dangSua || dangMo || !daThaoTac) return;
        var tap = loai === 'them' ? dsThem : dsSua;
        for (var i = 0; i < ids.length; i++) tap.add(String(ids[i])); // giữ nguyên id để tra lại trong thư viện; so với file thì viết hoa
        danhDauDaSua();
    }

    // Bộ xem chưa có tiếng Việt: vi/en → en, zh-CN → zh (theo lựa chọn ngôn ngữ chung siteLangGlobal)
    function ngonNguBoXem() {
        return (localStorage.getItem('siteLangGlobal') || 'vi') === 'zh-CN' ? 'zh' : 'en';
    }

    // Lý do mở hỏng thật của thư viện: openDocument chỉ trả false, chi tiết phát qua eventBus "failed-to-open-file".
    // eventBus là export "d" của chunk-LMNW7GZI.js — cùng URL với cad-xem.js import nên là cùng một thể hiện module.
    var loiMoGanNhat = '';
    function ngheLoiMo() {
        return import(goc + 'chunk-LMNW7GZI.js?v=3')
            .then(function (m) {
                if (m && m.d && m.d.on) m.d.on('failed-to-open-file', function (e) {
                    loiMoGanNhat = (e && (e.errorMessage || e.errorCode)) || '';
                });
            })
            .catch(function () { /* không nghe được thì chỉ mất chi tiết lỗi, vẫn mở được bản vẽ */ });
    }

    // Đọc 6 byte đầu file DWG ("AC1032"…) để báo đúng nguyên nhân: phiên bản lạ hay file không phải DWG thật
    // (file bị phần mềm mã hoá tài liệu bọc lại thì header không còn "AC").
    var TEN_PHIEN_BAN = {
        AC1009: 'R11/R12', AC1012: 'R13', AC1014: 'R14', AC1015: 'AutoCAD 2000', AC1018: 'AutoCAD 2004',
        AC1021: 'AutoCAD 2007', AC1024: 'AutoCAD 2010', AC1027: 'AutoCAD 2013', AC1032: 'AutoCAD 2018'
    };
    function docPhienBanDwg(file) {
        if (!/\.dwg$/i.test(file.name)) return Promise.resolve(null);
        return file.slice(0, 6).arrayBuffer().then(function (b) {
            var ma = String.fromCharCode.apply(null, new Uint8Array(b));
            if (!/^AC\d{4}$/.test(ma)) return { ma: '', ten: '' };
            return { ma: ma, ten: TEN_PHIEN_BAN[ma] || '' };
        }).catch(function () { return null; });
    }

    function lyDoMoHong(file) {
        return docPhienBanDwg(file).then(function (pb) {
            if (pb && !pb.ma) {
                return 'File không có header DWG hợp lệ — thường do file bị phần mềm mã hoá tài liệu bọc lại '
                    + '(chỉ mở được trên máy đã cài phần mềm đó) hoặc file tải về bị lỗi. Hãy lấy bản gốc chưa mã hoá, '
                    + 'hoặc mở bằng AutoCAD rồi Save As .dxf.';
            }
            var chu = 'File hỏng hoặc phiên bản DWG chưa hỗ trợ';
            if (pb) chu += ' (file ' + pb.ma + (pb.ten ? ' = ' + pb.ten : '') + ')';
            if (loiMoGanNhat) chu += ' — chi tiết: ' + loiMoGanNhat;
            if (pb && pb.ma === 'AC1021') chu += '. Định dạng 2007 bộ đọc hỗ trợ kém: mở bằng AutoCAD, Save As 2013/2018 hoặc .dxf';
            else chu += '. Thử mở bằng AutoCAD rồi Save As .dxf hoặc DWG 2018';
            return chu + '.';
        });
    }

    function napBoXem() {
        if (!boXem) {
            boXem = import(goc + 'cad-xem.js?v=5')
                .then(function () {
                    if (!window.CadXem) throw new Error('Không nạp được bộ xem CAD.');
                    return ngheLoiMo();
                })
                .then(function () {
                    return window.CadXem.khoiTao(khung, { goc: goc, locale: ngonNguBoXem() });
                })
                .then(function () { return window.CadXem; })
                .catch(function (e) { boXem = null; throw e; }); // lỗi mạng: lần chọn file sau thử nạp lại
        }
        return boXem;
    }

    // ---- Gửi file lên máy chủ đổi định dạng ----
    // Nén gzip trước khi gửi: DXF chữ nén ~5-10 lần, và nginx WAF chặn body có "<svg", "&lt;"… mà chữ trong bản vẽ có thể chứa.
    function nen(blob) {
        if (typeof window.CompressionStream !== 'function') return Promise.resolve(blob);
        return new Response(blob.stream().pipeThrough(new CompressionStream('gzip'))).blob();
    }

    function guiDoi(url, blob, thamSo) {
        return nen(blob).then(function (goi) {
            var fd = new FormData();
            fd.append('file', goi, 'ban-ve.bin');
            Object.keys(thamSo).forEach(function (k) { fd.append(k, thamSo[k]); });
            return fetch(url, { method: 'POST', body: fd, headers: { 'RequestVerificationToken': layToken() } });
        }).then(function (res) {
            if (res.status === 413) throw new Error('File quá lớn so với giới hạn của máy chủ.');
            if (!res.ok) throw new Error('Máy chủ trả lỗi ' + res.status + '.');
            var kieu = res.headers.get('content-type') || '';
            if (kieu.indexOf('json') >= 0) return res.json().then(function (j) { throw new Error((j && j.thongBao) || 'Máy chủ không đổi được bản vẽ.'); });
            if (kieu.indexOf('text/html') >= 0) throw new Error('Phiên đăng nhập đã hết, tải lại trang rồi thử lại.');
            return res.blob();
        });
    }

    // ---- Giữ bản vẽ vừa mở qua F5: lưu File (+ handle) vào IndexedDB của trình duyệt ----
    // localStorage chỉ ~5 MB nên không dùng được; IndexedDB chứa được Blob lớn (quota theo dung lượng ổ đĩa).
    var TEN_DB = 'eform-autocad', TEN_KHO = 'banVe', KHOA = 'ganNhat', KHOA_TRUOC = 'truocLuu';
    function moDb() {
        return new Promise(function (ok, loi) {
            if (!window.indexedDB) { loi(new Error('Trình duyệt không hỗ trợ IndexedDB')); return; }
            var yc = indexedDB.open(TEN_DB, 1);
            yc.onupgradeneeded = function () { yc.result.createObjectStore(TEN_KHO); };
            yc.onsuccess = function () { ok(yc.result); };
            yc.onerror = function () { loi(yc.error); };
        });
    }
    function thaoTacKho(cheDo, viec) {
        return moDb().then(function (db) {
            return new Promise(function (ok, loi) {
                var gd = db.transaction(TEN_KHO, cheDo);
                var yc = viec(gd.objectStore(TEN_KHO));
                gd.oncomplete = function () { db.close(); ok(yc && yc.result); };
                gd.onerror = gd.onabort = function () { db.close(); loi(gd.error); };
            });
        });
    }
    function luuBanVe(file, handle) {
        var banGhi = { ten: file.name, blob: file, luc: Date.now(), tayCam: handle || null };
        return thaoTacKho('readwrite', function (kho) { return kho.put(banGhi, KHOA); })
            .catch(function () {
                // Trình duyệt không cho lưu handle → lưu riêng file (F5 vẫn mở được, Lưu sẽ hỏi nơi lưu)
                return thaoTacKho('readwrite', function (kho) { return kho.put({ ten: file.name, blob: file, luc: Date.now() }, KHOA); });
            });
    }
    function xoaBanVe() {
        return thaoTacKho('readwrite', function (kho) { return kho.delete(KHOA); });
    }
    function docBanVe(khoa) {
        return thaoTacKho('readonly', function (kho) { return kho.get(khoa || KHOA); });
    }

    function moFile(file, laMoLai, handle) {
        if (!file || dangMo) return;
        if (chuaLuu && !laMoLai && !confirm('Bản vẽ "' + tenFile + '" có thay đổi chưa lưu. Bỏ thay đổi và mở file khác?')) return;
        baoLoi('');
        if (/\.dwf$/i.test(file.name)) { baoLoi('File .dwf là bản xuất để in, không phải bản vẽ — hãy mở file .dwg gốc.'); return; }
        if (!/\.(dwg|dxf)$/i.test(file.name)) { baoLoi('Chỉ mở được file .dwg hoặc .dxf.'); return; }
        if (file.size > DUNG_LUONG_TOI_DA) { baoLoi('File quá lớn (tối đa 500 MB).'); return; }

        dangMo = true;
        var lan = ++lanMo;
        chuaLuu = false;
        dangSua = false;
        daGiuBanTruoc = false;
        dxfGoc = null;
        dsSua = new Set();
        dsThem = new Set();
        tenFile = file.name;
        tayCam = handle || null;
        capNhatGiaoDienSua();
        // Đóng được ngay cả khi đang đọc (file lớn/hỏng có thể kẹt ở "Parsing file")
        nutDong.hidden = false;
        // Hiện khung trước khi khởi tạo: bộ xem lấy kích thước canvas theo khung lúc tạo
        batDau.hidden = true;
        khung.classList.add('tksd-cad-hien');
        oTen.textContent = file.name;
        document.title = file.name + ' - AutoCAD';
        baoTrangThai(boXem ? 'Đang đọc bản vẽ...' : 'Đang nạp bộ xem CAD (lần đầu hơi lâu)...', 'dang');

        var loiDoi = '';
        var cad = null;
        // Có quyền sửa: đổi qua ODA trên máy chủ (song song với nạp bộ xem). Không đổi được → vẫn mở chỉ xem.
        var banSua = !duocSua ? Promise.resolve(null) : guiDoi('/ThietKeSoDo/AutoCad/DoiDxf', file, { ten: file.name })
            .then(function (b) { return new File([b], tenKhongDuoi(file.name) + '.dxf', { type: 'application/dxf' }); })
            .catch(function (e) { loiDoi = (e && e.message) || 'lỗi không rõ'; return null; });

        napBoXem()
            .then(function (c) {
                cad = c;
                if (lan !== lanMo) return;
                if (duocSua) baoTrangThai('Đang chuẩn bị bản vẽ để sửa (máy chủ đổi định dạng)...', 'dang');
                return banSua;
            })
            .then(function (dxf) {
                if (lan !== lanMo) return;
                baoTrangThai('Đang đọc bản vẽ...', 'dang');
                loiMoGanNhat = '';
                dangSua = !!dxf;
                dxfGoc = dxf || null;
                return cad.mo(dxf || file, dangSua); // true = chế độ ghi (Write) để sửa được
            })
            .then(function (ok) {
                if (lan !== lanMo) return;
                if (ok === false) { dangSua = false; return lyDoMoHong(file).then(function (chu) { throw new Error(chu); }); }
                khung.dataset.daMo = '1';
                daThaoTac = false;
                if (dangSua) cad.theoDoiSua(ghiNhanSua); // gắn theo database của bản vẽ: mỗi lần mở gắn lại
                if (dangSua) cad.dongLenh(true); // các lệnh vẽ hỏi điểm/khoảng cách ở dòng lệnh
                if (dangSua) baoTrangThai(tayCam ? 'Đang sửa · Lưu sẽ ghi đè file gốc trên máy' : 'Đang sửa · Lưu sẽ hỏi nơi lưu file', 'tot');
                else if (duocSua) baoTrangThai('Chỉ xem — không chuẩn bị được để sửa: ' + loiDoi, 'loi');
                else baoTrangThai('Chỉ xem · bản vẽ đọc trên máy bạn, không lưu lên máy chủ', 'tot');
                if (laMoLai) return;
                // Mở được mới lưu lại, để F5 vẫn mở đúng bản vẽ này; không lưu được (hết quota) thì chỉ báo, vẫn xem bình thường
                return luuBanVe(file, tayCam).catch(function () {
                    if (!dangSua) baoTrangThai('Chỉ xem · không lưu được bản vẽ vào trình duyệt (file quá lớn so với dung lượng trống), F5 sẽ phải chọn lại', 'tot');
                });
            })
            .catch(function (e) {
                if (lan !== lanMo) return;
                // Chưa từng mở được bản vẽ nào thì quay lại màn chọn file để thấy lỗi
                if (!khung.dataset.daMo) { batDau.hidden = false; khung.classList.remove('tksd-cad-hien'); oTen.textContent = 'AutoCAD'; }
                baoLoi('Không mở được "' + file.name + '": ' + ((e && e.message) || 'lỗi không rõ'));
            })
            .then(function () {
                if (lan !== lanMo) return;
                dangMo = false;
                if (khung.classList.contains('tksd-cad-hien') && !oLoi.textContent) khung.dataset.daMo = '1';
                nutDong.hidden = !khung.dataset.daMo;
                capNhatGiaoDienSua();
            });
    }

    // ---- Chọn file: có quyền sửa thì dùng hộp mở file có handle (để Lưu ghi đè được); còn lại input file thường ----
    function chonFile() {
        if (!duocSua || !coApiFile) { oFile.click(); return; }
        window.showOpenFilePicker({ types: KIEU_CAD, excludeAcceptAllOption: false, multiple: false })
            .then(function (ds) { return ds[0].getFile().then(function (f) { moFile(f, false, ds[0]); }); })
            .catch(function (e) { if (e && e.name !== 'AbortError') oFile.click(); });
    }
    document.getElementById('tksd-nut-chon-cad').addEventListener('click', chonFile);
    document.addEventListener('click', function (ev) {
        if (ev.target.closest('[data-chon-cad]')) chonFile();
    });
    oFile.addEventListener('change', function () {
        var f = oFile.files && oFile.files[0];
        oFile.value = ''; // chọn lại đúng file đó vẫn nhận
        moFile(f);
    });

    // ---- Kéo thả file vào cả vùng xem (kể cả khi đang xem bản vẽ khác) ----
    function coFile(ev) { return ev.dataTransfer && Array.prototype.indexOf.call(ev.dataTransfer.types || [], 'Files') >= 0; }
    vungCad.addEventListener('dragover', function (ev) {
        if (!coFile(ev)) return;
        ev.preventDefault();
        vungTha.classList.add('dang-keo');
    });
    vungCad.addEventListener('dragleave', function (ev) {
        if (!vungCad.contains(ev.relatedTarget)) vungTha.classList.remove('dang-keo');
    });
    vungCad.addEventListener('drop', function (ev) {
        if (!coFile(ev)) return;
        ev.preventDefault();
        vungTha.classList.remove('dang-keo');
        var file = ev.dataTransfer.files[0];
        var muc = ev.dataTransfer.items && ev.dataTransfer.items[0];
        // getAsFileSystemHandle phải gọi ngay trong sự kiện drop (Chrome/Edge) → có handle để Lưu ghi đè
        if (duocSua && muc && typeof muc.getAsFileSystemHandle === 'function') {
            muc.getAsFileSystemHandle()
                .then(function (h) { moFile(file, false, h && h.kind === 'file' ? h : null); })
                .catch(function () { moFile(file); });
        } else {
            moFile(file);
        }
    });

    // ---- Đóng bản vẽ: quên bản đã nhớ (F5 không mở lại) và quay về màn chọn file ----
    // Bản vẽ cũ vẫn nằm trong bộ xem nhưng khung bị ẩn; lần mở file sau bộ xem thay bằng bản mới.
    nutDong.addEventListener('click', function () {
        if (chuaLuu && !confirm('Bản vẽ "' + tenFile + '" có thay đổi chưa lưu. Vẫn đóng?')) return;
        lanMo++;           // bỏ kết quả của lần mở đang chạy dở (bộ xem vẫn đọc nền, lần mở sau thay bản khác)
        dangMo = false;
        chuaLuu = false;
        dangSua = false;
        xoaBanVe().catch(function () { /* không xoá được kho: vẫn đóng trên màn hình */ });
        delete khung.dataset.daMo;
        khung.classList.remove('tksd-cad-hien');
        batDau.hidden = false;
        nutDong.hidden = true;
        oTen.textContent = 'AutoCAD';
        document.title = 'AutoCAD - Thiết kế sơ đồ';
        baoLoi('');
        baoTrangThai('Chọn file .dwg / .dxf để xem');
        capNhatGiaoDienSua();
    });

    // ---- Sửa: thanh lệnh (mỗi nút gửi 1 lệnh cho bộ xem, như gõ lệnh AutoCAD) ----
    if (duocSua) {
        thanhSua.addEventListener('click', function (ev) {
            var nut = ev.target.closest('[data-lenh]');
            if (!nut || !dangSua || !window.CadXem || !khung.dataset.daMo) return;
            window.CadXem.lenh(nut.dataset.lenh);
        });
        ['pointerdown', 'keydown'].forEach(function (loai) {
            khung.addEventListener(loai, function () { if (khung.dataset.daMo && !dangMo) daThaoTac = true; }, true);
            thanhSua.addEventListener(loai, function () { if (khung.dataset.daMo && !dangMo) daThaoTac = true; }, true);
        });
    }

    // ---- Lưu ----
    function xinQuyenGhi(h) {
        var tuyChon = { mode: 'readwrite' };
        if (!h.queryPermission) return Promise.resolve(true);
        return h.queryPermission(tuyChon).then(function (q) {
            return q === 'granted' ? true : h.requestPermission(tuyChon).then(function (r) { return r === 'granted'; });
        });
    }
    function ghiVao(h, blob) {
        return h.createWritable().then(function (w) {
            return w.write(blob).then(function () { return w.close(); });
        });
    }
    function taiVe(blob, ten) {
        var url = URL.createObjectURL(blob);
        var a = document.createElement('a');
        a.href = url; a.download = ten;
        document.body.appendChild(a); a.click(); a.remove();
        setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
    }

    // Chọn đích ghi TRƯỚC khi xuất: hộp Lưu / xin quyền ghi chỉ được gọi khi thao tác bấm còn hiệu lực (~5 giây),
    // xuất + đổi bản vẽ lớn mất lâu hơn thế.
    function chonDich() {
        if (tayCam) {
            return xinQuyenGhi(tayCam).then(function (duoc) {
                if (!duoc) throw new Error('Chưa cho phép ghi vào file ' + tenFile + '.');
                return tayCam;
            });
        }
        if (!coApiFile) return Promise.resolve(null); // không có API (HTTP / trình duyệt khác) → tải file về
        var duoi = '.' + duoiFile(tenFile);
        var kieu = {}; kieu[duoi === '.dwg' ? 'application/acad' : 'application/dxf'] = [duoi];
        return window.showSaveFilePicker({ suggestedName: tenFile, types: [{ description: 'Bản vẽ ' + duoi, accept: kieu }] });
    }

    // Lần lưu đầu sau khi mở: giữ nội dung file sắp bị ghi đè vào trình duyệt (phải đọc ra bộ nhớ TRƯỚC khi ghi,
    // File lấy từ handle sẽ không đọc được nữa sau khi file trên đĩa đổi).
    function giuBanTruoc(dich) {
        if (daGiuBanTruoc || !dich) return Promise.resolve();
        return dich.getFile()
            .then(function (f) { return f.arrayBuffer().then(function (b) { return { ten: f.name, blob: new Blob([b]), luc: Date.now() }; }); })
            .then(function (banGhi) {
                if (!banGhi.blob.size) return; // file mới tạo từ hộp Lưu: chưa có gì để giữ
                return thaoTacKho('readwrite', function (kho) { return kho.put(banGhi, KHOA_TRUOC); })
                    .then(function () { daGiuBanTruoc = true; });
            });
    }

    function luu() {
        if (!duocSua || !dangSua || dangLuu || dangMo || !khung.dataset.daMo || !window.CadXem || !window.CadDxfSuaLoi) return;
        dangLuu = true;
        capNhatGiaoDienSua();

        var dich = null, ketQua = null;
        chonDich().then(function (d) {
            dich = d;
            baoTrangThai('Đang lưu: giữ bản cũ...', 'dang');
            return giuBanTruoc(dich).catch(function (e) {
                if (!confirm('Không giữ được bản trước khi lưu (' + ((e && e.message) || 'lỗi không rõ') + '). Vẫn ghi đè file?')) {
                    var huy = new Error('Đã huỷ lưu.'); huy.name = 'AbortError'; throw huy;
                }
            });
        }).then(function () {
            baoTrangThai('Đang lưu: xuất bản vẽ...', 'dang');
            // Nhường một nhịp để thanh trạng thái kịp vẽ trước khi xuất DXF (chặn luồng chính vài giây với bản vẽ lớn)
            return new Promise(function (ok) { setTimeout(ok, 30); });
        }).then(function () {
            if (!dxfGoc) throw new Error('Không còn bản gốc để ghép, mở lại bản vẽ.');
            // Chỉ ghi lại đối tượng đã thêm/sửa; phần còn lại giữ nguyên văn bản DXF gốc (không qua bộ ghi của thư viện)
            var ids = [];
            dsSua.forEach(function (h) { ids.push(h); });
            dsThem.forEach(function (h) { if (!dsSua.has(h)) ids.push(h); });
            var tho = window.CadXem.xuatDoiTuong(ids, 'AC1032'), doiTuong = {}, suaHoa = new Set(), themHoa = new Set();
            Object.keys(tho).forEach(function (h) { doiTuong[h.toUpperCase()] = tho[h]; });
            dsSua.forEach(function (h) { suaHoa.add(h.toUpperCase()); });
            dsThem.forEach(function (h) { themHoa.add(h.toUpperCase()); });
            return window.CadDxfSuaLoi.ghepPhanSua(dxfGoc, doiTuong, suaHoa, themHoa);
        }).then(function (kq) {
            baoTrangThai('Đang lưu: máy chủ đổi về .' + duoiFile(tenFile) + '...', 'dang');
            return guiDoi('/ThietKeSoDo/AutoCad/Luu', new Blob(kq.phan, { type: 'application/dxf' }),
                { ten: tenFile, dinhDang: duoiFile(tenFile) });
        }).then(function (blob) {
            ketQua = blob;
            if (!dich) { taiVe(blob, tenFile); return; }
            return ghiVao(dich, blob).then(function () { tayCam = dich; tenFile = dich.name; });
        }).then(function () {
            chuaLuu = false;
            oTen.textContent = tenFile;
            document.title = tenFile + ' - AutoCAD';
            baoTrangThai((dich ? 'Đã lưu ' : 'Đã tải về ') + tenFile + ' lúc ' + new Date().toLocaleTimeString('vi-VN'), 'tot');
            // F5 mở lại đúng bản vừa lưu
            return luuBanVe(new File([ketQua], tenFile), tayCam).catch(function () { });
        }).catch(function (e) {
            if (e && e.name === 'AbortError') { baoTrangThai('Chưa lưu (đã huỷ)', 'dang'); return; }
            baoTrangThai('Lưu không được: ' + ((e && e.message) || 'lỗi không rõ') + ' — bản vẽ trên màn hình vẫn còn, thử lại', 'loi');
        }).then(function () {
            dangLuu = false;
            capNhatGiaoDienSua();
        });
    }

    if (duocSua) {
        nutLuu.addEventListener('click', luu);
        // Ctrl+S: bắt ở pha capture để trình duyệt không mở hộp "Lưu trang"
        document.addEventListener('keydown', function (ev) {
            if ((ev.ctrlKey || ev.metaKey) && !ev.shiftKey && !ev.altKey && (ev.key === 's' || ev.key === 'S')) {
                if (!dangSua || !khung.dataset.daMo) return;
                ev.preventDefault();
                ev.stopPropagation();
                luu();
            }
        }, true);
        nutBanTruoc.addEventListener('click', function () {
            docBanVe(KHOA_TRUOC).then(function (ban) {
                if (!ban || !ban.blob) { baoTrangThai('Không còn bản trước khi lưu trong trình duyệt', 'loi'); return; }
                taiVe(ban.blob, tenKhongDuoi(ban.ten) + '-truoc-khi-luu.' + duoiFile(ban.ten));
            }).catch(function (e) { baoTrangThai('Không đọc được bản trước khi lưu: ' + ((e && e.message) || ''), 'loi'); });
        });
        // Rời trang khi còn thay đổi chưa lưu → trình duyệt hỏi lại
        window.addEventListener('beforeunload', function (ev) {
            if (!chuaLuu) return;
            ev.preventDefault();
            ev.returnValue = '';
        });
    }

    // ---- Vào trang / F5: có bản vẽ đã lưu thì mở lại luôn ----
    docBanVe().then(function (ban) {
        if (!ban || !ban.blob) return;
        var file = ban.blob instanceof File ? ban.blob : new File([ban.blob], ban.ten || 'ban-ve.dwg');
        moFile(file, true, duocSua ? ban.tayCam || null : null);
    }).catch(function () { /* không đọc được kho: giữ màn chọn file như cũ */ });
})();
