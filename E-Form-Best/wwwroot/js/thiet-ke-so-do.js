// Dùng chung cho /ThietKeSoDo (vẽ sơ đồ, Visio) và /TaiLieuOffice (Word/Excel/PowerPoint):
//  - window.TksdApi: gọi API JSON kèm token chống giả mạo, sinh mã gửi chống bấm 2 lần.
//  - Hộp "Mở": mọi loại, theo tab Của tôi / Được chia sẻ / Tất cả.
//  - Màn bắt đầu của 1 chế độ (#tksd-bat-dau): nút tạo mới / tải lên + danh sách đúng loại đó.
//  - Thẻ: đổi tên / công khai / xoá bằng AJAX; mở = điều hướng thật sang trang bookmark được.
// Chuyển chế độ là link thật (thanh chế độ) vì mỗi chế độ là 1 trang có bố cục riêng.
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

    var TEN_CHE_DO = { 'so-do': 'sơ đồ', visio: 'sơ đồ Visio', docx: 'tài liệu Word', xlsx: 'bảng tính Excel', pptx: 'bản trình chiếu PowerPoint' };
    var ICON_OFFICE = { docx: 'fa-file-word-o', xlsx: 'fa-file-excel-o', pptx: 'fa-file-powerpoint-o' };
    var LA_OFFICE = { docx: 1, xlsx: 1, pptx: 1 };

    var hop = document.getElementById('tksd-hop-mo');
    var batDau = document.getElementById('tksd-bat-dau');
    var oFileOffice = document.getElementById('tksd-file-office');
    var maGuiTao = taoMaGui(); // giữ tới khi tạo xong → bấm 2 lần không sinh 2 file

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

    function tuSoDo(x) {
        return Object.assign({}, x, { loaiMuc: 'so-do', id: x.idSoDo, url: '/ThietKeSoDo/' + x.idSoDo, apiGoc: '/ThietKeSoDo/' + x.idSoDo });
    }
    function tuOffice(x) {
        return Object.assign({}, x, { loaiMuc: 'office', id: x.idTaiLieu, url: '/TaiLieuOffice/' + x.idTaiLieu, apiGoc: '/TaiLieuOffice/' + x.idTaiLieu });
    }

    function veThe(m, hienChu) {
        var the = phanTu('div', 'tksd-the');
        the._m = m; // giữ dữ liệu gốc để vẽ lại thẻ sau khi đổi tên / công khai
        the._hienChu = hienChu;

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
            anh.appendChild(phanTu('i', 'fa ' + (m.tenFileGoc ? 'fa-object-group tksd-loai-vsdx' : 'fa-sitemap') + ' tksd-the-trong'));
        }
        the.appendChild(anh);

        var than = phanTu('div', 'tksd-the-than');
        var ten = phanTu('a', 'tksd-the-ten', m.ten + (m.loaiMuc === 'office' ? '.' + m.loai : ''));
        ten.href = m.url;
        ten.title = ten.textContent;
        than.appendChild(ten);
        than.appendChild(phanTu('div', 'tksd-the-phu', (m.nguoiCapNhat || m.nguoiTao || '') + ' · ' + m.ngayCapNhat));
        if (hienChu && m.nguoiTao) than.appendChild(phanTu('div', 'tksd-the-phu', 'Chủ: ' + m.nguoiTao));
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

    /// Nạp danh sách vào 1 lưới. cheDo null = mọi loại; có giá trị = chỉ loại đó (chỉ gọi nguồn cần thiết).
    function napVao(luoi, oTrangThai, cheDo, phamVi) {
        oTrangThai.hidden = false;
        oTrangThai.textContent = 'Đang tải...';
        luoi.replaceChildren();
        var q = '?phamVi=' + encodeURIComponent(phamVi);
        var mot = function (url, chuyen) { // lỗi 1 nguồn (vd chưa có bảng Office) vẫn hiện nguồn còn lại
            return goiJson(url + q)
                .then(function (kq) { return kq.thanhCong ? { ds: kq.duLieu.map(chuyen) } : { loi: kq.thongBao }; })
                .catch(function (e) { return { loi: e.message }; });
        };
        var rong = Promise.resolve({ ds: [] });
        var canSoDo = !cheDo || !LA_OFFICE[cheDo];
        var canOffice = !cheDo || !!LA_OFFICE[cheDo];
        Promise.all([canSoDo ? mot('/ThietKeSoDo/DanhSach', tuSoDo) : rong, canOffice ? mot('/TaiLieuOffice/DanhSach', tuOffice) : rong])
            .then(function (kq) {
                var ds = (kq[0].ds || []).concat(kq[1].ds || []).filter(function (m) {
                    if (!cheDo) return true;
                    if (m.loaiMuc === 'office') return m.loai === cheDo;
                    return cheDo === 'visio' ? !!m.tenFileGoc : !m.tenFileGoc;
                });
                ds.sort(function (a, b) {
                    var ka = a.ngaySapXep ? a.ngaySapXep.slice(0, 12) : khoaNgay(a.ngayCapNhat);
                    var kb = b.ngaySapXep ? b.ngaySapXep.slice(0, 12) : khoaNgay(b.ngayCapNhat);
                    return kb < ka ? -1 : kb > ka ? 1 : 0;
                });
                var loi = [kq[0].loi && 'Sơ đồ: ' + kq[0].loi, kq[1].loi && 'Tài liệu Office: ' + kq[1].loi].filter(Boolean).join(' · ');
                if (!ds.length) {
                    var loaiChu = cheDo ? TEN_CHE_DO[cheDo] : 'sơ đồ hay tài liệu';
                    oTrangThai.textContent = loi || (phamVi === 'cua-toi'
                        ? 'Bạn chưa có ' + loaiChu + ' nào.'
                        : 'Chưa có ' + loaiChu + ' nào được chia sẻ.');
                    return;
                }
                oTrangThai.hidden = !loi;
                oTrangThai.textContent = loi;
                ds.forEach(function (m) { luoi.appendChild(veThe(m, phamVi !== 'cua-toi')); });
            });
    }

    // Tab Của tôi / Được chia sẻ / Tất cả trong 1 vùng (hộp Mở hoặc màn bắt đầu)
    function ganTab(vung, napLai) {
        vung.addEventListener('click', function (ev) {
            var tab = ev.target.closest('.tksd-tab-nut');
            if (!tab || !vung.contains(tab)) return;
            vung.querySelectorAll('.tksd-tab-nut').forEach(function (b) { b.classList.toggle('active', b === tab); });
            napLai(tab.dataset.phamVi);
        });
    }

    // Đổi tên / công khai / xoá trên thẻ (mọi lưới)
    document.addEventListener('click', function (ev) {
        var nut = ev.target.closest('.tksd-the .tksd-doi-ten, .tksd-the .tksd-cong-khai, .tksd-the .tksd-xoa');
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
                if (nut.classList.contains('tksd-xoa')) { the.remove(); return; }
                the.replaceWith(veThe(Object.assign({}, m, { ten: kq.duLieu.ten, congKhai: kq.duLieu.congKhai }), the._hienChu));
            })
            .catch(function (e) { oLoi.textContent = e.message; nut.disabled = false; });
    });

    // ---- Tạo mới / tải lên file Office, mở file Visio (nút có ở hộp Mở và màn bắt đầu) ----
    var oLoiDangDung = null; // ô báo lỗi cạnh nút vừa bấm
    function oLoiGan(nut) {
        var vung = nut.closest('.tksd-tao-moi, .tksd-bat-dau-tao');
        return vung ? vung.querySelector('.tksd-tao-moi-loi') : null;
    }
    function baoTao(chu) { if (oLoiDangDung) oLoiDangDung.textContent = chu; }
    function khoaNutTao(khoa) {
        document.querySelectorAll('[data-tao], [data-tai-len]').forEach(function (b) { b.disabled = khoa; });
    }
    function sauKhiTao(kq) {
        if (!kq.thanhCong) throw new Error(kq.thongBao || 'Không tạo được tài liệu.');
        maGuiTao = taoMaGui();
        window.location.href = kq.duLieu.url;
    }
    function loiTao(e) { baoTao(e.message); khoaNutTao(false); }

    document.addEventListener('click', function (ev) {
        var nut = ev.target.closest('[data-tao], [data-tai-len], [data-mo-visio]');
        if (!nut) return;
        oLoiDangDung = oLoiGan(nut);
        baoTao('');

        if (nut.hasAttribute('data-mo-visio')) {
            // Visio cần trình vẽ draw.io: trang vẽ có ô chọn file thì bấm thẳng, trang khác thì sang chế độ Visio
            var oVisio = document.getElementById('tksd-file-visio');
            if (oVisio) { if (hop) hop.hidden = true; oVisio.click(); }
            else window.location.href = '/ThietKeSoDo?cheDo=visio';
            return;
        }

        if (nut.hasAttribute('data-tai-len')) {
            var loaiTai = nut.dataset.taiLen; // rỗng = mọi loại Office
            oFileOffice.accept = loaiTai ? '.' + loaiTai + ',.' + loaiTai.slice(0, 3) : '.docx,.xlsx,.pptx,.doc,.xls,.ppt';
            oFileOffice.click();
            return;
        }

        var loai = nut.dataset.tao;
        var ten = window.prompt('Tên ' + TEN_CHE_DO[loai] + ' mới:', '');
        if (ten == null) return;
        baoTao('Đang tạo...');
        khoaNutTao(true);
        goiJson('/TaiLieuOffice/TaoMoi', { method: 'POST', body: JSON.stringify({ loai: loai, ten: ten.trim(), maGui: maGuiTao }) })
            .then(sauKhiTao).catch(loiTao);
    });

    // Gửi file Office lên server rồi chuyển sang trang xem (dùng cho cả nút chọn file và kéo thả)
    function taiLenOffice(f) {
        if (!f) return;
        if (/\.(doc|xls|ppt)$/i.test(f.name)) { baoTao('File đời cũ: mở bằng Office rồi Lưu thành .docx/.xlsx/.pptx trước.'); return; }
        if (!/\.(docx|xlsx|pptx)$/i.test(f.name)) { baoTao('Chỉ nhận file .docx, .xlsx, .pptx.'); return; }
        if (f.size > 50 * 1024 * 1024) { baoTao('File quá lớn (tối đa 50 MB).'); return; }
        var fd = new FormData();
        fd.append('file', f);
        fd.append('maGui', maGuiTao);
        baoTao('Đang mở ' + f.name + '...');
        khoaNutTao(true);
        fetch('/TaiLieuOffice/TaiLen', {
            method: 'POST', body: fd,
            headers: { 'Accept': 'application/json', 'RequestVerificationToken': layToken() }
        }).then(docJson).then(sauKhiTao).catch(loiTao);
    }

    if (oFileOffice) {
        oFileOffice.addEventListener('change', function () {
            var f = oFileOffice.files && oFileOffice.files[0];
            oFileOffice.value = '';
            taiLenOffice(f);
        });
    }

    // ---- Nút ngôn ngữ trên đầu trang: dùng chung changeLanguageGTranslate (form-layout-chung.js) → đổi luôn
    // ở mọi layout khác. Hàm đó tải lại trang; trang vẽ có thay đổi chưa lưu thì beforeunload tự hỏi lại.
    document.addEventListener('click', function (ev) {
        var muc = ev.target.closest('[data-ngon-ngu]');
        if (!muc || typeof changeLanguageGTranslate !== 'function') return;
        ev.preventDefault();
        changeLanguageGTranslate(muc.dataset.ngonNgu, muc.dataset.nhan);
    });

    // ---- Hộp "Mở" (mọi loại) ----
    if (hop) {
        var luoiHop = document.getElementById('tksd-luoi');
        var ttHop = document.getElementById('tksd-trang-thai-ds');
        var phamViHop = 'cua-toi';
        var napHop = function () { napVao(luoiHop, ttHop, null, phamViHop); };
        var moHop = function () { hop.hidden = false; napHop(); };
        var dongHop = function () { hop.hidden = true; };
        ganTab(hop, function (pv) { phamViHop = pv; napHop(); });
        document.getElementById('tksd-nut-mo').addEventListener('click', moHop);
        document.getElementById('tksd-nut-logo').addEventListener('click', moHop);
        document.getElementById('tksd-dong-mo').addEventListener('click', dongHop);
        hop.addEventListener('click', function (ev) { if (ev.target === hop) dongHop(); });
        document.addEventListener('keydown', function (ev) { if (ev.key === 'Escape' && !hop.hidden) dongHop(); });
    }

    // ---- Màn bắt đầu của chế độ (Visio / Word / Excel / PowerPoint) ----
    if (batDau) {
        var cheDoBd = batDau.dataset.cheDo;
        var phamViBd = 'cua-toi';
        var napBd = function () {
            napVao(document.getElementById('tksd-bd-luoi'), document.getElementById('tksd-bd-trang-thai'), cheDoBd, phamViBd);
        };
        ganTab(batDau, function (pv) { phamViBd = pv; napBd(); });
        napBd();

        // Word/Excel/PowerPoint: kéo thả file từ máy vào bất kỳ đâu trên màn để mở xem.
        // Đếm dragenter/dragleave vì đi qua phần tử con cũng bắn dragleave, đếm thì viền không nhấp nháy.
        if (LA_OFFICE[cheDoBd]) {
            var demKeo = 0;
            var coFile = function (ev) { return ev.dataTransfer && Array.prototype.indexOf.call(ev.dataTransfer.types || [], 'Files') >= 0; };
            var hienKeo = function (bat) { batDau.classList.toggle('tksd-dang-keo', bat); };
            document.addEventListener('dragenter', function (ev) {
                if (!coFile(ev)) return;
                ev.preventDefault();
                demKeo++;
                hienKeo(true);
            });
            document.addEventListener('dragover', function (ev) {
                if (!coFile(ev)) return;
                ev.preventDefault(); // không chặn thì trình duyệt tự mở file sang tab khác
                ev.dataTransfer.dropEffect = 'copy';
            });
            document.addEventListener('dragleave', function (ev) {
                if (!coFile(ev)) return;
                demKeo = Math.max(0, demKeo - 1);
                if (!demKeo) hienKeo(false);
            });
            document.addEventListener('drop', function (ev) {
                if (!coFile(ev)) return;
                ev.preventDefault();
                demKeo = 0;
                hienKeo(false);
                if (hop && !hop.hidden) hop.hidden = true;
                var ds = ev.dataTransfer.files;
                oLoiDangDung = batDau.querySelector('.tksd-tao-moi-loi');
                baoTao('');
                if (!ds || !ds.length) return;
                if (ds.length > 1) { baoTao('Mỗi lần chỉ mở 1 file.'); return; }
                taiLenOffice(ds[0]);
            });
        }
    }
})();
