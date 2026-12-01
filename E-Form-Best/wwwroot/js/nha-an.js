// Phân hệ Nhà ăn (/NhaAn): bảng thông báo thực đơn hôm nay + cả tuần; quản lý sửa thực đơn.
// Mọi thao tác qua fetch, không tải lại trang; DOM dựng bằng createElement + textContent.
(function () {
    'use strict';

    var app = document.getElementById('na-app');
    if (!app) return;
    var laQuanLy = app.dataset.quanLy === '1';
    var THU = ['Chủ nhật', 'Thứ 2', 'Thứ 3', 'Thứ 4', 'Thứ 5', 'Thứ 6', 'Thứ 7'];

    var trangThai = { tab: 'tuan', tuNgay: null, duLieu: null };

    // ---------- Tiện ích ----------
    function el(tag, lop, chu) {
        var e = document.createElement(tag);
        if (lop) e.className = lop;
        if (chu != null) e.textContent = chu;
        return e;
    }
    function icon(ten) { return el('i', 'fa ' + ten); }
    function token() {
        var o = document.querySelector('input[name="__RequestVerificationToken"]');
        return o ? o.value : '';
    }
    function docNgay(s) { var p = s.split('-'); return new Date(+p[0], +p[1] - 1, +p[2]); }
    function vietNgay(d) {
        return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0');
    }
    function ddmm(s) { var p = s.split('-'); return p[2] + '/' + p[1]; }
    function ddmmyyyy(s) { var p = s.split('-'); return p[2] + '/' + p[1] + '/' + p[0]; }
    function congNgay(s, n) { var d = docNgay(s); d.setDate(d.getDate() + n); return vietNgay(d); }
    function thuCua(s) { return THU[docNgay(s).getDay()]; }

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

    function khoaNut(nut, khoa) {
        if (!nut) return;
        nut.disabled = khoa;
        nut.classList.toggle('na-dang-gui', khoa);
    }

    function hienTrangThai(khung, chu, loi) {
        khung.replaceChildren(el('div', 'na-trang-thai' + (loi ? ' loi' : ''), chu));
    }

    function timThucDon(ngay, ca) {
        return trangThai.duLieu.thucDon.find(function (o) { return o.ngay === ngay && o.ca === ca; }) || null;
    }

    // Tách 1 bữa thành nhiều thực đơn (suất) theo cách nhà ăn hay gõ:
    //   "TĐ 1:" / "TĐ 2: Bánh đa cua" / "Thực đơn 3" / "1. Thịt kho trứng" → mở thực đơn mới
    //   dòng khác kết thúc bằng ":" → nhãn nhóm tự đặt; còn lại là món của thực đơn đang mở.
    var RE_TD_SO = /^(?:TĐ|TD|Thực\s*đơn|Thuc\s*don|Menu|Suất|Suat)\s*(\d+)\s*[:.\-–]?\s*(.*)$/i;
    var RE_SO_THU_TU = /^(\d+)\s*[.)]\s*(.+)$/;
    function tachThucDon(chu) {
        var nhom = [], hienTai = null;
        function moNhom(nhan) { hienTai = { nhan: nhan, mon: [] }; nhom.push(hienTai); }
        chu.split('\n').map(function (x) { return x.trim(); }).filter(Boolean).forEach(function (dong) {
            var m = dong.match(RE_TD_SO) || dong.match(RE_SO_THU_TU);
            if (m) { moNhom('Thực đơn ' + m[1]); if (m[2]) hienTai.mon.push(m[2]); return; }
            if (/:\s*$/.test(dong)) { moNhom(dong.replace(/\s*:\s*$/, '')); return; }
            if (!hienTai) moNhom(null);
            hienTai.mon.push(dong);
        });
        return nhom.filter(function (n) { return n.mon.length || n.nhan; });
    }

    function dsMon(td, lop) {
        if (!td) return el('div', 'na-mon-trong', 'Chưa có thực đơn');
        var nhom = tachThucDon(td.monAn);
        var veUl = function (ds) {
            var ul = el('ul', lop || 'na-mon');
            ds.forEach(function (m) { ul.appendChild(el('li', null, m)); });
            return ul;
        };
        // 1 thực đơn không nhãn → danh sách thường như cũ
        if (nhom.length <= 1 && !(nhom[0] && nhom[0].nhan)) return veUl(nhom[0] ? nhom[0].mon : []);
        // Nhiều thực đơn → mỗi thực đơn 1 ô riêng, tách biệt
        var khung = el('div', 'na-td-nhom');
        khung.dataset.soTd = nhom.length;
        nhom.forEach(function (n, i) {
            var o = el('div', 'na-td');
            var dau = el('div', 'na-td-nhan');
            var so = (n.nhan || '').match(/(\d+)\s*$/);
            dau.append(el('span', 'na-td-so', so ? so[1] : (n.nhan ? '•' : '★')), el('span', null, n.nhan || 'Món chung'));
            o.append(dau, n.mon.length ? veUl(n.mon) : el('div', 'na-mon-trong', '—'));
            khung.appendChild(o);
        });
        return khung;
    }

    // Biểu tượng theo mã bữa; màu theo vị trí bữa trong cấu hình (mã lạ vẫn có màu)
    var BIEU_TUONG_CA = { SANG: '🌅', TRUA: '☀️', TOI: '🌆', DEM: '🌙' };
    function bieuTuongCa(ca) { return BIEU_TUONG_CA[ca.ma] || '🍽️'; }

    // ---------- Tab ----------
    function chonTab(tab) {
        if (!document.querySelector('[data-pane="' + tab + '"]')) tab = 'tuan';
        trangThai.tab = tab;
        document.querySelectorAll('.na-tab').forEach(function (b) { b.classList.toggle('active', b.dataset.tab === tab); });
        document.querySelectorAll('.na-pane').forEach(function (p) { p.hidden = p.dataset.pane !== tab; });
        var tvQl = document.getElementById('na-tac-vu-quan-ly');
        if (tvQl) tvQl.hidden = tab !== 'quanly';
        // Thanh chọn tuần chỉ dùng cho Thực đơn / Sửa thực đơn
        document.getElementById('na-thanh-tuan').hidden = tab !== 'tuan' && tab !== 'quanly';
        // Tab Thực đơn gói vừa 1 màn hình (CSS .na-vua-man), các tab khác cuộn bình thường
        document.body.classList.toggle('na-vua-man', tab === 'tuan');
        if (history.replaceState) history.replaceState(null, '', tab === 'tuan' ? location.pathname : '#' + tab);
        // Báo cho nha-an-dat-mon.js tải dữ liệu tab Hoá đơn / Duyệt tài khoản khi mở
        document.dispatchEvent(new CustomEvent('na:tab', { detail: tab }));
        ve();
    }

    // ---------- Tải tuần ----------
    async function taiTuan(tuNgay) {
        var luoi = document.getElementById('na-luoi-tuan');
        hienTrangThai(luoi, 'Đang tải thực đơn…');
        var kq = await goiApi('/NhaAn/Tuan' + (tuNgay ? '?tuNgay=' + encodeURIComponent(tuNgay) : ''));
        if (!kq.thanhCong) {
            hienTrangThai(luoi, kq.thongBao || 'Không tải được thực đơn.', true);
            return;
        }
        trangThai.duLieu = kq.duLieu;
        trangThai.tuNgay = kq.duLieu.tuNgay;
        capNhatNhanTuan();
        ve();
    }

    function capNhatNhanTuan() {
        var d = trangThai.duLieu;
        var hn = docNgay(d.homNay);
        var dauTuanHomNay = congNgay(d.homNay, -((hn.getDay() + 6) % 7));
        var lech = Math.round((docNgay(d.tuNgay) - docNgay(dauTuanHomNay)) / 86400000 / 7);
        var tieuDe = lech === 0 ? 'Tuần này' : lech === 1 ? 'Tuần sau' : lech === -1 ? 'Tuần trước' : 'Tuần ' + ddmm(d.tuNgay);
        document.getElementById('na-tuan-tieu-de').textContent = tieuDe;
        document.getElementById('na-tuan-khoang').textContent = ddmm(d.tuNgay) + ' – ' + ddmmyyyy(d.denNgay);
    }

    function ve() {
        if (!trangThai.duLieu) return;
        veHomNay();
        if (trangThai.tab === 'tuan') veLuoiTuan();
        if (trangThai.tab === 'quanly') veBangQuanLy();
    }

    // ---------- Hôm nay ----------
    function veHomNay() {
        var d = trangThai.duLieu;
        var khung = document.getElementById('na-hom-nay');
        // Cố định: luôn hiện thực đơn hôm nay dù đang xem tuần nào (server trả riêng thucDonHomNay)
        khung.hidden = trangThai.tab !== 'tuan';
        if (khung.hidden) return;

        var dau = el('div', 'na-hn-dau');
        var trai = el('div');
        trai.appendChild(el('div', 'na-hn-nhan', 'Thực đơn hôm nay'));
        trai.appendChild(el('div', 'na-hn-ngay', thuCua(d.homNay) + ', ' + ddmmyyyy(d.homNay)));
        dau.append(trai, el('div', 'na-hn-bieu-tuong', '🍲'));

        var luoi = el('div', 'na-hn-luoi');
        d.dsCa.forEach(function (ca, viTri) {
            var td = d.thucDonHomNay.find(function (x) { return x.ca === ca.ma; }) || null;
            var o = el('div', 'na-hn-bua na-mau-ca-' + (viTri % 4) + (td ? '' : ' trong'));
            var tieuDe = el('div', 'na-hn-bua-ten');
            var ten = el('span', 'na-hn-bua-nhan');
            ten.append(el('span', 'na-ca-icon', bieuTuongCa(ca)), el('span', null, ca.ten));
            tieuDe.appendChild(ten);
            if (ca.gioAn) tieuDe.appendChild(el('span', 'na-hn-gio', ca.gioAn));
            var mon = dsMon(td, 'na-hn-mon');
            // Bữa có nhiều thực đơn được chia rộng hơn để các ô thực đơn nằm ngang hàng
            if (mon.dataset.soTd) { o.style.flexGrow = Math.min(+mon.dataset.soTd, 3); o.classList.add('nhieu-td'); }
            o.append(tieuDe, mon);
            if (td && td.ghiChu) o.appendChild(el('div', 'na-ghi-chu-bua', td.ghiChu));
            luoi.appendChild(o);
        });
        khung.replaceChildren(dau, luoi);
    }

    // ---------- Cả tuần ----------
    function veLuoiTuan() {
        var d = trangThai.duLieu;
        var luoi = document.getElementById('na-luoi-tuan');
        var frag = document.createDocumentFragment();
        for (var i = 0; i < 7; i++) {
            var ngay = congNgay(d.tuNgay, i);
            var the = el('article', 'na-ngay');
            if (ngay === d.homNay) the.classList.add('hom-nay');
            if (ngay < d.homNay) the.classList.add('da-qua');

            // Đầu ngày kiểu tờ lịch: số ngày to bên trái, thứ + tháng bên phải
            var dau = el('div', 'na-ngay-dau');
            var dm = ddmm(ngay).split('/');
            var chu = el('div', 'na-ngay-chu');
            chu.append(el('span', 'na-thu', thuCua(ngay)), el('span', 'na-ngay-so', 'Tháng ' + (+dm[1])));
            dau.append(el('span', 'na-ngay-to', dm[0]), chu);
            if (ngay === d.homNay) dau.appendChild(el('span', 'na-nhan-hom-nay', 'Hôm nay'));
            the.appendChild(dau);

            d.dsCa.forEach(function (ca, viTri) {
                var td = timThucDon(ngay, ca.ma);
                var bua = el('div', 'na-bua na-mau-ca-' + (viTri % 4) + (td ? '' : ' trong'));
                var bd = el('div', 'na-bua-dau');
                var ten = el('span', 'na-bua-ten');
                ten.append(el('span', 'na-ca-icon', bieuTuongCa(ca)), el('span', null, ca.ten));
                bd.appendChild(ten);
                if (ca.gioAn) bd.appendChild(el('span', 'na-bua-gio', ca.gioAn));
                bua.append(bd, dsMon(td));
                if (td && td.ghiChu) bua.appendChild(el('div', 'na-ghi-chu-bua', td.ghiChu));
                the.appendChild(bua);
            });
            frag.appendChild(the);
        }
        luoi.replaceChildren(frag);
        // Số hàng (đầu ngày + từng bữa) để CSS chia subgrid: bữa cùng tên thẳng hàng giữa các ngày
        luoi.style.setProperty('--so-hang', d.dsCa.length + 1);
    }

    // ---------- Sửa thực đơn (quản lý) ----------
    function veBangQuanLy() {
        var d = trangThai.duLieu;
        var bang = document.getElementById('na-bang-quan-ly');
        if (!bang) return;
        var tr = el('tr');
        tr.appendChild(el('th', 'na-ql-goc', 'Bữa ăn'));
        for (var i = 0; i < 7; i++) {
            var ngay = congNgay(d.tuNgay, i);
            var th = el('th', ngay === d.homNay ? 'hom-nay' : (ngay < d.homNay ? 'da-qua' : null));
            var dm = ddmm(ngay).split('/');
            var dau = el('div', 'na-ql-ngay');
            var chu = el('div', 'na-ngay-chu');
            chu.append(el('span', 'na-thu', thuCua(ngay)), el('span', 'na-ngay-so', 'Tháng ' + (+dm[1])));
            dau.append(el('span', 'na-ngay-to', dm[0]), chu);
            if (ngay === d.homNay) dau.appendChild(el('span', 'na-nhan-hom-nay', 'Hôm nay'));
            th.appendChild(dau);
            tr.appendChild(th);
        }
        var thead = el('thead');
        thead.appendChild(tr);

        var tbody = el('tbody');
        d.dsCa.forEach(function (ca, viTri) {
            var hang = el('tr', 'na-mau-ca-' + (viTri % 4));
            var thCa = el('th', 'na-ql-ca');
            thCa.appendChild(el('span', 'na-ca-icon', bieuTuongCa(ca)));
            thCa.appendChild(el('b', null, ca.ten));
            if (ca.gioAn) thCa.appendChild(el('small', null, 'Ăn ' + ca.gioAn));
            hang.appendChild(thCa);
            for (var i = 0; i < 7; i++) hang.appendChild(veOSua(congNgay(d.tuNgay, i), ca.ma, i));
            tbody.appendChild(hang);
        });
        bang.replaceChildren(thead, tbody);
        capNhatDemChuaLuu();
    }

    function soMon(chu) {
        return chu.split('\n').filter(function (x) { return x.trim() && !/:\s*$/.test(x); }).length;
    }

    function veOSua(ngay, ca, thuTu) {
        var td = timThucDon(ngay, ca);
        var homNay = trangThai.duLieu.homNay;
        var o = el('td', ngay === homNay ? 'hom-nay' : (ngay < homNay ? 'da-qua' : null));
        var khung = el('div', 'na-o-sua' + (td ? '' : ' trong'));
        khung.dataset.ngay = ngay;
        khung.dataset.ca = ca;

        var tren = el('div', 'na-o-tren');
        tren.appendChild(el('span', 'na-o-so', td ? soMon(td.monAn) + ' món' : 'Trống'));
        // Chép cùng bữa của ngày liền trước (chỉ khi ngày trước nằm trong tuần đang xem)
        if (thuTu > 0) {
            var chep = el('button', 'na-o-chep');
            chep.type = 'button';
            chep.title = 'Lấy giống ngày hôm trước';
            chep.dataset.chepHomTruoc = '1';
            chep.append(icon('fa-files-o'), document.createTextNode(' Giống hôm trước'));
            tren.appendChild(chep);
        }

        var ta = el('textarea');
        ta.name = 'monAn';
        ta.maxLength = 1000;
        ta.placeholder = 'Mỗi dòng một món…\nVD: TĐ 1:\nThịt kho trứng';
        ta.value = td ? td.monAn : '';
        // Ô gốc giữ chuỗi gửi server; người dùng sửa trên các ô thực đơn tách riêng (veTd/dongBo)
        ta.hidden = true;
        var gc = el('input');
        gc.name = 'ghiChu';
        gc.maxLength = 500;
        gc.placeholder = '✎ Ghi chú (tuỳ chọn)';
        gc.value = td && td.ghiChu ? td.ghiChu : '';
        var chan = el('div', 'na-o-chan');
        chan.appendChild(el('span', 'na-o-trang-thai'));
        var nut = el('button', 'na-o-luu');
        nut.type = 'button';
        nut.dataset.luuThucDon = '1';
        nut.append(icon('fa-check'), document.createTextNode(' Lưu'));
        chan.appendChild(nut);
        khung.append(tren, ta, el('div', 'na-td-ds'), gc, chan);
        veTd(khung);
        o.appendChild(khung);
        return o;
    }

    // ----- Sửa từng thực đơn trong 1 bữa (TĐ 1 / TĐ 2 / TĐ 3) -----
    function laNhanMacDinh(nhan) { return /^Thực đơn \d+$/.test(nhan || ''); }

    function veMotTd(nhan, mon, coNhieu) {
        var o = el('div', 'na-td-sua');
        if (coNhieu) {
            var dau = el('div', 'na-td-sua-dau');
            dau.appendChild(el('span', 'na-td-so'));
            var ten = el('input', 'na-td-ten');
            ten.maxLength = 60;
            ten.placeholder = 'Tên thực đơn';
            ten.value = nhan || '';
            var xoa = el('button', 'na-td-xoa');
            xoa.type = 'button';
            xoa.title = 'Bỏ thực đơn này';
            xoa.dataset.tdXoa = '1';
            xoa.appendChild(icon('fa-times'));
            dau.append(ten, xoa);
            o.appendChild(dau);
        }
        var ta = el('textarea', 'na-td-mon');
        ta.maxLength = 1000;
        ta.placeholder = coNhieu ? 'Mỗi dòng một món…' : 'Mỗi dòng một món…\nNhiều suất → bấm "Thêm thực đơn"';
        ta.value = mon.join('\n');
        o.appendChild(ta);
        return o;
    }

    // Dựng lại các ô thực đơn từ chuỗi gốc (lúc vẽ bảng, sau khi chép hôm trước)
    function veTd(khung) {
        var nhom = tachThucDon(khung.querySelector('[name="monAn"]').value);
        if (!nhom.length) nhom = [{ nhan: null, mon: [] }];
        var coNhieu = nhom.length > 1 || !!nhom[0].nhan;
        var ds = khung.querySelector('.na-td-ds');
        ds.replaceChildren();
        nhom.forEach(function (n, i) { ds.appendChild(veMotTd(n.nhan || (coNhieu ? 'Thực đơn ' + (i + 1) : ''), n.mon, coNhieu)); });
        var them = el('button', 'na-td-them');
        them.type = 'button';
        them.dataset.tdThem = '1';
        them.append(icon('fa-plus'), document.createTextNode(' Thêm thực đơn'));
        ds.appendChild(them);
        danhSoTd(khung);
    }

    function danhSoTd(khung) {
        khung.querySelectorAll('.na-td-sua').forEach(function (o, i) {
            var so = o.querySelector('.na-td-so');
            if (so) so.textContent = i + 1;
        });
    }

    // Gom các ô thực đơn thành chuỗi gửi server: "Thực đơn 1:\nmón\nmón\nThực đơn 2:\n…"
    // (đúng định dạng tachThucDon đọc lại; thực đơn chưa có món thì bỏ qua)
    function dongBo(khung) {
        var cac = Array.from(khung.querySelectorAll('.na-td-sua'));
        var dong = [];
        cac.forEach(function (o, i) {
            var mon = o.querySelector('.na-td-mon').value.split('\n').map(function (x) { return x.trim(); }).filter(Boolean);
            if (!mon.length) return;
            var ten = o.querySelector('.na-td-ten');
            if (ten) dong.push((ten.value.trim() || 'Thực đơn ' + (i + 1)).replace(/\s*:\s*$/, '') + ':');
            dong = dong.concat(mon);
        });
        khung.querySelector('[name="monAn"]').value = dong.join('\n');
    }

    function themTd(nut) {
        var khung = nut.closest('.na-o-sua');
        var ds = khung.querySelector('.na-td-ds');
        var cac = ds.querySelectorAll('.na-td-sua');
        // Đang là 1 danh sách thường → chuyển thành "Thực đơn 1" rồi thêm "Thực đơn 2"
        if (cac.length === 1 && !cac[0].querySelector('.na-td-ten')) {
            var monCu = cac[0].querySelector('.na-td-mon').value.split('\n');
            cac[0].replaceWith(veMotTd('Thực đơn 1', monCu, true));
        }
        var n = ds.querySelectorAll('.na-td-sua').length + 1;
        var moi = veMotTd('Thực đơn ' + n, [], true);
        ds.insertBefore(moi, nut);
        danhSoTd(khung);
        dongBo(khung);
        moi.querySelector('.na-td-mon').focus();
    }

    function xoaTd(nut) {
        var o = nut.closest('.na-td-sua');
        var khung = o.closest('.na-o-sua');
        if (o.querySelector('.na-td-mon').value.trim() && !confirm('Bỏ thực đơn này cùng các món trong đó?')) return;
        o.remove();
        var con = khung.querySelectorAll('.na-td-sua');
        // Đánh lại số cho các thực đơn mang tên mặc định
        con.forEach(function (x, i) { var t = x.querySelector('.na-td-ten'); if (t && laNhanMacDinh(t.value)) t.value = 'Thực đơn ' + (i + 1); });
        dongBo(khung);
        if (!con.length) veTd(khung);
        else danhSoTd(khung);
        danhDauDoi(khung);
    }

    function capNhatO(khung) {
        var chu = khung.querySelector('[name="monAn"]').value;
        var n = soMon(chu);
        var soTd = tachThucDon(chu).filter(function (x) { return x.nhan; }).length;
        khung.querySelector('.na-o-so').textContent = !n ? 'Trống' : (soTd > 1 ? soTd + ' thực đơn · ' : '') + n + ' món';
        khung.classList.toggle('trong', !chu.trim());
    }

    function danhDauDoi(khung) {
        khung.classList.add('da-doi');
        khung.classList.remove('vua-luu');
        khung.querySelector('.na-o-trang-thai').textContent = 'Chưa lưu';
        capNhatO(khung);
        capNhatDemChuaLuu();
    }

    // Nút "Lưu tất cả" trên thanh công cụ: hiện số ô đang sửa dở
    function capNhatDemChuaLuu() {
        var nut = document.getElementById('na-luu-tat-ca');
        if (!nut) return;
        var n = document.querySelectorAll('.na-o-sua.da-doi').length;
        document.getElementById('na-dem-chua-luu').textContent = n;
        nut.hidden = n === 0;
    }

    function chepHomTruoc(nut) {
        var khung = nut.closest('.na-o-sua');
        var truoc = congNgay(khung.dataset.ngay, -1);
        var nguon = document.querySelector('.na-o-sua[data-ngay="' + truoc + '"][data-ca="' + khung.dataset.ca + '"]');
        var ta = khung.querySelector('[name="monAn"]');
        var monTruoc = nguon ? nguon.querySelector('[name="monAn"]').value : '';
        if (!monTruoc.trim()) { toast('Ngày hôm trước bữa này đang trống.', true); return; }
        if (ta.value.trim() && ta.value !== monTruoc && !confirm('Thay món đang có bằng món của hôm trước?')) return;
        ta.value = monTruoc;
        khung.querySelector('[name="ghiChu"]').value = nguon.querySelector('[name="ghiChu"]').value;
        veTd(khung);
        danhDauDoi(khung);
        khung.querySelector('.na-td-mon').focus();
    }

    // Trả true nếu lưu xong (để "Lưu tất cả" biết dừng khi gặp lỗi)
    async function luuThucDon(nut, khongHoi) {
        var khung = nut.closest('.na-o-sua');
        var ngay = khung.dataset.ngay, ca = khung.dataset.ca;
        var cu = timThucDon(ngay, ca);
        var monAn = khung.querySelector('[name="monAn"]').value;
        var ghiChu = khung.querySelector('[name="ghiChu"]').value;
        if (!monAn.trim() && cu && !khongHoi && !confirm('Xoá thực đơn ô này?')) return false;
        var loiCu = khung.querySelector('.na-o-loi');
        if (loiCu) loiCu.remove();
        khoaNut(nut, true);
        var kq = await goiApi('/NhaAn/ThucDon', { ngay: ngay, ca: ca, monAn: monAn, ghiChu: ghiChu });
        khoaNut(nut, false);
        if (!kq.thanhCong) {
            khung.appendChild(el('div', 'na-o-loi', kq.thongBao));
            return false;
        }
        // Đồng bộ dữ liệu đã chuẩn hoá (bỏ dòng trống) để tab Thực đơn hiển thị đúng
        var chuan = monAn.split('\n').map(function (x) { return x.trim(); }).filter(Boolean).join('\n');
        var ds = trangThai.duLieu.thucDon;
        if (cu) ds.splice(ds.indexOf(cu), 1);
        if (chuan) ds.push({ ngay: ngay, ca: ca, monAn: chuan, ghiChu: ghiChu.trim() || null });
        // Sửa đúng ngày hôm nay → cập nhật luôn thẻ "Hôm nay"
        if (ngay === trangThai.duLieu.homNay) {
            var hn = trangThai.duLieu.thucDonHomNay.filter(function (x) { return x.ca !== ca; });
            if (chuan) hn.push({ ca: ca, monAn: chuan, ghiChu: ghiChu.trim() || null });
            trangThai.duLieu.thucDonHomNay = hn;
        }
        khung.querySelector('[name="monAn"]').value = chuan;
        if (!chuan) khung.querySelector('[name="ghiChu"]').value = '';
        khung.classList.remove('da-doi');
        khung.classList.add('vua-luu');
        khung.querySelector('.na-o-trang-thai').textContent = '✓ Đã lưu';
        capNhatO(khung);
        capNhatDemChuaLuu();
        if (!khongHoi) toast(kq.thongBao);
        return true;
    }

    async function luuTatCa(nut) {
        var ds = Array.from(document.querySelectorAll('.na-o-sua.da-doi'));
        if (!ds.length) return;
        var soXoa = ds.filter(function (k) { return !k.querySelector('[name="monAn"]').value.trim() && timThucDon(k.dataset.ngay, k.dataset.ca); }).length;
        if (soXoa && !confirm('Có ' + soXoa + ' ô bị xoá hết món — lưu sẽ bỏ thực đơn các ô đó. Tiếp tục?')) return;
        khoaNut(nut, true);
        var ok = 0;
        // Lưu lần lượt để lỗi ô nào hiện đúng ô đó, ô khác vẫn lưu được
        for (var i = 0; i < ds.length; i++) {
            if (await luuThucDon(ds[i].querySelector('[data-luu-thuc-don]'), true)) ok++;
        }
        khoaNut(nut, false);
        var loi = ds.length - ok;
        toast(loi ? 'Đã lưu ' + ok + ' ô, ' + loi + ' ô lỗi (xem ô viền đỏ).' : 'Đã lưu ' + ok + ' ô thực đơn.', loi > 0);
    }

    async function chepTuan(nut) {
        if (!confirm('Chép thực đơn tuần trước sang các ô còn trống của tuần này?')) return;
        khoaNut(nut, true);
        var kq = await goiApi('/NhaAn/SaoChepTuan', { tuNgay: trangThai.tuNgay });
        khoaNut(nut, false);
        toast(kq.thongBao, !kq.thanhCong);
        if (kq.thanhCong) taiTuan(trangThai.tuNgay);
    }

    // ---------- Sự kiện chung (delegation) ----------
    document.addEventListener('click', function (e) {
        var t = e.target;
        var tab = t.closest('.na-tab');
        if (tab) { chonTab(tab.dataset.tab); return; }
        var nutTuan = t.closest('[data-tuan]');
        if (nutTuan) {
            if (document.querySelector('.na-o-sua.da-doi') && !confirm('Còn ô thực đơn chưa lưu, vẫn chuyển tuần?')) return;
            var buoc = +nutTuan.dataset.tuan;
            taiTuan(buoc === 0 ? null : congNgay(trangThai.tuNgay, buoc * 7));
            return;
        }
        var nut;
        if ((nut = t.closest('[data-luu-thuc-don]'))) { luuThucDon(nut); return; }
        if ((nut = t.closest('[data-chep-hom-truoc]'))) { chepHomTruoc(nut); return; }
        if ((nut = t.closest('[data-td-them]'))) { themTd(nut); danhDauDoi(nut.closest('.na-o-sua')); return; }
        if ((nut = t.closest('[data-td-xoa]'))) { xoaTd(nut); return; }
        if ((nut = t.closest('#na-luu-tat-ca'))) { luuTatCa(nut); return; }
        if ((nut = t.closest('#na-chep-tuan'))) { chepTuan(nut); return; }
    });

    document.addEventListener('input', function (e) {
        var khung = e.target.closest('.na-o-sua');
        if (!khung) return;
        if (e.target.closest('.na-td-ds')) dongBo(khung);
        danhDauDoi(khung);
    });

    document.addEventListener('keydown', function (e) {
        // Ctrl+Enter trong ô thực đơn = lưu ô đó
        if (e.key === 'Enter' && e.ctrlKey) {
            var khung = e.target.closest('.na-o-sua');
            if (khung) luuThucDon(khung.querySelector('[data-luu-thuc-don]'));
        }
        // Ctrl+S ở tab Sửa thực đơn = lưu mọi ô đang sửa dở (chặn hộp lưu trang của trình duyệt)
        if ((e.key === 's' || e.key === 'S') && (e.ctrlKey || e.metaKey) && trangThai.tab === 'quanly') {
            e.preventDefault();
            var nutTc = document.getElementById('na-luu-tat-ca');
            if (nutTc && !nutTc.hidden && !nutTc.disabled) luuTatCa(nutTc);
        }
    });

    // Rời trang khi còn ô thực đơn chưa lưu → hỏi lại
    window.addEventListener('beforeunload', function (e) {
        if (document.querySelector('.na-o-sua.da-doi')) { e.preventDefault(); e.returnValue = ''; }
    });

    var tabDau = location.hash.replace('#', '');
    // Tab không tồn tại (vd. #duyet với người thường) → chonTab tự về Thực đơn
    chonTab(tabDau || 'tuan');
    taiTuan(null);
})();
