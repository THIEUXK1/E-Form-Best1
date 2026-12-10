// Trang vẽ /ThietKeSoDo[/{id}]: nhúng draw.io tự host (/drawio) chế độ embed, nói chuyện bằng postMessage (proto=json).
// draw.io chỉ vẽ; nạp/lưu đều qua server E-Form. Luồng:
//   iframe báo 'init' → gửi 'load' (sơ đồ có id thì lấy XML từ server, chưa có id thì trống)
//   Lưu / Ctrl+S → iframe báo 'save' → xin 'export' SVG làm ảnh xem trước → POST
//     chưa có id: /ThietKeSoDo/LuuMoi tạo bản ghi rồi đổi URL sang /ThietKeSoDo/{id} (history, không tải lại)
//     có id: /ThietKeSoDo/{id}/Luu kèm phienBan để không ghi đè bản người khác vừa lưu
//   'autosave' chỉ đánh dấu "chưa lưu" để cảnh báo khi rời trang (không tự ghi server).
// File Visio: postMessage của draw.io không có định dạng vsdx nên lấy thẳng đối tượng EditorUi trong iframe
// (cùng gốc, bắt qua App.prototype.getCurrentFile), rồi gọi importVisio / VsdxExport (tự host, xem napLopVsdx).
//   Nút "Mở file Visio" → importVisio ra XML → nạp như sơ đồ mới chưa lưu, giữ file gốc tới lần lưu đầu.
//   Mỗi lần lưu xuất kèm .vsdx (base64) → server ghi .drawio + .vsdx ra thư mục BanVeIT; xuất lỗi vẫn lưu bình thường.
(function () {
    'use strict';

    var api = window.TksdApi;
    var khung = document.getElementById('tksd-khung');
    var oTrangThai = document.getElementById('tksd-trang-thai');
    var oTen = document.getElementById('tksd-ten');
    var hopChiaSe = document.getElementById('tksd-hop-chia-se');
    var oCongKhai = document.getElementById('tksd-cong-khai');
    var oLink = document.getElementById('tksd-link');
    var oGhiChuChiaSe = document.getElementById('tksd-chia-se-ghi-chu');

    var idSoDo = parseInt(khung.dataset.id, 10) || 0;
    var duocSua = khung.dataset.duocSua === '1';
    var tenDaLuu = oTen.value;
    var phienBan = 0;
    var chuaLuu = false;
    var dangLuu = false;
    var daXoa = false;
    var maGuiMoi = api.taoMaGui(); // giữ nguyên tới khi tạo xong → bấm lưu 2 lần không sinh 2 sơ đồ
    var choAnh = null;
    var oDuongDan = document.getElementById('tksd-duong-dan');
    var oFileVisio = document.getElementById('tksd-file-visio');
    var editorUi = null;     // EditorUi của draw.io trong iframe, có sau 'init'
    var visioCho = null;     // file .vsdx người dùng chọn khi draw.io chưa tải xong, mở khi có editorUi
    var fileGocCho = null;   // { ten, base64 } file Visio vừa mở, gửi kèm lần lưu đầu rồi bỏ
    var VSDX_TOI_DA = 15 * 1024 * 1024;

    function hienDuongDan(duongDan) {
        if (!oDuongDan) return;
        oDuongDan.textContent = duongDan ? 'File trên máy chủ: ' + duongDan + '.vsdx / .drawio' : '';
    }

    // Blob/File → base64 (bỏ tiền tố data:...;base64,)
    function sangBase64(duLieu) {
        return new Promise(function (resolve, reject) {
            if (typeof duLieu === 'string') {
                var i = duLieu.indexOf('base64,');
                resolve(i >= 0 ? duLieu.slice(i + 7) : duLieu);
                return;
            }
            var doc = new FileReader();
            doc.onload = function () { var s = String(doc.result); resolve(s.slice(s.indexOf(',') + 1)); };
            doc.onerror = function () { reject(doc.error || new Error('Không đọc được file.')); };
            doc.readAsDataURL(duLieu);
        });
    }

    /// Xuất sơ đồ đang mở trong draw.io ra .vsdx (base64); không xuất được thì trả null, KHÔNG chặn việc lưu.
    // Bộ draw.io tự host (bản mới) đã bỏ VsdxExport (chỉ còn cho bản Atlassian) → E-Form tự host 2 file lấy từ
    // mã nguồn mở draw.io cũ ở /drawio/js/vsdx-export/, nạp vào iframe lần đầu cần xuất (~100 KB).
    var napVsdxExport = null;
    function coVsdxExport(w) {
        return typeof w.VsdxExport === 'function' && typeof w.mxVsdxCanvas2D === 'function';
    }
    function napLopVsdx() {
        var w = khung.contentWindow;
        if (coVsdxExport(w)) return Promise.resolve(true);
        if (napVsdxExport) return napVsdxExport;
        var nap = function (ten) {
            return new Promise(function (ok, loi) {
                var s = w.document.createElement('script');
                s.src = '/drawio/js/vsdx-export/' + ten + '?v=1';
                s.onload = ok;
                s.onerror = function () { loi(new Error('Không tải được ' + ten)); };
                w.document.head.appendChild(s);
            });
        };
        // mxVsdxCanvas2D trước: VsdxExport tạo nó ngay trong hàm dựng
        napVsdxExport = nap('mxVsdxCanvas2D.js').then(function () { return nap('VsdxExport.js'); })
            .then(function () { return coVsdxExport(w); })
            .catch(function () { napVsdxExport = null; return false; }); // lần lưu sau thử lại
        return napVsdxExport;
    }

    function xuatVsdx() {
        if (!editorUi || !khung.contentWindow) return Promise.resolve(null);
        return napLopVsdx().then(function (co) { return co ? xuatVsdxDaNap() : null; });
    }

    function xuatVsdxDaNap() {
        return new Promise(function (resolve) {
            var w = khung.contentWindow;
            // VsdxExport giao kết quả qua editorUi.saveData(ten, 'vsdx', base64, mime, true) (bình thường là tải file về)
            // → chặn tạm đúng lần gọi vsdx để lấy blob, các lần khác chạy như cũ.
            var coRieng = Object.prototype.hasOwnProperty.call(editorUi, 'saveData');
            var goc = editorUi.saveData;
            var xong = false;
            function ket(kq) {
                if (xong) return;
                xong = true;
                clearTimeout(hen);
                if (coRieng) editorUi.saveData = goc; else delete editorUi.saveData;
                resolve(kq);
            }
            var hen = setTimeout(function () { ket(null); }, 15000);
            editorUi.saveData = function (ten, dinhDang, duLieu) {
                if (dinhDang === 'vsdx') { sangBase64(duLieu).then(ket, function () { ket(null); }); return; }
                return goc.apply(this, arguments);
            };
            try {
                if (new w.VsdxExport(editorUi).exportCurrentDiagrams() === false) ket(null);
            } catch (e) { ket(null); }
        });
    }

    function baoTrangThai(chu, loai) {
        oTrangThai.textContent = chu;
        oTrangThai.className = 'tksd-trang-thai' + (loai ? ' ' + loai : '');
    }

    function gioPhut() {
        var d = new Date();
        return ('0' + d.getHours()).slice(-2) + ':' + ('0' + d.getMinutes()).slice(-2);
    }

    function guiIframe(thu) {
        khung.contentWindow.postMessage(JSON.stringify(thu), window.location.origin);
    }

    function datTieuDe(ten) {
        document.title = ten + ' - Thiết kế sơ đồ';
    }

    function capNhatChiaSe() {
        oLink.value = idSoDo ? window.location.origin + '/ThietKeSoDo/' + idSoDo : '';
        oCongKhai.disabled = !duocSua || !idSoDo;
        oGhiChuChiaSe.textContent = !idSoDo
            ? 'Lưu sơ đồ (Ctrl+S) trước rồi mới chia sẻ được.'
            : (oCongKhai.checked ? 'Ai có link và đã đăng nhập E-Form đều mở xem được.' : 'Riêng tư: chỉ bạn (và quản trị IT) mở được.');
    }

    // Tham số draw.io: embed + proto=json; offline/stealth/pwa=0 để KHÔNG gọi ra Internet — mọi thứ chạy từ /drawio.
    // Ngôn ngữ draw.io theo lựa chọn chung của E-Form (siteLangGlobal, cùng nút ở các layout khác);
    // draw.io dùng mã 'zh' cho tiếng Trung giản thể (resources/dia_zh.txt).
    var maNgonNgu = { 'vi': 'vi', 'en': 'en', 'zh-CN': 'zh' }[localStorage.getItem('siteLangGlobal') || 'vi'] || 'vi';
    var thamSo = [
        'embed=1', 'proto=json', 'spin=1', 'lang=' + maNgonNgu, 'offline=1', 'stealth=1', 'pwa=0',
        'libraries=1', 'noExitBtn=1', 'saveAndExit=0', 'modified=unsavedChanges', 'keepmodified=1'
    ];
    if (!duocSua) thamSo.push('chrome=0'); // chỉ xem: ẩn toàn bộ công cụ sửa
    khung.src = '/drawio/index.html?' + thamSo.join('&');
    setTimeout(anManCho, 15000); // phòng iframe không bao giờ báo 'load' → màn chờ không che mãi
    capNhatChiaSe();

    // Hàng menu draw.io thụt sang phải để nhường chỗ logo cao 2 hàng (giống bố cục app draw.io).
    // iframe cùng gốc nên chèn được <style>; lỗi thì bỏ qua, chỉ lệch giao diện.
    function chenCssIframe() {
        try {
            var d = khung.contentDocument;
            if (!d || d.getElementById('tksd-css')) return;
            var st = d.createElement('style');
            st.id = 'tksd-css';
            st.textContent = '.geEditor.geCompactMode>.geMenubarContainer>.geMenubar{padding-left:52px!important}';
            d.head.appendChild(st);
        } catch (e) { /* bỏ qua */ }
    }

    // Ẩn màn chờ (logo) phủ trên iframe; mờ dần rồi gỡ khỏi DOM
    function anManCho() {
        var manCho = document.getElementById('tksd-man-cho');
        if (!manCho || manCho.classList.contains('tksd-an')) return;
        manCho.classList.add('tksd-an');
        setTimeout(function () { manCho.remove(); }, 350);
    }

    function napNoiDung() {
        if (!idSoDo) {
            guiIframe({ action: 'load', xml: '', autosave: 1 });
            baoTrangThai('Chưa lưu · Ctrl+S để lưu', '');
            return;
        }
        api.goiJson('/ThietKeSoDo/' + idSoDo + '/NoiDung')
            .then(function (kq) {
                if (!kq.thanhCong) { anManCho(); baoTrangThai(kq.thongBao || 'Không tải được sơ đồ.', 'loi'); return; }
                var d = kq.duLieu;
                phienBan = d.phienBan;
                oTen.value = tenDaLuu = d.ten;
                datTieuDe(d.ten);
                guiIframe({ action: 'load', xml: d.noiDung || '', autosave: 1 }); // không gửi title: tên đã hiện ở đầu trang, draw.io sẽ lặp lại ở góc phải
                hienDuongDan(d.duongDan);
                baoTrangThai(duocSua ? 'Mọi thay đổi đã lưu' : '', '');
            })
            .catch(function (e) { anManCho(); baoTrangThai('Không tải được sơ đồ: ' + e.message, 'loi'); });
    }

    function xinAnhXemTruoc(xml) {
        return new Promise(function (resolve) {
            // Không có ảnh vẫn lưu được → hết 8 giây thì bỏ qua ảnh
            var hen = setTimeout(function () { choAnh = null; resolve(null); }, 8000);
            choAnh = function (data) {
                clearTimeout(hen); choAnh = null;
                resolve(data && data.indexOf('data:image/svg+xml;base64,') === 0 ? data : null);
            };
            guiIframe({ action: 'export', format: 'svg', xml: xml });
        });
    }

    // ---- Tải về máy: sơ đồ đang hiện trong trình vẽ (kể cả phần chưa lưu), không ghi gì lên server ----
    function tenFileTai() {
        var ten = (oTen.value || '').trim() || 'So do';
        return ten.replace(/[\\/:*?"<>|]+/g, '_').slice(0, 150);
    }

    function taiFile(base64, mime, tenFile) {
        var nhiPhan = atob(base64);
        var mang = new Uint8Array(nhiPhan.length);
        for (var i = 0; i < nhiPhan.length; i++) mang[i] = nhiPhan.charCodeAt(i);
        var url = URL.createObjectURL(new Blob([mang], { type: mime }));
        var a = document.createElement('a');
        a.href = url;
        a.download = tenFile;
        document.body.appendChild(a);
        a.click();
        a.remove();
        setTimeout(function () { URL.revokeObjectURL(url); }, 10000);
    }

    function xuatPng() {
        return new Promise(function (resolve) {
            if (choAnh) { resolve(null); return; } // đang xin ảnh cho lần lưu: tránh lẫn kết quả
            var hen = setTimeout(function () { choAnh = null; resolve(null); }, 20000);
            choAnh = function (data) {
                clearTimeout(hen); choAnh = null;
                resolve(data && data.indexOf('data:image/png;base64,') === 0 ? data.slice(22) : null);
            };
            guiIframe({ action: 'export', format: 'png', spinKey: 'export' });
        });
    }

    var hopTai = document.getElementById('tksd-tai-ve');
    var dsTai = document.getElementById('tksd-tai-ve-ds');
    var nutTai = document.getElementById('tksd-nut-tai');
    function batTatDsTai(hien) {
        if (dsTai) dsTai.hidden = !hien;
    }
    function taiVe(dinhDang) {
        var cacNut = dsTai.querySelectorAll('button');
        var khoa = function (k) { cacNut.forEach(function (b) { b.disabled = k; }); nutTai.disabled = k; };
        var ten = tenFileTai();
        var trangThaiCu = oTrangThai.textContent, loaiCu = oTrangThai.className.replace('tksd-trang-thai', '').trim();
        khoa(true);
        batTatDsTai(false);
        baoTrangThai('Đang chuẩn bị file tải về...', 'dang');
        var viec;
        if (dinhDang === 'drawio') {
            viec = Promise.resolve().then(function () {
                if (!editorUi) return null;
                var xml = editorUi.getFileData(true);
                return xml ? btoa(unescape(encodeURIComponent(xml))) : null; // UTF-8 → base64
            }).then(function (b) { if (b) taiFile(b, 'application/xml', ten + '.drawio'); return b; });
        } else if (dinhDang === 'png') {
            viec = xuatPng().then(function (b) { if (b) taiFile(b, 'image/png', ten + '.png'); return b; });
        } else {
            viec = xuatVsdx().then(function (b) { if (b) taiFile(b, 'application/vnd.ms-visio.drawing', ten + '.vsdx'); return b; });
        }
        viec.then(function (b) {
            if (b) baoTrangThai(trangThaiCu, loaiCu);
            else baoTrangThai('Không tạo được file tải về, thử lại sau vài giây.', 'loi');
        }, function (e) {
            baoTrangThai('Không tạo được file tải về: ' + ((e && e.message) || 'lỗi không rõ'), 'loi');
        }).then(function () { khoa(false); });
    }
    if (hopTai && dsTai && nutTai) {
        nutTai.addEventListener('click', function (ev) { ev.stopPropagation(); batTatDsTai(dsTai.hidden); });
        dsTai.addEventListener('click', function (ev) {
            var nut = ev.target.closest('button[data-tai]');
            if (nut && !nut.disabled) taiVe(nut.dataset.tai);
        });
        document.addEventListener('click', function (ev) { if (!hopTai.contains(ev.target)) batTatDsTai(false); });
        document.addEventListener('keydown', function (ev) { if (ev.key === 'Escape') batTatDsTai(false); });
        // Bấm vào trình vẽ (iframe) không phát click ở trang này, chỉ làm trang mất focus → đóng danh sách
        window.addEventListener('blur', function () { batTatDsTai(false); });
    }

    function luu(xml) {
        if (!duocSua || dangLuu || daXoa) return;
        dangLuu = true;
        baoTrangThai('Đang lưu...', 'dang');
        guiIframe({ action: 'spinner', show: true, messageKey: 'saving' });
        var anhXemTruoc = null;
        xinAnhXemTruoc(xml)
            .then(function (anh) { anhXemTruoc = anh; return xuatVsdx(); })
            .then(function (vsdx) {
                return Promise.all([sangBase64(new Blob([xml], { type: 'text/plain;charset=utf-8' })), vsdx]);
            })
            .then(function (kq) {
                // WAF của nginx chặn 403 body có "<svg", "data:image/…", "&lt;b&gt;"… (XML draw.io luôn có)
                // → gửi XML (UTF-8) và ảnh dạng base64 trần, server giải mã lại
                var noiDungB64 = kq[0], vsdx = kq[1];
                var i = anhXemTruoc ? anhXemTruoc.indexOf('base64,') : -1;
                var anhB64 = i >= 0 ? anhXemTruoc.slice(i + 7) : null;
                var url = idSoDo ? '/ThietKeSoDo/' + idSoDo + '/Luu' : '/ThietKeSoDo/LuuMoi';
                var body = idSoDo
                    ? { noiDungB64: noiDungB64, anhB64: anhB64, phienBan: phienBan, vsdx: vsdx }
                    : {
                        ten: oTen.value.trim(), noiDungB64: noiDungB64, anhB64: anhB64, maGui: maGuiMoi, vsdx: vsdx,
                        fileGoc: fileGocCho ? fileGocCho.base64 : null, tenFileGoc: fileGocCho ? fileGocCho.ten : null
                    };
                return api.goiJson(url, { method: 'POST', body: JSON.stringify(body) });
            })
            .then(function (kq) {
                if (!kq.thanhCong) {
                    baoTrangThai(kq.thongBao || 'Lưu không thành công.', 'loi');
                    guiIframe({ action: 'status', message: kq.xungDot ? 'Chưa lưu — có người vừa lưu bản khác' : 'Lưu lỗi', modified: true });
                    return;
                }
                if (!idSoDo) {
                    // Sơ đồ mới vừa có id: đổi URL để bookmark/chia sẻ được, không tải lại trang
                    idSoDo = kq.duLieu.idSoDo;
                    khung.dataset.id = idSoDo;
                    oTen.value = tenDaLuu = kq.duLieu.ten;
                    datTieuDe(tenDaLuu);
                    history.replaceState(null, '', '/ThietKeSoDo/' + idSoDo);
                    maGuiMoi = api.taoMaGui();
                    fileGocCho = null;
                    capNhatChiaSe();
                }
                phienBan = kq.duLieu.phienBan;
                chuaLuu = false;
                if (kq.duLieu.duongDan) hienDuongDan(kq.duLieu.duongDan);
                if (kq.duLieu.canhBaoFile) baoTrangThai('Đã lưu lúc ' + gioPhut() + ' · ' + kq.duLieu.canhBaoFile, 'chua');
                else baoTrangThai('Đã lưu lúc ' + gioPhut(), 'tot');
                guiIframe({ action: 'status', message: 'Đã lưu lúc ' + gioPhut(), modified: false });
            })
            .catch(function (e) {
                // Giữ nguyên bản đang vẽ trong iframe, bấm lưu lại được
                baoTrangThai('Lưu lỗi: ' + e.message, 'loi');
                guiIframe({ action: 'status', message: 'Lưu lỗi', modified: true });
            })
            .then(function () {
                dangLuu = false;
                guiIframe({ action: 'spinner', show: false });
            });
    }

    window.addEventListener('message', function (ev) {
        if (ev.source !== khung.contentWindow || ev.origin !== window.location.origin) return;
        if (typeof ev.data !== 'string' || ev.data.charAt(0) !== '{') return;
        var thu;
        try { thu = JSON.parse(ev.data); } catch (e) { return; }

        switch (thu.event) {
            case 'init':
                chenCssIframe();
                layEditorUi();
                napNoiDung();
                break;
            case 'load':
                anManCho(); // draw.io đã vẽ xong sơ đồ → bỏ màn chờ logo
                break;
            case 'autosave':
                if (duocSua && !chuaLuu) { chuaLuu = true; baoTrangThai('Có thay đổi chưa lưu · Ctrl+S', 'chua'); }
                break;
            case 'save':
                luu(thu.xml);
                break;
            case 'export':
                if (choAnh) choAnh(typeof thu.data === 'string' ? thu.data : null); // bên gọi tự kiểm đúng định dạng
                break;
        }
    });

    // Lấy EditorUi trong iframe. Không dùng Draw.loadPlugin: với offline=1 draw.io không tạo window.Draw
    // (đã thử: Draw undefined) nên trước đây editorUi luôn null → "Mở file Visio" báo chưa sẵn sàng.
    // Cách làm: bọc App.prototype.getCurrentFile — draw.io gọi hàm này ngay khi xử lý action 'load'
    // gửi sau 'init' — lần gọi đầu bắt được this là đối tượng App (kế thừa EditorUi), rồi trả hàm gốc.
    function layEditorUi() {
        try {
            var w = khung.contentWindow;
            var P = w && w.App && w.App.prototype;
            if (!P || typeof P.getCurrentFile !== 'function' || P.getCurrentFile.tksdBoc) return;
            var goc = P.getCurrentFile;
            var boc = function () {
                if (!editorUi && this instanceof w.EditorUi) {
                    editorUi = this;
                    P.getCurrentFile = goc;
                    anMenuHoTro();
                    if (visioCho) { var f = visioCho; visioCho = null; moFileVisio(f); }
                }
                return goc.apply(this, arguments);
            };
            boc.tksdBoc = true;
            P.getCurrentFile = boc;
        } catch (e) { editorUi = null; } // không lấy được: vẫn vẽ/lưu .drawio, chỉ mất phần Visio
    }

    // Bỏ menu "Hỗ trợ" (Help) của draw.io: toàn link ra trang draw.io/Internet, người dùng nội bộ không cần.
    // Tìm theo tên menu đã dịch (mxResources) nên đúng cả vi/en/zh; draw.io có thể vẽ lại hàng menu
    // (đổi chế độ xem...) → theo dõi bằng MutationObserver để ẩn lại.
    function anMenuHoTro() {
        try {
            var w = khung.contentWindow, d = khung.contentDocument;
            var ten = w.mxResources && w.mxResources.get('help');
            if (!ten || !d) return;
            var an = function () {
                // Mỗi mục menu là phần tử class 'geMenubar' (Menubar.prototype.addMenu trong js/grapheditor/Menus.js)
                d.querySelectorAll('.geMenubarContainer .geMenubar').forEach(function (a) {
                    if (a.textContent.trim() === ten) a.style.display = 'none';
                });
            };
            an();
            // Chỉ theo dõi khung menu (không theo dõi cả body: mỗi thao tác vẽ đổi SVG sẽ gọi an() liên tục)
            var khungMenu = d.querySelector('.geMenubarContainer');
            if (khungMenu) new w.MutationObserver(an).observe(khungMenu, { childList: true, subtree: true });
        } catch (e) { /* không ẩn được: menu vẫn hiện, không ảnh hưởng vẽ/lưu */ }
    }

    // ---- Mở file Visio: chuyển .vsdx thành sơ đồ MỚI chưa lưu, giữ file gốc tới lần lưu đầu ----
    function moFileVisio(file) {
        var ten = file.name || 'Visio.vsdx';
        if (/\.vsd$/i.test(ten)) { baoTrangThai('File .vsd đời cũ: mở bằng Visio rồi Lưu thành (.vsdx) trước.', 'loi'); return; }
        if (!/\.vsdx$/i.test(ten)) { baoTrangThai('Chỉ mở được file Visio .vsdx.', 'loi'); return; }
        if (file.size > VSDX_TOI_DA) { baoTrangThai('File Visio quá lớn (tối đa 15 MB).', 'loi'); return; }
        if (!editorUi) {
            // draw.io (app.min.js ~12 MB) chưa tải xong: giữ file, mở ngay khi bắt được EditorUi
            visioCho = file;
            baoTrangThai('Đang tải trình vẽ, sẽ mở "' + ten + '" ngay khi xong...', 'dang');
            return;
        }
        if (typeof editorUi.importVisio !== 'function') {
            baoTrangThai('Trình vẽ không hỗ trợ đọc file Visio.', 'loi'); return;
        }
        if (chuaLuu && !window.confirm('Sơ đồ đang mở có thay đổi chưa lưu. Vẫn mở file Visio (bỏ các thay đổi đó)?')) return;

        baoTrangThai('Đang đọc file Visio...', 'dang');
        guiIframe({ action: 'spinner', show: true, message: 'Đang đọc file Visio...' });
        var tat = function () { guiIframe({ action: 'spinner', show: false }); };
        sangBase64(file).then(function (base64) {
            editorUi.importVisio(file, function (xml) {
                tat();
                // Thành sơ đồ mới: lần Ctrl+S đầu tạo bản ghi (kèm file gốc), không đè lên sơ đồ đang mở
                idSoDo = 0; phienBan = 0; daXoa = false;
                khung.dataset.id = '0';
                maGuiMoi = api.taoMaGui();
                fileGocCho = { ten: ten, base64: base64 };
                // Chế độ Visio: màn bắt đầu (danh sách Visio) phủ trên trình vẽ → gỡ để thấy sơ đồ vừa mở
                var batDau = document.getElementById('tksd-bat-dau');
                if (batDau) batDau.remove();
                ['tksd-tai-ve', 'tksd-nut-dong'].forEach(function (id) { var n = document.getElementById(id); if (n) n.hidden = false; });
                oTen.value = tenDaLuu = ten.replace(/\.vsdx$/i, '');
                datTieuDe(tenDaLuu);
                history.replaceState(null, '', '/ThietKeSoDo');
                capNhatChiaSe();
                hienDuongDan(null);
                guiIframe({ action: 'load', xml: xml, autosave: 1 });
                chuaLuu = true;
                baoTrangThai('Đã mở "' + ten + '" · Ctrl+S để lưu (bản gốc giữ nguyên, bản sửa ghi .vsdx mới)', 'chua');
            }, function (e) {
                tat();
                baoTrangThai('Không đọc được file Visio: ' + ((e && e.message) || 'file hỏng hoặc không hỗ trợ'), 'loi');
            }, ten);
        }).catch(function (e) { tat(); baoTrangThai('Không đọc được file: ' + e.message, 'loi'); });
    }
    if (oFileVisio) {
        // Nút "Mở file Visio" trên đầu trang chỉ có ở chế độ Visio; màn bắt đầu / hộp Mở bấm thẳng vào input (thiet-ke-so-do.js)
        var nutVisio = document.getElementById('tksd-nut-visio');
        if (nutVisio) nutVisio.addEventListener('click', function () { oFileVisio.click(); });
        oFileVisio.addEventListener('change', function () {
            var f = oFileVisio.files && oFileVisio.files[0];
            oFileVisio.value = ''; // chọn lại cùng file vẫn chạy
            if (f) moFileVisio(f);
        });
    }

    // ---- Kéo thả file .vsdx vào trang (chỉ chế độ Visio, người được sửa) ----
    // Lớp phủ toàn màn hình hiện khi đang kéo file: che cả iframe draw.io để lần thả rơi về trang này
    // (draw.io tự nhận file thả vào sẽ mở thành sơ đồ khác, mất file gốc giữ cho lần lưu đầu).
    if (oFileVisio && document.body.classList.contains('tksd-cd-visio')) {
        var lopTha = document.createElement('div');
        lopTha.className = 'tksd-tha-file';
        lopTha.hidden = true;
        var lopThaHop = document.createElement('div');
        lopThaHop.className = 'tksd-tha-file-hop';
        var lopThaIcon = document.createElement('i');
        lopThaIcon.className = 'fa fa-object-group';
        var lopThaChu = document.createElement('b');
        lopThaChu.textContent = 'Thả file Visio (.vsdx) vào đây để mở';
        lopThaHop.appendChild(lopThaIcon);
        lopThaHop.appendChild(lopThaChu);
        lopTha.appendChild(lopThaHop);
        document.body.appendChild(lopTha);

        var coFile = function (ev) {
            var dt = ev.dataTransfer;
            return !!dt && Array.prototype.indexOf.call(dt.types || [], 'Files') >= 0;
        };
        var hienLopTha = function (ev) {
            if (!coFile(ev)) return;
            ev.preventDefault();
            lopTha.hidden = false;
        };
        document.addEventListener('dragenter', hienLopTha);
        document.addEventListener('dragover', function (ev) {
            if (!coFile(ev)) return;
            ev.preventDefault();
            ev.dataTransfer.dropEffect = 'copy';
            lopTha.hidden = false;
        });
        // Rời lớp phủ (ra ngoài cửa sổ) hoặc bấm Esc thì ẩn
        lopTha.addEventListener('dragleave', function (ev) {
            if (ev.target === lopTha) lopTha.hidden = true;
        });
        document.addEventListener('keydown', function (ev) { if (ev.key === 'Escape') lopTha.hidden = true; });
        document.addEventListener('drop', function (ev) {
            if (!coFile(ev)) return;
            ev.preventDefault();
            lopTha.hidden = true;
            var f = ev.dataTransfer.files && ev.dataTransfer.files[0];
            if (f) moFileVisio(f);
        });
        // Kéo thẳng từ ngoài vào vùng iframe: trang cha không nhận dragenter → nghe trong iframe (cùng gốc) để bật lớp phủ
        khung.addEventListener('load', function () {
            try { khung.contentDocument.addEventListener('dragenter', hienLopTha, true); } catch (e) { /* khác gốc: chỉ nhận khi kéo qua phần trang cha */ }
        });
    }

    // ---- Đổi tên ngay trên ô tiêu đề (như draw.io): Enter/bỏ chọn là lưu, Esc là huỷ ----
    function luuTen() {
        var ten = oTen.value.trim();
        if (!ten) { oTen.value = tenDaLuu; return; }
        if (ten === tenDaLuu) return;
        datTieuDe(ten);
        if (!idSoDo) { tenDaLuu = ten; return; } // chưa lưu: tên đi kèm lần lưu đầu
        oTen.disabled = true;
        api.goiJson('/ThietKeSoDo/' + idSoDo + '/CapNhat', { method: 'POST', body: JSON.stringify({ ten: ten }) })
            .then(function (kq) {
                if (!kq.thanhCong) throw new Error(kq.thongBao || 'Đổi tên không thành công.');
                oTen.value = tenDaLuu = kq.duLieu.ten;
                if (kq.duLieu.duongDan) hienDuongDan(kq.duLieu.duongDan);
                baoTrangThai('Đã đổi tên' + (kq.duLieu.canhBaoFile ? ' · ' + kq.duLieu.canhBaoFile : ''), kq.duLieu.canhBaoFile ? 'chua' : 'tot');
            })
            .catch(function (e) { oTen.value = tenDaLuu; datTieuDe(tenDaLuu); baoTrangThai(e.message, 'loi'); })
            .then(function () { oTen.disabled = false; });
    }
    if (duocSua) {
        oTen.addEventListener('keydown', function (ev) {
            if (ev.key === 'Enter') { ev.preventDefault(); oTen.blur(); }
            else if (ev.key === 'Escape') { oTen.value = tenDaLuu; oTen.blur(); }
        });
        oTen.addEventListener('blur', luuTen);
    }

    // ---- Chia sẻ ----
    document.getElementById('tksd-nut-chia-se').addEventListener('click', function (ev) {
        ev.stopPropagation();
        hopChiaSe.hidden = !hopChiaSe.hidden;
        capNhatChiaSe();
    });
    document.addEventListener('click', function (ev) {
        if (!hopChiaSe.hidden && !hopChiaSe.contains(ev.target)) hopChiaSe.hidden = true;
    });
    oCongKhai.addEventListener('change', function () {
        var muon = oCongKhai.checked;
        oCongKhai.disabled = true;
        api.goiJson('/ThietKeSoDo/' + idSoDo + '/CapNhat', { method: 'POST', body: JSON.stringify({ congKhai: muon }) })
            .then(function (kq) {
                if (!kq.thanhCong) throw new Error(kq.thongBao || 'Không đổi được chia sẻ.');
                oCongKhai.checked = kq.duLieu.congKhai;
                capNhatChiaSe();
            })
            .catch(function (e) { oCongKhai.checked = !muon; capNhatChiaSe(); oGhiChuChiaSe.textContent = e.message; })
            .then(function () { oCongKhai.disabled = !duocSua || !idSoDo; });
    });
    document.getElementById('tksd-chep-link').addEventListener('click', function () {
        if (!oLink.value) return;
        var xong = function () { oGhiChuChiaSe.textContent = 'Đã chép link.'; };
        if (navigator.clipboard && window.isSecureContext) {
            navigator.clipboard.writeText(oLink.value).then(xong, function () { oLink.select(); });
        } else {
            // http nội bộ không có Clipboard API → chọn ô rồi dùng lệnh copy cũ
            oLink.select();
            try { if (document.execCommand('copy')) xong(); } catch (e) { /* để người dùng tự Ctrl+C */ }
        }
    });

    // Hộp "Mở" vừa đổi tên / công khai / xoá đúng sơ đồ đang mở → đồng bộ lại đầu trang
    document.addEventListener('tksd:capnhat', function (ev) {
        if (ev.detail.loaiMuc === 'office' || String(ev.detail.id) !== String(idSoDo)) return;
        if (ev.detail.xoa) {
            daXoa = true; chuaLuu = false;
            baoTrangThai('Sơ đồ này đã bị xoá', 'loi');
            return;
        }
        oTen.value = tenDaLuu = ev.detail.duLieu.ten;
        datTieuDe(tenDaLuu);
        oCongKhai.checked = ev.detail.duLieu.congKhai;
        capNhatChiaSe();
    });

    // Rời trang khi còn thay đổi chưa lưu → trình duyệt hỏi lại
    window.addEventListener('beforeunload', function (ev) {
        if (chuaLuu) { ev.preventDefault(); ev.returnValue = ''; }
    });
})();
