using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace E_Form_Best.Models.ITForm;

/// <summary>
/// File Word/Excel/PowerPoint soạn bằng OnlyOffice nhúng (/TaiLieuOffice/{id}). Nội dung nằm trên share BanVeIT
/// (FileChiaSe, tương đối, có đuôi), DB chỉ giữ thông tin + quyền. Quyền giống IT_SoDoThietKe: chủ hoặc All/AdminIT sửa,
/// CongKhai = người đăng nhập khác xem được. PhienBan tăng mỗi khi OnlyOffice lưu xong (status 2) → khoá phiên soạn mới.
/// </summary>
[Table("IT_TaiLieuOffice")]
public partial class ItTaiLieuOffice
{
    [Key]
    [Column("id_tai_lieu")]
    public int IdTaiLieu { get; set; }

    [Column("ten")]
    [StringLength(200)]
    public string Ten { get; set; } = null!;

    /// <summary>docx / xlsx / pptx</summary>
    [Column("loai")]
    [StringLength(10)]
    [Unicode(false)]
    public string Loai { get; set; } = null!;

    [Column("file_chia_se")]
    [StringLength(400)]
    public string FileChiaSe { get; set; } = null!;

    [Column("kich_thuoc")]
    public long? KichThuoc { get; set; }

    [Column("cong_khai")]
    public bool CongKhai { get; set; }

    [Column("phien_ban")]
    public int PhienBan { get; set; }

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
}

/// <summary>Nhật ký append-only của IT_TaiLieuOffice: không sửa/xoá dòng cũ.</summary>
[Table("IT_TaiLieuOfficeLichSu")]
public partial class ItTaiLieuOfficeLichSu
{
    public const string Tao = "TAO";
    public const string TaiLen = "TAI_LEN";
    public const string Luu = "LUU";
    public const string DoiTen = "DOI_TEN";
    public const string ChiaSe = "CHIA_SE";
    public const string Xoa = "XOA";
    /// <summary>Mở xem/sửa (ghi tối đa 1 lần / người / 30 phút) — cho lịch sử sử dụng.</summary>
    public const string Mo = "MO";

    [Key]
    [Column("id_lich_su")]
    public int IdLichSu { get; set; }

    [Column("id_tai_lieu")]
    public int IdTaiLieu { get; set; }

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
