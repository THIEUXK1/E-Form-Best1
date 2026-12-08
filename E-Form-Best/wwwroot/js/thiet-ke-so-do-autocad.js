// Chế độ AutoCAD (/ThietKeSoDo/AutoCad): xem file .dwg/.dxf chọn từ máy, đọc ngay trên trình duyệt.
// Bộ xem tự host ở wwwroot/cad-viewer (mlightcad cad-simple-viewer đóng gói sẵn, DWG đọc bằng LibreDWG WebAssembly,
// font CAD ở cad-viewer/data/fonts) → không gọi ra Internet, file không gửi lên máy chủ.
// Bộ xem nặng (~6 MB JS + 8 MB wasm) nên chỉ nạp (import động) khi người dùng chọn file đầu tiên.
// Không có Sửa/Lưu: bộ ghi DXF của thư viện (database.dxfOut) ra file AutoCAD từ chối
// ("Invalid or incomplete DXF input", kiểm bằng AutoCAD 2023 ngày 07/12/2026) và không ghi được DWG.
(function () {
    'use strict';

    var DUNG_LUONG_TOI_DA = 500 * 1024 * 1024;
    var goc = (document.currentScript && document.currentScript.dataset.goc) || '/cad-viewer/';

    var khung = document.getElementById('tksd-cad-khung');
    var batDau = document.getElementById('tksd-cad-bat-dau');
    var vungTha = document.getElementById('tksd-cad-tha');
    var vungCad = document.getElementById('tksd-vung-cad');
    var oFile = document.getElementById('tksd-file-cad');
    var oLoi = document.getElementById('tksd-cad-loi');
    var oTen = document.getElementById('tksd-ten');
    var oTrangThai = document.getElementById('tksd-trang-thai');
    var nutDong = document.getElementById('tksd-nut-dong-cad');

    var boXem = null;      // Promise<window.CadXem> sau lần khởi tạo đầu
    var dangMo = false;
    var lanMo = 0;         // tăng mỗi lần mở/đóng: kết quả của lần mở đã bị Đóng giữa chừng thì bỏ qua

    function baoTrangThai(chu, loai) {
        oTrangThai.textContent = chu;
        oTrangThai.className = 'tksd-trang-thai' + (loai ? ' ' + loai : '');
    }

    function baoLoi(chu) {
        oLoi.textContent = chu;
        oLoi.hidden = !chu;
        if (chu) baoTrangThai(chu, 'loi');
    }

    // Bộ xem chưa có tiếng Việt: vi/en → en, zh-CN → zh (theo lựa chọn ngôn ngữ chung siteLangGlobal)
    function ngonNguBoXem() {
        return (localStorage.getItem('siteLangGlobal') || 'vi') === 'zh-CN' ? 'zh' : 'en';
    }

    // Lý do mở hỏng thật của thư viện: openDocument chỉ trả false, chi tiết phát qua eventBus "failed-to-open-file".
    // eventBus là export "d" của chunk-LMNW7GZI.js — cùng URL với cad-xem.js import nên là cùng một thể hiện module.
    var loiMoGanNhat = '';
    function ngheLoiMo() {
        return import(goc + 'chunk-LMNW7GZI.js')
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
            boXem = import(goc + 'cad-xem.js?v=2')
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

    // ---- Giữ bản vẽ vừa mở qua F5: lưu File vào IndexedDB của trình duyệt (vẫn không gửi lên máy chủ) ----
    // localStorage chỉ ~5 MB nên không dùng được; IndexedDB chứa được Blob lớn (quota theo dung lượng ổ đĩa).
    var TEN_DB = 'eform-autocad', TEN_KHO = 'banVe', KHOA = 'ganNhat';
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
    function luuBanVe(file) {
        // Lưu Blob kèm tên: File qua structured clone vẫn giữ tên, nhưng ghi rõ cho chắc ở mọi trình duyệt
        return thaoTacKho('readwrite', function (kho) { return kho.put({ ten: file.name, blob: file, luc: Date.now() }, KHOA); });
    }
    function xoaBanVe() {
        return thaoTacKho('readwrite', function (kho) { return kho.delete(KHOA); });
    }
    function docBanVe() {
        return thaoTacKho('readonly', function (kho) { return kho.get(KHOA); });
    }

    function moFile(file, laMoLai) {
        if (!file || dangMo) return;
        baoLoi('');
        if (/\.dwf$/i.test(file.name)) { baoLoi('File .dwf là bản xuất để in, không phải bản vẽ — hãy mở file .dwg gốc.'); return; }
        if (!/\.(dwg|dxf)$/i.test(file.name)) { baoLoi('Chỉ mở được file .dwg hoặc .dxf.'); return; }
        if (file.size > DUNG_LUONG_TOI_DA) { baoLoi('File quá lớn (tối đa 500 MB).'); return; }

        dangMo = true;
        var lan = ++lanMo;
        // Đóng được ngay cả khi đang đọc (file lớn/hỏng có thể kẹt ở "Parsing file")
        nutDong.hidden = false;
        // Hiện khung trước khi khởi tạo: bộ xem lấy kích thước canvas theo khung lúc tạo
        batDau.hidden = true;
        khung.classList.add('tksd-cad-hien');
        oTen.textContent = file.name;
        document.title = file.name + ' - AutoCAD';
        baoTrangThai(boXem ? 'Đang đọc bản vẽ...' : 'Đang nạp bộ xem CAD (lần đầu hơi lâu)...', 'dang');

        napBoXem()
            .then(function (cad) {
                if (lan !== lanMo) return;
                baoTrangThai('Đang đọc bản vẽ...', 'dang');
                loiMoGanNhat = '';
                return cad.mo(file);
            })
            .then(function (ok) {
                if (lan !== lanMo) return;
                if (ok === false) return lyDoMoHong(file).then(function (chu) { throw new Error(chu); });
                baoTrangThai('Chỉ xem · bản vẽ đọc trên máy bạn, không lưu lên máy chủ', 'tot');
                if (laMoLai) return;
                // Mở được mới lưu lại, để F5 vẫn mở đúng bản vẽ này; không lưu được (hết quota) thì chỉ báo, vẫn xem bình thường
                return luuBanVe(file).catch(function () {
                    baoTrangThai('Chỉ xem · không lưu được bản vẽ vào trình duyệt (file quá lớn so với dung lượng trống), F5 sẽ phải chọn lại', 'tot');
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
            });
    }

    // ---- Chọn file: nút trên đầu trang + nút ở màn bắt đầu ----
    document.getElementById('tksd-nut-chon-cad').addEventListener('click', function () { oFile.click(); });
    document.addEventListener('click', function (ev) {
        if (ev.target.closest('[data-chon-cad]')) oFile.click();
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
        moFile(ev.dataTransfer.files[0]);
    });

    // ---- Đóng bản vẽ: quên bản đã nhớ (F5 không mở lại) và quay về màn chọn file ----
    // Bản vẽ cũ vẫn nằm trong bộ xem nhưng khung bị ẩn; lần mở file sau bộ xem thay bằng bản mới.
    nutDong.addEventListener('click', function () {
        lanMo++;           // bỏ kết quả của lần mở đang chạy dở (bộ xem vẫn đọc nền, lần mở sau thay bản khác)
        dangMo = false;
        xoaBanVe().catch(function () { /* không xoá được kho: vẫn đóng trên màn hình */ });
        delete khung.dataset.daMo;
        khung.classList.remove('tksd-cad-hien');
        batDau.hidden = false;
        nutDong.hidden = true;
        oTen.textContent = 'AutoCAD';
        document.title = 'AutoCAD - Thiết kế sơ đồ';
        baoLoi('');
        baoTrangThai('Chọn file .dwg / .dxf để xem');
    });

    // ---- Vào trang / F5: có bản vẽ đã lưu thì mở lại luôn ----
    docBanVe().then(function (ban) {
        if (!ban || !ban.blob) return;
        var file = ban.blob instanceof File ? ban.blob : new File([ban.blob], ban.ten || 'ban-ve.dwg');
        moFile(file, true);
    }).catch(function () { /* không đọc được kho: giữ màn chọn file như cũ */ });
})();
