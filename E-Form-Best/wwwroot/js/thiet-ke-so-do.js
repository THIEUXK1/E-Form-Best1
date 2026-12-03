// Hộp "Mở" trên trang vẽ /ThietKeSoDo và trang soạn /TaiLieuOffice/{id}: danh sách sơ đồ + tài liệu Word/Excel/PowerPoint
// theo tab, đổi tên / công khai / xoá bằng AJAX, tạo mới / tải lên file Office.
// Mở 1 mục = điều hướng thật sang /ThietKeSoDo/{id} hoặc /TaiLieuOffice/{id} (trang bookmark được).
// Dùng chung hàm gọi API qua window.TksdApi cho thiet-ke-so-do-ve.js và tai-lieu-office.js.
(function () {
    'use strict';

    function layToken() {
        var o = document.querySelector('input[name="__RequestVerificationToken"]');
        return o ? o.value : '';
    }

    function docJson(res) {
        if (!res.ok) throw new Error(res.status === 413 ? 'Dữ liệu quá lớn để gửi lên máy chủ.' : 'Máy chủ trả lỗi ' + res.status + '.');
        return res.json();
    }

    function goiJson(url, tuyChon) {
        tuyChon = tuyChon || {};
        tuyChon.headers = Object.assign({ 'Accept': 'application/json' }, tuyChon.headers || {});
        if (tuyChon.method === 'POST') {
            tuyChon.headers['Content-Type'] = 'application/json';
            tuyChon.headers['RequestVerificationToken'] = layToken();
        }
        return fetch(url, tuyChon).then(docJson);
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
    var oLoiTao = document.getElementById('tksd-tao-moi-loi');
    var oFileOffice = document.getElementById('tksd-file-office');
    var phamVi = 'cua-toi';
    var maGuiTao = taoMaGui(); // giữ tới khi tạo xong → bấm 2 lần không sinh 2 file

    var ICON_OFFICE = { docx: 'fa-file-word-o', xlsx: 'fa-file-excel-o', pptx: 'fa-file-powerpoint-o' };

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

    // "dd/MM/yyyy HH:mm" → "yyyyMMddHHmm" để sắp xếp chung 2 nguồn
    function khoaNgay(s) {
        var m = /^(\d{2})\/(\d{2})\/(\d{4}) (\d{2}):(\d{2})/.exec(s || '');
        return m ? m[3] + m[2] + m[1] + m[4] + m[5] : '';
    }

    // Đưa sơ đồ và tài liệu Office về cùng 1 dạng
    function tuSoDo(x) {
        return Object.assign({}, x, { loaiMuc: 'so-do', id: x.idSoDo, url: '/ThietKeSoDo/' + x.idSoDo, apiGoc: '/ThietKeSoDo/' + x.idSoDo });
    }
    function tuOffice(x) {
        return Object.assign({}, x, { loaiMuc: 'office', id: x.idTaiLieu, url: '/TaiLieuOffice/' + x.idTaiLieu, apiGoc: '/TaiLieuOffice/' + x.idTaiLieu });
    }

    function veThe(m) {
        var the = phanTu('div', 'tksd-the');
        the._m = m; // giữ dữ liệu gốc để vẽ lại thẻ sau khi đổi tên / công khai

        var anh = phanTu('a', 'tksd-the-anh');
        anh.href = m.url;
        if (m.loaiMuc === 'so-do' && m.anhXemTruoc) {
            var img = document.createElement('img');
            img.src = m.anhXemTruoc; // server chỉ nhận data:image/svg+xml; qua <img> nên script trong SVG không chạy
            img.alt = m.ten;
            img.loading = 'lazy';
            anh.appendChild(img);
        } else if (m.loaiMuc === 'office') {
            anh.appendChild(phanTu('i', 'fa ' + (ICON_OFFICE[m.loai] || 'fa-file-o') + ' tksd-the-trong tksd-loai-' + m.loai));
        } else {
            anh.appendChild(phanTu('i', 'fa fa-sitemap tksd-the-trong'));
        }
        the.appendChild(anh);

        var than = phanTu('div', 'tksd-the-than');
        var ten = phanTu('a', 'tksd-the-ten', m.ten + (m.loaiMuc === 'office' ? '.' + m.loai : ''));
        ten.href = m.url;
        ten.title = ten.textContent;
        than.appendChild(ten);
        than.appendChild(phanTu('div', 'tksd-the-phu', (m.nguoiCapNhat || m.nguoiTao || '') + ' · ' + m.ngayCapNhat));
        if (phamVi !== 'cua-toi' && m.nguoiTao) than.appendChild(phanTu('div', 'tksd-the-phu', 'Chủ: ' + m.nguoiTao));
        if (m.congKhai) than.appendChild(phanTu('span', 'tksd-nhan-cong-khai', 'Công khai'));

        if (m.duocSua) {
            var nut = phanTu('div', 'tksd-the-nut');
            nut.appendChild(nutNho('tksd-doi-ten', 'fa-pencil', 'Đổi tên'));
            var nCk = nutNho('tksd-cong-khai', m.congKhai ? 'fa-globe' : 'fa-lock',
                m.congKhai ? 'Đang công khai — bấm để chỉ mình tôi xem' : 'Riêng tư — bấm để mọi người xem được');
            nCk.dataset.congKhai = m.congKhai ? '1' : '0';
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
        var q = '?phamVi=' + encodeURIComponent(phamVi);
        // Lỗi 1 nguồn (vd chưa có bảng Office) vẫn hiện nguồn còn lại
        var mot = function (url, chuyen) {
            return goiJson(url + q)
                .then(function (kq) { return kq.thanhCong ? { ds: kq.duLieu.map(chuyen) } : { loi: kq.thongBao }; })
                .catch(function (e) { return { loi: e.message }; });
        };
        Promise.all([mot('/ThietKeSoDo/DanhSach', tuSoDo), mot('/TaiLieuOffice/DanhSach', tuOffice)])
            .then(function (kq) {
                var ds = (kq[0].ds || []).concat(kq[1].ds || []);
                ds.sort(function (a, b) {
                    var ka = a.ngaySapXep ? a.ngaySapXep.slice(0, 12) : khoaNgay(a.ngayCapNhat);
                    var kb = b.ngaySapXep ? b.ngaySapXep.slice(0, 12) : khoaNgay(b.ngayCapNhat);
                    return kb < ka ? -1 : kb > ka ? 1 : 0;
                });
                var loi = [kq[0].loi && 'Sơ đồ: ' + kq[0].loi, kq[1].loi && 'Tài liệu Office: ' + kq[1].loi].filter(Boolean).join(' · ');
                if (!ds.length) {
                    oTrangThai.textContent = loi || (phamVi === 'cua-toi'
                        ? 'Bạn chưa có sơ đồ hay tài liệu nào. Vẽ rồi bấm Ctrl+S, hoặc tạo mới / tải lên file Office ở trên.'
                        : 'Chưa có mục nào.');
                    return;
                }
                oTrangThai.hidden = !loi;
                oTrangThai.textContent = loi;
                ds.forEach(function (m) { luoi.appendChild(veThe(m)); });
            });
    }

    function moHop() { hop.hidden = false; napDanhSach(); }
    function dongHop() { hop.hidden = true; }

    document.getElementById('tksd-nut-mo').addEventListener('click', moHop);
    document.getElementById('tksd-nut-logo').addEventListener('click', moHop);
    document.getElementById('tksd-dong-mo').addEventListener('click', dongHop);
    hop.addEventListener('click', function (ev) { if (ev.target === hop) dongHop(); });
    document.addEventListener('keydown', function (ev) { if (ev.key === 'Escape' && !hop.hidden) dongHop(); });

    // ---- Tạo mới Word/Excel/PowerPoint, tải lên file Office: xong thì mở trang soạn (điều hướng thật, bookmark được) ----
    function khoaNutTao(khoa) {
        hop.querySelectorAll('.tksd-nut-tao').forEach(function (b) { if (b.tagName === 'BUTTON') b.disabled = khoa; });
    }
    function sauKhiTao(kq) {
        if (!kq.thanhCong) throw new Error(kq.thongBao || 'Không tạo được tài liệu.');
        maGuiTao = taoMaGui();
        window.location.href = kq.duLieu.url;
    }
    function loiTao(e) { oLoiTao.textContent = e.message; khoaNutTao(false); }

    hop.addEventListener('click', function (ev) {
        var nutTao = ev.target.closest('[data-tao]');
        if (!nutTao) return;
        var loai = nutTao.dataset.tao;
        var ten = window.prompt('Tên tài liệu mới:', '');
        if (ten == null) return;
        oLoiTao.textContent = 'Đang tạo...';
        khoaNutTao(true);
        goiJson('/TaiLieuOffice/TaoMoi', { method: 'POST', body: JSON.stringify({ loai: loai, ten: ten.trim(), maGui: maGuiTao }) })
            .then(sauKhiTao).catch(loiTao);
    });

    document.getElementById('tksd-nut-tai-len').addEventListener('click', function () { oFileOffice.click(); });
    oFileOffice.addEventListener('change', function () {
        var f = oFileOffice.files && oFileOffice.files[0];
        oFileOffice.value = '';
        if (!f) return;
        if (/\.(doc|xls|ppt)$/i.test(f.name)) { oLoiTao.textContent = 'File đời cũ: mở bằng Office rồi Lưu thành .docx/.xlsx/.pptx trước.'; return; }
        if (!/\.(docx|xlsx|pptx)$/i.test(f.name)) { oLoiTao.textContent = 'Chỉ nhận file .docx, .xlsx, .pptx.'; return; }
        if (f.size > 50 * 1024 * 1024) { oLoiTao.textContent = 'File quá lớn (tối đa 50 MB).'; return; }
        var fd = new FormData();
        fd.append('file', f);
        fd.append('maGui', maGuiTao);
        oLoiTao.textContent = 'Đang tải lên ' + f.name + '...';
        khoaNutTao(true);
        fetch('/TaiLieuOffice/TaiLen', {
            method: 'POST', body: fd,
            headers: { 'Accept': 'application/json', 'RequestVerificationToken': layToken() }
        }).then(docJson).then(sauKhiTao).catch(loiTao);
    });

    // ---- Tab, đổi tên / công khai / xoá trên thẻ ----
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
        var m = the._m;
        var oLoi = the.querySelector('.tksd-the-loi');
        var url, body;

        if (nut.classList.contains('tksd-doi-ten')) {
            var tenMoi = window.prompt('Tên mới:', m.ten);
            if (tenMoi == null || !tenMoi.trim() || tenMoi.trim() === m.ten) return;
            url = m.apiGoc + '/CapNhat'; body = { ten: tenMoi.trim() };
        } else if (nut.classList.contains('tksd-cong-khai')) {
            url = m.apiGoc + '/CapNhat'; body = { congKhai: nut.dataset.congKhai !== '1' };
        } else {
            if (!window.confirm('Xoá "' + m.ten + (m.loaiMuc === 'office' ? '.' + m.loai : '') + '"?')) return;
            url = m.apiGoc + '/Xoa'; body = {};
        }

        nut.disabled = true;
        oLoi.textContent = '';
        goiJson(url, { method: 'POST', body: JSON.stringify(body) })
            .then(function (kq) {
                if (!kq.thanhCong) throw new Error(kq.thongBao || 'Không thành công.');
                // Báo cho trang đang mở nếu đúng mục này (đổi tên / công khai / bị xoá)
                document.dispatchEvent(new CustomEvent('tksd:capnhat', {
                    detail: { id: m.id, loaiMuc: m.loaiMuc, xoa: nut.classList.contains('tksd-xoa'), duLieu: kq.duLieu }
                }));
                if (nut.classList.contains('tksd-xoa')) {
                    the.remove();
                    if (!luoi.children.length) { oTrangThai.hidden = false; oTrangThai.textContent = 'Chưa có mục nào.'; }
                    return;
                }
                the.replaceWith(veThe(Object.assign({}, m, { ten: kq.duLieu.ten, congKhai: kq.duLieu.congKhai })));
            })
            .catch(function (e) { oLoi.textContent = e.message; nut.disabled = false; });
    });
})();
