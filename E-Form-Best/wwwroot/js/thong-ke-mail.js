// Trang /FormIT/ThongKeMail — thống kê đơn mail IT đã xử lý (cùng khuôn với Thống kê MAC Wi-Fi)
(function () {
    "use strict";

    // "Hiển thị tất cả": server nhận pageSize số nguyên → gửi số đủ lớn thay vì thêm tham số riêng
    const PAGE_SIZE_TAT_CA = 1000000;
    const GIA_TRI_CO = ["yes", "true", "1", "có"];

    const trangThai = { page: 1, pageSize: 100, sortColumn: "TimeAdmin", sortDir: "desc", duLieu: [] };
    let bieuDo = null;
    let dangTai = false;

    const $id = (id) => document.getElementById(id);

    function taoO(tag, text, className) {
        const el = document.createElement(tag);
        if (text != null) el.textContent = text;
        if (className) el.className = className;
        return el;
    }

    function dinhDangNgayGio(s) {
        if (!s) return "";
        const d = new Date(s);
        return d.toLocaleDateString("vi-VN") + " " + d.toLocaleTimeString("vi-VN", { hour: "2-digit", minute: "2-digit" });
    }

    const laCo = (v) => GIA_TRI_CO.includes(String(v || "").trim().toLowerCase());

    function lopLoaiYeuCau(loai) {
        const l = (loai || "").toLowerCase();
        if (l.includes("mới")) return "moi";
        if (l.includes("hủy") || l.includes("huỷ")) return "huy";
        if (l.includes("thay") || l.includes("cấp lại")) return "doi";
        return "";
    }

    async function layJson(url) {
        const res = await fetch(url, { headers: { "X-Requested-With": "XMLHttpRequest" } });
        if (!res.ok) throw new Error("Máy chủ trả lỗi " + res.status);
        const kq = await res.json();
        if (!kq.thanhCong) throw new Error(kq.thongBao || "Không tải được dữ liệu");
        return kq.duLieu;
    }

    function thamSoLoc() {
        return new URLSearchParams({
            tenNguoiNv: $id("txtTenNguoiNv").value.trim(),
            boPhan: $id("txtBoPhan").value.trim(),
            email: $id("txtEmail").value.trim(),
            loaiYeuCau: $id("ddlLoaiYeuCau").value,
            nhomEmail: $id("txtNhomEmail").value.trim(),
            guiRaNgoai: $id("ddlGuiRaNgoai").value,
            fromDate: $id("txtFromDate").value,
            toDate: $id("txtToDate").value,
            sortColumn: trangThai.sortColumn,
            sortDir: trangThai.sortDir
        });
    }

    // ===== Tổng quan + biểu đồ =====
    async function taiTongQuan() {
        try {
            const d = await layJson("/FormIT/GetDataThongKeMail");
            $id("lblTongDon").textContent = d.tongQuan.tongDon;
            $id("lblEmailDuyNhat").textContent = d.tongQuan.emailDuyNhat;
            $id("lblGuiRaNgoai").textContent = d.tongQuan.guiRaNgoai;
            $id("lblDungDienThoai").textContent = d.tongQuan.dungDienThoai;
            veBieuDo(d.theoLoai);
            veBangTheoLoai(d.theoLoai);
        } catch (e) {
            const tb = $id("tblTheoLoai");
            tb.replaceChildren();
            const tr = document.createElement("tr");
            const td = taoO("td", e.message, "tkm-error");
            td.colSpan = 3;
            tr.appendChild(td);
            tb.appendChild(tr);
        }
    }

    function veBieuDo(theoLoai) {
        if (typeof Chart === "undefined") return;
        if (typeof ChartDataLabels !== "undefined") Chart.register(ChartDataLabels);
        if (bieuDo) bieuDo.destroy();
        bieuDo = new Chart($id("chartMail"), {
            type: "bar",
            data: {
                labels: theoLoai.map(x => x.loaiYeuCau),
                datasets: [
                    { label: "Số đơn", data: theoLoai.map(x => x.soDon), backgroundColor: "#2a78d6", borderRadius: 4, maxBarThickness: 48 },
                    { label: "Email duy nhất", data: theoLoai.map(x => x.soEmailDuyNhat), backgroundColor: "#1baf7a", borderRadius: 4, maxBarThickness: 48 }
                ]
            },
            options: {
                maintainAspectRatio: false,
                plugins: {
                    legend: { position: "bottom", labels: { color: "#52514e", font: { size: 12.5, weight: "600" }, boxWidth: 12, padding: 16 } },
                    datalabels: { color: "#fff", font: { weight: "bold", size: 12 }, anchor: "end", align: "bottom", formatter: v => v > 0 ? v : "" }
                },
                scales: {
                    x: { grid: { display: false }, ticks: { color: "#52514e", font: { weight: "600" } } },
                    y: { beginAtZero: true, grid: { color: "#e1e0d9" }, ticks: { color: "#898781", precision: 0 } }
                }
            }
        });
    }

    function veBangTheoLoai(theoLoai) {
        const tb = $id("tblTheoLoai");
        tb.replaceChildren();
        if (!theoLoai.length) {
            const tr = document.createElement("tr");
            const td = taoO("td", "Chưa có đơn mail nào được xử lý", "tkm-empty");
            td.colSpan = 3;
            tr.appendChild(td);
            tb.appendChild(tr);
            return;
        }
        theoLoai.slice().sort((a, b) => b.soDon - a.soDon).forEach(x => {
            const tr = document.createElement("tr");
            const td1 = taoO("td", x.loaiYeuCau);
            td1.style.fontWeight = "600";
            const td2 = taoO("td", null, "center");
            td2.appendChild(taoO("span", x.soDon, "badge-total"));
            const td3 = taoO("td", null, "center");
            td3.appendChild(taoO("span", x.soEmailDuyNhat, "badge-unique"));
            tr.append(td1, td2, td3);
            tb.appendChild(tr);
        });
    }

    function batTatTongQuan(btn) {
        const khung = $id("tkmSummary");
        const mo = khung.classList.toggle("is-open");
        btn.classList.toggle("is-on", mo);
        btn.replaceChildren();
        const icon = taoO("i", null, mo ? "fa fa-eye-slash" : "fa fa-pie-chart");
        btn.append(icon, document.createTextNode(mo ? " Ẩn biểu đồ phân bổ" : " Biểu đồ phân bổ"));
        if (mo && bieuDo) bieuDo.resize();
    }

    // ===== Danh sách =====
    function dongThongBao(text, className) {
        const tr = document.createElement("tr");
        const td = taoO("td", text, className);
        td.colSpan = 12;
        tr.appendChild(td);
        return tr;
    }

    function oCo(v) {
        const td = taoO("td", null, "center");
        const co = laCo(v);
        const i = taoO("i", null, "tkm-flag " + (co ? "fa fa-check-circle co" : "fa fa-minus khong"));
        i.title = v || "";
        td.appendChild(i);
        return td;
    }

    function veDanhSach(data) {
        trangThai.duLieu = data || [];
        const tbody = $id("tblDanhSachMail");
        const laThe = window.DangXemDon && DangXemDon.getMode() === "card";
        const coDuLieu = trangThai.duLieu.length > 0;

        $id("tableViewWrap").style.display = (coDuLieu && laThe) ? "none" : "block";
        $id("cardViewWrap").style.display = (coDuLieu && laThe) ? "block" : "none";
        if (coDuLieu && laThe) {
            DangXemDon.renderCards(trangThai.duLieu, mapThe);
            return;
        }

        tbody.replaceChildren();
        if (!coDuLieu) {
            tbody.appendChild(dongThongBao("Không có dữ liệu phù hợp", "tkm-empty"));
            return;
        }

        const frag = document.createDocumentFragment();
        trangThai.duLieu.forEach(x => {
            const tr = document.createElement("tr");
            const tdTen = taoO("td", x.tenNguoiNv);
            tdTen.style.fontWeight = "600";
            const tdLoai = document.createElement("td");
            tdLoai.appendChild(taoO("span", x.loaiYeuCau, "tkm-pill " + lopLoaiYeuCau(x.loaiYeuCau)));
            const tdXem = taoO("td", null, "center");
            const a = taoO("a", null, "tkm-btn tkm-btn-detail");
            a.href = "/FormIT/ChiTiet/" + encodeURIComponent(x.formId);
            a.target = "_blank";
            a.rel = "noopener";
            a.title = "Xem chi tiết đơn " + (x.idForm || "");
            a.append(taoO("i", null, "fa fa-eye"), document.createTextNode(" Xem"));
            tdXem.appendChild(a);

            tr.append(
                tdTen,
                taoO("td", x.boPhan, "tkm-muted"),
                taoO("td", x.nguoiSuDung),
                taoO("td", x.email, "tkm-email"),
                tdLoai,
                taoO("td", x.nhomEmail, "tkm-muted"),
                oCo(x.guiRaNgoai),
                oCo(x.suDungTrenDienThoai),
                oCo(x.suDungWebMail),
                taoO("td", x.tenAdmin),
                taoO("td", dinhDangNgayGio(x.timeAdmin), "tkm-time"),
                tdXem
            );
            frag.appendChild(tr);
        });
        tbody.appendChild(frag);
    }

    // Dạng xem "Thẻ" trong Cài đặt giao diện
    function mapThe(x) {
        return {
            catalog: x.boPhan || "—",
            statusText: x.loaiYeuCau || "MAIL",
            statusBg: "#f1f5f9",
            statusFg: "#334155",
            title: x.email || "",
            name: x.tenNguoiNv || "",
            sub: "Người dùng: " + (x.nguoiSuDung || "—"),
            chips: x.tenAdmin ? [x.tenAdmin] : [],
            emptyChipText: "Chưa có IT xử lý",
            progressWidth: "100%",
            progressColor: "#1d5aa8",
            date: dinhDangNgayGio(x.timeAdmin),
            link: "/FormIT/ChiTiet/" + encodeURIComponent(x.formId),
            linkText: "Xem"
        };
    }

    let trangCho = null; // yêu cầu đến khi đang tải (vd. gõ tiếp ô Tên mail) → chạy lại sau khi xong
    async function taiDanhSach(page) {
        if (dangTai) { trangCho = page; return; }
        dangTai = true;
        const btn = document.querySelector('[data-tkm="search"]');
        btn.disabled = true;
        const tbody = $id("tblDanhSachMail");
        tbody.replaceChildren(dongThongBao("Đang tải dữ liệu...", "tkm-empty"));
        try {
            const ts = thamSoLoc();
            ts.append("page", page);
            ts.append("pageSize", trangThai.pageSize);
            const d = await layJson("/FormIT/GetDanhSachMail?" + ts.toString());
            trangThai.page = d.currentPage;
            $id("lblTotalRecords").textContent = "Tổng số: " + d.totalRecords + " bản ghi";
            veDanhSach(d.data);
            vePhanTrang(d.totalPages, d.currentPage);
        } catch (e) {
            tbody.replaceChildren(dongThongBao(e.message, "tkm-error"));
            $id("paginationContainer").replaceChildren();
        } finally {
            dangTai = false;
            btn.disabled = false;
            if (trangCho !== null) { const p = trangCho; trangCho = null; taiDanhSach(p); }
        }
    }

    function nutTrang(text, page, active, disabled) {
        const b = taoO("button", text, "page-btn" + (active ? " active" : ""));
        b.type = "button";
        b.disabled = !!disabled;
        if (!active && !disabled) b.dataset.page = page;
        return b;
    }

    function vePhanTrang(tongTrang, hienTai) {
        const box = $id("paginationContainer");
        box.replaceChildren();
        if (tongTrang <= 1) return;
        const dauCham = () => { const s = taoO("span", "..."); s.style.padding = "6px"; return s; };
        box.appendChild(nutTrang("Trước", hienTai - 1, false, hienTai === 1));
        const tu = Math.max(1, hienTai - 2), den = Math.min(tongTrang, hienTai + 2);
        if (tu > 1) { box.appendChild(nutTrang(1, 1, false)); if (tu > 2) box.appendChild(dauCham()); }
        for (let i = tu; i <= den; i++) box.appendChild(nutTrang(i, i, i === hienTai));
        if (den < tongTrang) { if (den < tongTrang - 1) box.appendChild(dauCham()); box.appendChild(nutTrang(tongTrang, tongTrang, false)); }
        box.appendChild(nutTrang("Sau", hienTai + 1, false, hienTai === tongTrang));
    }

    function capNhatIconSapXep() {
        document.querySelectorAll(".tkm-table th[data-sort] .sort-icon").forEach(i => {
            const col = i.parentElement.dataset.sort;
            i.className = col === trangThai.sortColumn
                ? "fa " + (trangThai.sortDir === "asc" ? "fa-sort-asc" : "fa-sort-desc") + " sort-icon active"
                : "fa fa-sort sort-icon";
        });
    }

    function boLoc() {
        ["txtTenNguoiNv", "txtBoPhan", "txtEmail", "txtNhomEmail", "txtFromDate", "txtToDate"].forEach(id => $id(id).value = "");
        $id("ddlLoaiYeuCau").value = "";
        $id("ddlGuiRaNgoai").value = "";
        trangThai.sortColumn = "TimeAdmin";
        trangThai.sortDir = "desc";
        capNhatIconSapXep();
        taiDanhSach(1);
    }

    // ===== Sự kiện (delegation trên document) =====
    document.addEventListener("click", function (e) {
        const hanhDong = e.target.closest("[data-tkm]");
        if (hanhDong) {
            const loai = hanhDong.dataset.tkm;
            if (loai === "toggle-summary") batTatTongQuan(hanhDong);
            else if (loai === "search") taiDanhSach(1);
            else if (loai === "clear") boLoc();
            return;
        }
        const th = e.target.closest(".tkm-table th[data-sort]");
        if (th) {
            const col = th.dataset.sort;
            if (trangThai.sortColumn === col) trangThai.sortDir = trangThai.sortDir === "asc" ? "desc" : "asc";
            else { trangThai.sortColumn = col; trangThai.sortDir = "asc"; }
            capNhatIconSapXep();
            taiDanhSach(1);
            return;
        }
        const nut = e.target.closest("#paginationContainer .page-btn[data-page]");
        if (nut) { taiDanhSach(parseInt(nut.dataset.page, 10)); return; }

        // Xuất Excel là tải file → điều hướng thật, chỉ gắn bộ lọc hiện tại vào link
        const xuat = e.target.closest("#lnkExport");
        if (xuat) xuat.href = "/FormIT/ExportExcelMail?" + thamSoLoc().toString();
    });

    document.addEventListener("keydown", function (e) {
        if (e.key === "Enter" && e.target.matches(".tkm-filter input, #txtEmail")) {
            e.preventDefault();
            taiDanhSach(1);
        }
    });

    // Ô Tên mail: gõ tới đâu lọc tới đó, chờ 400ms ngừng gõ để không gọi server mỗi phím
    let henGioTimMail = null;
    document.addEventListener("input", function (e) {
        if (e.target.id !== "txtEmail") return;
        clearTimeout(henGioTimMail);
        henGioTimMail = setTimeout(() => taiDanhSach(1), 400);
    });

    document.addEventListener("change", function (e) {
        if (e.target.id === "ddlPageSize") {
            const v = e.target.value;
            trangThai.pageSize = v === "all" ? PAGE_SIZE_TAT_CA : parseInt(v, 10);
            taiDanhSach(1);
        } else if (e.target.matches("#ddlLoaiYeuCau, #ddlGuiRaNgoai")) {
            taiDanhSach(1);
        }
    });

    document.addEventListener("DOMContentLoaded", function () {
        if (window.DangXemDon) DangXemDon.onChange(() => veDanhSach(trangThai.duLieu));
        taiTongQuan();
        taiDanhSach(1);
    });
})();
