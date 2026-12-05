// Chế độ AutoCAD (/ThietKeSoDo/AutoCad): xem file .dwg/.dxf chọn từ máy, đọc ngay trên trình duyệt.
// Bộ xem tự host ở wwwroot/cad-viewer (mlightcad cad-simple-viewer đóng gói sẵn, DWG đọc bằng LibreDWG WebAssembly,
// font CAD ở cad-viewer/data/fonts) → không gọi ra Internet, file không gửi lên máy chủ.
// Bộ xem nặng (~6 MB JS + 8 MB wasm) nên chỉ nạp (import động) khi người dùng chọn file đầu tiên.
(function () {
    'use strict';

    var DUNG_LUONG_TOI_DA = 100 * 1024 * 1024;
    var goc = (document.currentScript && document.currentScript.dataset.goc) || '/cad-viewer/';

    var khung = document.getElementById('tksd-cad-khung');
    var batDau = document.getElementById('tksd-cad-bat-dau');
    var vungTha = document.getElementById('tksd-cad-tha');
    var vungCad = document.getElementById('tksd-vung-cad');
    var oFile = document.getElementById('tksd-file-cad');
    var oLoi = document.getElementById('tksd-cad-loi');
    var oTen = document.getElementById('tksd-ten');
    var oTrangThai = document.getElementById('tksd-trang-thai');

    var boXem = null;      // Promise<window.CadXem> sau lần khởi tạo đầu
    var dangMo = false;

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

    function napBoXem() {
        if (!boXem) {
            boXem = import(goc + 'cad-xem.js?v=1')
                .then(function () {
                    if (!window.CadXem) throw new Error('Không nạp được bộ xem CAD.');
                    return window.CadXem.khoiTao(khung, { goc: goc, locale: ngonNguBoXem() });
                })
                .then(function () { return window.CadXem; })
                .catch(function (e) { boXem = null; throw e; }); // lỗi mạng: lần chọn file sau thử nạp lại
        }
        return boXem;
    }

    function moFile(file) {
        if (!file || dangMo) return;
        baoLoi('');
        if (/\.dwf$/i.test(file.name)) { baoLoi('File .dwf là bản xuất để in, không phải bản vẽ — hãy mở file .dwg gốc.'); return; }
        if (!/\.(dwg|dxf)$/i.test(file.name)) { baoLoi('Chỉ mở được file .dwg hoặc .dxf.'); return; }
        if (file.size > DUNG_LUONG_TOI_DA) { baoLoi('File quá lớn (tối đa 100 MB).'); return; }

        dangMo = true;
        // Hiện khung trước khi khởi tạo: bộ xem lấy kích thước canvas theo khung lúc tạo
        batDau.hidden = true;
        khung.classList.add('tksd-cad-hien');
        oTen.textContent = file.name;
        document.title = file.name + ' - AutoCAD';
        baoTrangThai(boXem ? 'Đang đọc bản vẽ...' : 'Đang nạp bộ xem CAD (lần đầu hơi lâu)...', 'dang');

        napBoXem()
            .then(function (cad) {
                baoTrangThai('Đang đọc bản vẽ...', 'dang');
                return cad.mo(file);
            })
            .then(function (ok) {
                if (ok === false) throw new Error('File hỏng hoặc phiên bản DWG chưa hỗ trợ.');
                baoTrangThai('Chỉ xem · bản vẽ đọc trên máy bạn, không lưu lên máy chủ', 'tot');
            })
            .catch(function (e) {
                // Chưa từng mở được bản vẽ nào thì quay lại màn chọn file để thấy lỗi
                if (!khung.dataset.daMo) { batDau.hidden = false; khung.classList.remove('tksd-cad-hien'); oTen.textContent = 'AutoCAD'; }
                baoLoi('Không mở được "' + file.name + '": ' + ((e && e.message) || 'lỗi không rõ'));
            })
            .then(function () {
                dangMo = false;
                if (khung.classList.contains('tksd-cad-hien') && !oLoi.textContent) khung.dataset.daMo = '1';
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
})();
