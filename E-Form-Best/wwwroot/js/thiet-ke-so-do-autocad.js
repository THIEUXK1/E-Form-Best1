// Chế độ AutoCAD (/ThietKeSoDo/AutoCad): xem file .dwg/.dxf chọn từ máy, đọc ngay trên trình duyệt.
// Bộ xem tự host ở wwwroot/cad-viewer (mlightcad cad-simple-viewer đóng gói sẵn, DWG đọc bằng LibreDWG WebAssembly,
// font CAD ở cad-viewer/data/fonts) → không gọi ra Internet. Bộ xem nặng (~6 MB JS + 8 MB wasm) nên chỉ nạp khi mở file đầu.
//
// Sửa/Lưu (quyền All / SuaAutoCad, view gắn data-duoc-sua="1") — 08/12/2026:
//   Mở: file gốc gửi lên máy chủ, ODA đổi sang DXF (/ThietKeSoDo/AutoCad/DoiDxf) rồi bộ xem mở DXF đó ở chế độ ghi.
//       Đọc thẳng DWG thì thư viện làm mất kích thước/wipeout ngay lúc mở, lưu lại sẽ hỏng bản vẽ.
//   Lưu: bộ xem xuất DXF → cad-dxf-sua-loi.js sửa lỗi bộ ghi → máy chủ ODA đổi về đúng định dạng file gốc
//       (/ThietKeSoDo/AutoCad/Luu) → ghi đè file gốc trên máy (File System Access API: Chrome/Edge, HTTPS hoặc localhost).
//       Lần lưu đầu mỗi lần mở giữ bản trước khi lưu trong trình duyệt (nút "Bản trước khi lưu" tải lại được).
//   Máy chủ không giữ file nào. Người không có quyền: chỉ xem như cũ, file không rời máy.
//   Máy đã cài E-Form CAD Agent (tools/CadAgent, 09/12/2026): bước ODA chạy ngay trên máy, file không lên máy chủ.
(function () {
    'use strict';

    var DUNG_LUONG_TOI_DA = 500 * 1024 * 1024;
    var script = document.currentScript;
    var goc = (script && script.dataset.goc) || '/cad-viewer/';
    var duocSua = !!(script && script.dataset.duocSua === '1') && !!document.getElementById('tksd-nut-luu-cad');
    var coApiFile = typeof window.showOpenFilePicker === 'function' && typeof window.showSaveFilePicker === 'function';
    var KIEU_CAD = [{ description: 'Bản vẽ CAD', accept: { 'application/acad': ['.dwg', '.dxf'] } }];

    var khung = document.getElementById('tksd-cad-khung');
    var batDau = document.getElementById('tksd-cad-bat-dau');
    var vungTha = document.getElementById('tksd-cad-tha');
    var vungCad = document.getElementById('tksd-vung-cad');
    var oFile = document.getElementById('tksd-file-cad');
    var oLoi = document.getElementById('tksd-cad-loi');
    var oTen = document.getElementById('tksd-ten');
    var oTrangThai = document.getElementById('tksd-trang-thai');
    var nutDong = document.getElementById('tksd-nut-dong-cad');
    var nutLuu = document.getElementById('tksd-nut-luu-cad');
    var nutBanTruoc = document.getElementById('tksd-nut-ban-truoc-cad');
    var nutChuyenSua = document.getElementById('tksd-nut-chuyen-sua-cad');
    var chuyenSuaCho = null; // hàm chuyển sang sửa khi máy chủ đã đổi xong bản DXF; null = chưa sẵn sàng / không còn
    var thanhSua = document.getElementById('tksd-cad-sua');
    var nhanCheDo = document.getElementById('tksd-nhan-che-do-cad');
    var oTienDo = document.getElementById('tksd-cad-tien-do');

    var boXem = null;      // Promise<window.CadXem> sau lần khởi tạo đầu
    var dangMo = false;
    var lanMo = 0;         // tăng mỗi lần mở/đóng: kết quả của lần mở đã bị Đóng giữa chừng thì bỏ qua
    var dangSua = false;   // bản vẽ đang mở ở chế độ sửa (đã qua ODA)
    var dangLuu = false;
    var tenFile = '';      // tên file gốc (.dwg/.dxf) — Lưu ghi đúng định dạng này
    var tayCam = null;     // FileSystemFileHandle của file gốc (để ghi đè)
    var daGiuBanTruoc = false;
    var chuaLuu = false;
    var dxfGoc = null;      // Blob DXF ODA đổi từ file gốc lúc mở — nền để ghép khi Lưu
    var maGoc = null;       // mã băm file gốc trong bộ nhớ đệm CAD Agent (agent đổi DXF) — có thì Lưu chỉ gửi phần sửa
    var dsSua = new Set();  // handle bị sửa / xoá
    var dsThem = new Set(); // handle được thêm
    // Bộ xem còn nạp thực thể dần sau khi mở xong (cũng phát sự kiện thêm thực thể) → chỉ coi là "đã sửa" sau khi người dùng bấm/gõ
    var daThaoTac = false;

    function baoTrangThai(chu, loai) {
        oTrangThai.textContent = chu;
        oTrangThai.className = 'tksd-trang-thai' + (loai ? ' ' + loai : '');
    }

    // ---- Thanh % ngang khi mở/lưu ----
    // Mỗi lượt (mở / lưu) gọi batDauTienDo rồi hienTienDo(%, chữ); % chỉ tăng, không lùi (các bước báo theo thang riêng).
    var ptDangHien = 0;
    function batDauTienDo(chu) {
        if (!oTienDo) return;
        ptDangHien = -1;
        hienTienDo(0, chu);
    }
    function hienTienDo(pt, chu) {
        if (!oTienDo) return;
        pt = Math.max(0, Math.min(100, pt || 0));
        if (pt < ptDangHien) pt = ptDangHien;
        ptDangHien = pt;
        oTienDo.querySelector('.tksd-cad-tien-do-thanh').style.width = pt + '%';
        oTienDo.querySelector('.tksd-cad-tien-do-so').textContent = Math.floor(pt) + '%';
        if (chu) oTienDo.querySelector('.tksd-cad-tien-do-buoc').textContent = chu;
        oTienDo.hidden = false;
    }
    function anTienDo() {
        if (!oTienDo) return;
        oTienDo.hidden = true;
        ptDangHien = 0;
    }

    function baoLoi(chu) {
        oLoi.textContent = chu;
        oLoi.hidden = !chu;
        if (chu) baoTrangThai(chu, 'loi');
    }

    function duoiFile(ten) { var m = /\.([^.]+)$/.exec(ten || ''); return m ? m[1].toLowerCase() : ''; }
    function tenKhongDuoi(ten) { return String(ten || 'ban-ve').replace(/\.[^.]+$/, '') || 'ban-ve'; }

    function layToken() {
        var o = document.querySelector('input[name="__RequestVerificationToken"]');
        return o ? o.value : '';
    }

    function capNhatGiaoDienSua() {
        if (!duocSua) return;
        var hien = !!khung.dataset.daMo && dangSua;
        nutLuu.hidden = !hien;
        nutLuu.disabled = dangLuu || dangMo;
        nutLuu.classList.toggle('co-thay-doi', chuaLuu);
        nutLuu.querySelector('span').textContent = dangLuu ? 'Đang lưu...' : 'Lưu';
        nutLuu.title = tayCam
            ? 'Ghi đè vào file ' + tenFile + ' trên máy (Ctrl+S)'
            : 'Lưu thành ' + tenFile + ' — chọn nơi lưu (Ctrl+S)';
        thanhSua.hidden = !hien;
        nutBanTruoc.hidden = !(hien && daGiuBanTruoc);
        if (nutChuyenSua) {
            nutChuyenSua.hidden = !(chuyenSuaCho && khung.dataset.daMo && !dangSua);
            nutChuyenSua.disabled = dangMo || dangLuu;
        }
        if (nhanCheDo) nhanCheDo.innerHTML = hien ? '<i class="fa fa-pencil"></i> Sửa' : '<i class="fa fa-eye"></i> Chỉ xem';
    }

    function danhDauDaSua() {
        if (chuaLuu || dangMo || !daThaoTac || !dangSua) return;
        chuaLuu = true;
        oTen.textContent = '● ' + tenFile;
        baoTrangThai('Có thay đổi chưa lưu — bấm Lưu hoặc Ctrl+S', 'dang');
        capNhatGiaoDienSua();
    }

    // Ghi nhận handle đối tượng bị thêm / sửa / xoá để Lưu chỉ ghi lại các đối tượng đó (xem ghepPhanSua).
    // Giữ suốt phiên mở (không xoá khi Lưu): mỗi lần Lưu đều ghép vào bản DXF gốc lúc mở.
    function ghiNhanSua(loai, ids) {
        if (!dangSua || dangMo || !daThaoTac) return;
        var tap = loai === 'them' ? dsThem : dsSua;
        for (var i = 0; i < ids.length; i++) tap.add(String(ids[i])); // giữ nguyên id để tra lại trong thư viện; so với file thì viết hoa
        danhDauDaSua();
    }

    // Bộ xem chưa có tiếng Việt: vi/en → en, zh-CN → zh (theo lựa chọn ngôn ngữ chung siteLangGlobal)
    function ngonNguBoXem() {
        return (localStorage.getItem('siteLangGlobal') || 'vi') === 'zh-CN' ? 'zh' : 'en';
    }

    // Lý do mở hỏng thật của thư viện: openDocument chỉ trả false, chi tiết phát qua eventBus "failed-to-open-file".
    // eventBus là export "d" của chunk-LMNW7GZI.js — cùng URL với cad-xem.js import nên là cùng một thể hiện module.
    var loiMoGanNhat = '';
    // % bộ xem đọc bản vẽ (sự kiện "open-file-progress": stage FETCH_FILE rồi CONVERSION, percentage 0-100 mỗi stage)
    var khiDocBanVe = null;
    function ngheLoiMo() {
        return import(goc + 'chunk-LMNW7GZI.js?v=3')
            .then(function (m) {
                if (m && m.d && m.d.on) m.d.on('failed-to-open-file', function (e) {
                    loiMoGanNhat = (e && (e.errorMessage || e.errorCode)) || '';
                });
                if (m && m.d && m.d.on) m.d.on('open-file-progress', function (e) {
                    if (!khiDocBanVe || !e) return;
                    var p = Math.max(0, Math.min(100, Number(e.percentage) || 0));
                    khiDocBanVe(e.stage === 'FETCH_FILE' ? p * 0.1 : 10 + p * 0.9); // 0-100 cho cả lượt đọc
                });
            })
            .catch(function () { /* không nghe được thì chỉ mất chi tiết lỗi, vẫn mở được bản vẽ */ });
    }

    // Đọc 6 byte đầu file DWG ("AC1032"…) để báo đúng nguyên nhân: phiên bản lạ hay file không phải DWG thật
    // (file bị phần mềm mã hoá tài liệu bọc lại thì header không còn "AC").
    var TEN_PHIEN_BAN = {
        AC1009: 'R11/R12', AC1012: 'R13', AC1014: 'R14', AC1015: 'AutoCAD 2000', AC1018: 'AutoCAD 2004',
        AC1021: 'AutoCAD 2007', AC1024: 'AutoCAD 2010', AC1027: 'AutoCAD 2013', AC1032: 'AutoCAD 2018'
    };
    function docPhienBanDwg(file) {
        if (!/\.dwg$/i.test(file.name)) return Promise.resolve(null);
        return file.slice(0, 6).arrayBuffer().then(function (b) {
            var ma = String.fromCharCode.apply(null, new Uint8Array(b));
            if (!/^AC\d{4}$/.test(ma)) return { ma: '', ten: '' };
            return { ma: ma, ten: TEN_PHIEN_BAN[ma] || '' };
        }).catch(function () { return null; });
    }

    function lyDoMoHong(file) {
        return docPhienBanDwg(file).then(function (pb) {
            if (pb && !pb.ma) {
                return 'File không có header DWG hợp lệ — thường do file bị phần mềm mã hoá tài liệu bọc lại '
                    + '(chỉ mở được trên máy đã cài phần mềm đó) hoặc file tải về bị lỗi. Hãy lấy bản gốc chưa mã hoá, '
                    + 'hoặc mở bằng AutoCAD rồi Save As .dxf.';
            }
            var chu = 'File hỏng hoặc phiên bản DWG chưa hỗ trợ';
            if (pb) chu += ' (file ' + pb.ma + (pb.ten ? ' = ' + pb.ten : '') + ')';
            if (loiMoGanNhat) chu += ' — chi tiết: ' + loiMoGanNhat;
            if (pb && pb.ma === 'AC1021') chu += '. Định dạng 2007 bộ đọc hỗ trợ kém: mở bằng AutoCAD, Save As 2013/2018 hoặc .dxf';
            else chu += '. Thử mở bằng AutoCAD rồi Save As .dxf hoặc DWG 2018';
            return chu + '.';
        });
    }

    function napBoXem() {
        if (!boXem) {
            boXem = import(goc + 'cad-xem.js?v=6')
                .then(function () {
                    if (!window.CadXem) throw new Error('Không nạp được bộ xem CAD.');
                    return ngheLoiMo();
                })
                .then(function () {
                    return window.CadXem.khoiTao(khung, { goc: goc, locale: ngonNguBoXem() });
                })
                .then(function () { return window.CadXem; })
                .catch(function (e) { boXem = null; throw e; }); // lỗi mạng: lần chọn file sau thử nạp lại
        }
        return boXem;
    }

    // ---- Gửi file lên máy chủ đổi định dạng ----
    // Nén gzip trước khi gửi: DXF chữ nén ~5-10 lần, và nginx WAF chặn body có "<svg", "&lt;"… mà chữ trong bản vẽ có thể chứa.
    function nen(blob) {
        if (typeof window.CompressionStream !== 'function') return Promise.resolve(blob);
        return new Response(blob.stream().pipeThrough(new CompressionStream('gzip'))).blob();
    }

    // Gửi theo phiên nhiều bước (08/12/2026, đo trên e-form thật): nginx trả 413 với body từ ~30 MB, WAF trả 403 với body
    // nhị phân thô ~1 MB, ODA đổi bản vẽ lớn lâu hơn thời gian chờ của nginx → chia phần ~3 MB gửi dạng base64 (WAF không
    // chặn), máy chủ đổi nền, trình duyệt hỏi trạng thái rồi tải kết quả (gzip, trình duyệt tự giải).
    // Đo lại sau deploy 08/12/2026: nginx còn chặn (403) mọi POST text/plain và mọi body từ ~1 MB → gửi form d=base64url,
    // 384 KB/phần (body ~512 KB, đã thử lọt).
    var PHAN = 384 * 1024;
    var GOC_API = '/ThietKeSoDo/AutoCad/Phien';

    function docJson(res) {
        var loi = null;
        if (res.status === 413) loi = 'Dữ liệu vượt giới hạn của máy chủ (413).';
        else if (res.status === 403) loi = 'Tường lửa máy chủ chặn dữ liệu bản vẽ (403).';
        else if (res.status === 401) loi = 'Phiên đăng nhập đã hết, tải lại trang rồi thử lại.';
        else if (!res.ok) loi = 'Máy chủ trả lỗi ' + res.status + '.';
        var kieu = res.headers.get('content-type') || '';
        if (!loi && kieu.indexOf('json') < 0) loi = 'Phiên đăng nhập đã hết, tải lại trang rồi thử lại.';
        if (loi) { var e = new Error(loi); e.mayChu = true; throw e; }
        return res.json().then(function (j) {
            if (!j || !j.thanhCong) { var e2 = new Error((j && j.thongBao) || 'Máy chủ không đổi được bản vẽ.'); e2.mayChu = true; throw e2; }
            return j;
        });
    }

    function sangBase64(blob) {
        return new Promise(function (ok, loi) {
            var r = new FileReader();
            // base64url: dấu + của base64 thường bị đọc thành khoảng trắng khi máy chủ giải form
            r.onload = function () { var s = String(r.result); ok(s.slice(s.indexOf(',') + 1).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')); };
            r.onerror = function () { loi(r.error); };
            r.readAsDataURL(blob);
        });
    }

    function postJson(url, body, kieu) {
        var h = { 'RequestVerificationToken': layToken(), 'Accept': 'application/json' };
        if (kieu) h['Content-Type'] = kieu;
        return fetch(url, { method: 'POST', body: body, headers: h }).then(docJson);
    }

    function guiMotPhan(ma, goi, i, lanThu) {
        return sangBase64(goi.slice(i * PHAN, (i + 1) * PHAN))
            .then(function (b64) { return postJson(GOC_API + '/' + ma + '/Phan?thuTu=' + i + '&viTri=' + (i * PHAN), 'd=' + b64, 'application/x-www-form-urlencoded'); })
            .catch(function (e) {
                // Lỗi mạng (không phải máy chủ từ chối) → thử lại phần đó tối đa 2 lần; máy chủ bỏ qua phần đã nhận
                if (e && !e.mayChu && (lanThu || 0) < 2) return guiMotPhan(ma, goi, i, (lanThu || 0) + 1);
                throw e;
            });
    }

    // Gửi LUONG_GUI phần cùng lúc (09/12/2026): gửi lần lượt thì mỗi phần 384 KB chờ trọn một vòng qua nginx,
    // bản vẽ 40 MB ~100 vòng nối đuôi. Máy chủ ghi theo vị trí byte nên phần đến lệch thứ tự vẫn ghép đúng.
    var LUONG_GUI = 4;
    function guiPhan(ma, goi, soPhan, baoTienDo) {
        var tiep = 0, xong = 0, loi = null;
        function chay() {
            if (loi || tiep >= soPhan) return Promise.resolve();
            var i = tiep++;
            return guiMotPhan(ma, goi, i, 0).then(function () {
                xong++;
                baoTienDo('Đang gửi bản vẽ lên máy chủ (' + xong + '/' + soPhan + ')...', 0.02 + 0.48 * xong / soPhan);
                return chay();
            }, function (e) { loi = loi || e; });
        }
        baoTienDo('Đang gửi bản vẽ lên máy chủ (0/' + soPhan + ')...', 0.02);
        var luong = [];
        for (var k = 0; k < Math.min(LUONG_GUI, soPhan); k++) luong.push(chay());
        return Promise.all(luong).then(function () { if (loi) throw loi; });
    }

    // Hỏi trạng thái dày lúc đầu (bản vẽ nhỏ ODA đổi ~1 giây), thưa dần tới 1,5 giây cho bản vẽ lớn
    function choXong(ma, batDau, baoTienDo) {
        var cho = Math.min(1500, 300 + (Date.now() - batDau) / 10);
        return new Promise(function (ok) { setTimeout(ok, cho); })
            .then(function () { return fetch(GOC_API + '/' + ma, { headers: { 'Accept': 'application/json' } }).then(docJson); })
            .then(function (j) {
                var tt = j.duLieu && j.duLieu.trangThai;
                if (tt === 'xong') return;
                if (tt === 'loi') throw new Error((j.duLieu && j.duLieu.loi) || 'ODA không đổi được bản vẽ.');
                var giay = Math.round((Date.now() - batDau) / 1000);
                if (giay > 20 * 60) throw new Error('Máy chủ đổi bản vẽ quá 20 phút.');
                // Không biết ODA còn bao lâu → tiệm cận dần 80%, bản vẽ ~40 MB thường đổi ~1 phút
                baoTienDo('Máy chủ đang đổi định dạng bản vẽ (' + giay + ' giây)...', 0.5 + 0.3 * (1 - Math.exp(-giay / 40)));
                return choXong(ma, batDau, baoTienDo);
            });
    }

    // Đọc thân phản hồi từng khúc để báo %: trình duyệt tự giải gzip nên đếm byte đã giải, so với X-Do-Dai-Goc (kích thước trước nén)
    function taiCoTienDo(res, baoTyLe) {
        var tong = Number(res.headers.get('X-Do-Dai-Goc')) || 0;
        if (!tong || !res.body || typeof window.TransformStream !== 'function') return res.blob();
        // Chỉ đếm byte khi dữ liệu chảy qua, để trình duyệt tự dựng Blob. Không gom từng khúc vào mảng rồi new Blob(mảng):
        // bản vẽ vài trăm MB thành hàng nghìn khúc → Chrome giết tab (RESULT_CODE_KILLED_BAD_MESSAGE, gặp 08/12/2026).
        var daNhan = 0, lanBao = 0;
        var dem = new TransformStream({
            transform: function (khuc, dieuKhien) {
                daNhan += khuc.byteLength;
                var bay = Date.now();
                if (bay - lanBao > 150) { lanBao = bay; baoTyLe(Math.min(1, daNhan / tong)); }
                dieuKhien.enqueue(khuc);
            }
        });
        return new Response(res.body.pipeThrough(dem)).blob().then(function (b) { baoTyLe(1); return b; });
    }

    // ---- E-Form CAD Agent (tools/CadAgent, 09/12/2026): ODA chạy ngay trên máy người dùng ----
    // Có agent thì bản vẽ không rời máy: gửi thẳng byte thô vào 127.0.0.1, không nén/chia phần/hỏi trạng thái.
    // Chỉ hỏi agent khi máy đã đánh dấu có cài (bộ cài mở trang với ?agent=1, ?agent=0 để tắt): Chrome/Edge hiện hộp
    // xin quyền "truy cập mạng cục bộ" ngay lần đầu trang gọi 127.0.0.1, không muốn làm phiền máy chưa cài.
    var AGENT = 'http://127.0.0.1:47800', KHOA_AGENT = 'eform-cad-agent';
    var agentSan = null; // Promise<bool>
    var agentCoHinh = false; // agent ≥ 1.1.0 có lõi đọc bản vẽ (/hinh) cho bộ xem nhanh
    var agentCoLuuSua = false; // agent ≥ 1.3.0 nhận /luu-sua: Lưu chỉ gửi đối tượng đã sửa, agent ghép vào DXF gốc nó đang giữ
    (function () {
        var m = /[?&]agent=([01])/.exec(location.search);
        try {
            if (m && m[1] === '1') localStorage.setItem(KHOA_AGENT, '1');
            else if (m) localStorage.removeItem(KHOA_AGENT);
        } catch (e) { /* trình duyệt chặn localStorage: coi như chưa cài agent */ }
    })();
    function coAgent() {
        if (!agentSan) {
            var batAgent = false;
            try { batAgent = localStorage.getItem(KHOA_AGENT) === '1'; } catch (e) { }
            if (!batAgent || typeof AbortController !== 'function') return Promise.resolve(false);
            var huy = new AbortController();
            var hen = setTimeout(function () { huy.abort(); }, 1500);
            agentSan = fetch(AGENT + '/ping', { signal: huy.signal, targetAddressSpace: 'loopback' })
                .then(function (r) { return r.ok ? r.json() : null; })
                .then(function (j) {
                    var co = !!(j && j.thanhCong && j.duLieu && j.duLieu.coOda);
                    // Bộ xem nhanh không cần ODA (agent ≥ 1.2 đọc thẳng DWG); ODA chỉ cần cho Sửa/Lưu (giá trị trả về)
                    agentCoHinh = !!(j && j.thanhCong && j.duLieu && j.duLieu.coHinh === true && j.duLieu.phienBanHinh === 1);
                    agentCoLuuSua = !!(co && j.duLieu.coLuuSua === true);
                    return co;
                })
                .catch(function () { return false; })
                .then(function (co) { clearTimeout(hen); return co; });
        }
        return agentSan;
    }
    function doiQuaAgent(viec, blob, thamSo, baoTienDo) {
        var q = new URLSearchParams();
        q.append('viec', viec);
        Object.keys(thamSo).forEach(function (k) { q.append(k, thamSo[k]); });
        var batDau = Date.now();
        var dem = setInterval(function () {
            var giay = Math.round((Date.now() - batDau) / 1000);
            baoTienDo('Máy bạn đang đổi định dạng bản vẽ (' + giay + ' giây)...', 0.05 + 0.85 * (1 - Math.exp(-giay / 30)));
        }, 500);
        baoTienDo('Máy bạn đang đổi định dạng bản vẽ...', 0.05);
        return fetch(AGENT + '/doi?' + q.toString(), {
            method: 'POST', body: blob, targetAddressSpace: 'loopback',
            headers: { 'Content-Type': 'application/octet-stream', 'X-EForm-Cad': '1' }
        }).then(function (res) {
            var kieu = res.headers.get('content-type') || '';
            if (kieu.indexOf('json') >= 0) return res.json().then(function (j) {
                // Agent trả lỗi ODA (file hỏng…) → báo thẳng, gửi lên máy chủ cũng ra cùng lỗi
                var e = new Error((j && j.thongBao) || 'CAD Agent không đổi được bản vẽ.'); e.tuAgent = true; throw e;
            });
            if (!res.ok) throw new Error('CAD Agent trả lỗi ' + res.status + '.');
            var ma = res.headers.get('X-EForm-Ma'); // DoiDxf: mã bản gốc agent giữ → Lưu chỉ gửi phần sửa
            return res.blob().then(function (b) { if (ma) b.maAgent = ma; return b; });
        }).then(function (b) { clearInterval(dem); baoTienDo('Đã đổi xong trên máy bạn.', 1); return b; },
            function (e) { clearInterval(dem); throw e; });
    }

    // Nút "Tải CAD Agent" ở màn bắt đầu (chỉ người có quyền sửa, khi máy chủ có cấu hình CadAgent:ThuMucGoi).
    // Hỏi máy chủ có gói trước rồi mới chuyển sang link tải: thiếu gói / ổ chung lỗi thì báo tại chỗ, không mở trang lỗi.
    function ganNutTaiAgent() {
        var nut = document.getElementById('tksd-nut-tai-agent');
        if (!nut) return;
        var oLoiAgent = document.getElementById('tksd-cad-agent-loi');
        coAgent().then(function (co) {
            if (!co) return;
            var chu = document.getElementById('tksd-cad-agent-chu');
            if (chu) chu.textContent = agentCoHinh
                ? 'Máy này đã có E-Form CAD Agent — bản vẽ đọc bằng lõi trên máy (bộ xem nhanh), Sửa/Lưu đổi định dạng ngay trên máy bạn.'
                : 'Máy này có E-Form CAD Agent bản cũ — tải bản mới để đọc bản vẽ bằng lõi trên máy (nhanh hơn nhiều với bản vẽ lớn).';
            nut.lastChild.textContent = ' Tải bản mới';
        });
        nut.addEventListener('click', function () {
            if (nut.disabled) return;
            nut.disabled = true;
            oLoiAgent.hidden = true;
            fetch('/ThietKeSoDo/AutoCad/Agent', { headers: { 'Accept': 'application/json' } })
                .then(docJson)
                .then(function () { window.location.href = '/ThietKeSoDo/AutoCad/Agent/Tai'; }) // tải file: điều hướng được phép
                .catch(function (e) { oLoiAgent.textContent = (e && e.message) || 'Không tải được CAD Agent.'; oLoiAgent.hidden = false; })
                .then(function () { setTimeout(function () { nut.disabled = false; }, 1500); });
        });
    }

    // viec: 'DoiDxf' (mở để sửa) | 'Luu'; thamSo: { ten, dinhDang }; baoTienDo(chữ, tỷ lệ 0-1). Trả Blob kết quả.
    // Có CAD Agent → đổi trên máy; agent tắt/hỏng giữa chừng (lỗi mạng) → quay về máy chủ, lần sau hỏi lại agent.
    function guiDoi(viec, blob, thamSo, baoTienDo) {
        baoTienDo = baoTienDo || function () { };
        return coAgent().then(function (co) {
            if (!co) return guiDoiMayChu(viec, blob, thamSo, baoTienDo);
            return doiQuaAgent(viec, blob, thamSo, baoTienDo).catch(function (e) {
                if (e && e.tuAgent) throw e;
                agentSan = null;
                return guiDoiMayChu(viec, blob, thamSo, baoTienDo);
            });
        });
    }

    function guiDoiMayChu(viec, blob, thamSo, baoTienDo) {
        var ma = null, goi = null, soPhan = 1;
        baoTienDo('Đang nén bản vẽ...', 0);
        return nen(blob).then(function (g) {
            goi = g;
            soPhan = Math.max(1, Math.ceil(goi.size / PHAN));
            return postJson(GOC_API, null);
        }).then(function (j) {
            ma = j.duLieu.ma;
            return guiPhan(ma, goi, soPhan, baoTienDo);
        }).then(function () {
            var fd = new URLSearchParams();
            fd.append('viec', viec);
            fd.append('soPhan', soPhan);
            Object.keys(thamSo).forEach(function (k) { fd.append(k, thamSo[k]); });
            return postJson(GOC_API + '/' + ma + '/Chay', fd);
        }).then(function () {
            baoTienDo('Máy chủ đang đổi định dạng bản vẽ...', 0.5);
            return choXong(ma, Date.now(), baoTienDo);
        }).then(function () {
            baoTienDo('Đang tải bản vẽ đã đổi về...', 0.8);
            return fetch(GOC_API + '/' + ma + '/KetQua');
        }).then(function (res) {
            var kieu = res.headers.get('content-type') || '';
            if (!res.ok || kieu.indexOf('json') >= 0 || kieu.indexOf('text/html') >= 0) return docJson(res).then(function () { throw new Error('Không tải được kết quả.'); });
            return taiCoTienDo(res, function (tyLe) { baoTienDo('Đang tải bản vẽ đã đổi về ' + Math.round(tyLe * 100) + '%...', 0.8 + 0.2 * tyLe); });
        });
    }

    // ---- Giữ bản vẽ vừa mở qua F5: lưu File (+ handle) vào IndexedDB của trình duyệt ----
    // localStorage chỉ ~5 MB nên không dùng được; IndexedDB chứa được Blob lớn (quota theo dung lượng ổ đĩa).
    var TEN_DB = 'eform-autocad', TEN_KHO = 'banVe', KHOA = 'ganNhat', KHOA_TRUOC = 'truocLuu';
    function moDb() {
        return new Promise(function (ok, loi) {
            if (!window.indexedDB) { loi(new Error('Trình duyệt không hỗ trợ IndexedDB')); return; }
            var yc = indexedDB.open(TEN_DB, 1);
            yc.onupgradeneeded = function () { yc.result.createObjectStore(TEN_KHO); };
            yc.onsuccess = function () { ok(yc.result); };
            yc.onerror = function () { loi(yc.error); };
        });
    }
    function thaoTacKho(cheDo, viec) {
        return moDb().then(function (db) {
            return new Promise(function (ok, loi) {
                var gd = db.transaction(TEN_KHO, cheDo);
                var yc = viec(gd.objectStore(TEN_KHO));
                gd.oncomplete = function () { db.close(); ok(yc && yc.result); };
                gd.onerror = gd.onabort = function () { db.close(); loi(gd.error); };
            });
        });
    }
    function luuBanVe(file, handle) {
        var banGhi = { ten: file.name, blob: file, luc: Date.now(), tayCam: handle || null };
        return thaoTacKho('readwrite', function (kho) { return kho.put(banGhi, KHOA); })
            .catch(function () {
                // Trình duyệt không cho lưu handle → lưu riêng file (F5 vẫn mở được, Lưu sẽ hỏi nơi lưu)
                return thaoTacKho('readwrite', function (kho) { return kho.put({ ten: file.name, blob: file, luc: Date.now() }, KHOA); });
            });
    }
    function xoaBanVe() {
        return thaoTacKho('readwrite', function (kho) { return kho.delete(KHOA); });
    }
    function docBanVe(khoa) {
        return thaoTacKho('readonly', function (kho) { return kho.get(khoa || KHOA); });
    }

    // ---- Nhớ bản DXF máy chủ đã đổi (09/12/2026): F5 / mở lại đúng file đó thì khỏi gửi lên ODA đổi lại ----
    // Khoá theo tên + kích thước + giờ sửa của file gốc: file trên đĩa đổi (lưu từ AutoCAD) thì khoá đổi → đổi lại.
    var KHOA_DXF = 'dxfDaDoi';
    function khoaDxf(file) { return file.name + '|' + file.size + '|' + file.lastModified; }
    function docDxfDaDoi(file) {
        return docBanVe(KHOA_DXF)
            .then(function (b) {
                if (!b || b.khoa !== khoaDxf(file) || !b.blob) return null;
                if (b.ma) b.blob.maAgent = b.ma; // IndexedDB không giữ thuộc tính gắn thêm trên Blob → lưu riêng
                return b.blob;
            })
            .catch(function () { return null; });
    }
    function nhoDxf(file, blob) {
        return thaoTacKho('readwrite', function (kho) { return kho.put({ khoa: khoaDxf(file), blob: blob, ma: blob.maAgent || null }, KHOA_DXF); })
            .catch(function () { /* hết dung lượng: lần sau đổi lại trên máy chủ, không ảnh hưởng đang sửa */ });
    }

    function moFile(file, laMoLai, handle) {
        if (!file || dangMo) return;
        if (chuaLuu && !laMoLai && !confirm('Bản vẽ "' + tenFile + '" có thay đổi chưa lưu. Bỏ thay đổi và mở file khác?')) return;
        baoLoi('');
        if (/\.dwf$/i.test(file.name)) { baoLoi('File .dwf là bản xuất để in, không phải bản vẽ — hãy mở file .dwg gốc.'); return; }
        if (!/\.(dwg|dxf)$/i.test(file.name)) { baoLoi('Chỉ mở được file .dwg hoặc .dxf.'); return; }
        if (file.size > DUNG_LUONG_TOI_DA) { baoLoi('File quá lớn (tối đa 500 MB).'); return; }

        // Máy có CAD Agent ≥ 1.1 → lõi trên máy đọc bản vẽ, bộ xem nhanh vẽ (11/12/2026); không thì bộ xem web như cũ
        dangMo = true; // giữ chỗ trong lúc hỏi agent (≤ 1,5 giây)
        coAgent().then(function () {
            dangMo = false;
            if (agentCoHinh && window.CadXemNhanh) moFileNhanh(file, laMoLai, handle);
            else moFileThuong(file, laMoLai, handle);
        });
    }

    // ---- Bộ xem nhanh: CAD Agent đọc bản vẽ thành gói hình, cad-xem-nhanh.js vẽ bằng WebGL2 (11/12/2026) ----
    var fileNhanh = null; // file đang mở ở bộ xem nhanh (để chuyển sang bộ xem web / sửa)

    function dongNhanh() {
        fileNhanh = null;
        if (window.CadXemNhanh) window.CadXemNhanh.dong();
    }

    // Đọc thân phản hồi vào 1 mảng cấp sẵn theo Content-Length để báo % (gói hình có thể vài trăm MB)
    function taiBuf(res, baoTyLe) {
        var tong = Number(res.headers.get('Content-Length')) || 0;
        if (!tong || !res.body) return res.arrayBuffer();
        var dich = new Uint8Array(tong), vt = 0, doc = res.body.getReader(), lanBao = 0;
        function buoc() {
            return doc.read().then(function (kq) {
                if (kq.done) { baoTyLe(1); return vt === tong ? dich.buffer : dich.slice(0, vt).buffer; }
                if (vt + kq.value.length > tong) { var to = new Uint8Array(Math.max(tong * 2, vt + kq.value.length)); to.set(dich.subarray(0, vt)); dich = to; tong = dich.length; }
                dich.set(kq.value, vt);
                vt += kq.value.length;
                var bay = Date.now();
                if (bay - lanBao > 150) { lanBao = bay; baoTyLe(Math.min(1, vt / tong)); }
                return buoc();
            });
        }
        return buoc();
    }

    function moFileNhanh(file, laMoLai, handle) {
        if (dangMo) return;
        dangMo = true;
        var lan = ++lanMo;
        chuyenSuaCho = null;
        chuaLuu = false;
        dangSua = false;
        daGiuBanTruoc = false;
        dxfGoc = null;
        maGoc = null;
        dsSua = new Set();
        dsThem = new Set();
        tenFile = file.name;
        tayCam = handle || null;
        delete khung.dataset.daMo;
        capNhatGiaoDienSua();
        nutDong.hidden = false;
        batDau.hidden = true;
        khung.classList.remove('tksd-cad-hien');
        oTen.textContent = file.name;
        document.title = file.name + ' - AutoCAD';
        var chu = 'Máy bạn đang đọc bản vẽ (CAD Agent)...';
        baoTrangThai(chu, 'dang');
        batDauTienDo(chu);
        var batDauLuc = Date.now();
        // ODA đổi lần đầu mất lâu (bản vẽ 40 MB ~15 giây); mở lại cùng file thì agent trả ngay từ bộ nhớ đệm
        var dem = setInterval(function () {
            if (lan !== lanMo) return;
            var giay = Math.round((Date.now() - batDauLuc) / 1000);
            hienTienDo(70 * (1 - Math.exp(-giay / 8)), 'Máy bạn đang đọc bản vẽ (' + giay + ' giây)...');
        }, 500);
        var veLaiBoXemCu = false;

        fetch(AGENT + '/hinh?ten=' + encodeURIComponent(file.name), {
            method: 'POST', body: file, targetAddressSpace: 'loopback',
            headers: { 'Content-Type': 'application/octet-stream', 'X-EForm-Cad': '1' }
        }).then(function (res) {
            clearInterval(dem);
            var kieu = res.headers.get('content-type') || '';
            if (kieu.indexOf('json') >= 0) return res.json().then(function (j) {
                var e = new Error((j && j.thongBao) || 'CAD Agent không đọc được bản vẽ.'); e.tuAgent = true; throw e;
            });
            if (!res.ok) throw new Error('CAD Agent trả lỗi ' + res.status + '.');
            return taiBuf(res, function (p) { if (lan === lanMo) hienTienDo(70 + 25 * p, 'Đang nhận hình bản vẽ ' + Math.round(p * 100) + '%...'); });
        }).then(function (buf) {
            if (lan !== lanMo) return;
            hienTienDo(96, 'Đang vẽ...');
            var kq = window.CadXemNhanh.nap(buf);
            fileNhanh = file;
            khung.dataset.daMo = '1';
            baoTrangThai('Lõi trên máy · ' + kq.tomTat + (kq.canhBao ? ' · ⚠ ' + kq.canhBao : ''), kq.canhBao ? 'dang' : 'tot');
            if (!laMoLai) luuBanVe(file, tayCam).catch(function () { /* hết quota: F5 phải chọn lại file */ });
            if (duocSua) chuanBiSuaNhanh(file, lan);
        }).catch(function (e) {
            clearInterval(dem);
            if (lan !== lanMo) return;
            // Agent lỗi (file hỏng, ODA không đổi được…) hoặc tắt giữa chừng → thử bộ xem web, có khi nó đọc được
            if (!(e && e.tuAgent)) agentSan = null;
            veLaiBoXemCu = true;
            dangMo = false;
            anTienDo();
            dongNhanh();
            if (window.console) console.warn('CAD Agent /hinh:', e);
            moFileThuong(file, laMoLai, handle);
        }).then(function () {
            if (veLaiBoXemCu || lan !== lanMo) return;
            anTienDo();
            dangMo = false;
            nutDong.hidden = !khung.dataset.daMo;
            capNhatGiaoDienSua();
        });
    }

    // Có quyền sửa: lấy sẵn bản DXF (agent vừa đổi khi đọc nên trả ngay từ bộ nhớ đệm), nhớ vào IndexedDB rồi hiện
    // "Chuyển sang sửa" — bộ xem web mở thẳng bản DXF đó ở chế độ sửa.
    function chuanBiSuaNhanh(file, lan) {
        docDxfDaDoi(file).then(function (daCo) {
            if (daCo) return true;
            return guiDoi('DoiDxf', file, { ten: file.name }).then(function (b) { return nhoDxf(file, b).then(function () { return true; }); });
        }).then(function () {
            if (lan !== lanMo || !fileNhanh) return;
            chuyenSuaCho = function () { sangBoXemWeb(); };
            capNhatGiaoDienSua();
        }).catch(function (e) {
            if (lan === lanMo) baoTrangThai('Lõi trên máy · chỉ xem — không chuẩn bị được để sửa: ' + ((e && e.message) || 'lỗi không rõ'), 'loi');
        });
    }

    // Từ bộ xem nhanh sang bộ xem web (nút ⇄ trên thanh công cụ, hoặc "Chuyển sang sửa")
    function sangBoXemWeb() {
        var f = fileNhanh, h = tayCam;
        if (!f || dangMo) return;
        chuyenSuaCho = null;
        dongNhanh();
        moFileThuong(f, true, h);
    }
    if (window.CadXemNhanh) {
        window.CadXemNhanh.khiChuyenBoXemCu = sangBoXemWeb;
    }

    function moFileThuong(file, laMoLai, handle) {
        if (dangMo) return;
        dongNhanh();
        dangMo = true;
        var lan = ++lanMo;
        chuyenSuaCho = null;
        chuaLuu = false;
        dangSua = false;
        daGiuBanTruoc = false;
        dxfGoc = null;
        maGoc = null;
        dsSua = new Set();
        dsThem = new Set();
        tenFile = file.name;
        tayCam = handle || null;
        capNhatGiaoDienSua();
        // Đóng được ngay cả khi đang đọc (file lớn/hỏng có thể kẹt ở "Parsing file")
        nutDong.hidden = false;
        // Hiện khung trước khi khởi tạo: bộ xem lấy kích thước canvas theo khung lúc tạo
        batDau.hidden = true;
        khung.classList.add('tksd-cad-hien');
        oTen.textContent = file.name;
        document.title = file.name + ' - AutoCAD';
        baoTrangThai(boXem ? 'Đang đọc bản vẽ...' : 'Đang nạp bộ xem CAD (lần đầu hơi lâu)...', 'dang');
        batDauTienDo(boXem ? 'Đang đọc bản vẽ...' : 'Đang nạp bộ xem CAD...');
        var loiDoi = '';
        var cad = null;
        var hoiXong = false; // đã chạy phần kết thúc chung (ẩn thanh %, mở khoá) chưa

        // Có quyền sửa: lấy bản DXF đã nhớ, không có thì gửi máy chủ đổi qua ODA (chạy nền, song song với nạp bộ xem).
        var dxfDaNho = duocSua ? docDxfDaDoi(file) : Promise.resolve(null);
        var banSua = !duocSua ? Promise.resolve(null) : dxfDaNho.then(function (daCo) {
                if (daCo) return daCo;
                return guiDoi('DoiDxf', file, { ten: file.name }, function (chu) {
                    // Lúc này bản vẽ đã/đang hiện ở chế độ xem → chỉ báo ở dòng trạng thái, không che bản vẽ bằng thanh %
                    if (lan !== lanMo || dangSua) return;
                    if (khung.dataset.daMo && !dangMo) baoTrangThai('Đang xem · chuẩn bị chế độ sửa: ' + chu.charAt(0).toLowerCase() + chu.slice(1), 'dang');
                }).then(function (b) { nhoDxf(file, b); return b; });
            })
            .then(function (b) {
                var f = new File([b], tenKhongDuoi(file.name) + '.dxf', { type: 'application/dxf' });
                if (b.maAgent) f.maAgent = b.maAgent;
                return f;
            })
            .catch(function (e) { loiDoi = (e && e.message) || 'lỗi không rõ'; return null; });

        function docVao(nguon, sua, chu) {
            baoTrangThai(chu, 'dang');
            hienTienDo(0, chu);
            khiDocBanVe = function (p) { if (lan === lanMo) hienTienDo(p, chu + ' '); };
            loiMoGanNhat = '';
            return cad.mo(nguon, sua); // true = chế độ ghi (Write) để sửa được
        }

        function batSua(dxf) {
            dangSua = true;
            dxfGoc = dxf;
            maGoc = dxf.maAgent || null;
            daThaoTac = false;
            dsSua = new Set();
            dsThem = new Set();
            cad.theoDoiSua(ghiNhanSua); // gắn theo database của bản vẽ: mỗi lần mở gắn lại
            cad.dongLenh(true);         // các lệnh vẽ hỏi điểm/khoảng cách ở dòng lệnh
            baoTrangThai(tayCam ? 'Đang sửa · Lưu sẽ ghi đè file gốc trên máy' : 'Đang sửa · Lưu sẽ hỏi nơi lưu file', 'tot');
        }

        function nhoChoF5() {
            if (laMoLai) return;
            // Mở được mới lưu lại, để F5 vẫn mở đúng bản vẽ này; không lưu được (hết quota) thì chỉ báo, vẫn xem bình thường
            return luuBanVe(file, tayCam).catch(function () {
                if (!dangSua && !duocSua) baoTrangThai('Chỉ xem · không lưu được bản vẽ vào trình duyệt (file quá lớn so với dung lượng trống), F5 sẽ phải chọn lại', 'tot');
            });
        }

        function ketThucMo() {
            if (lan !== lanMo) return;
            khiDocBanVe = null;
            anTienDo();
            dangMo = false;
            if (khung.classList.contains('tksd-cad-hien') && !oLoi.textContent) khung.dataset.daMo = '1';
            nutDong.hidden = !khung.dataset.daMo;
            capNhatGiaoDienSua();
        }

        function loiMo(e) {
            if (lan !== lanMo) return;
            // Chưa từng mở được bản vẽ nào thì quay lại màn chọn file để thấy lỗi
            if (!khung.dataset.daMo) { batDau.hidden = false; khung.classList.remove('tksd-cad-hien'); oTen.textContent = 'AutoCAD'; }
            baoLoi('Không mở được "' + file.name + '": ' + ((e && e.message) || 'lỗi không rõ'));
        }

        // Giai đoạn 2 (09/12/2026): bản vẽ đã hiện chỉ xem; máy chủ đổi xong thì hiện nút "Chuyển sang sửa".
        // Không tự chuyển: mở lại bản DXF thì bộ xem về khung nhìn mặc định (thư viện không cho giữ vị trí zoom),
        // tự nhảy giữa lúc người dùng đang zoom xem chi tiết rất khó chịu → để người dùng bấm khi sẵn sàng.
        function choChuyenSua() {
            return banSua.then(function (dxf) {
                if (lan !== lanMo) return;
                if (!dxf) { baoTrangThai('Chỉ xem — không chuẩn bị được để sửa: ' + loiDoi, 'loi'); return; }
                chuyenSuaCho = function () { return chuyenSangSua(dxf); };
                baoTrangThai('Đang xem · đã sẵn sàng sửa — bấm "Chuyển sang sửa"', 'tot');
                capNhatGiaoDienSua();
            });
        }

        // CadXem.mo (cad-viewer/cad-xem.js, 09/12/2026) đóng bản vẽ đang mở trước khi mở bản mới: openDocument của
        // mlightcad mở thêm phiên (kiểu nhiều tab) và giữ nguyên bản cũ → bản xem DWG + DXF sửa ~300 MB cùng nằm
        // trong bộ nhớ, tab chết "Out of Memory" (gặp với PFVN THIEUXK.dwg 38 MB → DXF 297 MB).
        function chuyenSangSua(dxf) {
            if (lan !== lanMo || dangMo || dangLuu) return Promise.resolve();
            chuyenSuaCho = null;
            dangMo = true;
            capNhatGiaoDienSua();
            batDauTienDo('Chuyển sang chế độ sửa...');
            return docVao(dxf, true, 'Chuyển sang chế độ sửa: đọc lại bản vẽ...')
                .then(function (ok) {
                    if (lan !== lanMo) return;
                    if (ok === false) {
                        // Bản DXF không đọc được: mở lại bản gốc chỉ xem để người dùng vẫn xem tiếp
                        dangSua = false;
                        return docVao(file, false, 'Đọc lại bản vẽ chỉ xem...').then(function () {
                            baoTrangThai('Chỉ xem — bộ xem không đọc được bản đã đổi để sửa', 'loi');
                        });
                    }
                    batSua(dxf);
                })
                .catch(function (e) { if (lan === lanMo) baoTrangThai('Chỉ xem — chuyển sang sửa lỗi: ' + ((e && e.message) || 'lỗi không rõ'), 'loi'); })
                .then(ketThucMo);
        }

        Promise.all([napBoXem(), dxfDaNho])
            .then(function (kq) {
                cad = kq[0];
                if (lan !== lanMo) return;
                var daCo = kq[1];
                if (daCo) {
                    // Đã có bản DXF nhớ từ lần trước → mở thẳng chế độ sửa, khỏi qua bước chỉ xem
                    var dxf = new File([daCo], tenKhongDuoi(file.name) + '.dxf', { type: 'application/dxf' });
                    return docVao(dxf, true, 'Đang đọc bản vẽ...').then(function (ok) {
                        if (lan !== lanMo) return;
                        if (ok === false) throw new Error('Bộ xem không đọc được bản đã đổi để sửa — Đóng rồi mở lại file.');
                        khung.dataset.daMo = '1';
                        batSua(dxf);
                        return nhoChoF5();
                    });
                }
                // Giai đoạn 1: mở ngay bản gốc chỉ xem (không chờ máy chủ)
                return docVao(file, false, 'Đang đọc bản vẽ...').then(function (ok) {
                    if (lan !== lanMo) return;
                    if (ok === false) {
                        if (!duocSua) return lyDoMoHong(file).then(function (chu) { throw new Error(chu); });
                        // Bộ xem không đọc được DWG này (vd phiên bản quá mới) nhưng ODA có thể đổi được → chờ bản DXF
                        baoTrangThai('Bộ xem không đọc trực tiếp được — đang nhờ máy chủ đổi định dạng...', 'dang');
                        hienTienDo(0, 'Đang chờ máy chủ đổi định dạng...');
                        return banSua.then(function (dxf2) {
                            if (lan !== lanMo) return;
                            if (!dxf2) return lyDoMoHong(file).then(function (chu) { throw new Error(chu + (loiDoi ? ' (máy chủ: ' + loiDoi + ')' : '')); });
                            return docVao(dxf2, true, 'Đang đọc bản vẽ...').then(function (ok2) {
                                if (lan !== lanMo) return;
                                if (ok2 === false) return lyDoMoHong(file).then(function (chu) { throw new Error(chu); });
                                khung.dataset.daMo = '1';
                                batSua(dxf2);
                                return nhoChoF5();
                            });
                        });
                    }
                    khung.dataset.daMo = '1';
                    daThaoTac = false;
                    if (duocSua) {
                        baoTrangThai('Đang xem · đang chuẩn bị chế độ sửa (máy chủ đổi định dạng)...', 'dang');
                        hoiXong = true;
                        ketThucMo(); // mở khoá ngay: xem/zoom/mở file khác được trong lúc chờ máy chủ
                        nhoChoF5();
                        return choChuyenSua();
                    }
                    baoTrangThai('Chỉ xem · bản vẽ đọc trên máy bạn, không lưu lên máy chủ', 'tot');
                    return nhoChoF5();
                });
            })
            .catch(loiMo)
            .then(function () { if (!hoiXong) ketThucMo(); });
    }

    // ---- Chọn file: có quyền sửa thì dùng hộp mở file có handle (để Lưu ghi đè được); còn lại input file thường ----
    function chonFile() {
        if (!duocSua || !coApiFile) { oFile.click(); return; }
        window.showOpenFilePicker({ types: KIEU_CAD, excludeAcceptAllOption: false, multiple: false })
            .then(function (ds) { return ds[0].getFile().then(function (f) { moFile(f, false, ds[0]); }); })
            .catch(function (e) { if (e && e.name !== 'AbortError') oFile.click(); });
    }
    document.getElementById('tksd-nut-chon-cad').addEventListener('click', chonFile);
    document.addEventListener('click', function (ev) {
        if (ev.target.closest('[data-chon-cad]')) chonFile();
    });
    oFile.addEventListener('change', function () {
        var f = oFile.files && oFile.files[0];
        oFile.value = ''; // chọn lại đúng file đó vẫn nhận
        moFile(f);
    });

    // ---- Kéo thả file vào cả vùng xem (kể cả khi đang xem bản vẽ khác) ----
    function coFile(ev) { return ev.dataTransfer && Array.prototype.indexOf.call(ev.dataTransfer.types || [], 'Files') >= 0; }
    vungCad.addEventListener('dragover', function (ev) {
        if (!coFile(ev)) return;
        ev.preventDefault();
        vungTha.classList.add('dang-keo');
    });
    vungCad.addEventListener('dragleave', function (ev) {
        if (!vungCad.contains(ev.relatedTarget)) vungTha.classList.remove('dang-keo');
    });
    vungCad.addEventListener('drop', function (ev) {
        if (!coFile(ev)) return;
        ev.preventDefault();
        vungTha.classList.remove('dang-keo');
        var file = ev.dataTransfer.files[0];
        var muc = ev.dataTransfer.items && ev.dataTransfer.items[0];
        // getAsFileSystemHandle phải gọi ngay trong sự kiện drop (Chrome/Edge) → có handle để Lưu ghi đè
        if (duocSua && muc && typeof muc.getAsFileSystemHandle === 'function') {
            muc.getAsFileSystemHandle()
                .then(function (h) { moFile(file, false, h && h.kind === 'file' ? h : null); })
                .catch(function () { moFile(file); });
        } else {
            moFile(file);
        }
    });

    // ---- Đóng bản vẽ: quên bản đã nhớ (F5 không mở lại) và quay về màn chọn file ----
    // Bản vẽ cũ vẫn nằm trong bộ xem nhưng khung bị ẩn; lần mở file sau bộ xem thay bằng bản mới.
    nutDong.addEventListener('click', function () {
        if (chuaLuu && !confirm('Bản vẽ "' + tenFile + '" có thay đổi chưa lưu. Vẫn đóng?')) return;
        lanMo++;           // bỏ kết quả của lần mở đang chạy dở (bộ xem vẫn đọc nền, lần mở sau thay bản khác)
        chuyenSuaCho = null;
        dongNhanh();       // trả bộ nhớ GPU của bộ xem nhanh
        dangMo = false;
        chuaLuu = false;
        dangSua = false;
        xoaBanVe().catch(function () { /* không xoá được kho: vẫn đóng trên màn hình */ });
        thaoTacKho('readwrite', function (kho) { return kho.delete(KHOA_DXF); }).catch(function () { });
        delete khung.dataset.daMo;
        khung.classList.remove('tksd-cad-hien');
        batDau.hidden = false;
        nutDong.hidden = true;
        oTen.textContent = 'AutoCAD';
        document.title = 'AutoCAD - Thiết kế sơ đồ';
        baoLoi('');
        baoTrangThai('Chọn file .dwg / .dxf để xem');
        capNhatGiaoDienSua();
    });

    // ---- Sửa: thanh lệnh (mỗi nút gửi 1 lệnh cho bộ xem, như gõ lệnh AutoCAD) ----
    if (duocSua) {
        thanhSua.addEventListener('click', function (ev) {
            var nut = ev.target.closest('[data-lenh]');
            if (!nut || !dangSua || !window.CadXem || !khung.dataset.daMo) return;
            window.CadXem.lenh(nut.dataset.lenh);
        });
        ['pointerdown', 'keydown'].forEach(function (loai) {
            khung.addEventListener(loai, function () { if (khung.dataset.daMo && !dangMo) daThaoTac = true; }, true);
            thanhSua.addEventListener(loai, function () { if (khung.dataset.daMo && !dangMo) daThaoTac = true; }, true);
        });
    }

    // ---- Lưu ----
    function xinQuyenGhi(h) {
        var tuyChon = { mode: 'readwrite' };
        if (!h.queryPermission) return Promise.resolve(true);
        return h.queryPermission(tuyChon).then(function (q) {
            return q === 'granted' ? true : h.requestPermission(tuyChon).then(function (r) { return r === 'granted'; });
        });
    }
    function ghiVao(h, blob) {
        return h.createWritable().then(function (w) {
            return w.write(blob).then(function () { return w.close(); });
        });
    }
    function taiVe(blob, ten) {
        var url = URL.createObjectURL(blob);
        var a = document.createElement('a');
        a.href = url; a.download = ten;
        document.body.appendChild(a); a.click(); a.remove();
        setTimeout(function () { URL.revokeObjectURL(url); }, 1000);
    }

    // Chọn đích ghi TRƯỚC khi xuất: hộp Lưu / xin quyền ghi chỉ được gọi khi thao tác bấm còn hiệu lực (~5 giây),
    // xuất + đổi bản vẽ lớn mất lâu hơn thế.
    function chonDich() {
        if (tayCam) {
            return xinQuyenGhi(tayCam).then(function (duoc) {
                if (!duoc) throw new Error('Chưa cho phép ghi vào file ' + tenFile + '.');
                return tayCam;
            });
        }
        if (!coApiFile) return Promise.resolve(null); // không có API (HTTP / trình duyệt khác) → tải file về
        var duoi = '.' + duoiFile(tenFile);
        var kieu = {}; kieu[duoi === '.dwg' ? 'application/acad' : 'application/dxf'] = [duoi];
        return window.showSaveFilePicker({ suggestedName: tenFile, types: [{ description: 'Bản vẽ ' + duoi, accept: kieu }] });
    }

    // Lần lưu đầu sau khi mở: giữ nội dung file sắp bị ghi đè vào trình duyệt (phải đọc ra bộ nhớ TRƯỚC khi ghi,
    // File lấy từ handle sẽ không đọc được nữa sau khi file trên đĩa đổi).
    function giuBanTruoc(dich) {
        if (daGiuBanTruoc || !dich) return Promise.resolve();
        return dich.getFile()
            .then(function (f) { return f.arrayBuffer().then(function (b) { return { ten: f.name, blob: new Blob([b]), luc: Date.now() }; }); })
            .then(function (banGhi) {
                if (!banGhi.blob.size) return; // file mới tạo từ hộp Lưu: chưa có gì để giữ
                return thaoTacKho('readwrite', function (kho) { return kho.put(banGhi, KHOA_TRUOC); })
                    .then(function () { daGiuBanTruoc = true; });
            });
    }

    // Lưu chỉ gửi phần đã sửa (11/12/2026, agent ≥ 1.3.0): agent đang giữ DXF gốc (mã maGoc) trong bộ nhớ đệm → trang chỉ
    // gửi bản ghi DXF của đối tượng thêm/sửa (đã qua suaDxf) + danh sách handle; agent ghép rồi ODA ghi. Bỏ được khâu quét
    // và gửi cả DXF vài trăm MB. Trả Blob kết quả, hoặc null = không dùng được đường này (để luu() quay về đường cũ).
    function luuQuaAgent(doiTuong, suaHoa, themHoa) {
        if (!maGoc || !dxfGoc) return Promise.resolve(null);
        return coAgent().then(function (co) {
            if (!co || !agentCoLuuSua) return null;
            var daSua = {};
            Object.keys(doiTuong).forEach(function (h) { daSua[h] = window.CadDxfSuaLoi.suaDxf(doiTuong[h]).dxf; });
            var than = JSON.stringify({ doiTuong: daSua, sua: Array.from(suaHoa), them: Array.from(themHoa) });
            var q = new URLSearchParams({ ma: maGoc, dinhDang: duoiFile(tenFile), coGoc: String(dxfGoc.size) });
            var batDau = Date.now();
            var bao = function () {
                var giay = Math.round((Date.now() - batDau) / 1000);
                var chu = 'Đang lưu: máy bạn ghép ' + Object.keys(daSua).length + ' đối tượng và ghi .' + duoiFile(tenFile) + ' (' + giay + ' giây)...';
                baoTrangThai(chu, 'dang');
                hienTienDo(15 + 80 * (1 - Math.exp(-giay / 15)), chu);
            };
            bao();
            var dem = setInterval(bao, 500);
            return fetch(AGENT + '/luu-sua?' + q.toString(), {
                method: 'POST', body: than, targetAddressSpace: 'loopback',
                headers: { 'Content-Type': 'application/json', 'X-EForm-Cad': '1' }
            }).then(function (res) {
                var kieu = res.headers.get('content-type') || '';
                if (kieu.indexOf('json') >= 0) return res.json().then(function (j) {
                    if (j && j.khongCoGoc) return null; // agent đã dọn bản gốc → đường cũ
                    throw new Error((j && j.thongBao) || 'CAD Agent không lưu được bản vẽ.');
                });
                if (!res.ok) throw new Error('CAD Agent trả lỗi ' + res.status + '.');
                return res.blob();
            }, function () { return null; /* agent tắt giữa chừng → đường cũ (guiDoi tự chuyển sang máy chủ) */ })
                .then(function (b) { clearInterval(dem); return b; }, function (e) { clearInterval(dem); throw e; });
        });
    }

    function luu() {
        if (!duocSua || !dangSua || dangLuu || dangMo || !khung.dataset.daMo || !window.CadXem || !window.CadDxfSuaLoi) return;
        dangLuu = true;
        capNhatGiaoDienSua();

        var dich = null, ketQua = null;
        chonDich().then(function (d) {
            dich = d;
            baoTrangThai('Đang lưu: giữ bản cũ...', 'dang');
            batDauTienDo('Đang lưu: giữ bản cũ...');
            return giuBanTruoc(dich).catch(function (e) {
                if (!confirm('Không giữ được bản trước khi lưu (' + ((e && e.message) || 'lỗi không rõ') + '). Vẫn ghi đè file?')) {
                    var huy = new Error('Đã huỷ lưu.'); huy.name = 'AbortError'; throw huy;
                }
            });
        }).then(function () {
            baoTrangThai('Đang lưu: xuất bản vẽ...', 'dang');
            hienTienDo(5, 'Đang lưu: xuất bản vẽ...');
            // Nhường một nhịp để thanh trạng thái kịp vẽ trước khi xuất DXF (chặn luồng chính vài giây với bản vẽ lớn)
            return new Promise(function (ok) { setTimeout(ok, 30); });
        }).then(function () {
            if (!dxfGoc) throw new Error('Không còn bản gốc để ghép, mở lại bản vẽ.');
            // Chỉ ghi lại đối tượng đã thêm/sửa; phần còn lại giữ nguyên văn bản DXF gốc (không qua bộ ghi của thư viện)
            var ids = [];
            dsSua.forEach(function (h) { ids.push(h); });
            dsThem.forEach(function (h) { if (!dsSua.has(h)) ids.push(h); });
            var tho = window.CadXem.xuatDoiTuong(ids, 'AC1032'), doiTuong = {}, suaHoa = new Set(), themHoa = new Set();
            Object.keys(tho).forEach(function (h) { doiTuong[h.toUpperCase()] = tho[h]; });
            dsSua.forEach(function (h) { suaHoa.add(h.toUpperCase()); });
            dsThem.forEach(function (h) { themHoa.add(h.toUpperCase()); });
            return luuQuaAgent(doiTuong, suaHoa, themHoa).then(function (blob) {
                if (blob) return blob;
                // Đường cũ: ghép cả DXF trong trình duyệt rồi gửi nguyên file (máy chủ, agent cũ, agent mất bản gốc)
                return window.CadDxfSuaLoi.ghepPhanSua(dxfGoc, doiTuong, suaHoa, themHoa).then(function (kq) {
                    baoTrangThai('Đang lưu: máy chủ đổi về .' + duoiFile(tenFile) + '...', 'dang');
                    return guiDoi('Luu', new Blob(kq.phan, { type: 'application/dxf' }),
                        { ten: tenFile, dinhDang: duoiFile(tenFile) }, function (chu, tyLe) {
                            chu = 'Đang lưu: ' + chu.charAt(0).toLowerCase() + chu.slice(1);
                            baoTrangThai(chu, 'dang');
                            hienTienDo(15 + 80 * (tyLe || 0), chu);
                        });
                });
            });
        }).then(function (blob) {
            ketQua = blob;
            hienTienDo(95, 'Đang lưu: ghi file...');
            if (!dich) { taiVe(blob, tenFile); return; }
            return ghiVao(dich, blob).then(function () { tayCam = dich; tenFile = dich.name; });
        }).then(function () {
            chuaLuu = false;
            oTen.textContent = tenFile;
            document.title = tenFile + ' - AutoCAD';
            baoTrangThai((dich ? 'Đã lưu ' : 'Đã tải về ') + tenFile + ' lúc ' + new Date().toLocaleTimeString('vi-VN'), 'tot');
            // F5 mở lại đúng bản vừa lưu
            return luuBanVe(new File([ketQua], tenFile), tayCam).catch(function () { });
        }).catch(function (e) {
            if (e && e.name === 'AbortError') { baoTrangThai('Chưa lưu (đã huỷ)', 'dang'); return; }
            baoTrangThai('Lưu không được: ' + ((e && e.message) || 'lỗi không rõ') + ' — bản vẽ trên màn hình vẫn còn, thử lại', 'loi');
        }).then(function () {
            anTienDo();
            dangLuu = false;
            capNhatGiaoDienSua();
        });
    }

    if (duocSua) {
        nutLuu.addEventListener('click', luu);
        if (nutChuyenSua) nutChuyenSua.addEventListener('click', function () { if (chuyenSuaCho) chuyenSuaCho(); });
        ganNutTaiAgent();
        // Ctrl+S: bắt ở pha capture để trình duyệt không mở hộp "Lưu trang"
        document.addEventListener('keydown', function (ev) {
            if ((ev.ctrlKey || ev.metaKey) && !ev.shiftKey && !ev.altKey && (ev.key === 's' || ev.key === 'S')) {
                if (!dangSua || !khung.dataset.daMo) return;
                ev.preventDefault();
                ev.stopPropagation();
                luu();
            }
        }, true);
        nutBanTruoc.addEventListener('click', function () {
            docBanVe(KHOA_TRUOC).then(function (ban) {
                if (!ban || !ban.blob) { baoTrangThai('Không còn bản trước khi lưu trong trình duyệt', 'loi'); return; }
                taiVe(ban.blob, tenKhongDuoi(ban.ten) + '-truoc-khi-luu.' + duoiFile(ban.ten));
            }).catch(function (e) { baoTrangThai('Không đọc được bản trước khi lưu: ' + ((e && e.message) || ''), 'loi'); });
        });
        // Rời trang khi còn thay đổi chưa lưu → trình duyệt hỏi lại
        window.addEventListener('beforeunload', function (ev) {
            if (!chuaLuu) return;
            ev.preventDefault();
            ev.returnValue = '';
        });
    }

    // ---- Vào trang / F5: có bản vẽ đã lưu thì mở lại luôn ----
    docBanVe().then(function (ban) {
        if (!ban || !ban.blob) { taiTruocBoXem(); return; }
        var file = ban.blob instanceof File ? ban.blob : new File([ban.blob], ban.ten || 'ban-ve.dwg');
        moFile(file, true, duocSua ? ban.tayCam || null : null);
    }).catch(function () { taiTruocBoXem(); /* không đọc được kho: giữ màn chọn file như cũ */ });

    // ---- Tải trước bộ xem (09/12/2026) trong lúc người dùng còn đang chọn file ----
    // Bộ xem ~6 MB JS + 8 MB wasm + 1,6 MB worker trước đây chỉ tải sau khi chọn file. Tải trước vào bộ nhớ đệm HTTP
    // (cache 7 ngày, xem Program.cs) mà KHÔNG chạy: khởi tạo cần khung đã hiện để lấy kích thước canvas.
    function taiTruocBoXem() {
        if (boXem) return;
        var lam = function () {
            ['cad-xem.js?v=6', 'chunk-LMNW7GZI.js?v=3'].forEach(function (f) {
                var l = document.createElement('link');
                l.rel = 'modulepreload'; l.href = goc + f;
                document.head.appendChild(l);
            });
            ['workers/libredwg-parser-worker.js', 'workers/libredwg-web.wasm', 'workers/mtext-renderer-worker.js'].forEach(function (f) {
                fetch(goc + f, { priority: 'low' }).then(function (r) { return r.blob(); }).catch(function () { });
            });
        };
        if (window.requestIdleCallback) window.requestIdleCallback(lam, { timeout: 3000 }); else setTimeout(lam, 1500);
    }
})();
