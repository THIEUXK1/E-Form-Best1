// Tab "Đặt đồ ăn" (/NhaAn#datdoan): trưng bày danh sách món từ DB (GET /NhaAn/MonAn) kèm giá + nguyên liệu.
// Nút + trên thẻ do nha-an-dat-mon.js xử lý. DOM dựng bằng createElement + textContent.
(function () {
    'use strict';

    var khung = document.getElementById('na-qc-noi-dung');
    if (!khung) return;

    var trangThai = { loai: 'COM_SUAT', tuKhoa: '', nhom: null, dsMon: [] };

    function el(tag, lop, chu) {
        var e = document.createElement(tag);
        if (lop) e.className = lop;
        if (chu != null) e.textContent = chu;
        return e;
    }
    // Bỏ dấu tiếng Việt để tìm "ga" ra "gà"
    function chuan(s) {
        return (s || '').toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd').trim();
    }
    function tien(so) { return so == null ? null : Number(so).toLocaleString('vi-VN') + 'đ'; }

    // Biểu tượng theo tên nhóm (đã bỏ dấu); không khớp thì dùng 🍽️
    var BIEU_TUONG = {
        'thit lon': '🥓', 'suon': '🍖', 'gio cha': '🌭', 'thit ga': '🍗', 'thit vit': '🦆', 'tom/ tep': '🦐', 'tom': '🦐',
        'ca': '🐟', 'thit bo': '🥩', 'bo': '🥩', 'trung': '🥚', 'dau': '🧈', 'khoai tay': '🥔', 'cu cai': '🥕',
        'bap cai': '🥬', 'ca tim': '🍆', 'bi do': '🎃', 'bi xanh': '🍈', 'gia do': '🌱', 'ngo': '🌽', 'dua chuot': '🥒',
        'mung toi': '🌿', 'rau can': '🌿', 'salad': '🥗', 'soup': '🍲', 'pho': '🍜', 'ngo/khoai chien': '🍟',
        'cu qua': '🥕', 'lac': '🥜', 'so': '🦪', 'nem/ cha': '🥟', 'cuon': '🌯', 'muc': '🦑', 'de': '🐐',
        'com/mi': '🍚', 'mon xao': '🥦', 'canh': '🍲', 'trang mieng': '🍉'
    };
    function bieuTuong(ten) {
        var k = chuan(ten);
        if (BIEU_TUONG[k]) return BIEU_TUONG[k];
        if (k.indexOf('cai') === 0) return '🥬';
        return '🍽️';
    }
    var MAU = ['#fff1e6', '#fdf2d8', '#e9f7ef', '#e8f1fd', '#fbe9f1', '#f0ecfd', '#e6f6f6', '#fdecea'];

    // Gom món phẳng thành nhóm theo thứ tự xuất hiện: { ten, tenTrung, phan, phanTrung, mon[] }
    function dsNhom(loai) {
        var kq = [], theoKhoa = {};
        trangThai.dsMon.forEach(function (m) {
            if (m.loai !== loai) return;
            var khoa = (m.phan || '') + '|' + m.nhom;
            if (!theoKhoa[khoa]) {
                theoKhoa[khoa] = { ten: m.nhom, tenTrung: m.nhomTrung, phan: m.phan, phanTrung: m.phanTrung, mon: [] };
                kq.push(theoKhoa[khoa]);
            }
            theoKhoa[khoa].mon.push(m);
        });
        return kq;
    }

    function veSoLieu() {
        var o = document.getElementById('na-qc-so-lieu');
        var dem = function (loai) { return trangThai.dsMon.filter(function (m) { return m.loai === loai; }).length; };
        o.replaceChildren();
        [[dem('COM_SUAT'), 'món cơm suất'], [dem('COM_KHACH'), 'món cơm khách'], [dsNhom('COM_SUAT').length, 'nhóm nguyên liệu']]
            .forEach(function (x) {
                var d = el('div', 'na-qc-so');
                d.append(el('b', null, String(x[0])), el('span', null, x[1]));
                o.appendChild(d);
            });
    }

    function veChip(ds) {
        var chip = document.getElementById('na-qc-chip');
        chip.replaceChildren();
        var tatCa = el('button', 'na-qc-chip-nut' + (trangThai.nhom == null ? ' active' : ''), 'Tất cả');
        tatCa.type = 'button';
        tatCa.dataset.qcNhom = '';
        chip.appendChild(tatCa);
        ds.forEach(function (n, i) {
            var b = el('button', 'na-qc-chip-nut' + (trangThai.nhom === i ? ' active' : ''), bieuTuong(n.ten) + ' ' + n.ten);
            b.type = 'button';
            b.dataset.qcNhom = String(i);
            chip.appendChild(b);
        });
    }

    function veThe(m, n, mau) {
        var the = el('article', 'na-qc-the');
        the.style.setProperty('--na-qc-nen', mau);
        the.appendChild(el('div', 'na-qc-the-anh', bieuTuong(n.ten)));
        var chu = el('div', 'na-qc-the-chu');
        chu.appendChild(el('div', 'na-qc-the-ten', m.tenMon));
        if (m.tenMonTrung) chu.appendChild(el('div', 'na-qc-the-trung', m.tenMonTrung));
        if (m.moTa) {
            var mt = el('div', 'na-qc-the-mo-ta');
            mt.append(el('b', null, 'Nguyên liệu: '), document.createTextNode(m.moTa));
            chu.appendChild(mt);
        }
        chu.appendChild(el('div', 'na-qc-gia' + (m.gia == null ? ' chua' : ''), m.gia == null ? 'Chưa có giá' : tien(m.gia)));
        the.appendChild(chu);
        if (/^(canh|soup)/i.test(m.tenMon)) the.appendChild(el('span', 'na-qc-nhan-nho', 'Canh'));
        // Nút thêm vào giỏ — nha-an-dat-mon.js bắt sự kiện (kiểm tài khoản đã duyệt trước khi thêm)
        var them = el('button', 'na-dm-nut-them');
        them.type = 'button';
        them.title = 'Thêm vào giỏ';
        them.dataset.themMon = String(m.idMon);
        them.appendChild(el('i', 'fa fa-plus'));
        the.appendChild(them);
        return the;
    }

    function veMon() {
        var ds = dsNhom(trangThai.loai);
        var tk = chuan(trangThai.tuKhoa), tkGoc = trangThai.tuKhoa.trim();
        var frag = document.createDocumentFragment();
        var phanTruoc = null, soHien = 0;

        ds.forEach(function (n, i) {
            if (trangThai.nhom != null && trangThai.nhom !== i) return;
            var mon = n.mon.filter(function (m) {
                return !tk || chuan(m.tenMon).indexOf(tk) >= 0 || chuan(m.moTa).indexOf(tk) >= 0 ||
                    (m.tenMonTrung || '').indexOf(tkGoc) >= 0 || chuan(n.ten).indexOf(tk) >= 0;
            });
            if (!mon.length) return;
            soHien += mon.length;

            // Cơm khách: tiêu đề phần (Khai vị, Món chính…) khi đổi phần
            if (n.phan && n.phan !== phanTruoc) {
                phanTruoc = n.phan;
                var tp = el('h2', 'na-qc-phan', n.phan);
                if (n.phanTrung) tp.appendChild(el('small', null, n.phanTrung));
                frag.appendChild(tp);
            }

            var muc = el('section', 'na-qc-nhom');
            var dau = el('div', 'na-qc-nhom-dau');
            dau.appendChild(el('span', 'na-qc-nhom-icon', bieuTuong(n.ten)));
            var ten = el('div', 'na-qc-nhom-ten', n.ten);
            if (n.tenTrung) ten.appendChild(el('small', null, n.tenTrung));
            dau.append(ten, el('span', 'na-qc-nhom-dem', mon.length + ' món'));
            muc.appendChild(dau);

            var luoi = el('div', 'na-qc-luoi');
            mon.forEach(function (m, j) { luoi.appendChild(veThe(m, n, MAU[(i + j) % MAU.length])); });
            muc.appendChild(luoi);
            frag.appendChild(muc);
        });

        if (!soHien) frag.appendChild(el('div', 'na-trang-thai', trangThai.tuKhoa ? 'Không tìm thấy món nào khớp "' + trangThai.tuKhoa + '".' : 'Chưa có món nào.'));
        khung.replaceChildren(frag);
    }

    function veLai() { veChip(dsNhom(trangThai.loai)); veMon(); }

    async function taiMon() {
        khung.replaceChildren(el('div', 'na-trang-thai', 'Đang tải danh sách món…'));
        var kq;
        try {
            var res = await fetch('/NhaAn/MonAn', { headers: { 'Accept': 'application/json' } });
            kq = res.ok ? await res.json() : { thanhCong: false, thongBao: 'Máy chủ trả lỗi ' + res.status + '.' };
        } catch (e) { kq = { thanhCong: false, thongBao: 'Mất kết nối máy chủ, thử lại sau.' }; }
        if (!kq.thanhCong) { khung.replaceChildren(el('div', 'na-trang-thai loi', kq.thongBao)); return; }
        trangThai.dsMon = kq.duLieu;
        // Cho nha-an-dat-mon.js tra món theo id khi bấm + (tên, giá mới nhất)
        window.NHA_AN_MON = {};
        kq.duLieu.forEach(function (m) { window.NHA_AN_MON[m.idMon] = m; });
        veSoLieu();
        veLai();
    }

    document.addEventListener('click', function (e) {
        var loai = e.target.closest('[data-qc-loai]');
        if (loai) {
            trangThai.loai = loai.dataset.qcLoai;
            trangThai.nhom = null;
            document.querySelectorAll('[data-qc-loai]').forEach(function (b) { b.classList.toggle('active', b === loai); });
            veLai();
            return;
        }
        var nhom = e.target.closest('[data-qc-nhom]');
        if (nhom) {
            trangThai.nhom = nhom.dataset.qcNhom === '' ? null : +nhom.dataset.qcNhom;
            veLai();
        }
    });

    var henTim;
    document.getElementById('na-qc-tim').addEventListener('input', function (e) {
        clearTimeout(henTim);
        var gt = e.target.value;
        henTim = setTimeout(function () { trangThai.tuKhoa = gt; veMon(); }, 150);
    });

    // Quản lý sửa món ở tab Quản lý món → tải lại trưng bày
    document.addEventListener('na:mon-doi', taiMon);

    taiMon();
})();
