using TimViecLam.Models.ViewModels;

namespace TimViecLam.Services;

/// <summary>
/// Giao diện dịch vụ tìm kiếm việc làm công khai theo vị trí công việc, địa điểm, lương, bán kính, bản đồ và gợi ý.
/// </summary>
public interface IJobSearchService
{
    /// <summary>Tìm kiếm và lọc danh sách việc làm công khai kèm phân trang phía server.</summary>
    Task<JobSearchResultViewModel> SearchJobsAsync(JobFilterCriteria criteria, bool includeFilterOptions = true);

    /// <summary>Lấy danh sách ghim bản đồ trong vùng giới hạn (tối đa 500 ghim kèm cờ Truncated).</summary>
    Task<JobMapPinsResult> GetMapPinsAsync(JobFilterCriteria criteria, JobMapBounds bounds);

    /// <summary>Gợi ý tự động hoàn thành từ khóa tìm kiếm (tối đa 8 gợi ý, có cache ngắn hạn).</summary>
    Task<List<JobSuggestItemDto>> SuggestAsync(string? prefix);

    /// <summary>Lấy chi tiết một tin tuyển dụng đang hiển thị công khai.</summary>
    Task<JobDetailViewModel?> GetJobDetailAsync(int jobId, string? slug = null);

    /// <summary>Lấy danh sách các tin tuyển dụng tương tự đang hiển thị công khai (loại trừ chính tin đó).</summary>
    Task<List<JobCardViewModel>> GetSimilarJobsAsync(int jobId, int count = 6);

    /// <summary>Lấy danh sách việc làm nổi bật đang hiển thị công khai.</summary>
    Task<List<JobCardViewModel>> GetFeaturedJobsAsync(int count = 6);

    /// <summary>Lấy danh sách việc làm mới nhất đang hiển thị công khai.</summary>
    Task<List<JobCardViewModel>> GetRecentJobsAsync(int count = 6);

    /// <summary>Kiểm tra tính hợp lệ của bộ tiêu chí tìm kiếm (dùng cho API trả 400 BadRequest).</summary>
    string? ValidateCriteria(JobFilterCriteria criteria);
}
