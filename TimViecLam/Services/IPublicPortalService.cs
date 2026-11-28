using Microsoft.AspNetCore.Http;
using TimViecLam.Models.ViewModels;

namespace TimViecLam.Services;

/// <summary>
/// Dịch vụ cung cấp dữ liệu cho các trang công khai: Trang chủ, Chi tiết việc làm, Công ty, Blog và Liên hệ.
/// </summary>
public interface IPublicPortalService
{
    /// <summary>Lấy dữ liệu tổng hợp cho Trang chủ (ngành, việc nổi bật, việc mới, tỉnh phổ biến, công ty nổi bật, 3 bài blog).</summary>
    Task<HomeIndexViewModel> GetHomeDataAsync();

    /// <summary>
    /// Lấy chi tiết tin tuyển dụng cho trang công khai (bao gồm cả tin Expired với cờ IsExpired = true; trả null nếu Draft/Pending/Rejected/Closed hoặc công ty chưa Approved).
    /// </summary>
    Task<JobPublicDetailPageViewModel?> GetPublicJobDetailPageAsync(int jobId);

    /// <summary>Tăng ViewCount tối đa 1 lần mỗi 30 phút cho mỗi phiên và bỏ qua bot theo User-Agent.</summary>
    Task<bool> TrackJobViewIfEligibleAsync(int jobId, HttpContext httpContext);

    /// <summary>Kiểm tra chuỗi User-Agent có phải bot/crawler hay không.</summary>
    bool IsBotUserAgent(string? userAgent);

    /// <summary>Lấy danh sách công ty đã được phê duyệt (lọc theo từ khóa, tỉnh/thành, phân trang).</summary>
    Task<CompanyPublicListViewModel> GetPublicCompaniesAsync(string? keyword, int? provinceId, int page = 1, int pageSize = 12);

    /// <summary>Lấy hồ sơ chi tiết công ty đã được phê duyệt theo Slug (hoặc trả về CanonicalSlug nếu truy cập qua định dạng cũ slug-id).</summary>
    Task<(CompanyPublicDetailViewModel? Company, string? RedirectToSlug)> GetPublicCompanyDetailAsync(string slug);

    /// <summary>Lấy danh sách bài viết Blog đã xuất bản (lọc từ khóa/danh mục, phân trang).</summary>
    Task<BlogListViewModel> GetPublishedPostsAsync(string? keyword, string? category, int page = 1, int pageSize = 9);

    /// <summary>Lấy chi tiết bài viết Blog đã xuất bản theo Slug (nội dung được làm sạch XSS trước khi hiển thị).</summary>
    Task<BlogDetailViewModel?> GetPublishedPostDetailAsync(string slug);

    /// <summary>Lưu thông tin liên hệ từ người dùng sau khi kiểm tra honeypot chống bot.</summary>
    Task<(bool Success, string Message)> SaveContactAsync(ContactInputModel model);
}
