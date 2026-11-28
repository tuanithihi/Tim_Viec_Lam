using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace TimViecLam.Models;

/// <summary>
/// Thực thể Ảnh mô tả chi tiết cho tin tuyển dụng (môi trường làm việc, văn phòng, đội ngũ...).
/// </summary>
[Table("tblJobImage")]
public class tblJobImage
{
    [Key]
    public int JobImageId { get; set; }

    [Required]
    [Display(Name = "Tin tuyển dụng")]
    public int JobId { get; set; }

    [Required]
    [StringLength(300)]
    [Display(Name = "Đường dẫn ảnh")]
    public string ImagePath { get; set; } = string.Empty;

    [StringLength(300)]
    [Display(Name = "Đường dẫn ảnh thu nhỏ")]
    public string? ThumbnailPath { get; set; }

    [StringLength(200)]
    [Display(Name = "Chú thích ảnh")]
    public string? Caption { get; set; }

    [Display(Name = "Thứ tự hiển thị")]
    public int SortOrder { get; set; } = 0;

    [Display(Name = "Ngày tạo")]
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    // ── Navigation Properties ───────────────────────────────────────────
    [ForeignKey(nameof(JobId))]
    public virtual tblJob? Job { get; set; }
}
