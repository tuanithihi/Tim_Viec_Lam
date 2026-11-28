using Microsoft.AspNetCore.Mvc;
using TimViecLam.Models.ViewModels;
using TimViecLam.Services;

namespace TimViecLam.Controllers;

/// <summary>
/// API JSON phục vụ tìm kiếm việc làm, lấy ghim bản đồ và gợi ý tự động hoàn thành.
/// </summary>
[ApiController]
[Route("api/jobs")]
public class ApiJobsController : ControllerBase
{
    private readonly IJobSearchService _jobSearchService;

    public ApiJobsController(IJobSearchService jobSearchService)
    {
        _jobSearchService = jobSearchService;
    }

    /// <summary>
    /// Tìm kiếm danh sách việc làm theo tiêu chí lọc và phân trang.
    /// GET /api/jobs/search
    /// </summary>
    [HttpGet("search")]
    public async Task<IActionResult> Search([FromQuery] JobFilterCriteria criteria)
    {
        criteria ??= new JobFilterCriteria();

        var validationError = _jobSearchService.ValidateCriteria(criteria);
        if (!string.IsNullOrEmpty(validationError))
        {
            return BadRequest(new { message = validationError });
        }

        var result = await _jobSearchService.SearchJobsAsync(criteria, includeFilterOptions: false);

        return Ok(new
        {
            items = result.Items,
            totalItems = result.TotalItems,
            page = result.Page,
            pageSize = result.PageSize,
            totalPages = result.TotalPages,
            hasPreviousPage = result.HasPreviousPage,
            hasNextPage = result.HasNextPage
        });
    }

    /// <summary>
    /// Lấy danh sách ghim việc làm trong khung giới hạn bản đồ (tối đa 500 ghim).
    /// GET /api/jobs/map?swLat=...&amp;swLng=...&amp;neLat=...&amp;neLng=...
    /// </summary>
    [HttpGet("map")]
    public async Task<IActionResult> Map(
        [FromQuery] double? swLat,
        [FromQuery] double? swLng,
        [FromQuery] double? neLat,
        [FromQuery] double? neLng,
        [FromQuery] JobFilterCriteria criteria)
    {
        if (!swLat.HasValue || !swLng.HasValue || !neLat.HasValue || !neLng.HasValue)
        {
            return BadRequest(new { message = "Vui lòng truyền đầy đủ 4 tọa độ khung bản đồ: swLat, swLng, neLat, neLng." });
        }

        criteria ??= new JobFilterCriteria();
        var validationError = _jobSearchService.ValidateCriteria(criteria);
        if (!string.IsNullOrEmpty(validationError))
        {
            return BadRequest(new { message = validationError });
        }

        try
        {
            var bounds = new JobMapBounds
            {
                SwLat = swLat.Value,
                SwLng = swLng.Value,
                NeLat = neLat.Value,
                NeLng = neLng.Value
            };

            var pinsResult = await _jobSearchService.GetMapPinsAsync(criteria, bounds);
            return Ok(new
            {
                pins = pinsResult.Pins,
                count = pinsResult.Count,
                truncated = pinsResult.Truncated
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Gợi ý tự động hoàn thành từ khóa (việc làm, kỹ năng, công ty - tối đa 8 gợi ý).
    /// GET /api/jobs/suggest?prefix=...
    /// </summary>
    [HttpGet("suggest")]
    public async Task<IActionResult> Suggest([FromQuery] string? prefix, [FromQuery] string? q)
    {
        string? term = !string.IsNullOrWhiteSpace(prefix) ? prefix : q;
        var suggestions = await _jobSearchService.SuggestAsync(term);
        return Ok(new { suggestions });
    }
}
