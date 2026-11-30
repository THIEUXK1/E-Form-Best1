// Tab "Quản lý món" (/NhaAn#mon, chỉ NhaAnQuanLy/All): danh sách món + giá + nguyên liệu, thêm/sửa/ẩn/xoá mềm.
// Server kiểm quyền lại ở mọi API. DOM dựng bằng createElement + textContent.
(function () {
    'use strict';

    var tbody = document.getElementById('na-qm-ds');
    var form = document.getElementById('na-qm-form');
    if (!tbody || !form) return;

    var tt = { ds: [], daTai: false };

    function el(tag, lop, chu) {
        var e = document.createElement(tag);
        if (lop) e.className = lop;
        if (chu != null) e.textContent = chu;
        return e;
    }
    function chuan(s) {
        return (s || '').toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd').trim();
    }
    function token() {
        var o = document.querySelector('input[name="__RequestVerificationToken"]');
        return o ? o.value : '';
    }
    var henToast;
    function toast(chu, loi) {
        var t = document.getElementById('na-toast');
        t.textContent = chu;
        t.classList.toggle('loi', !!loi);
        t.hidden = false;
        clearTimeout(henToast);
        henToast = setTimeout(function () { t.hidden = true; }, loi ? 5000 : 2500);
    }
    async function goiApi(url, duLieu) {
        var tuyChon = { headers: { 'Accept': 'application/json' } };
        if (duLieu !== undefined) {
            tuyChon.method = 'POST';
            tuyChon.headers['Content-Type'] = 'application/json';
            tuyChon.headers['RequestVerificationToken'] = token();
            tuyChon.body = JSON.stringify(duLieu);
        }
        var res;
        try { res = await fetch(url, tuyChon); }
        catch (e) { return { thanhCong: false, thongBao: 'Mất kết nối máy chủ, thử lại sau.' }; }
        if (!res.ok) return { thanhCong: false, thongBao: 'Máy chủ trả lỗi ' + res.status + '.' };
        try { return await res.json(); }
        catch (e) { return { thanhCong: false, thongBao: 'Phản hồi không hợp lệ (có thể phiên đăng nhập đã hết).' }; }
    }
    function khoaNut(nut, khoa) { if (nut) { nut.disabled = khoa; nut.classList.toggle('na-dang-gui', khoa); } }
    function dongTrong(chu) { var tr = el('tr'); var td = el('td', 'na-trong-nho', chu); td.colSpan = 7; tr.appendChild(td); return tr; }

    async function taiDs() {
        tbody.replaceChildren(dongTrong('Đang tải…'));
        var kq = await goiApi('/NhaAn/MonAn?tatCa=true');
        if (!kq.thanhCong) { tbody.replaceChildren(dongTrong(kq.thongBao)); return; }
        tt.ds = kq.duLieu;
        tt.daTai = true;
        napGoiY();
        veDs();
    }

    // Gợi ý nhóm / phần đã có để nhập cho thống nhất
    function napGoiY() {
        var napVao = function (id, ds) {
            var o = document.getElementById(id);
            o.replaceChildren();
            Array.from(new Set(ds.filter(Boolean))).forEach(function (x) { var op = el('option'); op.value = x; o.appendChild(op); });
        };
        napVao('na-qm-ds-nhom', tt.ds.map(function (m) { return m.nhom; }));
        napVao('na-qm-ds-phan', tt.ds.map(function (m) { return m.phan; }));
    }

    function veDs() {
        var loai = document.getElementById('na-qm-loai').value;
        var tk = chuan(document.getElementById('na-qm-tim').value);
        var chuaGia = document.getElementById('na-qm-chua-gia').checked;
        var ds = tt.ds.filter(function (m) {
            return (!loai || m.loai === loai) && (!chuaGia || m.gia == null) &&
                (!tk || chuan(m.tenMon + ' ' + m.nhom + ' ' + (m.moTa || '') + ' ' + (m.phan || '')).indexOf(tk) >= 0 || (m.tenMonTrung || '').indexOf(tk) >= 0);
        });
        if (!ds.length) { tbody.replaceChildren(dongTrong('Không có món nào khớp.')); return; }
        var frag = document.createDocumentFragment();
        ds.forEach(function (m) {
            var tr = el('tr', m.hien ? null : 'na-qm-an');
            var tdLoai = el('td');
            tdLoai.appendChild(el('div', 'na-qm-loai', m.loai === 'COM_KHACH' ? 'Cơm khách' : 'Cơm suất'));
            tdLoai.appendChild(el('small', 'na-hd-zh', (m.phan ? m.phan + ' · ' : '') + m.nhom));
            var tdMon = el('td');
            tdMon.appendChild(el('div', 'na-qc-the-ten', m.tenMon));
            if (m.tenMonTrung) tdMon.appendChild(el('small', 'na-hd-zh', m.tenMonTrung));
            var tdGia = el('td', 'na-hd-so' + (m.gia == null ? ' na-qm-chua-gia' : ''), m.gia == null ? 'Chưa có' : Number(m.gia).toLocaleString('vi-VN'));
            var tdHien = el('td', null, m.hien ? '✔' : 'Ẩn');
            var tdNut = el('td', 'na-dy-nut');
            var sua = el('button', 'na-nut-nho na-nut-xanh', 'Sửa'); sua.type = 'button'; sua.dataset.qmSua = String(m.idMon);
            var xoa = el('button', 'na-nut-nho', 'Xoá'); xoa.type = 'button'; xoa.dataset.qmXoa = String(m.idMon);
            tdNut.append(sua, xoa);
            tr.append(tdLoai, tdMon, el('td', 'na-qm-mo-ta', m.moTa || ''), tdGia, tdHien, el('td', 'na-hd-zh', m.ngayCapNhat + (m.nguoiCapNhat ? ' · ' + m.nguoiCapNhat : '')), tdNut);
            frag.appendChild(tr);
        });
        tbody.replaceChildren(frag);
    }

    function moHop(m) {
        document.getElementById('na-qm-tieu-de').textContent = m ? 'Sửa món' : 'Thêm món';
        form.idMon.value = m ? m.idMon : '';
        form.loai.value = m ? m.loai : (document.getElementById('na-qm-loai').value || 'COM_SUAT');
        form.phan.value = m && m.phan ? m.phan : '';
        form.nhom.value = m ? m.nhom : '';
        form.tenMon.value = m ? m.tenMon : '';
        form.tenMonTrung.value = m && m.tenMonTrung ? m.tenMonTrung : '';
        form.moTa.value = m && m.moTa ? m.moTa : '';
        form.gia.value = m && m.gia != null ? m.gia : '';
        form.hien.checked = m ? m.hien : true;
        document.getElementById('na-qm-loi').hidden = true;
        document.getElementById('na-qm-hop').hidden = false;
        (m ? form.gia : form.nhom).focus();
    }
    function dongHop() { document.getElementById('na-qm-hop').hidden = true; }

    form.addEventListener('submit', async function (e) {
        e.preventDefault();
        var nut = form.querySelector('button[type="submit"]');
        var loi = document.getElementById('na-qm-loi');
        var gia = form.gia.value.trim();
        khoaNut(nut, true);
        var kq = await goiApi('/NhaAn/MonAn/Luu', {
            idMon: form.idMon.value ? +form.idMon.value : null,
            loai: form.loai.value, phan: form.phan.value, nhom: form.nhom.value,
            tenMon: form.tenMon.value, tenMonTrung: form.tenMonTrung.value, moTa: form.moTa.value,
            gia: gia === '' ? null : +gia, hien: form.hien.checked
        });
        khoaNut(nut, false);
        if (!kq.thanhCong) { loi.textContent = kq.thongBao; loi.hidden = false; return; }
        var i = tt.ds.findIndex(function (x) { return x.idMon === kq.duLieu.idMon; });
        if (i >= 0) tt.ds[i] = kq.duLieu; else tt.ds.push(kq.duLieu);
        napGoiY();
        veDs();
        dongHop();
        toast(kq.thongBao);
        document.dispatchEvent(new CustomEvent('na:mon-doi'));
    });

    async function xoaMon(nut) {
        var m = tt.ds.find(function (x) { return x.idMon === +nut.dataset.qmXoa; });
        if (!m || !confirm('Xoá món "' + m.tenMon + '"? Hoá đơn đã đặt vẫn giữ tên và giá cũ.')) return;
        khoaNut(nut, true);
        var kq = await goiApi('/NhaAn/MonAn/Xoa', { idMon: m.idMon });
        khoaNut(nut, false);
        toast(kq.thongBao, !kq.thanhCong);
        if (!kq.thanhCong) return;
        tt.ds = tt.ds.filter(function (x) { return x.idMon !== m.idMon; });
        veDs();
        document.dispatchEvent(new CustomEvent('na:mon-doi'));
    }

    document.addEventListener('na:tab', function (e) { if (e.detail === 'mon' && !tt.daTai) taiDs(); });
    // Mở thẳng /NhaAn#mon: nha-an.js đã chọn tab trước khi file này nạp
    var tabMo = document.querySelector('.na-tab.active');
    if (tabMo && tabMo.dataset.tab === 'mon') taiDs();

    document.addEventListener('click', function (e) {
        var t = e.target, nut;
        if (t.closest('[data-qm-them]')) { moHop(null); return; }
        if ((nut = t.closest('[data-qm-sua]'))) { moHop(tt.ds.find(function (x) { return x.idMon === +nut.dataset.qmSua; })); return; }
        if ((nut = t.closest('[data-qm-xoa]'))) { xoaMon(nut); return; }
        if (t.closest('[data-qm-dong]') || t.id === 'na-qm-hop') dongHop();
    });
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape') dongHop(); });
    ['na-qm-loai', 'na-qm-tim', 'na-qm-chua-gia'].forEach(function (id) {
        document.getElementById(id).addEventListener('input', function () { if (tt.daTai) veDs(); });
    });
})();
