using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace E_Form_Best.Models.ITForm;

/// <summary>
/// Sơ đồ vẽ bằng draw.io nhúng (/ThietKeSoDo). NoiDung là XML mxfile của draw.io, lưu nguyên để mở lại.
/// Chủ sơ đồ = IdNguoiTao; chỉ chủ hoặc All/AdminIT sửa được. CongKhai = mọi người đăng nhập xem được (chỉ đọc).
/// PhienBan tăng mỗi lần lưu, client gửi kèm để không ghi đè bản người khác vừa lưu. Xoá mềm qua NgayXoa.
/// </summary>
[Table("IT_SoDoThietKe")]
public partial class ItSoDoThietKe
{
    [Key]
    [Column("id_so_do")]
    public int IdSoDo { get; set; }

    [Column("ten")]
    [StringLength(200)]
    public string Ten { get; set; } = null!;

    [Column("noi_dung")]
    public string? NoiDung { get; set; }

    [Column("anh_xem_truoc")]
    public string? AnhXemTruoc { get; set; }

    [Column("cong_khai")]
    public bool CongKhai { get; set; }

    [Column("phien_ban")]
    public int PhienBan { get; set; }

    /// <summary>Khoá chống bấm tạo 2 lần — unique (lọc NOT NULL) ở tầng DB.</summary>
    [Column("ma_gui")]
    public Guid? MaGui { get; set; }

    [Column("id_nguoi_tao")]
    public int IdNguoiTao { get; set; }

    [Column("nguoi_tao")]
    [StringLength(100)]
    public string? NguoiTao { get; set; }

    [Column("ngay_tao", TypeName = "datetime")]
    public DateTime NgayTao { get; set; }

    [Column("nguoi_cap_nhat")]
    [StringLength(100)]
    public string? NguoiCapNhat { get; set; }

    [Column("ngay_cap_nhat", TypeName = "datetime")]
    public DateTime? NgayCapNhat { get; set; }

    [Column("ngay_xoa", TypeName = "datetime")]
    public DateTime? NgayXoa { get; set; }

    [Column("nguoi_xoa")]
    [StringLength(100)]
    public string? NguoiXoa { get; set; }

    /// <summary>Tên file Visio gốc khi sơ đồ mở từ .vsdx; bản gốc nằm ở &lt;FileChiaSe&gt;_goc.vsdx, không bị ghi đè.</summary>
    [Column("ten_file_goc")]
    [StringLength(260)]
    public string? TenFileGoc { get; set; }

    /// <summary>
    /// Đường dẫn tương đối trong thư mục BanVeIT, không đuôi (vd "V240298\So do mang"). Chốt ở lần ghi file đầu
    /// và khi đổi tên, để 2 sơ đồ trùng tên không ghi đè file của nhau.
    /// </summary>
    [Column("file_chia_se")]
    [StringLength(400)]
    public string? FileChiaSe { get; set; }
}

/// <summary>Nhật ký append-only của IT_SoDoThietKe: không sửa/xoá dòng cũ.</summary>
[Table("IT_SoDoThietKeLichSu")]
public partial class ItSoDoThietKeLichSu
{
    public const string Tao = "TAO";
    public const string Luu = "LUU";
    public const string DoiTen = "DOI_TEN";
    public const string ChiaSe = "CHIA_SE";
    public const string Xoa = "XOA";
    public const string NhapVisio = "NHAP_VISIO";
    /// <summary>Mở xem/sửa (ghi tối đa 1 lần / người / 30 phút) — cho lịch sử sử dụng.</summary>
    public const string Mo = "MO";

    [Key]
    [Column("id_lich_su")]
    public int IdLichSu { get; set; }

    [Column("id_so_do")]
    public int IdSoDo { get; set; }

    [Column("thoi_gian", TypeName = "datetime")]
    public DateTime ThoiGian { get; set; }

    [Column("nguoi_thao_tac")]
    [StringLength(100)]
    public string? NguoiThaoTac { get; set; }

    [Column("hanh_dong")]
    [StringLength(20)]
    [Unicode(false)]
    public string HanhDong { get; set; } = null!;

    [Column("ghi_chu")]
    [StringLength(500)]
    public string? GhiChu { get; set; }
}
