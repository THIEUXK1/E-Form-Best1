// Trang soạn /TaiLieuOffice/{id}: nhúng OnlyOffice Docs (api.js nạp từ máy chủ OnlyOffice).
// Cấu hình trình soạn do server ký JWT (/CauHinh) — trang này không giữ secret. OnlyOffice tự lưu bản nháp trên máy chủ
// của nó; FILE trên share BanVeIT được ghi khi người dùng bấm Lưu/Ctrl+S (forcesave) hoặc khi mọi người đóng tài liệu.
(function () {
    'use strict';

    var api = window.TksdApi;
    var khung = document.getElementById('tlo-khung');
    var oLoi = document.getElementById('tlo-bao-loi');
    var oTrangThai = document.getElementById('tksd-trang-thai');
    var oTen = document.getElementById('tksd-ten');
    var hopChiaSe = document.getElementById('tksd-hop-chia-se');
    var oCongKhai = document.getElementById('tksd-cong-khai');
    var oLink = document.getElementById('tksd-link');
    var oGhiChuChiaSe = document.getElementById('tksd-chia-se-ghi-chu');
    var oDuongDan = document.getElementById('tksd-duong-dan');

    var id = parseInt(khung.dataset.id, 10) || 0;
    var duocSua = khung.dataset.duocSua === '1';
    var tenDaLuu = oTen.value;
    var coThayDoi = false;

    function baoTrangThai(chu, loai) {
        oTrangThai.textContent = chu;
        oTrangThai.className = 'tksd-trang-thai' + (loai ? ' ' + loai : '');
    }

    function baoLoiLon(chu) {
        oLoi.textContent = chu;
        oLoi.hidden = false;
        baoTrangThai('Không mở được trình soạn', 'loi');
    }

    function gioPhut() {
        var d = new Date();
        return ('0' + d.getHours()).slice(-2) + ':' + ('0' + d.getMinutes()).slice(-2);
    }

    function hienDuongDan(duongDan) {
        oDuongDan.textContent = duongDan ? 'File trên máy chủ: ' + duongDan : '';
    }

    oLink.value = window.location.origin + '/TaiLieuOffice/' + id;
    oCongKhai.disabled = !duocSua;

    // ---- Mở trình soạn ----
    if (typeof window.DocsAPI === 'undefined') {
        baoLoiLon('Không kết nối được máy chủ OnlyOffice (chưa cấu hình hoặc máy chủ đang tắt). Báo IT kiểm tra.');
    } else {
        api.goiJson('/TaiLieuOffice/' + id + '/CauHinh')
            .then(function (kq) {
                if (!kq.thanhCong) { baoLoiLon(kq.thongBao || 'Không lấy được cấu hình trình soạn.'); return; }
                hienDuongDan(kq.duLieu.duongDan);
                var cfg = kq.duLieu.cauHinh;
                // width/height/events không nằm trong token đã ký
                cfg.width = '100%';
                cfg.height = '100%';
                cfg.events = {
                    onAppReady: function () { baoTrangThai(duocSua ? 'Sẵn sàng · Ctrl+S để ghi file' : 'Chỉ xem', ''); },
                    onDocumentStateChange: function (ev) {
                        if (!duocSua) return;
                        if (ev.data) { coThayDoi = true; baoTrangThai('Đang sửa...', 'chua'); }
                        else if (coThayDoi) baoTrangThai('Đã đồng bộ lúc ' + gioPhut() + ' · Ctrl+S để ghi file lên máy chủ', 'tot');
                    },
                    onError: function (ev) {
                        var d = ev && ev.data;
                        baoTrangThai('Lỗi trình soạn: ' + ((d && (d.errorDescription || d.errorCode)) || 'không rõ'), 'loi');
                    },
                    onWarning: function (ev) {
                        var d = ev && ev.data;
                        if (d && d.warningDescription) baoTrangThai(d.warningDescription, 'chua');
                    }
                };
                new window.DocsAPI.DocEditor('tlo-trinh-soan', cfg);
            })
            .catch(function (e) { baoLoiLon('Không lấy được cấu hình trình soạn: ' + e.message); });
    }

    // ---- Đổi tên trên ô tiêu đề: Enter/bỏ chọn là lưu, Esc là huỷ ----
    function luuTen() {
        var ten = oTen.value.trim();
        if (!ten) { oTen.value = tenDaLuu; return; }
        if (ten === tenDaLuu) return;
        oTen.disabled = true;
        api.goiJson('/TaiLieuOffice/' + id + '/CapNhat', { method: 'POST', body: JSON.stringify({ ten: ten }) })
            .then(function (kq) {
                if (!kq.thanhCong) throw new Error(kq.thongBao || 'Đổi tên không thành công.');
                oTen.value = tenDaLuu = kq.duLieu.ten;
                document.title = tenDaLuu;
                hienDuongDan(kq.duLieu.duongDan);
                baoTrangThai('Đã đổi tên' + (kq.duLieu.canhBaoFile ? ' · ' + kq.duLieu.canhBaoFile : ''), kq.duLieu.canhBaoFile ? 'chua' : 'tot');
            })
            .catch(function (e) { oTen.value = tenDaLuu; baoTrangThai(e.message, 'loi'); })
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
    });
    document.addEventListener('click', function (ev) {
        if (!hopChiaSe.hidden && !hopChiaSe.contains(ev.target)) hopChiaSe.hidden = true;
    });
    oCongKhai.addEventListener('change', function () {
        var muon = oCongKhai.checked;
        oCongKhai.disabled = true;
        api.goiJson('/TaiLieuOffice/' + id + '/CapNhat', { method: 'POST', body: JSON.stringify({ congKhai: muon }) })
            .then(function (kq) {
                if (!kq.thanhCong) throw new Error(kq.thongBao || 'Không đổi được chia sẻ.');
                oCongKhai.checked = kq.duLieu.congKhai;
                oGhiChuChiaSe.textContent = kq.duLieu.congKhai ? 'Ai có link và đã đăng nhập E-Form đều mở xem được.' : 'Riêng tư: chỉ bạn (và quản trị IT) mở được.';
            })
            .catch(function (e) { oCongKhai.checked = !muon; oGhiChuChiaSe.textContent = e.message; })
            .then(function () { oCongKhai.disabled = !duocSua; });
    });
    document.getElementById('tksd-chep-link').addEventListener('click', function () {
        var xong = function () { oGhiChuChiaSe.textContent = 'Đã chép link.'; };
        if (navigator.clipboard && window.isSecureContext) {
            navigator.clipboard.writeText(oLink.value).then(xong, function () { oLink.select(); });
        } else {
            oLink.select();
            try { if (document.execCommand('copy')) xong(); } catch (e) { /* để người dùng tự Ctrl+C */ }
        }
    });

    // Hộp "Mở" vừa đổi tên / công khai / xoá đúng tài liệu đang mở → đồng bộ đầu trang
    document.addEventListener('tksd:capnhat', function (ev) {
        if (ev.detail.loaiMuc !== 'office' || String(ev.detail.id) !== String(id)) return;
        if (ev.detail.xoa) { baoTrangThai('Tài liệu này đã bị xoá', 'loi'); return; }
        oTen.value = tenDaLuu = ev.detail.duLieu.ten;
        oCongKhai.checked = ev.detail.duLieu.congKhai;
    });
})();
