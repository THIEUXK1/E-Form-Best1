// Chế độ AutoCAD (/ThietKeSoDo/AutoCad): xem + sửa cơ bản file .dwg/.dxf chọn từ máy, đọc ngay trên trình duyệt.
// Bộ xem tự host ở wwwroot/cad-viewer (mlightcad cad-simple-viewer đóng gói sẵn, DWG đọc bằng LibreDWG WebAssembly,
// font CAD ở cad-viewer/data/fonts) → không gọi ra Internet, file không gửi lên máy chủ.
// Bộ xem nặng (~6 MB JS + 8 MB wasm) nên chỉ nạp (import động) khi người dùng chọn file đầu tiên.
// Lưu: thư viện chỉ GHI được DXF (đọc được DWG nhưng không ghi DWG) →
//   file .dxf: ghi đè thẳng vào file gốc trên máy (File System Access API, Chrome/Edge, cần HTTPS hoặc localhost);
//   file .dwg: lưu thành .dxf cùng tên (hộp Lưu mở sẵn thư mục file gốc), các lần Lưu sau ghi vào file .dxf đó;
//   trình duyệt không hỗ trợ API → tải file .dxf về.
(function () {
    'use strict';

    var DUNG_LUONG_TOI_DA = 500 * 1024 * 1024;
    var goc = (document.currentScript && document.currentScript.dataset.goc) || '/cad-viewer/';
    // Chỉ tài khoản quyền All được sửa (view gắn data-duoc-sua); người khác mở bản vẽ ở chế độ chỉ đọc của bộ xem
    var duocSua = !!(document.currentScript && document.currentScript.dataset.duocSua === '1')
        && !!document.getElementById('tksd-nut-luu-cad');
    var coApiFile = typeof window.showOpenFilePicker === 'function' && typeof window.showSaveFilePicker === 'function';
    var KIEU_CAD = [{ description: 'Bản vẽ CAD', accept: { 'application/acad': ['.dwg', '.dxf'] } }];
    var KIEU_DXF = [{ description: 'Bản vẽ DXF', accept: { 'application/dxf': ['.dxf'] } }];

    var khung = document.getElementById('tksd-cad-khung');
    var batDau = document.getElementById('tksd-cad-bat-dau');
    var vungTha = document.getElementById('tksd-cad-tha');
    var vungCad = document.getElementById('tksd-vung-cad');
    var oFile = document.getElementById('tksd-file-cad');
    var oLoi = document.getElementById('tksd-cad-loi');
    var oTen = document.getElementById('tksd-ten');
    var oTrangThai = document.getElementById('tksd-trang-thai');
    var nutLuu = document.getElementById('tksd-nut-luu-cad');
    var thanhSua = document.getElementById('tksd-cad-sua');

    var boXem = null;      // Promise<window.CadXem> sau lần khởi tạo đầu
    var dangMo = false;
    var dangLuu = false;
    var tenFile = '';      // tên file đang mở / đã lưu gần nhất
    var tayCam = null;     // FileSystemFileHandle của file sẽ ghi đè khi Lưu (chỉ khi là .dxf)
    var tayCamGoc = null;  // handle file gốc (kể cả .dwg) — để hộp Lưu mở đúng thư mục
    var chuaLuu = false;   // có thay đổi chưa lưu
    // Bộ xem còn nạp thực thể dần sau khi mở xong (cũng phát sự kiện thêm thực thể) → chỉ coi là "đã sửa" sau khi người dùng bấm/gõ trên bản vẽ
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

    function laDxf(ten) { return /\.dxf$/i.test(ten || ''); }
    function tenDxf(ten) { return (String(ten || 'ban-ve').replace(/\.[^.]+$/, '') || 'ban-ve') + '.dxf'; }

    function capNhatNutLuu() {
        if (!duocSua || !nutLuu) return;
        nutLuu.hidden = !khung.dataset.daMo;
        nutLuu.disabled = dangLuu;
        nutLuu.classList.toggle('co-thay-doi', chuaLuu);
        var nhan = nutLuu.querySelector('span');
        nhan.textContent = dangLuu ? 'Đang lưu...' : (laDxf(tenFile) && tayCam ? 'Lưu' : 'Lưu (.dxf)');
        nutLuu.title = laDxf(tenFile) && tayCam
            ? 'Ghi đè vào file ' + tenFile + ' trên máy (Ctrl+S)'
            : 'Bản vẽ chỉ ghi được dạng DXF — lưu thành ' + tenDxf(tenFile) + ' (Ctrl+S)';
    }

    function danhDauDaSua() {
        if (chuaLuu || dangMo || !daThaoTac) return;
        chuaLuu = true;
        oTen.textContent = '● ' + tenFile;
        baoTrangThai('Có thay đổi chưa lưu — bấm Lưu hoặc Ctrl+S', 'dang');
        capNhatNutLuu();
    }

    function danhDauDaLuu(ten) {
        chuaLuu = false;
        tenFile = ten;
        oTen.textContent = ten;
        document.title = ten + ' - AutoCAD';
        capNhatNutLuu();
    }

    // Bộ xem chưa có tiếng Việt: vi/en → en, zh-CN → zh (theo lựa chọn ngôn ngữ chung siteLangGlobal)
    function ngonNguBoXem() {
        return (localStorage.getItem('siteLangGlobal') || 'vi') === 'zh-CN' ? 'zh' : 'en';
    }

    function napBoXem() {
        if (!boXem) {
            boXem = import(goc + 'cad-xem.js?v=2')
                .then(function () {
                    if (!window.CadXem) throw new Error('Không nạp được bộ xem CAD.');
                    return window.CadXem.khoiTao(khung, { goc: goc, locale: ngonNguBoXem() });
                })
                .then(function () { return window.CadXem; })
                .catch(function (e) { boXem = null; throw e; }); // lỗi mạng: lần chọn file sau thử nạp lại
        }
        return boXem;
    }

    // ---- Giữ bản vẽ vừa mở qua F5: lưu File (+ handle) vào IndexedDB của trình duyệt (vẫn không gửi lên máy chủ) ----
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
        // Lưu Blob kèm tên + handle (handle lưu được qua structured clone) để F5 vẫn Lưu đè đúng file
        var banGhi = { ten: file.name, blob: file, luc: Date.now(), tayCam: tayCam, tayCamGoc: tayCamGoc };
        return thaoTacKho('readwrite', function (kho) { return kho.put(banGhi, KHOA); })
            .catch(function () {
                // Trình duyệt không cho lưu handle → lưu riêng file
                return thaoTacKho('readwrite', function (kho) { return kho.put({ ten: file.name, blob: file, luc: Date.now() }, KHOA); });
            });
    }
    function docBanVe() {
        return thaoTacKho('readonly', function (kho) { return kho.get(KHOA); });
    }

    function moFile(file, laMoLai, handle) {
        if (!file || dangMo) return;
        if (chuaLuu && !laMoLai && !confirm('Bản vẽ "' + tenFile + '" có thay đổi chưa lưu. Bỏ thay đổi và mở file khác?')) return;
        baoLoi('');
        if (/\.dwf$/i.test(file.name)) { baoLoi('File .dwf là bản xuất để in, không phải bản vẽ — hãy mở file .dwg gốc.'); return; }
        if (!/\.(dwg|dxf)$/i.test(file.name)) { baoLoi('Chỉ mở được file .dwg hoặc .dxf.'); return; }
        if (file.size > DUNG_LUONG_TOI_DA) { baoLoi('File quá lớn (tối đa 500 MB).'); return; }

        dangMo = true;
        // Hiện khung trước khi khởi tạo: bộ xem lấy kích thước canvas theo khung lúc tạo
        batDau.hidden = true;
        khung.classList.add('tksd-cad-hien');
        oTen.textContent = file.name;
        document.title = file.name + ' - AutoCAD';
        baoTrangThai(boXem ? 'Đang đọc bản vẽ...' : 'Đang nạp bộ xem CAD (lần đầu hơi lâu)...', 'dang');

        var cadDangDung = null;
        napBoXem()
            .then(function (cad) {
                cadDangDung = cad;
                baoTrangThai('Đang đọc bản vẽ...', 'dang');
                return cad.mo(file, duocSua); // true = chế độ ghi (Write) để sửa được
            })
            .then(function (ok) {
                if (ok === false) throw new Error('File hỏng hoặc phiên bản DWG chưa hỗ trợ.');
                tayCamGoc = handle || null;
                tayCam = handle && laDxf(file.name) ? handle : null;
                khung.dataset.daMo = '1';
                daThaoTac = false;
                danhDauDaLuu(file.name);
                if (duocSua) {
                    thanhSua.hidden = false;
                    cadDangDung.theoDoiSua(danhDauDaSua);
                    cadDangDung.dongLenh(true); // hiện dòng lệnh: các lệnh vẽ hỏi điểm/khoảng cách ở đây
                }
                baoTrangThai(!duocSua ? 'Chỉ xem · bản vẽ đọc trên máy bạn, không lưu lên máy chủ' : laDxf(file.name)
                    ? 'Sửa trên máy bạn · Lưu ghi đè vào file gốc'
                    : 'Sửa trên máy bạn · file .dwg sẽ lưu thành .dxf', 'tot');
                if (laMoLai) return;
                // Mở được mới lưu lại, để F5 vẫn mở đúng bản vẽ này; không lưu được (hết quota) thì chỉ báo
                return luuBanVe(file).catch(function () {
                    baoTrangThai('Không lưu được bản vẽ vào trình duyệt (file quá lớn so với dung lượng trống), F5 sẽ phải chọn lại', 'tot');
                });
            })
            .catch(function (e) {
                // Chưa từng mở được bản vẽ nào thì quay lại màn chọn file để thấy lỗi
                if (!khung.dataset.daMo) { batDau.hidden = false; khung.classList.remove('tksd-cad-hien'); oTen.textContent = 'AutoCAD'; }
                baoLoi('Không mở được "' + file.name + '": ' + ((e && e.message) || 'lỗi không rõ'));
            })
            .then(function () {
                dangMo = false;
                capNhatNutLuu();
            });
    }

    // ---- Chọn file: dùng hộp mở file có handle (để Lưu ghi đè được); không có API thì input file thường ----
    function chonFile() {
        if (!coApiFile) { oFile.click(); return; }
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
        if (muc && typeof muc.getAsFileSystemHandle === 'function') {
            muc.getAsFileSystemHandle()
                .then(function (h) { moFile(file, false, h && h.kind === 'file' ? h : null); })
                .catch(function () { moFile(file); });
        } else {
            moFile(file);
        }
    });

    // ---- Thanh công cụ sửa: mỗi nút gửi một lệnh cho bộ xem (giống gõ lệnh AutoCAD) ----
    if (thanhSua) thanhSua.addEventListener('click', function (ev) {
        var nut = ev.target.closest('[data-lenh]');
        if (!duocSua || !nut || !window.CadXem || !khung.dataset.daMo) return;
        window.CadXem.lenh(nut.dataset.lenh);
    });

    ['pointerdown', 'keydown'].forEach(function (loai) {
        khung.addEventListener(loai, function () { if (khung.dataset.daMo && !dangMo) daThaoTac = true; }, true);
        if (thanhSua) thanhSua.addEventListener(loai, function () { if (khung.dataset.daMo && !dangMo) daThaoTac = true; }, true);
    });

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

    // Chọn đích ghi TRƯỚC khi xuất DXF: hộp Lưu / xin quyền ghi chỉ được gọi khi thao tác bấm còn hiệu lực
    // (~5 giây); xuất DXF bản vẽ lớn mất vài giây nên làm trước thì trình duyệt từ chối showSaveFilePicker.
    function chonDich() {
        if (tayCam && laDxf(tenFile)) {
            // File .dxf mở có handle: ghi đè thẳng file gốc
            return xinQuyenGhi(tayCam).then(function (duoc) {
                if (!duoc) throw new Error('Chưa cho phép ghi vào file ' + tenFile + '.');
                return tayCam;
            });
        }
        if (!coApiFile) return Promise.resolve(null); // không có API → tải về
        // File .dwg (hoặc mở không có handle): chọn nơi lưu .dxf, mặc định cạnh file gốc
        var tuyChon = { suggestedName: tenDxf(tenFile), types: KIEU_DXF };
        if (tayCamGoc) tuyChon.startIn = tayCamGoc;
        return window.showSaveFilePicker(tuyChon).catch(function (e) {
            if ((e && e.name === 'AbortError') || !tuyChon.startIn) throw e;
            // handle gốc không dùng làm thư mục mở sẵn được (vd. lấy lại từ IndexedDB sau F5) → mở hộp Lưu không startIn
            delete tuyChon.startIn;
            return window.showSaveFilePicker(tuyChon);
        });
    }

    function luu() {
        if (!duocSua || dangLuu || dangMo || !khung.dataset.daMo || !window.CadXem) return;
        dangLuu = true;
        capNhatNutLuu();

        var blob;
        chonDich().then(function (dich) {
            baoTrangThai('Đang lưu...', 'dang');
            // Nhường một nhịp để thanh trạng thái kịp vẽ trước khi xuất DXF (chặn luồng chính)
            return new Promise(function (ok) { setTimeout(ok, 30); }).then(function () {
                blob = new Blob([window.CadXem.xuatDxf()], { type: 'application/dxf' });
                if (!dich) { taiVe(blob, tenDxf(tenFile)); return tenDxf(tenFile); }
                return ghiVao(dich, blob).then(function () { tayCam = dich; return dich.name; });
            });
        }).then(function (tenMoi) {
            danhDauDaLuu(tenMoi);
            baoTrangThai('Đã lưu ' + tenMoi + ' lúc ' + new Date().toLocaleTimeString('vi-VN'), 'tot');
            // Giữ bản đã sửa cho F5
            return luuBanVe(new File([blob], tenMoi, { type: 'application/dxf' })).catch(function () { });
        }).catch(function (e) {
            if (e && e.name === 'AbortError') { baoTrangThai('Chưa lưu (đã huỷ chọn nơi lưu)', 'dang'); return; }
            baoTrangThai('Lưu không được: ' + ((e && e.message) || 'lỗi không rõ'), 'loi');
        }).then(function () {
            dangLuu = false;
            capNhatNutLuu();
        });
    }
    if (nutLuu) nutLuu.addEventListener('click', luu);
    // Ctrl+S: bắt ở pha capture để trình duyệt không mở hộp "Lưu trang"
    document.addEventListener('keydown', function (ev) {
        if ((ev.ctrlKey || ev.metaKey) && !ev.shiftKey && !ev.altKey && (ev.key === 's' || ev.key === 'S')) {
            if (!duocSua || !khung.dataset.daMo) return;
            ev.preventDefault();
            ev.stopPropagation();
            luu();
        }
    }, true);

    // Rời trang khi còn thay đổi chưa lưu → trình duyệt hỏi lại
    window.addEventListener('beforeunload', function (ev) {
        if (!chuaLuu) return;
        ev.preventDefault();
        ev.returnValue = '';
    });

    // ---- Vào trang / F5: có bản vẽ đã lưu thì mở lại luôn ----
    docBanVe().then(function (ban) {
        if (!ban || !ban.blob) return;
        var file = ban.blob instanceof File ? ban.blob : new File([ban.blob], ban.ten || 'ban-ve.dwg');
        moFile(file, true, ban.tayCam || ban.tayCamGoc || null);
    }).catch(function () { /* không đọc được kho: giữ màn chọn file như cũ */ });
})();
