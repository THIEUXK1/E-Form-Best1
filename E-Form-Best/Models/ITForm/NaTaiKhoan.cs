using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace E_Form_Best.Models.ITForm;

/// <summary>
/// Tài khoản đặt món nhà ăn: người dùng điền thông tin gửi yêu cầu, NhaAnQuanLy/All duyệt.
/// Chỉ DA_DUYET mới đặt được; duyệt 1 lần, đặt nhiều lần. 1 dòng / người, không đụng bảng User.
/// </summary>
[Table("NA_TaiKhoan")]
public partial class NaTaiKhoan
{
    public const string ChoDuyet = "CHO_DUYET";
    public const string DaDuyet = "DA_DUYET";
    public const string TuChoi = "TU_CHOI";
    public const string Khoa = "KHOA";

    [Key]
    [Column("id_nguoi_dung")]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int IdNguoiDung { get; set; }

    [Column("so_dien_thoai")]
    [StringLength(15)]
    [Unicode(false)]
    public string SoDienThoai { get; set; } = null!;

    [Column("ho_ten")]
    [StringLength(100)]
    public string HoTen { get; set; } = null!;

    [Column("phong_ban")]
    [StringLength(200)]
    public string PhongBan { get; set; } = null!;

    [Column("email")]
    [StringLength(150)]
    [Unicode(false)]
    public string? Email { get; set; }

    [Column("trang_thai")]
    [StringLength(10)]
    [Unicode(false)]
    public string TrangThai { get; set; } = ChoDuyet;

    [Column("ngay_gui", TypeName = "datetime")]
    public DateTime NgayGui { get; set; }

    [Column("nguoi_duyet")]
    [StringLength(100)]
    public string? NguoiDuyet { get; set; }

    [Column("ngay_duyet", TypeName = "datetime")]
    public DateTime? NgayDuyet { get; set; }

    /// <summary>Lý do từ chối / khoá.</summary>
    [Column("ly_do")]
    [StringLength(300)]
    public string? LyDo { get; set; }

    [Column("ngay_cap_nhat", TypeName = "datetime")]
    public DateTime? NgayCapNhat { get; set; }
}
