using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace E_Form_Best.Models.ITForm;

/// <summary>
/// Món ăn trong danh sách đặt món (tab Đặt đồ ăn). Quản lý sửa giá, mô tả nguyên liệu, ẩn/hiện; xoá mềm qua NgayXoa.
/// Gia null = chưa có giá.
/// </summary>
[Table("NA_MonAn")]
public partial class NaMonAn
{
    public const string ComSuat = "COM_SUAT";
    public const string ComKhach = "COM_KHACH";

    [Key]
    [Column("id_mon")]
    public int IdMon { get; set; }

    [Column("loai")]
    [StringLength(20)]
    [Unicode(false)]
    public string Loai { get; set; } = null!;

    /// <summary>Cơm khách: Khai vị / Món chính / Món xào / Canh / Tráng miệng.</summary>
    [Column("phan")]
    [StringLength(50)]
    public string? Phan { get; set; }

    [Column("phan_trung")]
    [StringLength(50)]
    public string? PhanTrung { get; set; }

    [Column("nhom")]
    [StringLength(100)]
    public string Nhom { get; set; } = null!;

    [Column("nhom_trung")]
    [StringLength(100)]
    public string? NhomTrung { get; set; }

    [Column("ten_mon")]
    [StringLength(200)]
    public string TenMon { get; set; } = null!;

    [Column("ten_mon_trung")]
    [StringLength(200)]
    public string? TenMonTrung { get; set; }

    /// <summary>Nguyên liệu.</summary>
    [Column("mo_ta")]
    [StringLength(500)]
    public string? MoTa { get; set; }

    [Column("gia", TypeName = "decimal(12, 0)")]
    public decimal? Gia { get; set; }

    [Column("hien")]
    public bool Hien { get; set; } = true;

    [Column("thu_tu")]
    public int ThuTu { get; set; }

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
