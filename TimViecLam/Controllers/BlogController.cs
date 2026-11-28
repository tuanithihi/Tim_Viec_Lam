using Microsoft.AspNetCore.Mvc;
using TimViecLam.Helpers;
using TimViecLam.Services;

namespace TimViecLam.Controllers;

/// <summary>
/// Controller hiển thị chuyên mục Blog / Cẩm nang nghề nghiệp công khai.
/// </summary>
public class BlogController : Controller
{
    private readonly IPublicPortalService _portalService;

    public BlogController(IPublicPortalService portalService)
    {
        _portalService = portalService;
    }

    /// <summary>Trang danh sách bài viết Blog đã xuất bản (/blog).</summary>
    [HttpGet]
    public async Task<IActionResult> Index(
        [FromQuery] string? keyword,
        [FromQuery] string? category,
        [FromQuery] int page = 1)
    {
        var vm = await _portalService.GetPublishedPostsAsync(keyword, category, page);
        ViewData["Title"] = "Cẩm nang nghề nghiệp & Blog tuyển dụng - TimViecLam";
        ViewData["Description"] = "Chia sẻ kinh nghiệm viết CV, phỏng vấn, định hướng sự nghiệp và xu hướng thị trường lao động.";
        return View(vm);
    }

    /// <summary>Trang chi tiết bài viết Blog (/blog/{slug}). Trả 404 nếu chưa xuất bản hoặc không tồn tại.</summary>
    [HttpGet]
    public async Task<IActionResult> Detail(string slug)
    {
        var post = await _portalService.GetPublishedPostDetailAsync(slug);
        if (post == null)
        {
            return NotFound();
        }

        ViewData["Title"] = !string.IsNullOrWhiteSpace(post.MetaTitle)
            ? $"{post.MetaTitle} | Blog TimViecLam"
            : $"{post.Title} | Blog TimViecLam";
        ViewData["Description"] = !string.IsNullOrWhiteSpace(post.MetaDescription)
            ? post.MetaDescription
            : DisplayHelper.Truncate(post.Summary ?? post.Title, 155);
        ViewData["OgType"] = "article";

        return View(post);
    }
}
