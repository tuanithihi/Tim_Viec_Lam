using Microsoft.AspNetCore.Mvc;
using TimViecLam.Helpers;
using TimViecLam.Services;

namespace TimViecLam.Controllers;

/// <summary>
/// Controller hiển thị danh sách và hồ sơ công khai các công ty đã được phê duyệt.
/// </summary>
public class CompanyController : Controller
{
    private readonly IPublicPortalService _portalService;

    public CompanyController(IPublicPortalService portalService)
    {
        _portalService = portalService;
    }

    /// <summary>Trang danh sách công ty đang tuyển dụng (/cong-ty).</summary>
    [HttpGet]
    public async Task<IActionResult> Index(
        [FromQuery] string? keyword,
        [FromQuery] int? provinceId,
        [FromQuery] int page = 1)
    {
        var vm = await _portalService.GetPublicCompaniesAsync(keyword, provinceId, page);
        ViewData["Title"] = "Danh sách Công ty uy tín đang tuyển dụng - TimViecLam";
        ViewData["Description"] = "Khám phá thông tin doanh nghiệp, địa điểm văn phòng và các vị trí đang tuyển tại TimViecLam.";
        return View(vm);
    }

    /// <summary>Trang hồ sơ công khai của một công ty (/cong-ty/{slug}).</summary>
    [HttpGet]
    public async Task<IActionResult> Detail(string slug)
    {
        var (company, redirectToSlug) = await _portalService.GetPublicCompanyDetailAsync(slug);

        if (!string.IsNullOrEmpty(redirectToSlug))
        {
            return RedirectPermanent($"/cong-ty/{redirectToSlug}");
        }

        if (company == null)
        {
            return NotFound();
        }

        ViewData["Title"] = $"{company.Name} - Tuyển dụng & Thông tin công ty | TimViecLam";
        ViewData["Description"] = DisplayHelper.Truncate(
            $"Xem thông tin giới thiệu, địa điểm làm việc và {company.ActiveJobs.Count} việc làm đang tuyển tại {company.Name}.", 155);

        return View(company);
    }
}
