// Trang Công cụ đa dụng: lọc thẻ công cụ theo ô tìm (bỏ dấu tiếng Việt), phím "/" để nhảy vào ô tìm.
(function () {
    const oTim = document.getElementById('ccddTim');
    const luoi = document.getElementById('ccddLuoi');
    if (!oTim || !luoi) return;
    const khongThay = document.getElementById('ccddKhongThay');

    function boDau(s) {
        return (s || '').toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd');
    }
    const dsThe = Array.from(luoi.querySelectorAll('.ccdd-the')).map(function (el) {
        return { el: el, tuKhoa: boDau(el.dataset.tuKhoa) };
    });

    oTim.addEventListener('input', function () {
        const tu = boDau(oTim.value.trim()).split(/\s+/).filter(Boolean);
        let soHien = 0;
        dsThe.forEach(function (t) {
            const hien = tu.every(function (x) { return t.tuKhoa.includes(x); });
            t.el.hidden = !hien;
            if (hien) soHien++;
        });
        khongThay.hidden = soHien > 0;
    });

    document.addEventListener('keydown', function (e) {
        if (e.key !== '/' || e.ctrlKey || e.metaKey || e.altKey) return;
        const dangGo = e.target.closest('input, textarea, select, [contenteditable="true"]');
        const coPopupMo = document.querySelector('.them-mac-wlc-nen:not([hidden])');
        if (dangGo || coPopupMo) return;
        e.preventDefault();
        oTim.focus();
    });
})();
