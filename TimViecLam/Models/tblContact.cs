using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace TimViecLam.Models;

/// <summary>
/// Thực thể Liên hệ / Phản hồi từ người dùng gửi qua trang Liên hệ công khai.
/// </summary>
[Table("tblContact")]
public class tblContact
{
    [Key]
    public int ContactId { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập họ và tên.")]
    [StringLength(120, ErrorMessage = "Họ và tên tối đa 120 ký tự.")]
    [Display(Name = "Họ và tên")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập địa chỉ email.")]
    [StringLength(200, ErrorMessage = "Email tối đa 200 ký tự.")]
    [EmailAddress(ErrorMessage = "Email không đúng định dạng.")]
    [Display(Name = "Email")]
    public string Email { get; set; } = string.Empty;

    [StringLength(20, ErrorMessage = "Số điện thoại tối đa 20 ký tự.")]
    [Display(Name = "Số điện thoại")]
    public string? Phone { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập tiêu đề liên hệ.")]
    [StringLength(200, ErrorMessage = "Tiêu đề tối đa 200 ký tự.")]
    [Display(Name = "Chủ đề")]
    public string Subject { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập nội dung liên hệ.")]
    [StringLength(2000, MinimumLength = 10, ErrorMessage = "Nội dung phải từ 10 đến 2000 ký tự.")]
    [Display(Name = "Nội dung")]
    public string Message { get; set; } = string.Empty;

    [Display(Name = "Đã đọc")]
    public bool IsRead { get; set; } = false;

    [Display(Name = "Ngày gửi")]
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}
