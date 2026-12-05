# Bộ nhớ bối cảnh — đọc đầu mỗi task, giữ ≤ 3 KB

> 5 quyết định gần nhất, tóm 1 dòng; chi tiết + cũ hơn ở [`decision-log.md`](decision-log.md).
> Ngày tuyệt đối dd/mm/yyyy.

## Đang làm (09/10/2026)

- Quản lý AP + quyền xem CCDC đã commit (`1018d26`).
- Quản lý Switch (`QLSwitchController`, `Switch*` service, `switch-*.js`) + Sơ đồ (`SoDoController`,
  `so-do.js`) — **chưa commit**. Script `kk-switch-*`, `quyen-switch-cong-ty-*` trong `plans/sql/`.

## Blockers

| # | Vấn đề | Cần để gỡ |
|---|---|---|
| B1 | `KK_ThietBiChan` phải tạo tay trên `10.0.60.33` trước deploy | Người có quyền chạy DDL đã duyệt |
| B2 | Connection string dùng `sa` | Tài khoản SQL quyền tối thiểu + đổi mật khẩu `sa` |
| B3 | Chưa có gì gọi `/health/ready` | Uptime check |
| B7 | `KK_ThietBiChotNgay` chưa tạo → `ThietBiChotNgayWorker` log lỗi, tab Thiết bị `/BaoCaoDinhKy` báo "không đọc được bản chụp" | Chạy `plans/sql/kk-thietbi-chot-ngay-20261009.sql` trên prod trước deploy; có số kỳ trước sau ≥ 1 kỳ chụp |
| B6 | `KK_AccessPoint` + `KK_AccessPointLichSu` chưa tạo → `/QLAP/*` lỗi, `AccessPointPingWorker` log `Invalid object name` | Chạy `kk-access-point-20261008.sql` + `quyen-ap-cong-ty-20261008.sql` trước deploy; PFVN cần `AccessPointController__PFVN__*` trong `.env` |


## 5 quyết định gần nhất

- 01/12 — Thiết kế sơ đồ `/ThietKeSoDo` (cờ dưới thẻ IT trang chủ): nhúng draw.io v32.7.10 tự host `wwwroot/drawio` (2.939 file ~69 MB, chỉ sửa `js/PreConfig.js`), iframe embed `proto=json`, offline/stealth không gọi Internet. `ThietKeSoDoController` + `IT_SoDoThietKe` (XML + ảnh SVG xem trước, `phien_ban` chống ghi đè, `ma_gui`, xoá mềm) + `IT_SoDoThietKeLichSu`. Mọi người đăng nhập tạo được; chủ hoặc All/AdminIT sửa; "công khai" người khác chỉ xem. Script `it-so-do-thiet-ke-20261201.sql` đã chạy prod 01/12 — không chạy lại. **Chưa deploy, chưa commit**.

- 18/11 — QA Check xuất hàng `/QAForm/CheckXuatHang`: tab "Tra xuất hàng" (`CheckXuatHangService`: WMS `rwms/cpOtherOutM/MdList` + MES `plan/saleItem/list`, cùng SSO của `MesApiService.GoiJsonAsync`) và tab "Bảng khiếu nại" kiểu Excel (`QaKhieuNaiService`, `qa-khieu-nai.js`) trên `QA_KhieuNai` (cột A..AB như file CUSTOMER COMPLAINT SUMMARY + `ghi_chu`, `trang_thai` pending/close, xoá mềm, `khoa_tao` chống trùng) + `QA_KhieuNaiLichSu` (append-only). Nhập mã lot → tự điền B,C,E,G,H,I,J,K. Script `qa-khieu-nai-20261118.sql` + `qa-khieu-nai-qa-phu-trach-20261118.sql` đã chạy prod 18/11; dữ liệu 4.117 dòng (file 10.2026 + `KhieuNaiDongBoWorker` đọc thư mục share "Tousu khách hàng 2026", 30 phút/lần, nút "Đồng bộ thư mục QA"); id 409 là dòng thử đã xoá mềm — không chạy lại. Máy chủ IIS cần quyền đọc share 10.0.60.30 thì job mới chạy được ở đó. **Chưa deploy, chưa commit**.

- 05/11 — Số liệu KPI + Kế hoạch phát triển: `DanhGiaSoLieuService` (đơn theo `IT_CT_NguoiHoTro`, thời gian từ lúc duyệt, hài lòng bỏ lượt "Hệ thống (Auto)", sự cố/uptime là số toàn hệ thống, loại DOWN giả BPVN-NAS 02–05/11), chỉ tham khảo, không vào điểm. `DanhGiaMucTieuService` + `DG_MucTieuPhatTrien`, `DG_GoiYDaoTao` (33 dòng, ghép năng lực là đề xuất của Claude): nội dung sửa khi kỳ tạo mục tiêu còn mở, tiến độ cập nhật được sau khi đóng kỳ; kỳ mở chưa có điểm thì gợi ý theo kỳ đóng gần nhất. Script `dg-muc-tieu-*`, `dg-goi-y-dao-tao-data-*` đã chạy prod 05/11 — không chạy lại. **Chưa deploy**.

- 05/11 — Đánh giá chạy theo KỲ + Bản đồ năng lực: `DG_KyDanhGia` (tối đa 1 kỳ mở, chốt bằng filtered unique index), `DG_PhieuDanhGia.id_ky` + UNIQUE (id_ky, ma_nhan_vien, loai); `DG_NhomCongViecNangLuc` (62 cặp, nhiều-nhiều), ma trận đủ 8 bậc; `DanhGiaNangLucService` + `/QLCongViec/DanhGia/NangLuc`, `/NangLucCuaToi`, `/KyDanhGia`; ô chọn kỳ dùng chung `ky-danh-gia.js`. GAP = trung bình (điểm quản lý − yêu cầu) trên năng lực của nhóm có yêu cầu > 0, thang 0–8, không cộng vào điểm 100 — file Excel so 47 năng lực với yêu cầu của nhóm nên ai cũng "Vượt chuẩn". Kỳ đóng đọc theo dòng đã lưu trong phiếu, kỳ thang cũ không tính GAP/xếp loại. Script `dg-ky-nang-luc-*`, `dg-nang-luc-excel-2025-*` đã chạy prod 05/11 — không chạy lại. **Chưa deploy**: trước khi deploy, bản prod không tạo được phiếu mới.

- 02/11 — Module Đánh giá đổi theo mẫu `IT_Biểu đánh giá nhân viên 2025.xlsx`: Part 1 KPI chấm mức 1–5 (điểm = trọng số×mức/5, tổng trọng số 50), Part 2 tiêu chí riêng từng NV (`DG_TieuChiNangLuc`/`DG_PhieuTieuChi`, tổng tối đa 50), Part 3 chữ trên `DG_PhieuDanhGia`; tổng 100, chuẩn 60 → xếp loại (±20). Ma trận cấp bậc/`DG_PhieuNangLuc` không dùng nữa. Excel xuất đúng bố cục mẫu + `/QuanLy/ExcelTatCa`. Script `dg-mau-excel-2025-*.sql` (DDL + 20 tiêu chí của 5 người) đã chạy prod 02/11 — không chạy lại. **Chưa commit, chưa deploy** (deploy phải sau script — đã chạy).

- 26/10 — Tủ điện thoại HR (`TuDienThoaiController`, bảng `HR_TuDienThoai`, `HR_TuDienThoaiMauTem` đã tạo prod) + thiết kế/in tem trên web (`tem-nhan.js` lõi vẽ/in, `tem-thiet-ke.js`), mẫu = JSON 1 trang .tnl của app TemNhan. Chọn máy in/khổ tem driver + in thẳng qua **Tem in Agent** (`TemNhan.Agent`, đặt cạnh TemNhan ở `Downloads\Vấn đề và Sửa chữa\1.phanmemintemBrotherP-touth`, 127.0.0.1:47123); không có agent thì in qua hộp thoại trình duyệt. Barcode/QR từ CDN jsdelivr.

- 15/10 — Viết lại native trang Tự đánh giá (app evaluation `/employee/evaluation`) vào QLCongViec: menu nhóm "Đánh giá" → `/QLCongViec/DanhGia/TuDanhGia` (`DanhGiaController`, `DanhGiaService`, `tu-danh-gia.js/.css`), 10 bảng `DG_*` khoá GUID giữ id cũ, định danh theo claim `MaNv`. Script DDL + data đã chạy trên prod 15/10 (188 ma trận, 32 KPI mẫu, 3 phiếu) — không chạy lại. Phía quản lý (15/10): `DanhGiaQuanLyController/Service`, quyền `DanhGiaQuanLy` (gán V170192), trang /QLCongViec/DanhGia/NhanVien + /DanhGiaNhanVien, phiếu loại manager riêng; script `dg-quan-ly-20261015.sql` đã chạy prod.


## Ghi chú phiên sau

- `kk-wkna-bosung-20260917.sql` chưa chạy (tính đến 17/09/2026).
- Form còn submit đồng bộ: [`00-master-plan.md`](00-master-plan.md) mục 4.
- Màu thẻ đơn IT đã dùng 10 hue (21°…333°), hở lớn nhất ~64° (78°–142°) → đơn mới phân biệt bằng độ đậm/icon.

## 05/11/2026 Lộ trình + ký 3 cấp (chưa deploy, chưa commit)
- Đã chạy prod: dg-lo-trinh-ky-20261105.sql, dg-lo-trinh-data-20261105.sql. Không chạy lại.
- Trang mới: /QLCongViec/DanhGia/LoTrinhCuaToi, /LoTrinh/{maNv}, /DuyetPhieu. Khung ký dùng chung ky-xac-nhan.js.
- Luồng ghi đã thử trên LocalDB (37/37). Giao diện chưa ai bấm thử; V170192 phải đăng nhập lại để có DanhGiaCapTren.
- Chờ người dùng: ngày giữ bậc của từng người; xử lý 4 người 6B đang rơi vào bậc Thử việc; bậc Huân 6A hay 6B.

## 05/11/2026 Phân công + dashboard Logo (chưa deploy, chưa commit)
- Đã chạy prod: dg-phan-cong-20261105.sql, dg-phan-cong-data-20261105.sql. Không chạy lại.
- Trang mới: /QLCongViec/DanhGia/PhanCong; /QLCongViec/Logo thành dashboard cá nhân.
- Chờ quản lý: tách người theo từng đầu việc, nhập chuẩn mỗi người, gán người mới vào ma trận.
