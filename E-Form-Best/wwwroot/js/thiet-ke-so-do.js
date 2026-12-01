// Hộp "Mở sơ đồ" trên trang vẽ /ThietKeSoDo: danh sách sơ đồ theo tab, đổi tên / công khai / xoá bằng AJAX.
// Mở 1 sơ đồ = điều hướng thật sang /ThietKeSoDo/{id} (trang vẽ bookmark được).
// Dùng chung hàm gọi API qua window.TksdApi cho thiet-ke-so-do-ve.js.
(function () {
    'use strict';

    function layToken() {
        var o = document.querySelector('input[name="__RequestVerificationToken"]');
        return o ? o.value : '';
    }

    function goiJson(url, tuyChon) {
        tuyChon = tuyChon || {};
        tuyChon.headers = Object.assign({ 'Accept': 'application/json' }, tuyChon.headers || {});
        if (tuyChon.method === 'POST') {
            tuyChon.headers['Content-Type'] = 'application/json';
            tuyChon.headers['RequestVerificationToken'] = layToken();
        }
        return fetch(url, tuyChon).then(function (res) {
            if (!res.ok) throw new Error(res.status === 413 ? 'Sơ đồ quá lớn để gửi lên máy chủ.' : 'Máy chủ trả lỗi ' + res.status + '.');
            return res.json();
        });
    }

    function taoMaGui() {
        if (window.crypto && crypto.randomUUID) return crypto.randomUUID();
        return 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g, function (c) {
            var r = Math.random() * 16 | 0;
            return (c === 'x' ? r : (r & 0x3 | 0x8)).toString(16);
        });
    }

    window.TksdApi = { goiJson: goiJson, taoMaGui: taoMaGui };

    var hop = document.getElementById('tksd-hop-mo');
    if (!hop) return;
    var luoi = document.getElementById('tksd-luoi');
    var oTrangThai = document.getElementById('tksd-trang-thai-ds');
    var phamVi = 'cua-toi';

    function phanTu(tag, lop, chu) {
        var e = document.createElement(tag);
        if (lop) e.className = lop;
        if (chu != null) e.textContent = chu;
        return e;
    }

    function nutNho(lop, icon, tieuDe) {
        var b = phanTu('button', 'tksd-nut-nho ' + lop);
        b.type = 'button';
        b.title = tieuDe;
        b.appendChild(phanTu('i', 'fa ' + icon));
        return b;
    }

    function veThe(sd) {
        var the = phanTu('div', 'tksd-the');
        the.dataset.id = sd.idSoDo;
        the._sd = sd; // giữ dữ liệu gốc để vẽ lại thẻ sau khi đổi tên / công khai

        var anh = phanTu('a', 'tksd-the-anh');
        anh.href = '/ThietKeSoDo/' + sd.idSoDo;
        if (sd.anhXemTruoc) {
            var img = document.createElement('img');
            img.src = sd.anhXemTruoc; // server chỉ nhận data:image/svg+xml; qua <img> nên script trong SVG không chạy
            img.alt = sd.ten;
            img.loading = 'lazy';
            anh.appendChild(img);
        } else {
            anh.appendChild(phanTu('i', 'fa fa-sitemap tksd-the-trong'));
        }
        the.appendChild(anh);

        var than = phanTu('div', 'tksd-the-than');
        var ten = phanTu('a', 'tksd-the-ten', sd.ten);
        ten.href = '/ThietKeSoDo/' + sd.idSoDo;
        ten.title = sd.ten;
        than.appendChild(ten);
        than.appendChild(phanTu('div', 'tksd-the-phu', (sd.nguoiCapNhat || sd.nguoiTao || '') + ' · ' + sd.ngayCapNhat));
        if (phamVi !== 'cua-toi' && sd.nguoiTao) than.appendChild(phanTu('div', 'tksd-the-phu', 'Chủ: ' + sd.nguoiTao));
        if (sd.congKhai) than.appendChild(phanTu('span', 'tksd-nhan-cong-khai', 'Công khai'));

        if (sd.duocSua) {
            var nut = phanTu('div', 'tksd-the-nut');
            nut.appendChild(nutNho('tksd-doi-ten', 'fa-pencil', 'Đổi tên'));
            var nCk = nutNho('tksd-cong-khai', sd.congKhai ? 'fa-globe' : 'fa-lock',
                sd.congKhai ? 'Đang công khai — bấm để chỉ mình tôi xem' : 'Riêng tư — bấm để mọi người xem được');
            nCk.dataset.congKhai = sd.congKhai ? '1' : '0';
            nut.appendChild(nCk);
            nut.appendChild(nutNho('tksd-nut-do tksd-xoa', 'fa-trash', 'Xoá'));
            than.appendChild(nut);
        }
        than.appendChild(phanTu('div', 'tksd-the-loi'));
        the.appendChild(than);
        return the;
    }

    function napDanhSach() {
        oTrangThai.hidden = false;
        oTrangThai.textContent = 'Đang tải...';
        luoi.replaceChildren();
        goiJson('/ThietKeSoDo/DanhSach?phamVi=' + encodeURIComponent(phamVi))
            .then(function (kq) {
                if (!kq.thanhCong) { oTrangThai.textContent = kq.thongBao || 'Không tải được danh sách.'; return; }
                if (!kq.duLieu.length) {
                    oTrangThai.textContent = phamVi === 'cua-toi'
                        ? 'Bạn chưa có sơ đồ nào. Vẽ rồi bấm Ctrl+S để lưu sơ đồ đầu tiên.'
                        : 'Chưa có sơ đồ nào.';
                    return;
                }
                oTrangThai.hidden = true;
                kq.duLieu.forEach(function (sd) { luoi.appendChild(veThe(sd)); });
            })
            .catch(function (e) { oTrangThai.textContent = 'Không tải được danh sách: ' + e.message; });
    }

    function moHop() { hop.hidden = false; napDanhSach(); }
    function dongHop() { hop.hidden = true; }

    document.getElementById('tksd-nut-mo').addEventListener('click', moHop);
    document.getElementById('tksd-nut-logo').addEventListener('click', moHop);
    document.getElementById('tksd-dong-mo').addEventListener('click', dongHop);
    hop.addEventListener('click', function (ev) { if (ev.target === hop) dongHop(); });
    document.addEventListener('keydown', function (ev) { if (ev.key === 'Escape' && !hop.hidden) dongHop(); });

    hop.addEventListener('click', function (ev) {
        var tab = ev.target.closest('.tksd-tab-nut');
        if (tab) {
            hop.querySelectorAll('.tksd-tab-nut').forEach(function (b) { b.classList.toggle('active', b === tab); });
            phamVi = tab.dataset.phamVi;
            napDanhSach();
            return;
        }

        var nut = ev.target.closest('.tksd-doi-ten, .tksd-cong-khai, .tksd-xoa');
        if (!nut) return;
        var the = nut.closest('.tksd-the');
        var id = the.dataset.id;
        var oLoi = the.querySelector('.tksd-the-loi');
        var tenCu = the._sd.ten;
        var url, body;

        if (nut.classList.contains('tksd-doi-ten')) {
            var tenMoi = window.prompt('Tên mới của sơ đồ:', tenCu);
            if (tenMoi == null || !tenMoi.trim() || tenMoi.trim() === tenCu) return;
            url = '/ThietKeSoDo/' + id + '/CapNhat'; body = { ten: tenMoi.trim() };
        } else if (nut.classList.contains('tksd-cong-khai')) {
            url = '/ThietKeSoDo/' + id + '/CapNhat'; body = { congKhai: nut.dataset.congKhai !== '1' };
        } else {
            if (!window.confirm('Xoá sơ đồ "' + tenCu + '"?')) return;
            url = '/ThietKeSoDo/' + id + '/Xoa'; body = {};
        }

        nut.disabled = true;
        oLoi.textContent = '';
        goiJson(url, { method: 'POST', body: JSON.stringify(body) })
            .then(function (kq) {
                if (!kq.thanhCong) throw new Error(kq.thongBao || 'Không thành công.');
                // Báo cho trang vẽ nếu đang sửa đúng sơ đồ này (đổi tên / công khai / bị xoá)
                document.dispatchEvent(new CustomEvent('tksd:capnhat', { detail: { id: id, xoa: nut.classList.contains('tksd-xoa'), duLieu: kq.duLieu } }));
                if (nut.classList.contains('tksd-xoa')) {
                    the.remove();
                    if (!luoi.children.length) { oTrangThai.hidden = false; oTrangThai.textContent = 'Chưa có sơ đồ nào.'; }
                    return;
                }
                the.replaceWith(veThe(Object.assign({}, the._sd, { ten: kq.duLieu.ten, congKhai: kq.duLieu.congKhai })));
            })
            .catch(function (e) { oLoi.textContent = e.message; nut.disabled = false; });
    });
})();
