// Công cụ đa dụng › Thêm MAC Wi-Fi nhanh: popup giống popup "+" ở chi tiết đơn Wi-Fi (RADIUS trái · WLC giữa · bảng MAC phải)
// nhưng MAC / mô tả nhập tay. Server tự tra trước khi thêm, MAC đã có thì giữ nguyên nên bấm lại không sao.
(function () {
    // Ô công cụ có data-mo-modal → mở popup tương ứng
    document.addEventListener('click', function (e) {
        const nut = e.target.closest('[data-mo-modal]');
        if (!nut) return;
        const modal = document.getElementById(nut.dataset.moModal);
        if (modal) { modal.hidden = false; modal.dispatchEvent(new CustomEvent('mo-modal')); }
    });

    const modal = document.getElementById('modalMacNhanh');
    if (!modal) return;

    function dong() { modal.hidden = true; }
    document.addEventListener('click', function (e) {
        if (modal.hidden) return;
        if (e.target === modal || e.target.closest('#modalMacNhanh [data-dong-modal]')) dong();
    });
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && !modal.hidden) dong(); });

    const formWlc = document.getElementById('formThemMacWlc');
    if (!formWlc) return; // chưa cấu hình công ty nào: popup chỉ có thông báo

    let dsCauHinh = [];
    try { dsCauHinh = JSON.parse(modal.dataset.cauHinh || '[]'); } catch { dsCauHinh = []; }

    const $ = function (id) { return document.getElementById(id); };
    const oCongTy = $('mnCongTy'), oMac = $('mnMac'), oHoSo = $('mnHoSo'), oMoTa = $('mnMoTa');
    const oTaiKhoan = $('mnTaiKhoan'), oMatKhau = $('mnMatKhau');
    const oKetQua = $('mnKetQua'), oLoi = $('mnLoi'), khungNut = $('mnNut');
    const formRadius = $('formThemMacRadius');
    const oMacRadius = $('mrMac'), oNhom = $('mrNhom'), oMoTaRadius = $('mrMoTa');
    const oTaiKhoanRadius = $('mrTaiKhoan'), oMatKhauRadius = $('mrMatKhau');
    const oKetQuaRadius = $('mrKetQua'), oLoiRadius = $('mrLoi');
    const nutKiemTraWlc = $('btnKiemTraMacWlc'), nutKiemTraRadius = $('btnKiemTraMacRadius'), nutThemRadius = $('btnGuiThemMacRadius');

    // Trạng thái bảng bên phải: { ip: true/false/null }, radius: true/false
    let trangThai = {}, coRadius = false, dangGui = false;

    function cauHinh() { return dsCauHinh.find(function (c) { return c.CongTy === oCongTy.value; }) || dsCauHinh[0]; }
    function macHex() { return oMac.value.replace(/[^0-9a-fA-F]/g, ''); }
    function macHopLe() { return macHex().length === 12; }
    function macHien() {
        const h = macHex().toUpperCase();
        return h.length === 12 ? h.match(/../g).join(':') : oMac.value.trim();
    }

    function dienChon(select, ds) {
        select.replaceChildren();
        ds.forEach(function (m) {
            const op = document.createElement('option');
            op.value = m.Ma;
            op.textContent = m.Ten;
            select.appendChild(op);
        });
    }

    // Đổi công ty: profile, nút từng WLC, loại RADIUS, cột bảng
    function dungTheoCongTy() {
        const c = cauHinh();
        if (!c) return;
        $('mnTenMang').textContent = c.CongTy + '-Staff';
        $('mnDsWlc').textContent = 'WLC: ' + c.DsWlc.map(function (w) { return w.Ten; }).join(' · ') + ' — thêm riêng từng con bằng nút bên dưới';
        dienChon(oHoSo, c.DsHoSo);

        khungNut.querySelectorAll('.btn-gui-them-mac-wlc').forEach(function (b) { b.remove(); });
        c.DsWlc.forEach(function (w) {
            const b = document.createElement('button');
            b.type = 'button';
            b.className = 'btn-gui-them-mac-wlc';
            b.dataset.ip = w.Ma;
            b.dataset.wlc = w.Ten;
            b.title = w.Ten;
            // Nhãn bỏ IP cho gọn (tên mặc định "WLC 9800 10.0.63.210" có kèm IP)
            b.textContent = 'Thêm lên ' + (w.Ten.replace(w.Ma, '').trim() || w.Ten);
            khungNut.appendChild(b);
        });

        const coCauHinhRadius = c.DsNhomRadius.length > 0;
        formRadius.hidden = !coCauHinhRadius;
        dienChon(oNhom, c.DsNhomRadius);

        const dau = $('mnBangDau');
        dau.replaceChildren();
        const th0 = document.createElement('th');
        th0.textContent = 'Thiết bị / MAC';
        dau.appendChild(th0);
        c.DsWlc.forEach(function (w) {
            const th = document.createElement('th');
            th.dataset.ip = w.Ma;
            th.textContent = w.Ten;
            dau.appendChild(th);
        });
        if (coCauHinhRadius) {
            const th = document.createElement('th');
            th.className = 'cot-radius';
            th.title = 'Theo lịch sử E-Form (app RADIUS không tra cứu được)';
            th.textContent = 'RADIUS (PDA/TV)';
            dau.appendChild(th);
        }
        trangThai = {};
        coRadius = false;
        veBang();
        taiTrangThai();
    }

    function veBang() {
        const c = cauHinh();
        const than = $('mnBangThan');
        than.replaceChildren();
        const tr = than.insertRow();
        if (!macHopLe()) {
            const td = tr.insertCell();
            td.colSpan = 1 + c.DsWlc.length + (c.DsNhomRadius.length ? 1 : 0);
            td.className = 'bang-mac-wlc-trong';
            td.textContent = 'Nhập MAC để xem trạng thái.';
            return;
        }
        tr.className = 'dang-chon';
        const tdTb = tr.insertCell();
        tdTb.className = 'thiet-bi';
        const ten = document.createElement('b');
        ten.textContent = oMoTa.value.trim() || '(chưa có mô tả)';
        const mac = document.createElement('span');
        mac.textContent = macHien();
        tdTb.append(ten, mac);
        c.DsWlc.forEach(function (w) {
            const co = trangThai[w.Ma];
            const td = tr.insertCell();
            td.className = co === true ? 'co' : co === false ? 'thieu' : 'chua-ro';
            td.textContent = co === true ? '✔' : co === false ? '✘' : '?';
            td.title = co === true ? 'Đã có' : co === false ? 'Thiếu' : 'Chưa tra được';
        });
        if (c.DsNhomRadius.length) {
            const td = tr.insertCell();
            td.className = coRadius ? 'co' : 'chua-ro';
            td.textContent = coRadius ? '✔' : '–';
            td.title = coRadius ? 'Đã lên RADIUS (theo lịch sử E-Form)' : 'Chưa thêm lên RADIUS qua E-Form';
        }
    }

    async function goi(url, du) {
        const res = await fetch(url, {
            method: 'POST',
            headers: {
                'Content-Type': 'application/json',
                'RequestVerificationToken': document.querySelector('input[name="__RequestVerificationToken"]')?.value || ''
            },
            body: JSON.stringify(du)
        });
        if (!res.ok) throw new Error('Máy chủ trả lỗi ' + res.status);
        return res.json();
    }

    // Trạng thái theo bản chụp (không cần mật khẩu) mỗi khi MAC / công ty đổi
    let henTai = null, luotTai = 0;
    function taiTrangThai() {
        clearTimeout(henTai);
        $('mnQuetLuc').textContent = '';
        if (!macHopLe()) return;
        henTai = setTimeout(async function () {
            const luot = ++luotTai;
            try {
                const kq = await goi('/CongCuDaDung/MacWifi/TrangThai', { congTy: oCongTy.value, mac: oMac.value });
                if (luot !== luotTai || !kq.thanhCong) return;
                trangThai = {};
                (kq.duLieu.wlc || []).forEach(function (t) { trangThai[t.ip] = t.co; });
                coRadius = !!kq.duLieu.radius;
                $('mnQuetLuc').textContent = kq.duLieu.quetLuc ? 'theo bản quét lúc ' + kq.duLieu.quetLuc : '';
                veBang();
            } catch { /* bảng giữ "?" — không chặn thao tác thêm */ }
        }, 350);
    }

    function hien(o, tb) { o.textContent = tb || ''; o.hidden = !tb; }

    function hienKetQuaWlc(duLieu, laKiemTra) {
        oKetQua.replaceChildren();
        oKetQua.classList.remove('da-co');
        const ds = duLieu?.ketQua || [];
        if (!ds.length) { oKetQua.hidden = true; return; }
        ds.forEach(function (k) {
            const mot = document.createElement('div');
            mot.className = 'them-mac-wlc-mot';
            const ten = document.createElement('b');
            ten.textContent = k.wlc;
            const nd = document.createElement('div');
            if (k.daTonTai) {
                nd.textContent = 'Đã có sẵn' + (k.hienCo ? ': ' : '');
                if (k.hienCo) { const code = document.createElement('code'); code.textContent = k.hienCo; nd.appendChild(code); }
                oKetQua.classList.add('da-co');
            } else if (k.thanhCong) {
                nd.textContent = laKiemTra ? 'Chưa có MAC này.' : 'Đã thêm.';
                if (k.lenh) { const code = document.createElement('code'); code.textContent = k.lenh; nd.appendChild(code); }
            } else {
                nd.textContent = k.thongBao;
            }
            mot.append(ten, nd);
            oKetQua.appendChild(mot);
            // Cập nhật bảng: đã có / vừa thêm = có; tra xong mà chưa có = thiếu; lỗi giữ nguyên
            if (k.daTonTai || (k.thanhCong && !laKiemTra)) trangThai[k.ip] = true;
            else if (k.thanhCong && laKiemTra) trangThai[k.ip] = false;
        });
        oKetQua.hidden = false;
        veBang();
    }

    function khoa(bat) {
        dangGui = bat;
        modal.querySelectorAll('.them-mac-wlc-nut button:not([data-dong-modal])').forEach(function (b) { b.disabled = bat; });
    }

    async function guiWlc(laKiemTra, nutBam) {
        if (dangGui) return;
        hien(oLoi, '');
        if (!macHopLe()) { hien(oLoi, 'MAC cần đủ 12 ký tự hex.'); oMac.focus(); return; }
        if (!laKiemTra && !oMoTa.value.trim()) { hien(oLoi, 'Nhập mô tả.'); oMoTa.focus(); return; }
        if (!oTaiKhoan.value.trim()) { hien(oLoi, 'Nhập tài khoản domain.'); oTaiKhoan.focus(); return; }
        if (!oMatKhau.value) { hien(oLoi, 'Nhập mật khẩu domain.'); oMatKhau.focus(); return; }

        khoa(true);
        const chuCu = nutBam.textContent;
        nutBam.textContent = laKiemTra ? 'Đang tra...' : 'Đang tra & đẩy lệnh...';
        try {
            const kq = await goi(laKiemTra ? '/CongCuDaDung/MacWifi/KiemTra' : '/CongCuDaDung/MacWifi/Them', {
                congTy: oCongTy.value, mac: oMac.value, hoSo: oHoSo.value, moTa: oMoTa.value,
                taiKhoan: oTaiKhoan.value, matKhau: oMatKhau.value, ipWlc: laKiemTra ? null : nutBam.dataset.ip
            });
            hienKetQuaWlc(kq.duLieu, laKiemTra);
            if (!kq.thanhCong && !(laKiemTra && kq.duLieu)) hien(oLoi, kq.thongBao || 'Không thành công.');
        } catch (e) {
            hien(oLoi, 'Không gửi được: ' + e.message);
        } finally {
            khoa(false);
            nutBam.textContent = chuCu;
        }
    }

    async function guiRadius(laKiemTra, nutBam) {
        if (dangGui) return;
        hien(oLoiRadius, '');
        if (!macHopLe()) { hien(oLoiRadius, 'Nhập MAC đủ 12 ký tự hex ở khung WLC.'); oMac.focus(); return; }
        if (!laKiemTra && !oMoTaRadius.value.trim()) { hien(oLoiRadius, 'Nhập mô tả.'); oMoTaRadius.focus(); return; }
        if (!oTaiKhoanRadius.value.trim()) { hien(oLoiRadius, 'Nhập tài khoản domain.'); oTaiKhoanRadius.focus(); return; }
        if (!oMatKhauRadius.value) { hien(oLoiRadius, 'Nhập mật khẩu domain.'); oMatKhauRadius.focus(); return; }

        khoa(true);
        const chuCu = nutBam.textContent;
        nutBam.textContent = laKiemTra ? 'Đang tra...' : 'Đang thêm...';
        try {
            const kq = await goi(laKiemTra ? '/CongCuDaDung/MacRadius/KiemTra' : '/CongCuDaDung/MacRadius/Them', {
                congTy: oCongTy.value, mac: oMac.value, nhom: oNhom.value, moTa: oMoTaRadius.value,
                taiKhoan: oTaiKhoanRadius.value, matKhau: oMatKhauRadius.value
            });
            if (kq.thanhCong) {
                hien(oKetQuaRadius, kq.thongBao);
                oKetQuaRadius.classList.toggle('da-co', !!kq.duLieu?.daTonTai);
                if (laKiemTra) coRadius = !!kq.duLieu?.coTrenRadius; else coRadius = true;
                veBang();
            } else {
                hien(oKetQuaRadius, '');
                hien(oLoiRadius, kq.thongBao || 'Không thành công.');
            }
        } catch (e) {
            hien(oLoiRadius, 'Không gửi được: ' + e.message);
        } finally {
            khoa(false);
            nutBam.textContent = chuCu;
        }
    }

    // MAC chung: khung RADIUS hiện lại MAC đã nhập ở khung WLC
    // Gõ/dán kiểu nào (AABB…, AA-BB…) cũng tự thành AA:BB:CC:DD:EE:FF như form tạo đơn Wi-Fi;
    // giữ con trỏ theo số ký tự hex đứng trước nó để sửa giữa chuỗi không bị nhảy về cuối.
    // Gõ đủ 2 ký tự là hiện sẵn ":" ở cuối; khi đang xoá thì không thêm lại, kẻo Backspace kẹt ở dấu ":".
    function dinhDangMac(giaTri, themDauCuoi) {
        const hex = (giaTri || '').toUpperCase().replace(/[^0-9A-F]/g, '').slice(0, 12);
        let kq = hex.replace(/(..)(?=.)/g, '$1:');
        if (themDauCuoi && hex.length > 0 && hex.length < 12 && hex.length % 2 === 0) kq += ':';
        return kq;
    }
    oMac.addEventListener('input', function (e) {
        const dangXoa = (e.inputType || '').startsWith('delete');
        const viTri = oMac.selectionStart ?? oMac.value.length;
        const cuoiChuoi = viTri === oMac.value.length;
        const soHexTruoc = oMac.value.slice(0, viTri).replace(/[^0-9a-fA-F]/g, '').length;
        const moi = dinhDangMac(oMac.value, !dangXoa);
        if (moi !== oMac.value) {
            oMac.value = moi;
            // Đang gõ ở cuối → con trỏ ra sau ":" vừa thêm; sửa giữa chuỗi → giữ đúng sau ký tự hex vừa gõ
            const conTro = cuoiChuoi ? moi.length
                : soHexTruoc === 0 ? 0 : Math.min(moi.length, soHexTruoc + Math.floor((soHexTruoc - 1) / 2));
            oMac.setSelectionRange(conTro, conTro);
        }
        oMacRadius.textContent = macHien();
        hien(oKetQua, ''); hien(oKetQuaRadius, '');
        trangThai = {}; coRadius = false;
        veBang();
        taiTrangThai();
    });
    // Mô tả / tài khoản điền một bên thì bên kia theo, trừ khi bên kia đã tự sửa khác
    // _cu = giá trị lần trước của mỗi ô, cập nhật cả khi bị điền hộ để chiều ngược lại so đúng
    function dongBo(nguon, dich) {
        nguon.addEventListener('input', function () {
            if (dich.value === (nguon._cu || '')) { dich.value = nguon.value; dich._cu = nguon.value; }
            nguon._cu = nguon.value;
            veBang();
        });
    }
    dongBo(oMoTa, oMoTaRadius); dongBo(oMoTaRadius, oMoTa);
    dongBo(oTaiKhoan, oTaiKhoanRadius); dongBo(oTaiKhoanRadius, oTaiKhoan);
    dongBo(oMatKhau, oMatKhauRadius); dongBo(oMatKhauRadius, oMatKhau);

    oCongTy.addEventListener('change', dungTheoCongTy);
    nutKiemTraWlc.addEventListener('click', function () { guiWlc(true, nutKiemTraWlc); });
    khungNut.addEventListener('click', function (e) {
        const b = e.target.closest('.btn-gui-them-mac-wlc');
        if (b) guiWlc(false, b);
    });
    formWlc.addEventListener('submit', function (e) { e.preventDefault(); });
    formRadius.addEventListener('submit', function (e) { e.preventDefault(); });
    nutKiemTraRadius.addEventListener('click', function () { guiRadius(true, nutKiemTraRadius); });
    nutThemRadius.addEventListener('click', function () { guiRadius(false, nutThemRadius); });
    modal.addEventListener('mo-modal', function () { setTimeout(function () { oMac.focus(); }, 0); });

    dungTheoCongTy();
})();
