using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace E_Form_Best.Models.ITForm;

/// <summary>Đơn đặt món: 1 người · 1 ngày · 1 bữa. Huỷ = TrangThai HUY, không xoá dòng.</summary>
[Table("NA_DonDat")]
public partial class NaDonDat
{
    public const string Dat = "DAT";
    public const string Huy = "HUY";

    [Key]
    [Column("id_don")]
    public int IdDon { get; set; }

    [Column("id_nguoi_dung")]
    public int IdNguoiDung { get; set; }

    [Column("so_dien_thoai")]
    [StringLength(15)]
    [Unicode(false)]
    public string SoDienThoai { get; set; } = null!;

    [Column("ngay", TypeName = "date")]
    public DateTime Ngay { get; set; }

    [Column("ca")]
    [StringLength(20)]
    [Unicode(false)]
    public string Ca { get; set; } = null!;

    [Column("ghi_chu")]
    [StringLength(500)]
    public string? GhiChu { get; set; }

    [Column("trang_thai")]
    [StringLength(10)]
    [Unicode(false)]
    public string TrangThai { get; set; } = Dat;

    /// <summary>Khoá chống bấm đặt 2 lần (client sinh mỗi giỏ hàng), UNIQUE ở DB.</summary>
    [Column("ma_gui")]
    public Guid MaGui { get; set; }

    [Column("ngay_tao", TypeName = "datetime")]
    public DateTime NgayTao { get; set; }

    [Column("ngay_huy", TypeName = "datetime")]
    public DateTime? NgayHuy { get; set; }

    [Column("nguoi_huy")]
    [StringLength(100)]
    public string? NguoiHuy { get; set; }

    [InverseProperty(nameof(NaDonDatChiTiet.Don))]
    public virtual ICollection<NaDonDatChiTiet> ChiTiets { get; set; } = new List<NaDonDatChiTiet>();
}
