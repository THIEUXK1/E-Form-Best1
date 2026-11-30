// Nhà ăn: kích hoạt tài khoản đặt món (quản lý duyệt), giỏ món + đặt món, hoá đơn, duyệt tài khoản.
// Mọi thao tác qua fetch, không tải lại trang; DOM dựng bằng createElement + textContent.
(function () {
    'use strict';

    var app = document.getElementById('na-app');
    if (!app) return;
    var THU = ['CN', 'T2', 'T3', 'T4', 'T5', 'T6', 'T7'];
    var TEN_TRANG_THAI = { CHO_DUYET: 'Chờ duyệt', DA_DUYET: 'Đã duyệt', TU_CHOI: 'Từ chối', KHOA: 'Đã khoá' };

    var tt = {
        daTai: false, tk: null, dienSan: {}, laQuanLy: false, dsCa: [], dsNgay: [], soLuongToiDa: 50,
        gio: [], maGui: null, hanhDongCho: null, hdDaMo: false, dyTrangThai: 'CHO_DUYET'
    };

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
    function nhanNgay(s) { var p = s.split('-'); return THU[docNgay(s).getDay()] + ' ' + p[2] + '/' + p[1]; }
    function tien(so) { return Number(so || 0).toLocaleString('vi-VN') + 'đ'; }
    function tenCa(ma) { var c = tt.dsCa.find(function (x) { return x.ma === ma; }); return c ? c.ten : ma; }
    // crypto.randomUUID chỉ có trên https/localhost; máy chủ nội bộ chạy http → tự sinh UUID v4
    function uuid() {
        var b = crypto.getRandomValues(new Uint8Array(16));
        b[6] = (b[6] & 0x0f) | 0x40; b[8] = (b[8] & 0x3f) | 0x80;
        var h = Array.prototype.map.call(b, function (x) { return x.toString(16).padStart(2, '0'); }).join('');
        return h.slice(0, 8) + '-' + h.slice(8, 12) + '-' + h.slice(12, 16) + '-' + h.slice(16, 20) + '-' + h.slice(20);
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

    function khoaNut(nut, khoa) {
        if (!nut) return;
        nut.disabled = khoa;
        nut.classList.toggle('na-dang-gui', khoa);
    }
    function hienLoi(id, chu) {
        var o = document.getElementById(id);
        o.textContent = chu || '';
        o.hidden = !chu;
    }

    // ---------- Tài khoản ----------
    async function taiTaiKhoan() {
        var kq = await goiApi('/NhaAn/TaiKhoan');
        if (!kq.thanhCong) { document.getElementById('na-dm-trang-thai').textContent = kq.thongBao; return; }
        var d = kq.duLieu;
        tt.daTai = true;
        tt.tk = d.taiKhoan;
        tt.dienSan = d.dienSan || {};
        tt.laQuanLy = d.laQuanLy;
        tt.dsCa = d.dsCa;
        tt.dsNgay = d.dsNgay;
        tt.soLuongToiDa = d.soLuongToiDa;
        veTrangThaiTaiKhoan();
        napLocHoaDon();
        if (tt.laQuanLy) taiDemChoDuyet();
        var tabMo = document.querySelector('.na-tab.active');
        if (tabMo) moTab(tabMo.dataset.tab);
    }

    function daDuyet() { return tt.tk && tt.tk.trangThai === 'DA_DUYET'; }

    function veTrangThaiTaiKhoan() {
        var o = document.getElementById('na-dm-trang-thai');
        o.className = 'na-dm-trang-thai';
        var tk = tt.tk;
        if (!tk) { o.textContent = 'Chưa kích hoạt tài khoản đặt món'; }
        else if (tk.trangThai === 'DA_DUYET') { o.textContent = '✔ Đã kích hoạt · ' + tk.soDienThoai; o.classList.add('ok'); }
        else if (tk.trangThai === 'CHO_DUYET') { o.textContent = '⏳ Đang chờ quản lý duyệt'; o.classList.add('cho'); }
        else if (tk.trangThai === 'TU_CHOI') { o.textContent = '✖ Bị từ chối' + (tk.lyDo ? ': ' + tk.lyDo : '') + ' — sửa và gửi lại'; o.classList.add('loi'); }
        else { o.textContent = '⛔ Tài khoản đặt món đã bị khoá'; o.classList.add('loi'); }
        document.getElementById('na-dm-gio-nut').hidden = !daDuyet();
    }

    function moKichHoat() {
        var f = document.getElementById('na-dm-form-kich-hoat');
        var tk = tt.tk, ds = tt.dienSan;
        f.soDienThoai.value = tk ? tk.soDienThoai : (ds.soDienThoai || '');
        f.hoTen.value = tk ? tk.hoTen : (ds.hoTen || '');
        f.phongBan.value = tk ? tk.phongBan : (ds.phongBan || '');
        f.email.value = tk && tk.email ? tk.email : '';
        var hop = document.getElementById('na-kh-trang-thai');
        hop.className = 'na-kh-trang-thai';
        if (tk) {
            hop.hidden = false;
            hop.classList.add(tk.trangThai.toLowerCase());
            hop.textContent = 'Trạng thái: ' + TEN_TRANG_THAI[tk.trangThai] + ' · gửi lúc ' + tk.ngayGui +
                (tk.nguoiDuyet ? ' · ' + tk.nguoiDuyet + ' xử lý ' + tk.ngayDuyet : '') + (tk.lyDo ? ' · Lý do: ' + tk.lyDo : '');
        } else hop.hidden = true;
        var nut = f.querySelector('button[type="submit"]');
        nut.disabled = tk && tk.trangThai === 'KHOA';
        nut.querySelector('span').textContent = !tk ? 'Gửi yêu cầu' : tk.trangThai === 'DA_DUYET' ? 'Lưu thông tin' : tk.trangThai === 'TU_CHOI' ? 'Gửi lại' : 'Cập nhật yêu cầu';
        hienLoi('na-kh-loi', '');
        document.getElementById('na-dm-kich-hoat').hidden = false;
        f.soDienThoai.focus();
    }

    document.getElementById('na-dm-form-kich-hoat').addEventListener('submit', async function (e) {
        e.preventDefault();
        var f = e.target;
        var nut = f.querySelector('button[type="submit"]');
        khoaNut(nut, true);
        var kq = await goiApi('/NhaAn/TaiKhoan/Gui', {
            soDienThoai: f.soDienThoai.value, hoTen: f.hoTen.value, phongBan: f.phongBan.value, email: f.email.value
        });
        khoaNut(nut, false);
        if (!kq.thanhCong) { hienLoi('na-kh-loi', kq.thongBao); return; }
        tt.tk = kq.duLieu;
        veTrangThaiTaiKhoan();
        dongHop();
        toast(kq.thongBao);
        if (tt.laQuanLy) taiDemChoDuyet();
    });

    // Chưa duyệt thì mọi thao tác đặt món đều mở hộp kích hoạt
    function canDuyet() {
        if (!tt.daTai) { toast('Đang tải tài khoản, thử lại sau giây lát.', true); return false; }
        if (daDuyet()) return true;
        moKichHoat();
        if (tt.tk && tt.tk.trangThai === 'CHO_DUYET') toast('Yêu cầu đang chờ quản lý nhà ăn duyệt.');
        return false;
    }

    // ---------- Giỏ món ----------
    function khoaGio() { return 'na-gio-' + (tt.dienSan.maNv || ''); }
    function luuGio() {
        try { localStorage.setItem(khoaGio(), JSON.stringify({ gio: tt.gio, maGui: tt.maGui })); } catch (e) { /* hết chỗ / chặn storage thì bỏ qua */ }
        document.getElementById('na-dm-gio-dem').textContent = String(tt.gio.reduce(function (s, x) { return s + x.soLuong; }, 0));
    }
    function docGio() {
        try {
            var o = JSON.parse(localStorage.getItem(khoaGio()) || 'null');
            if (o && Array.isArray(o.gio)) { tt.gio = o.gio.filter(function (x) { return x.idMon; }); tt.maGui = o.maGui; }
        } catch (e) { tt.gio = []; }
        if (!tt.maGui) tt.maGui = uuid();
        luuGio();
    }

    function themMon(nut) {
        if (!canDuyet()) return;
        var goc = (window.NHA_AN_MON || {})[nut.dataset.themMon];
        if (!goc) { toast('Không tìm thấy món, tải lại trang.', true); return; }
        var mon = { idMon: goc.idMon, loai: goc.loai, ten: goc.tenMon, zh: goc.tenMonTrung, nhom: goc.nhom, gia: goc.gia, soLuong: 1 };
        var co = tt.gio.find(function (x) { return x.idMon === mon.idMon; });
        if (co) co.soLuong = Math.min(co.soLuong + 1, tt.soLuongToiDa);
        else tt.gio.push(mon);
        luuGio();
        nut.classList.add('da-them');
        setTimeout(function () { nut.classList.remove('da-them'); }, 600);
        toast('Đã thêm "' + mon.ten + '" vào giỏ');
    }

    function veGio() {
        var ds = document.getElementById('na-dm-gio-ds');
        // Giá trong giỏ lấy theo danh sách món mới nhất (quản lý có thể vừa đổi giá)
        var dsMon = window.NHA_AN_MON || {};
        tt.gio.forEach(function (m) { if (dsMon[m.idMon]) m.gia = dsMon[m.idMon].gia; });
        var tong = tt.gio.reduce(function (s, m) { return s + (m.gia || 0) * m.soLuong; }, 0);
        var thieuGia = tt.gio.some(function (m) { return m.gia == null; });
        var oTong = document.getElementById('na-dm-gio-tong');
        oTong.hidden = !tt.gio.length;
        oTong.replaceChildren(el('span', null, 'Tạm tính'), el('b', null, tien(tong)));
        if (thieuGia) oTong.appendChild(el('small', null, 'Có món chưa có giá, chưa tính vào tổng'));
        if (!tt.gio.length) {
            ds.replaceChildren(el('div', 'na-trong-nho', 'Giỏ đang trống — bấm dấu + trên thẻ món để thêm.'));
        } else {
            var frag = document.createDocumentFragment();
            tt.gio.forEach(function (m, i) {
                var hang = el('div', 'na-dm-gio-hang');
                var chu = el('div', 'na-dm-gio-chu');
                chu.appendChild(el('div', 'na-qc-the-ten', m.ten));
                chu.appendChild(el('div', 'na-qc-the-trung', (m.loai === 'COM_KHACH' ? 'Cơm khách' : 'Cơm suất') + ' · ' + m.nhom + (m.zh ? ' · ' + m.zh : '')));
                chu.appendChild(el('div', 'na-dm-gio-gia', m.gia == null ? 'Chưa có giá' : tien(m.gia) + ' × ' + m.soLuong + ' = ' + tien(m.gia * m.soLuong)));
                var sl = el('div', 'na-dm-so-luong');
                var tru = el('button', null); tru.type = 'button'; tru.dataset.gioDoi = i + ':-1'; tru.appendChild(icon('fa-minus'));
                var cong = el('button', null); cong.type = 'button'; cong.dataset.gioDoi = i + ':1'; cong.appendChild(icon('fa-plus'));
                sl.append(tru, el('b', null, String(m.soLuong)), cong);
                var xoa = el('button', 'na-dm-xoa'); xoa.type = 'button'; xoa.title = 'Bỏ món'; xoa.dataset.gioXoa = String(i); xoa.appendChild(icon('fa-trash-o'));
                hang.append(chu, sl, xoa);
                frag.appendChild(hang);
            });
            ds.replaceChildren(frag);
        }
        document.querySelector('#na-dm-form-dat button[type="submit"]').disabled = !tt.gio.length;
    }

    function napChonNgay() {
        var f = document.getElementById('na-dm-form-dat');
        var ngayCu = f.ngay.value, caCu = f.ca.value;
        f.ngay.replaceChildren();
        tt.dsNgay.forEach(function (n) {
            var o = el('option', null, nhanNgay(n.ngay)); o.value = n.ngay; f.ngay.appendChild(o);
        });
        if (ngayCu && tt.dsNgay.some(function (n) { return n.ngay === ngayCu; })) f.ngay.value = ngayCu;
        napChonCa(caCu);
    }
    function napChonCa(caCu) {
        var f = document.getElementById('na-dm-form-dat');
        var n = tt.dsNgay.find(function (x) { return x.ngay === f.ngay.value; });
        f.ca.replaceChildren();
        (n ? n.dsCa : []).forEach(function (ma) {
            var c = tt.dsCa.find(function (x) { return x.ma === ma; });
            var o = el('option', null, c ? c.ten + ' · ' + c.gioAn + ' (chốt ' + c.gioChot + ')' : ma); o.value = ma; f.ca.appendChild(o);
        });
        if (caCu && n && n.dsCa.indexOf(caCu) >= 0) f.ca.value = caCu;
    }

    function moGio() {
        if (!canDuyet()) return;
        veGio();
        napChonNgay();
        hienLoi('na-dm-gio-loi', '');
        document.getElementById('na-dm-gio').hidden = false;
    }

    document.getElementById('na-dm-form-dat').addEventListener('change', function (e) {
        if (e.target.name === 'ngay') napChonCa();
    });

    document.getElementById('na-dm-form-dat').addEventListener('submit', async function (e) {
        e.preventDefault();
        if (!tt.gio.length) return;
        var f = e.target;
        if (!f.ngay.value || !f.ca.value) { hienLoi('na-dm-gio-loi', 'Chọn ngày và bữa ăn.'); return; }
        var nut = f.querySelector('button[type="submit"]');
        khoaNut(nut, true);
        hienLoi('na-dm-gio-loi', '');
        var kq = await goiApi('/NhaAn/DatMon', {
            maGui: tt.maGui, ngay: f.ngay.value, ca: f.ca.value, ghiChu: f.ghiChu.value,
            dsMon: tt.gio.map(function (m) { return { idMon: m.idMon, soLuong: m.soLuong }; })
        });
        khoaNut(nut, false);
        if (!kq.thanhCong) {
            hienLoi('na-dm-gio-loi', kq.thongBao);
            // Bữa vừa qua giờ chốt trong lúc mở giỏ → tải lại danh sách ngày/bữa còn đặt được
            if (/chốt/.test(kq.thongBao || '')) taiTaiKhoan().then(napChonNgay);
            return;
        }
        tt.gio = [];
        tt.maGui = uuid();
        f.ghiChu.value = '';
        luuGio();
        dongHop();
        toast(kq.thongBao);
        tt.hdDaMo = false; // hoá đơn tải lại khi mở tab
    });

    // ---------- Hoá đơn ----------
    var formHd = document.getElementById('na-hd-loc');

    function napLocHoaDon() {
        var homNay = new Date();
        var tu = new Date(homNay); tu.setDate(tu.getDate() - 7);
        var den = new Date(homNay); den.setDate(den.getDate() + 7);
        if (!formHd.tuNgay.value) formHd.tuNgay.value = vietNgay(tu);
        if (!formHd.denNgay.value) formHd.denNgay.value = vietNgay(den);
        if (formHd.ca.options.length <= 1) {
            tt.dsCa.forEach(function (c) { var o = el('option', null, c.ten); o.value = c.ma; formHd.ca.appendChild(o); });
        }
    }

    async function taiHoaDon() {
        var khung = document.getElementById('na-hd-noi-dung');
        var nut = formHd.querySelector('button[type="submit"]');
        var tatCa = formHd.tatCa ? formHd.tatCa.value === 'true' : false;
        var url = '/NhaAn/HoaDon?tuNgay=' + encodeURIComponent(formHd.tuNgay.value) + '&denNgay=' + encodeURIComponent(formHd.denNgay.value) +
            '&ca=' + encodeURIComponent(formHd.ca.value) + '&tatCa=' + tatCa + '&kemHuy=' + formHd.kemHuy.checked;
        khoaNut(nut, true);
        khung.replaceChildren(el('div', 'na-trang-thai', 'Đang tải hoá đơn…'));
        var kq = await goiApi(url);
        khoaNut(nut, false);
        tt.hdDaMo = true;
        if (!kq.thanhCong) { khung.replaceChildren(el('div', 'na-trang-thai loi', kq.thongBao)); return; }
        veHoaDon(khung, kq.duLieu, tatCa);
    }

    function veHoaDon(khung, d, tatCa) {
        var frag = document.createDocumentFragment();
        var conHieuLuc = d.dsDon.filter(function (x) { return x.trangThai === 'DAT'; });

        var kpi = el('div', 'na-kpi');
        [['Số đơn', conHieuLuc.length],
         ['Tổng phần món', conHieuLuc.reduce(function (s, x) { return s + x.dsMon.reduce(function (a, m) { return a + m.soLuong; }, 0); }, 0)],
         ['Tổng tiền', tien(conHieuLuc.reduce(function (s, x) { return s + (x.tongTien || 0); }, 0))],
         [tatCa ? 'Số người đặt' : 'Đơn đã huỷ', tatCa ? new Set(conHieuLuc.map(function (x) { return x.maNv; })).size : d.dsDon.length - conHieuLuc.length]]
            .forEach(function (x) {
                var o = el('div', 'na-kpi-o');
                o.append(el('div', 'na-kpi-nhan', x[0]), el('div', 'na-kpi-so', String(x[1])));
                kpi.appendChild(o);
            });
        frag.appendChild(kpi);

        // Quản lý: tổng số lượng từng món theo ngày + bữa để bếp chuẩn bị
        if (tatCa && d.tongMon && d.tongMon.length) {
            var the = el('div', 'na-the-tk');
            the.appendChild(el('h4', null, 'Tổng món cần chuẩn bị'));
            var bang = el('table', 'na-bang-tk');
            var th = el('tr');
            ['Ngày', 'Bữa', 'Món', 'Số lượng', 'Số đơn', 'Thành tiền'].forEach(function (t) { th.appendChild(el('th', null, t)); });
            var thead = el('thead'); thead.appendChild(th);
            var tbody = el('tbody');
            d.tongMon.forEach(function (m) {
                var tr = el('tr');
                var tdMon = el('td', null, m.tenMon);
                if (m.tenMonTrung) tdMon.appendChild(el('small', 'na-hd-zh', ' ' + m.tenMonTrung));
                tr.append(el('td', null, nhanNgay(m.ngay)), el('td', null, tenCa(m.ca)), tdMon, el('td', 'na-hd-so', String(m.soLuong)), el('td', null, String(m.soDon)), el('td', 'na-hd-so', m.thanhTien ? tien(m.thanhTien) : '—'));
                tbody.appendChild(tr);
            });
            bang.append(thead, tbody);
            var cuon = el('div', 'na-bang-cuon'); cuon.appendChild(bang);
            the.appendChild(cuon);
            frag.appendChild(the);
        }

        if (!d.dsDon.length) frag.appendChild(el('div', 'na-trang-thai', tatCa ? 'Chưa có đơn nào trong khoảng này.' : 'Bạn chưa đặt món nào trong khoảng này.'));
        if (d.quaGioiHan) frag.appendChild(el('div', 'na-trang-thai loi', 'Chỉ hiện 1000 đơn đầu, thu hẹp khoảng ngày để xem hết.'));

        var luoi = el('div', 'na-hd-luoi');
        d.dsDon.forEach(function (don) { luoi.appendChild(veDon(don, tatCa)); });
        frag.appendChild(luoi);
        khung.replaceChildren(frag);
    }

    function veDon(don, tatCa) {
        var the = el('article', 'na-hd-don' + (don.trangThai === 'HUY' ? ' da-huy' : ''));
        var dau = el('div', 'na-hd-dau');
        var trai = el('div');
        trai.appendChild(el('div', 'na-hd-ma', 'Đơn #' + don.idDon));
        trai.appendChild(el('div', 'na-hd-bua', nhanNgay(don.ngay) + ' · ' + tenCa(don.ca)));
        dau.append(trai, el('span', 'na-hd-nhan ' + (don.trangThai === 'HUY' ? 'huy' : 'dat'), don.trangThai === 'HUY' ? 'Đã huỷ' : 'Đã đặt'));
        the.appendChild(dau);

        if (tatCa || !don.laCuaToi) {
            var nguoi = el('div', 'na-hd-nguoi');
            nguoi.append(icon('fa-user'), document.createTextNode(' ' + (don.maNv || '') + ' · ' + (don.hoTen || '') + ' · ' + (don.phongBan || '') + ' · '),
                icon('fa-phone'), document.createTextNode(' ' + don.soDienThoai));
            the.appendChild(nguoi);
        }

        var bang = el('table', 'na-hd-mon');
        var tong = 0;
        don.dsMon.forEach(function (m) {
            tong += m.soLuong;
            var tr = el('tr');
            var ten = el('td');
            ten.appendChild(el('div', null, m.tenMon));
            if (m.tenMonTrung) ten.appendChild(el('small', 'na-hd-zh', m.tenMonTrung));
            var tdSl = el('td', 'na-hd-sl', (m.donGia != null ? tien(m.donGia) + ' ' : '') + '× ' + m.soLuong);
            tr.append(ten, tdSl, el('td', 'na-hd-so', m.donGia != null ? tien(m.thanhTien) : 'Chưa có giá'));
            bang.appendChild(tr);
        });
        var trTong = el('tr', 'na-hd-tong');
        trTong.append(el('td', null, 'Tổng'), el('td', 'na-hd-sl', String(tong) + ' phần'), el('td', 'na-hd-so', tien(don.tongTien)));
        if (don.thieuGia) {
            var trGhi = el('tr', 'na-hd-thieu-gia');
            var tdGhi = el('td', null, '* Có món chưa có giá, chưa tính vào tổng tiền'); tdGhi.colSpan = 3;
            trGhi.appendChild(tdGhi);
            bang.appendChild(trTong);
            bang.appendChild(trGhi);
        }
        if (!don.thieuGia) bang.appendChild(trTong);
        the.appendChild(bang);

        if (don.ghiChu) the.appendChild(el('div', 'na-hd-ghi-chu', '📝 ' + don.ghiChu));
        var chan = el('div', 'na-hd-chan');
        chan.appendChild(el('span', null, 'Đặt lúc ' + don.ngayTao + (don.ngayHuy ? ' · huỷ ' + don.ngayHuy + (don.nguoiHuy ? ' bởi ' + don.nguoiHuy : '') : '')));
        if (don.duocHuy) {
            var huy = el('button', 'na-nut-nho'); huy.type = 'button'; huy.dataset.huyDon = String(don.idDon);
            huy.append(icon('fa-times'), document.createTextNode(' Huỷ đơn'));
            chan.appendChild(huy);
        }
        the.appendChild(chan);
        return the;
    }

    async function huyDon(nut) {
        if (!confirm('Huỷ đơn #' + nut.dataset.huyDon + '?')) return;
        khoaNut(nut, true);
        var kq = await goiApi('/NhaAn/HoaDon/Huy', { idDon: +nut.dataset.huyDon });
        khoaNut(nut, false);
        toast(kq.thongBao, !kq.thanhCong);
        if (kq.thanhCong) taiHoaDon();
    }

    formHd.addEventListener('submit', function (e) { e.preventDefault(); taiHoaDon(); });
    document.getElementById('na-hd-in').addEventListener('click', function () { window.print(); });

    // ---------- Duyệt tài khoản (quản lý) ----------
    async function taiDemChoDuyet() {
        var kq = await goiApi('/NhaAn/TaiKhoan/DanhSach?trangThai=CHO_DUYET');
        if (!kq.thanhCong) return;
        capNhatDem(kq.duLieu.dem);
    }
    function capNhatDem(dem) {
        var so = dem.CHO_DUYET || 0;
        var nhan = document.getElementById('na-dem-cho-duyet');
        if (nhan) { nhan.textContent = String(so); nhan.hidden = !so; }
        document.querySelectorAll('[data-dy-dem]').forEach(function (b) { b.textContent = String(dem[b.dataset.dyDem] || 0); });
    }

    async function taiDuyet() {
        var tbody = document.getElementById('na-dy-ds');
        if (!tbody) return;
        tbody.replaceChildren(dongTrong('Đang tải…'));
        var kq = await goiApi('/NhaAn/TaiKhoan/DanhSach?trangThai=' + encodeURIComponent(tt.dyTrangThai));
        if (!kq.thanhCong) { tbody.replaceChildren(dongTrong(kq.thongBao)); return; }
        capNhatDem(kq.duLieu.dem);
        if (!kq.duLieu.ds.length) { tbody.replaceChildren(dongTrong('Không có tài khoản nào ở trạng thái này.')); return; }
        var frag = document.createDocumentFragment();
        kq.duLieu.ds.forEach(function (x) {
            var t = x.taiKhoan;
            var tr = el('tr');
            var tdTt = el('td');
            tdTt.appendChild(el('span', 'na-hd-nhan ' + t.trangThai.toLowerCase(), TEN_TRANG_THAI[t.trangThai]));
            if (t.lyDo) tdTt.appendChild(el('small', 'na-hd-zh', ' ' + t.lyDo));
            var tdNut = el('td', 'na-dy-nut');
            var nut = function (hd, nhan, lop) {
                var b = el('button', 'na-nut-nho ' + (lop || ''), nhan); b.type = 'button';
                b.dataset.duyet = hd; b.dataset.id = String(t.idNguoiDung); b.dataset.ten = t.hoTen;
                tdNut.appendChild(b);
            };
            if (t.trangThai === 'CHO_DUYET') { nut('DUYET', '✔ Duyệt', 'na-nut-xanh'); nut('TU_CHOI', '✖ Từ chối'); }
            else if (t.trangThai === 'DA_DUYET') nut('KHOA', '⛔ Khoá');
            else if (t.trangThai === 'TU_CHOI') nut('DUYET', '✔ Duyệt', 'na-nut-xanh');
            else nut('MO_KHOA', 'Mở khoá', 'na-nut-xanh');
            tr.append(el('td', null, x.maNv || ''), el('td', null, t.hoTen), el('td', null, t.phongBan), el('td', null, t.soDienThoai),
                el('td', null, t.email || ''), el('td', null, t.ngayGui), tdTt, tdNut);
            frag.appendChild(tr);
        });
        tbody.replaceChildren(frag);
    }
    function dongTrong(chu) {
        var tr = el('tr'); var td = el('td', 'na-trong-nho', chu); td.colSpan = 8; tr.appendChild(td); return tr;
    }

    async function duyet(nut) {
        var hd = nut.dataset.duyet, lyDo = null;
        if (hd === 'TU_CHOI' || hd === 'KHOA') {
            lyDo = prompt((hd === 'TU_CHOI' ? 'Lý do từ chối ' : 'Lý do khoá ') + nut.dataset.ten + (hd === 'KHOA' ? ' (không bắt buộc)' : '') + ':');
            if (lyDo === null) return;
        }
        khoaNut(nut, true);
        var kq = await goiApi('/NhaAn/TaiKhoan/Duyet', { idNguoiDung: +nut.dataset.id, hanhDong: hd, lyDo: lyDo });
        khoaNut(nut, false);
        toast(kq.thongBao, !kq.thanhCong);
        if (kq.thanhCong) taiDuyet();
    }

    // ---------- Đóng hộp / tab ----------
    function dongHop() {
        document.getElementById('na-dm-gio').hidden = true;
        document.getElementById('na-dm-kich-hoat').hidden = true;
    }

    function moTab(tab) {
        if (!tt.daTai) return;
        if (tab === 'hoadon' && !tt.hdDaMo) taiHoaDon();
        if (tab === 'duyet') taiDuyet();
    }
    document.addEventListener('na:tab', function (e) { moTab(e.detail); });

    document.addEventListener('click', function (e) {
        var t = e.target, nut;
        if ((nut = t.closest('[data-them-mon]'))) { themMon(nut); return; }
        if (t.closest('[data-dm-mo-dat]')) { if (canDuyet()) moGio(); return; }
        if (t.closest('[data-dm-mo-gio]')) { moGio(); return; }
        // Nút đóng hoặc bấm ra nền mờ ngoài hộp
        if (t.closest('[data-dm-dong]') || t.classList.contains('na-hop-nen')) { dongHop(); return; }
        if ((nut = t.closest('[data-gio-doi]'))) {
            var p = nut.dataset.gioDoi.split(':'), m = tt.gio[+p[0]];
            if (m) { m.soLuong = Math.max(1, Math.min(tt.soLuongToiDa, m.soLuong + (+p[1]))); luuGio(); veGio(); }
            return;
        }
        if ((nut = t.closest('[data-gio-xoa]'))) { tt.gio.splice(+nut.dataset.gioXoa, 1); luuGio(); veGio(); return; }
        if ((nut = t.closest('[data-huy-don]'))) { huyDon(nut); return; }
        if ((nut = t.closest('[data-duyet]'))) { duyet(nut); return; }
        if ((nut = t.closest('[data-dy-trang-thai]'))) {
            tt.dyTrangThai = nut.dataset.dyTrangThai;
            document.querySelectorAll('[data-dy-trang-thai]').forEach(function (b) { b.classList.toggle('active', b === nut); });
            taiDuyet();
        }
    });

    document.addEventListener('keydown', function (e) {
        if (e.key === 'Escape') dongHop();
    });

    taiTaiKhoan().then(docGio);
})();
