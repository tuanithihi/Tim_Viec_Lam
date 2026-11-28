using Microsoft.AspNetCore.Mvc;
using TimViecLam.Helpers;
using TimViecLam.Models.ViewModels;
using TimViecLam.Services;

namespace TimViecLam.Controllers;

/// <summary>
/// Controller hiển thị danh sách tìm kiếm việc làm công khai và trang chi tiết tin tuyển dụng.
/// </summary>
public class JobController : Controller
{
    private readonly IJobSearchService _jobSearchService;
    private readonly IPublicPortalService _portalService;

    public JobController(IJobSearchService jobSearchService, IPublicPortalService portalService)
    {
        _jobSearchService = jobSearchService;
        _portalService = portalService;
    }

    /// <summary>
    /// Trang danh sách việc làm công khai (/viec-lam, /viec-lam/{tinh}, /viec-lam/{tinh}/{quan}).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(string? tinh, string? quan, [FromQuery] JobFilterCriteria criteria)
    {
        criteria ??= new JobFilterCriteria();

        if (!string.IsNullOrWhiteSpace(tinh) && string.IsNullOrWhiteSpace(criteria.ProvinceSlug))
        {
            criteria.ProvinceSlug = tinh.Trim();
        }

        if (!string.IsNullOrWhiteSpace(quan) && string.IsNullOrWhiteSpace(criteria.DistrictSlug))
        {
            criteria.DistrictSlug = quan.Trim();
        }

        // Hỗ trợ tham số q ngắn gọn nếu điều hướng từ ô tìm kiếm nhanh
        if (string.IsNullOrWhiteSpace(criteria.Keyword) && Request.Query.TryGetValue("q", out var qVal))
        {
            criteria.Keyword = qVal.ToString();
        }

        var result = await _jobSearchService.SearchJobsAsync(criteria, includeFilterOptions: true);

        string titlePrefix = "Tìm việc làm";
        if (!string.IsNullOrWhiteSpace(criteria.Keyword))
        {
            titlePrefix = $"Việc làm {criteria.Keyword.Trim()}";
        }
        if (!string.IsNullOrWhiteSpace(result.SelectedDistrictName) && !string.IsNullOrWhiteSpace(result.SelectedProvinceName))
        {
            titlePrefix += $" tại {result.SelectedDistrictName}, {result.SelectedProvinceName}";
        }
        else if (!string.IsNullOrWhiteSpace(result.SelectedProvinceName))
        {
            titlePrefix += $" tại {result.SelectedProvinceName}";
        }

        ViewData["Title"] = $"{titlePrefix} - TimViecLam";
        ViewData["Description"] = $"Khám phá {result.TotalItems} tin tuyển dụng phù hợp theo vị trí, mức lương, địa điểm và kỹ năng tại TimViecLam.";
        ViewData["HeadingTitle"] = titlePrefix;

        return View(result);
    }

    /// <summary>
    /// Trang chi tiết tin tuyển dụng (/viec/{slug}-{id:int}).
    /// Chuyển hướng 301 nếu sai slug hoặc dùng đường dẫn cũ; 404 nếu tin chưa công khai; 200 + biểu ngữ + noindex nếu tin hết hạn.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Detail(int id, string slug)
    {
        var vm = await _portalService.GetPublicJobDetailPageAsync(id);
        if (vm == null)
        {
            return NotFound();
        }

        string canonicalUrl = $"/viec/{vm.Job.Slug}-{vm.Job.JobId}";
        bool isLegacyPath = HttpContext.Request.Path.StartsWithSegments("/viec-lam", StringComparison.OrdinalIgnoreCase);

        if (isLegacyPath || !string.Equals(slug, vm.Job.Slug, StringComparison.OrdinalIgnoreCase))
        {
            return RedirectPermanent(canonicalUrl);
        }

        await _portalService.TrackJobViewIfEligibleAsync(id, HttpContext);

        ViewData["Title"] = $"{vm.Job.Title} - {vm.Job.CompanyName} | TimViecLam";
        ViewData["Description"] = DisplayHelper.Truncate(
            $"Tuyển dụng {vm.Job.Title} tại {vm.Job.CompanyName} - Mức lương {vm.Job.FormattedSalary}. Ứng tuyển ngay tại TimViecLam.", 155);
        ViewData["OgType"] = "article";
        ViewData["NoIndex"] = vm.IsExpired;

        return View(vm);
    }
}
