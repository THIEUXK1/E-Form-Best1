// Trang vẽ /ThietKeSoDo[/{id}]: nhúng draw.io tự host (/drawio) chế độ embed, nói chuyện bằng postMessage (proto=json).
// draw.io chỉ vẽ; nạp/lưu đều qua server E-Form. Luồng:
//   iframe báo 'init' → gửi 'load' (sơ đồ có id thì lấy XML từ server, chưa có id thì trống)
//   Lưu / Ctrl+S → iframe báo 'save' → xin 'export' SVG làm ảnh xem trước → POST
//     chưa có id: /ThietKeSoDo/LuuMoi tạo bản ghi rồi đổi URL sang /ThietKeSoDo/{id} (history, không tải lại)
//     có id: /ThietKeSoDo/{id}/Luu kèm phienBan để không ghi đè bản người khác vừa lưu
//   'autosave' chỉ đánh dấu "chưa lưu" để cảnh báo khi rời trang (không tự ghi server).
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
    var thamSo = [
        'embed=1', 'proto=json', 'spin=1', 'lang=vi', 'offline=1', 'stealth=1', 'pwa=0',
        'libraries=1', 'noExitBtn=1', 'saveAndExit=0', 'modified=unsavedChanges', 'keepmodified=1'
    ];
    if (!duocSua) thamSo.push('chrome=0'); // chỉ xem: ẩn toàn bộ công cụ sửa
    khung.src = '/drawio/index.html?' + thamSo.join('&');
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

    function napNoiDung() {
        if (!idSoDo) {
            guiIframe({ action: 'load', xml: '', autosave: 1 });
            baoTrangThai('Chưa lưu · Ctrl+S để lưu', '');
            return;
        }
        api.goiJson('/ThietKeSoDo/' + idSoDo + '/NoiDung')
            .then(function (kq) {
                if (!kq.thanhCong) { baoTrangThai(kq.thongBao || 'Không tải được sơ đồ.', 'loi'); return; }
                var d = kq.duLieu;
                phienBan = d.phienBan;
                oTen.value = tenDaLuu = d.ten;
                datTieuDe(d.ten);
                guiIframe({ action: 'load', xml: d.noiDung || '', autosave: 1 }); // không gửi title: tên đã hiện ở đầu trang, draw.io sẽ lặp lại ở góc phải
                baoTrangThai(duocSua ? 'Mọi thay đổi đã lưu' : '', '');
            })
            .catch(function (e) { baoTrangThai('Không tải được sơ đồ: ' + e.message, 'loi'); });
    }

    function xinAnhXemTruoc(xml) {
        return new Promise(function (resolve) {
            // Không có ảnh vẫn lưu được → hết 8 giây thì bỏ qua ảnh
            var hen = setTimeout(function () { choAnh = null; resolve(null); }, 8000);
            choAnh = function (data) { clearTimeout(hen); choAnh = null; resolve(data); };
            guiIframe({ action: 'export', format: 'svg', xml: xml });
        });
    }

    function luu(xml) {
        if (!duocSua || dangLuu || daXoa) return;
        dangLuu = true;
        baoTrangThai('Đang lưu...', 'dang');
        guiIframe({ action: 'spinner', show: true, messageKey: 'saving' });
        xinAnhXemTruoc(xml)
            .then(function (anh) {
                var url = idSoDo ? '/ThietKeSoDo/' + idSoDo + '/Luu' : '/ThietKeSoDo/LuuMoi';
                var body = idSoDo
                    ? { noiDung: xml, anhXemTruoc: anh, phienBan: phienBan }
                    : { ten: oTen.value.trim(), noiDung: xml, anhXemTruoc: anh, maGui: maGuiMoi };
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
                    capNhatChiaSe();
                }
                phienBan = kq.duLieu.phienBan;
                chuaLuu = false;
                baoTrangThai('Đã lưu lúc ' + gioPhut(), 'tot');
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
                napNoiDung();
                break;
            case 'autosave':
                if (duocSua && !chuaLuu) { chuaLuu = true; baoTrangThai('Có thay đổi chưa lưu · Ctrl+S', 'chua'); }
                break;
            case 'save':
                luu(thu.xml);
                break;
            case 'export':
                if (choAnh) choAnh(typeof thu.data === 'string' && thu.data.indexOf('data:image/svg+xml;base64,') === 0 ? thu.data : null);
                break;
        }
    });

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
                baoTrangThai('Đã đổi tên', 'tot');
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
        if (String(ev.detail.id) !== String(idSoDo)) return;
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
