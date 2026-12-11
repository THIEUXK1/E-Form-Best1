// Công cụ đa dụng › Thêm MAC Wi-Fi nhanh: nhập tay công ty/profile/tên/MAC + tài khoản domain rồi gửi
// /CongCuDaDung/ThemMacWifi. Server tự tra trước khi thêm, MAC đã có thì giữ nguyên nên bấm lại không sao.
(function () {
    const form = document.getElementById('ccddFormMac');
    if (!form) return;

    const oCongTy = document.getElementById('ccddCongTy');
    const oHoSo = document.getElementById('ccddHoSo');
    const oDsWlc = document.getElementById('ccddDsWlc');
    const oTen = document.getElementById('ccddTen');
    const oMac = document.getElementById('ccddMac');
    const oTaiKhoan = document.getElementById('ccddTaiKhoan');
    const oMatKhau = document.getElementById('ccddMatKhau');
    const oLoi = document.getElementById('ccddLoi');
    const oKetQua = document.getElementById('ccddKetQua');
    const nutKiemTra = document.getElementById('ccddKiemTra');
    const nutThem = document.getElementById('ccddThem');
    let dangGui = false;

    // Profile chỉ hiện của công ty đang chọn
    function locHoSo() {
        const congTy = oCongTy.value;
        let chonDau = null;
        for (const op of oHoSo.options) {
            const dung = op.dataset.congTy === congTy;
            op.hidden = !dung;
            op.disabled = !dung;
            if (dung && !chonDau) chonDau = op;
        }
        if (oHoSo.selectedOptions[0]?.disabled !== false && chonDau) chonDau.selected = true;
        oDsWlc.textContent = 'WLC: ' + (oCongTy.selectedOptions[0]?.dataset.wlc || '');
    }
    oCongTy.addEventListener('change', locHoSo);
    locHoSo();

    function hienLoi(tb) {
        oLoi.textContent = tb;
        oLoi.hidden = !tb;
    }

    function hienKetQua(duLieu) {
        oKetQua.replaceChildren();
        if (!duLieu?.ketQua?.length) { oKetQua.hidden = true; return; }
        const tieuDe = document.createElement('div');
        tieuDe.className = 'ccdd-kq-mac';
        tieuDe.textContent = 'MAC ' + duLieu.mac;
        oKetQua.appendChild(tieuDe);
        for (const k of duLieu.ketQua) {
            const dong = document.createElement('div');
            const trangThai = k.thanhCong ? 'ok' : (k.daTonTai ? 'co' : 'loi');
            dong.className = 'ccdd-kq-dong ccdd-kq-' + trangThai;
            const ten = document.createElement('b');
            ten.textContent = k.wlc + ': ';
            const nd = document.createElement('span');
            nd.textContent = k.daTonTai ? 'đã có sẵn — ' + (k.hienCo || k.thongBao) : k.thongBao;
            dong.append(ten, nd);
            oKetQua.appendChild(dong);
        }
        oKetQua.hidden = false;
    }

    async function gui(chiKiemTra, nutBam) {
        if (dangGui) return;
        hienLoi('');
        if (!oMac.value.trim()) { hienLoi('Nhập MAC.'); oMac.focus(); return; }
        if (!chiKiemTra && !oTen.value.trim()) { hienLoi('Nhập tên thiết bị.'); oTen.focus(); return; }
        if (!oTaiKhoan.value.trim()) { hienLoi('Nhập tài khoản domain.'); oTaiKhoan.focus(); return; }
        if (!oMatKhau.value) { hienLoi('Nhập mật khẩu domain.'); oMatKhau.focus(); return; }

        dangGui = true;
        nutKiemTra.disabled = nutThem.disabled = true;
        const chuCu = nutBam.innerHTML;
        nutBam.textContent = chiKiemTra ? 'Đang tra...' : 'Đang tra & đẩy lệnh...';
        try {
            const res = await fetch('/CongCuDaDung/ThemMacWifi', {
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'RequestVerificationToken': form.querySelector('input[name="__RequestVerificationToken"]')?.value || ''
                },
                body: JSON.stringify({
                    congTy: oCongTy.value,
                    hoSo: oHoSo.value,
                    ten: oTen.value,
                    mac: oMac.value,
                    taiKhoan: oTaiKhoan.value,
                    matKhau: oMatKhau.value,
                    chiKiemTra: chiKiemTra
                })
            });
            if (!res.ok) throw new Error('Máy chủ trả lỗi ' + res.status);
            const kq = await res.json();
            hienKetQua(kq.duLieu);
            if (!kq.thanhCong) hienLoi(kq.thongBao || 'Không thành công.');
        } catch (e) {
            hienLoi('Không gửi được: ' + e.message);
        } finally {
            dangGui = false;
            nutKiemTra.disabled = nutThem.disabled = false;
            nutBam.innerHTML = chuCu;
        }
    }

    form.addEventListener('submit', function (e) {
        e.preventDefault();
        gui(false, nutThem);
    });
    nutKiemTra.addEventListener('click', function () { gui(true, nutKiemTra); });
})();
