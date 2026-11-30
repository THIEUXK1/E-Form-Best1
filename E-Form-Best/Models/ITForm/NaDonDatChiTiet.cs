using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace E_Form_Best.Models.ITForm;

/// <summary>Món + số lượng trong đơn đặt. Lưu tên món lúc đặt vì danh sách món đổi theo tháng.</summary>
[Table("NA_DonDatChiTiet")]
public partial class NaDonDatChiTiet
{
    public const string ComSuat = "COM_SUAT";
    public const string ComKhach = "COM_KHACH";

    [Key]
    [Column("id")]
    public int Id { get; set; }

    [Column("id_don")]
    public int IdDon { get; set; }

    [Column("loai")]
    [StringLength(20)]
    [Unicode(false)]
    public string Loai { get; set; } = null!;

    [Column("nhom")]
    [StringLength(100)]
    public string? Nhom { get; set; }

    [Column("ten_mon")]
    [StringLength(200)]
    public string TenMon { get; set; } = null!;

    [Column("ten_mon_trung")]
    [StringLength(200)]
    public string? TenMonTrung { get; set; }

    [Column("so_luong")]
    public int SoLuong { get; set; }

    /// <summary>Món trong NA_MonAn lúc đặt (đơn cũ trước 30/11/2026 null).</summary>
    [Column("id_mon")]
    public int? IdMon { get; set; }

    /// <summary>Giá 1 phần tại thời điểm đặt; null = món chưa có giá. Sửa giá sau không đổi hoá đơn cũ.</summary>
    [Column("don_gia", TypeName = "decimal(12, 0)")]
    public decimal? DonGia { get; set; }

    [ForeignKey(nameof(IdDon))]
    [InverseProperty(nameof(NaDonDat.ChiTiets))]
    public virtual NaDonDat Don { get; set; } = null!;
}
