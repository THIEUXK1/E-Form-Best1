// Hộp "Lịch sử sử dụng" trên /ThietKeSoDo, /ThietKeSoDo/AutoCad, /TaiLieuOffice — chỉ tài khoản quyền All
// (view chỉ render nút + hộp cho All; API /ThietKeSoDo/LichSu cũng tự chặn).
(function () {
    'use strict';

    var hop = document.getElementById('tksd-hop-lich-su');
    var nut = document.getElementById('tksd-nut-lich-su');
    if (!hop || !nut) return;

    var form = document.getElementById('tksd-ls-loc');
    var bang = document.getElementById('tksd-ls-bang');
    var than = document.getElementById('tksd-ls-dong');
    var oTrangThai = document.getElementById('tksd-ls-trang-thai');
    var oTomTat = document.getElementById('tksd-ls-tom-tat');
    var nutLoc = form.querySelector('.tksd-ls-nut-loc');

    var TEN_HANH_DONG = {
        MO: 'Mở', TAO: 'Tạo', TAI_LEN: 'Tải lên', NHAP_VISIO: 'Mở từ Visio', LUU: 'Lưu',
        DOI_TEN: 'Đổi tên', CHIA_SE: 'Chia sẻ', XOA: 'Xoá'
    };
    var TEN_LOAI = { 'so-do': 'Sơ đồ', visio: 'Visio', docx: 'Word', xlsx: 'Excel', pptx: 'PowerPoint' };
    var daNap = false;

    function o(the, lop, chu) {
        var e = document.createElement(the);
        if (lop) e.className = lop;
        if (chu != null) e.textContent = chu;
        return e;
    }

    function veDong(d) {
        var tr = document.createElement('tr');
        tr.appendChild(o('td', 'tksd-ls-tg', d.thoiGian));
        tr.appendChild(o('td', null, d.nguoi || ''));
        tr.appendChild(o('td', null)).appendChild(o('span', 'tksd-ls-hd tksd-ls-hd-' + d.hanhDong.toLowerCase(), TEN_HANH_DONG[d.hanhDong] || d.hanhDong));

        var tdTen = o('td', 'tksd-ls-ten');
        tdTen.appendChild(o('span', 'tksd-ls-loai tksd-ls-loai-' + d.loai, TEN_LOAI[d.loai] || d.loai));
        if (d.url) {
            var a = o('a', null, d.ten);
            a.href = d.url;
            a.target = '_blank';
            a.rel = 'noopener';
            tdTen.appendChild(a);
        } else {
            tdTen.appendChild(o('span', null, d.ten));
        }
        if (d.daXoa) tdTen.appendChild(o('small', 'tksd-ls-da-xoa', 'đã xoá'));
        tr.appendChild(tdTen);

        tr.appendChild(o('td', null, d.chuSoHuu || ''));
        tr.appendChild(o('td', 'tksd-ls-ghi-chu', d.ghiChu || ''));
        return tr;
    }

    function nap() {
        var tham = new URLSearchParams(new FormData(form));
        nutLoc.disabled = true;
        oTrangThai.hidden = false;
        oTrangThai.textContent = 'Đang tải...';
        fetch('/ThietKeSoDo/LichSu?' + tham.toString(), { headers: { 'Accept': 'application/json' } })
            .then(function (res) {
                if (!res.ok) throw new Error('Máy chủ trả lỗi ' + res.status + '.');
                return res.json();
            })
            .then(function (kq) {
                if (!kq.thanhCong) throw new Error(kq.thongBao || 'Không tải được lịch sử.');
                var dl = kq.duLieu;
                // Lần đầu: điền khoảng ngày mặc định server chọn (30 ngày gần nhất)
                if (!form.tu.value) form.tu.value = dl.tu;
                if (!form.den.value) form.den.value = dl.den;
                than.textContent = '';
                dl.dong.forEach(function (d) { than.appendChild(veDong(d)); });
                bang.hidden = dl.dong.length === 0;
                oTrangThai.hidden = dl.dong.length > 0;
                oTrangThai.textContent = 'Không có hoạt động nào trong khoảng này.';
                oTomTat.textContent = dl.dong.length + ' hoạt động · ' + dl.soNguoi + ' người'
                    + (dl.biCat ? ' · chỉ hiện 1000 dòng mới nhất, thu hẹp khoảng ngày để xem cũ hơn' : '');
                daNap = true;
            })
            .catch(function (e) {
                bang.hidden = true;
                oTrangThai.hidden = false;
                oTrangThai.textContent = e.message; // giữ nguyên bộ lọc đã nhập
            })
            .then(function () { nutLoc.disabled = false; });
    }

    nut.addEventListener('click', function () {
        hop.hidden = false;
        if (!daNap) nap();
    });
    form.addEventListener('submit', function (ev) { ev.preventDefault(); nap(); });
    document.getElementById('tksd-ls-nut-dong').addEventListener('click', function () { hop.hidden = true; });
    hop.addEventListener('click', function (ev) { if (ev.target === hop) hop.hidden = true; });
    document.addEventListener('keydown', function (ev) { if (ev.key === 'Escape' && !hop.hidden) hop.hidden = true; });
})();
