using System.ComponentModel.DataAnnotations;

namespace TimViecLam.Models.ViewModels;

/// <summary>Tỉnh/Thành phố phổ biến hiển thị trên Trang chủ kèm số lượng tin tuyển dụng.</summary>
public class PopularProvinceViewModel
{
    public int ProvinceId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public int JobCount { get; set; }
}

/// <summary>ViewModel Trang chủ công khai.</summary>
public class HomeIndexViewModel
{
    public List<GeoItemDto> Provinces { get; set; } = new();
    public List<PopularProvinceViewModel> PopularProvinces { get; set; } = new();
    public List<JobCategoryViewModel> Categories { get; set; } = new();
    public List<JobCardViewModel> FeaturedJobs { get; set; } = new();
    public List<JobCardViewModel> RecentJobs { get; set; } = new();
    public List<CompanyPublicCardViewModel> FeaturedCompanies { get; set; } = new();
    public List<BlogPostCardViewModel> LatestPosts { get; set; } = new();
    public int TotalActiveJobs { get; set; }
    public int TotalApprovedCompanies { get; set; }
}

/// <summary>ViewModel trang Chi tiết tin tuyển dụng công khai (bao gồm cờ IsExpired và việc làm tương tự).</summary>
public class JobPublicDetailPageViewModel
{
    public JobDetailViewModel Job { get; set; } = new();
    public bool IsExpired { get; set; }
    public string ApprovalStatus { get; set; } = string.Empty;
    public List<JobCardViewModel> SimilarJobs { get; set; } = new();
}

/// <summary>Thẻ tóm tắt công ty hiển thị công khai.</summary>
public class CompanyPublicCardViewModel
{
    public int CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Logo { get; set; }
    public string CompanySize { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string? ProvinceName { get; set; }
    public int ActiveJobCount { get; set; }
    public string? Website { get; set; }
}

/// <summary>ViewModel danh sách công ty công khai.</summary>
public class CompanyPublicListViewModel
{
    public PagedResult<CompanyPublicCardViewModel> Companies { get; set; } = new();
    public string? Keyword { get; set; }
    public int? ProvinceId { get; set; }
    public List<GeoItemDto> Provinces { get; set; } = new();
}

/// <summary>Địa điểm làm việc tóm tắt trong trang hồ sơ công ty.</summary>
public class CompanyWorkplaceItemDto
{
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string? ProvinceName { get; set; }
    public string? DistrictName { get; set; }
    public bool IsHeadOffice { get; set; }
}

/// <summary>ViewModel trang chi tiết hồ sơ công ty công khai.</summary>
public class CompanyPublicDetailViewModel
{
    public int CompanyId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Logo { get; set; }
    public string? Website { get; set; }
    public string CompanySize { get; set; } = string.Empty;
    public string? SanitizedDescription { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public List<CompanyWorkplaceItemDto> Workplaces { get; set; } = new();
    public List<JobCardViewModel> ActiveJobs { get; set; } = new();
}

/// <summary>Thẻ tóm tắt bài viết Blog.</summary>
public class BlogPostCardViewModel
{
    public int PostId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Summary { get; set; }
    public string? ThumbnailImage { get; set; }
    public string? Category { get; set; }
    public DateTime? PublishedAt { get; set; }
    public int ViewCount { get; set; }
    public bool IsPinned { get; set; }
}

/// <summary>ViewModel trang danh sách Blog công khai.</summary>
public class BlogListViewModel
{
    public PagedResult<BlogPostCardViewModel> Posts { get; set; } = new();
    public string? Keyword { get; set; }
    public string? Category { get; set; }
    public List<string> AvailableCategories { get; set; } = new();
}

/// <summary>ViewModel trang chi tiết bài viết Blog.</summary>
public class BlogDetailViewModel
{
    public int PostId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? Summary { get; set; }
    public string SanitizedContent { get; set; } = string.Empty;
    public string? ThumbnailImage { get; set; }
    public string? Category { get; set; }
    public DateTime? PublishedAt { get; set; }
    public int ViewCount { get; set; }
    public string? MetaTitle { get; set; }
    public string? MetaDescription { get; set; }
    public List<BlogPostCardViewModel> RelatedPosts { get; set; } = new();
}

/// <summary>Model nhập liệu trang Liên hệ kèm trường honeypot chống bot.</summary>
public class ContactInputModel
{
    [Required(ErrorMessage = "Vui lòng nhập họ và tên.")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Họ và tên từ 2 đến 120 ký tự.")]
    [Display(Name = "Họ và tên")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập địa chỉ email.")]
    [StringLength(200, ErrorMessage = "Email tối đa 200 ký tự.")]
    [EmailAddress(ErrorMessage = "Địa chỉ email không đúng định dạng.")]
    [Display(Name = "Email")]
    public string Email { get; set; } = string.Empty;

    [StringLength(20, ErrorMessage = "Số điện thoại tối đa 20 ký tự.")]
    [RegularExpression(@"^$|^(0|\+84)[0-9]{8,11}$", ErrorMessage = "Số điện thoại Việt Nam không hợp lệ.")]
    [Display(Name = "Số điện thoại")]
    public string? Phone { get; set; }

    [Required(ErrorMessage = "Vui lòng nhập chủ đề liên hệ.")]
    [StringLength(200, MinimumLength = 3, ErrorMessage = "Chủ đề từ 3 đến 200 ký tự.")]
    [Display(Name = "Chủ đề")]
    public string Subject { get; set; } = string.Empty;

    [Required(ErrorMessage = "Vui lòng nhập nội dung cần hỗ trợ.")]
    [StringLength(2000, MinimumLength = 10, ErrorMessage = "Nội dung phải từ 10 đến 2000 ký tự.")]
    [Display(Name = "Nội dung")]
    public string Message { get; set; } = string.Empty;

    /// <summary>Trường bẫy bot (honeypot) - người dùng thật luôn để trống.</summary>
    public string? WebsiteUrl { get; set; }
}
