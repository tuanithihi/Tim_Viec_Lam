namespace TimViecLam.Models.ViewModels;

/// <summary>
/// Tiêu chí tìm kiếm và lọc tin tuyển dụng công khai.
/// </summary>
public class JobFilterCriteria
{
    public string? Keyword { get; set; }

    public int? ProvinceId { get; set; }
    public string? ProvinceSlug { get; set; }

    public int? DistrictId { get; set; }
    public string? DistrictSlug { get; set; }

    public int? WardId { get; set; }
    public string? WardSlug { get; set; }

    public int? CategoryId { get; set; }
    public string? CategorySlug { get; set; }

    public int? JobTypeId { get; set; }
    public string? WorkMode { get; set; }
    public string? ExperienceLevel { get; set; }
    public string? EducationLevel { get; set; }

    /// <summary>Mức lương tối thiểu (quy đổi VND).</summary>
    public decimal? MinSalary { get; set; }

    /// <summary>Mức lương tối đa (quy đổi VND).</summary>
    public decimal? MaxSalary { get; set; }

    /// <summary>Có bao gồm tin lương thỏa thuận khi lọc khoảng lương hay không.</summary>
    public bool IncludeNegotiable { get; set; } = false;

    /// <summary>Danh sách mã kỹ năng cần lọc.</summary>
    public List<int>? SkillIds { get; set; } = new();

    /// <summary>Kiểu khớp kỹ năng: "all" (AND - khớp tất cả) hoặc "any" (OR - khớp ít nhất một).</summary>
    public string SkillMatch { get; set; } = "all";

    /// <summary>Lọc tin đăng trong N ngày gần đây.</summary>
    public int? PostedWithinDays { get; set; }

    /// <summary>Vĩ độ tâm tìm kiếm theo bán kính.</summary>
    public double? Lat { get; set; }

    /// <summary>Kinh độ tâm tìm kiếm theo bán kính.</summary>
    public double? Lng { get; set; }

    /// <summary>Bán kính tìm kiếm (km, từ 0.5 đến 100).</summary>
    public double? RadiusKm { get; set; }

    /// <summary>
    /// Kiểu sắp xếp: newest | salary_desc | salary_asc | nearest | relevance | deadline.
    /// </summary>
    public string? SortBy { get; set; } = "newest";

    /// <summary>
    /// Chế độ hiển thị: list | grid | map.
    /// </summary>
    public string? ViewMode { get; set; } = "list";

    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 12;
}

/// <summary>
/// Thẻ hiển thị tóm tắt một tin tuyển dụng trong danh sách tìm kiếm.
/// </summary>
public class JobCardViewModel
{
    public int JobId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;

    public int CompanyId { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public string CompanySlug { get; set; } = string.Empty;
    public string? CompanyLogo { get; set; }

    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string JobTypeName { get; set; } = string.Empty;

    public decimal? SalaryMin { get; set; }
    public decimal? SalaryMax { get; set; }
    public string SalaryUnit { get; set; } = "VND";
    public bool IsSalaryNegotiable { get; set; }
    public string FormattedSalary { get; set; } = string.Empty;

    public string WorkMode { get; set; } = "OnSite";
    public string ExperienceLevel { get; set; } = string.Empty;
    public string EducationLevel { get; set; } = string.Empty;

    public int? ProvinceId { get; set; }
    public string? ProvinceName { get; set; }
    public int? DistrictId { get; set; }
    public string? DistrictName { get; set; }
    public string? Address { get; set; }
    public string LocationDisplay { get; set; } = string.Empty;

    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? DistanceKm { get; set; }

    public bool IsFeatured { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime CreatedAt { get; set; }

    public List<string> Skills { get; set; } = new();
}

/// <summary>
/// Kết quả tìm kiếm việc làm kèm thông tin phân trang và danh mục bộ lọc đã cache.
/// </summary>
public class JobSearchResultViewModel
{
    public List<JobCardViewModel> Items { get; set; } = new();
    public int TotalItems { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 12;
    public int TotalPages => PageSize > 0 ? (int)Math.Ceiling(TotalItems / (double)PageSize) : 0;
    public bool HasPreviousPage => Page > 1;
    public bool HasNextPage => Page < TotalPages;

    public JobFilterCriteria Criteria { get; set; } = new();

    public List<GeoItemDto> AvailableProvinces { get; set; } = new();
    public List<GeoItemDto> AvailableDistricts { get; set; } = new();
    public List<GeoItemDto> AvailableWards { get; set; } = new();
    public List<JobCategoryViewModel> AvailableCategories { get; set; } = new();
    public List<JobTypeViewModel> AvailableJobTypes { get; set; } = new();
    public List<SkillViewModel> AvailableSkills { get; set; } = new();

    public string? SelectedProvinceName { get; set; }
    public string? SelectedDistrictName { get; set; }
    public string? SelectedWardName { get; set; }
}

/// <summary>
/// Chi tiết đầy đủ của một tin tuyển dụng công khai.
/// </summary>
public class JobDetailViewModel
{
    public int JobId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? Requirements { get; set; }

    public decimal? SalaryMin { get; set; }
    public decimal? SalaryMax { get; set; }
    public string SalaryUnit { get; set; } = "VND";
    public bool IsSalaryNegotiable { get; set; }
    public string FormattedSalary { get; set; } = string.Empty;

    public string ExperienceLevel { get; set; } = string.Empty;
    public string EducationLevel { get; set; } = string.Empty;
    public string WorkMode { get; set; } = "OnSite";
    public int Headcount { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public int ViewCount { get; set; }
    public bool IsFeatured { get; set; }

    public int CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string CategorySlug { get; set; } = string.Empty;

    public int JobTypeId { get; set; }
    public string JobTypeName { get; set; } = string.Empty;

    public int CompanyId { get; set; }
    public string CompanyName { get; set; } = string.Empty;
    public string CompanySlug { get; set; } = string.Empty;
    public string? CompanyLogo { get; set; }
    public string? CompanyWebsite { get; set; }
    public string CompanySize { get; set; } = string.Empty;
    public string? CompanyAddress { get; set; }
    public string? CompanyDescription { get; set; }

    public int? WorkplaceId { get; set; }
    public string? WorkplaceName { get; set; }
    public string? WorkplaceAddress { get; set; }
    public int? ProvinceId { get; set; }
    public string? ProvinceName { get; set; }
    public int? DistrictId { get; set; }
    public string? DistrictName { get; set; }
    public int? WardId { get; set; }
    public string? WardName { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    public List<SkillViewModel> Skills { get; set; } = new();
    public List<BenefitViewModel> Benefits { get; set; } = new();
    public List<JobImageDto> Images { get; set; } = new();
}

/// <summary>
/// Khung giới hạn bản đồ (Bounding Box) theo tọa độ Tây Nam - Đông Bắc.
/// </summary>
public class JobMapBounds
{
    public double SwLat { get; set; }
    public double SwLng { get; set; }
    public double NeLat { get; set; }
    public double NeLng { get; set; }
}

/// <summary>
/// Dữ liệu ghim gọn nhẹ hiển thị trên bản đồ tìm việc.
/// </summary>
public class JobMapPinDto
{
    public int JobId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string CompanyName { get; set; } = string.Empty;
    public string? CompanyLogo { get; set; }
    public string FormattedSalary { get; set; } = string.Empty;
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public string WorkplaceName { get; set; } = string.Empty;
    public string? Address { get; set; }
    public string WorkMode { get; set; } = string.Empty;
}

/// <summary>
/// Kết quả truy vấn ghim bản đồ (tối đa 500 ghim kèm cờ Truncated).
/// </summary>
public class JobMapPinsResult
{
    public List<JobMapPinDto> Pins { get; set; } = new();
    public int Count => Pins.Count;
    public bool Truncated { get; set; }
}

/// <summary>
/// Gợi ý tự động hoàn thành khi nhập từ khóa tìm kiếm việc làm.
/// </summary>
public class JobSuggestItemDto
{
    public string Text { get; set; } = string.Empty;
    public string Type { get; set; } = "job"; // "job" | "skill" | "company"
}
