using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TimViecLam.Models.ViewModels;
using TimViecLam.Services;

namespace TimViecLam.Controllers;

/// <summary>Controller trang chủ và các trang tĩnh, liên hệ công khai.</summary>
public class HomeController : Controller
{
    private readonly IPublicPortalService _portalService;
    private readonly ILogger<HomeController> _logger;

    /// <summary>Khởi tạo HomeController với dịch vụ cổng công khai và logger.</summary>
    public HomeController(IPublicPortalService portalService, ILogger<HomeController> logger)
    {
        _portalService = portalService;
        _logger = logger;
    }

    /// <summary>Trang chủ hiển thị tìm kiếm nhanh, lối tắt ngành nghề, việc làm và bài viết nổi bật.</summary>
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        ViewData["Title"] = "TimViecLam - Sàn Tìm Việc Làm Hàng Đầu Việt Nam";
        ViewData["Description"] = "Tìm kiếm việc làm nhanh chóng theo vị trí, địa điểm, mức lương. Hàng nghìn tin tuyển dụng từ các nhà tuyển dụng uy tín.";
        var vm = await _portalService.GetHomeDataAsync();
        return View(vm);
    }

    /// <summary>Hiển thị trang liên hệ và hỗ trợ.</summary>
    [HttpGet]
    public IActionResult Contact()
    {
        ViewData["Title"] = "Liên hệ & Hỗ trợ - TimViecLam";
        ViewData["Description"] = "Gửi thắc mắc, góp ý hoặc yêu cầu hỗ trợ tới đội ngũ vận hành sàn tuyển dụng TimViecLam.";
        return View(new ContactInputModel());
    }

    /// <summary>Xử lý gửi biểu mẫu liên hệ kèm kiểm tra honeypot và giới hạn tần suất (rate limit).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("contact-policy")]
    public async Task<IActionResult> Contact(ContactInputModel model)
    {
        ViewData["Title"] = "Liên hệ & Hỗ trợ - TimViecLam";
        ViewData["Description"] = "Gửi thắc mắc, góp ý hoặc yêu cầu hỗ trợ tới đội ngũ vận hành sàn tuyển dụng TimViecLam.";

        if (!string.IsNullOrWhiteSpace(model.WebsiteUrl))
        {
            _logger.LogWarning("Phát hiện gửi liên hệ qua honeypot từ IP.");
            ModelState.AddModelError(string.Empty, "Yêu cầu không hợp lệ.");
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View(model);
        }

        if (!ModelState.IsValid)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View(model);
        }

        var result = await _portalService.SaveContactAsync(model);
        if (!result.Success)
        {
            ModelState.AddModelError(string.Empty, result.Message);
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View(model);
        }

        TempData["Success"] = result.Message;
        return RedirectToAction(nameof(Contact));
    }

    /// <summary>Trang chính sách bảo mật.</summary>
    [HttpGet]
    public IActionResult Privacy()
    {
        ViewData["Title"] = "Chính sách bảo mật - TimViecLam";
        ViewData["Description"] = "Chính sách thu thập, sử dụng và bảo vệ thông tin cá nhân trên nền tảng TimViecLam.";
        return View();
    }

    /// <summary>Trang lỗi 500 - không lộ stack trace.</summary>
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        ViewData["Title"] = "Đã xảy ra lỗi - TimViecLam";
        ViewData["Description"] = "Hệ thống gặp sự cố tạm thời. Vui lòng thử lại sau.";
        return View(new ErrorViewModel
        {
            RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier
        });
    }

    /// <summary>Trang từ chối truy cập (403).</summary>
    [HttpGet]
    public IActionResult AccessDenied()
    {
        ViewData["Title"] = "Từ chối truy cập - TimViecLam";
        ViewData["Description"] = "Bạn không có quyền truy cập vào tài nguyên này.";
        Response.StatusCode = 403;
        return View();
    }

    /// <summary>Trang không tìm thấy (404) - dùng trong UseStatusCodePages.</summary>
    [HttpGet]
    public new IActionResult NotFound()
    {
        ViewData["Title"] = "Không tìm thấy trang - TimViecLam";
        ViewData["Description"] = "Trang bạn yêu cầu không tồn tại hoặc đã bị gỡ bỏ.";
        Response.StatusCode = 404;
        return View();
    }
}
