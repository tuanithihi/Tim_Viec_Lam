using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using TimViecLam.Areas.Admin.Data;
using TimViecLam.Extensions;
using TimViecLam.Helpers;
using TimViecLam.Models;
using TimViecLam.Models.ViewModels;

namespace TimViecLam.Services;

/// <summary>
/// Cài đặt nghiệp vụ tìm kiếm việc làm công khai:
/// tìm theo vị trí công việc (không dấu, token, cụm ngoặc kép, xếp hạng relevance),
/// lọc địa điểm theo ID/Slug (có cache), lọc lương chồng lấp quy đổi USD,
/// tìm theo bán kính (bounding box + Haversine), ghim bản đồ (tối đa 500), và gợi ý tìm kiếm.
/// </summary>
public class JobSearchService : IJobSearchService
{
    private readonly DataContext _context;
    private readonly IGeoService _geoService;
    private readonly ICategoryService _categoryService;
    private readonly IMemoryCache _cache;
    private readonly decimal _usdToVnd;

    private const int MaxKeywordLength = 100;
    private const int MaxTokenCount = 8;
    private const int MaxPageSize = 50;
    private const int DefaultPageSize = 12;
    private const int MaxMapPins = 500;
    private const int MaxSuggestCount = 8;
    private const double EarthRadiusKm = 6371.0;

    private static readonly Regex QuotedTokenRegex = new("\"([^\"]+)\"|(\\S+)", RegexOptions.Compiled);

    public JobSearchService(
        DataContext context,
        IGeoService geoService,
        ICategoryService categoryService,
        IMemoryCache cache,
        IConfiguration configuration)
    {
        _context = context;
        _geoService = geoService;
        _categoryService = categoryService;
        _cache = cache;

        var configuredRate = configuration.GetValue<decimal?>("Search:UsdToVnd");
        _usdToVnd = configuredRate.HasValue && configuredRate.Value > 0 ? configuredRate.Value : 25000m;
    }

    public string? ValidateCriteria(JobFilterCriteria criteria)
    {
        if (criteria == null) return null;

        if (criteria.MinSalary.HasValue && criteria.MinSalary.Value < 0)
            return "Mức lương tối thiểu không được âm.";

        if (criteria.MaxSalary.HasValue && criteria.MaxSalary.Value < 0)
            return "Mức lương tối đa không được âm.";

        if (criteria.MinSalary.HasValue && criteria.MaxSalary.HasValue && criteria.MinSalary.Value > criteria.MaxSalary.Value)
            return "Mức lương tối thiểu không được lớn hơn mức lương tối đa.";

        if (criteria.PostedWithinDays.HasValue && (criteria.PostedWithinDays.Value < 1 || criteria.PostedWithinDays.Value > 365))
            return "Số ngày đăng tin phải nằm trong khoảng từ 1 đến 365 ngày.";

        bool hasGeoParam = criteria.Lat.HasValue || criteria.Lng.HasValue || criteria.RadiusKm.HasValue;
        if (hasGeoParam)
        {
            if (!criteria.Lat.HasValue || !criteria.Lng.HasValue)
                return "Cần cung cấp đầy đủ cả vĩ độ (Lat) và kinh độ (Lng) để tìm theo bán kính.";

            if (double.IsNaN(criteria.Lat.Value) || double.IsInfinity(criteria.Lat.Value) ||
                criteria.Lat.Value < -90.0 || criteria.Lat.Value > 90.0)
                return "Vĩ độ (Lat) phải nằm trong khoảng từ -90 đến 90.";

            if (double.IsNaN(criteria.Lng.Value) || double.IsInfinity(criteria.Lng.Value) ||
                criteria.Lng.Value < -180.0 || criteria.Lng.Value > 180.0)
                return "Kinh độ (Lng) phải nằm trong khoảng từ -180 đến 180.";

            if (criteria.RadiusKm.HasValue)
            {
                if (double.IsNaN(criteria.RadiusKm.Value) || double.IsInfinity(criteria.RadiusKm.Value) ||
                    criteria.RadiusKm.Value < 0.5 || criteria.RadiusKm.Value > 100.0)
                    return "Bán kính tìm kiếm (RadiusKm) phải nằm trong khoảng từ 0.5 đến 100 km.";
            }
        }

        if (string.Equals(criteria.SortBy, "nearest", StringComparison.OrdinalIgnoreCase) &&
            (!criteria.Lat.HasValue || !criteria.Lng.HasValue))
        {
            return "Sắp xếp theo khoảng cách gần nhất (nearest) yêu cầu tọa độ Lat và Lng.";
        }

        return null;
    }

    public async Task<JobSearchResultViewModel> SearchJobsAsync(JobFilterCriteria criteria, bool includeFilterOptions = true)
    {
        criteria ??= new JobFilterCriteria();

        // Chuẩn hóa phân trang an toàn (Page < 1 -> 1; PageSize 1..50)
        int page = criteria.Page < 1 ? 1 : criteria.Page;
        int pageSize = criteria.PageSize < 1 ? DefaultPageSize : Math.Min(criteria.PageSize, MaxPageSize);
        criteria.Page = page;
        criteria.PageSize = pageSize;

        // Xác định điều kiện bán kính
        bool isRadiusSearch = criteria.Lat.HasValue || criteria.Lng.HasValue || criteria.RadiusKm.HasValue;
        bool invalidGeoOrSalary = false;

        if (isRadiusSearch)
        {
            if (!criteria.Lat.HasValue || !criteria.Lng.HasValue ||
                double.IsNaN(criteria.Lat.Value) || double.IsInfinity(criteria.Lat.Value) ||
                double.IsNaN(criteria.Lng.Value) || double.IsInfinity(criteria.Lng.Value) ||
                criteria.Lat.Value < -90.0 || criteria.Lat.Value > 90.0 ||
                criteria.Lng.Value < -180.0 || criteria.Lng.Value > 180.0)
            {
                invalidGeoOrSalary = true;
            }

            if (criteria.RadiusKm.HasValue &&
                (double.IsNaN(criteria.RadiusKm.Value) || double.IsInfinity(criteria.RadiusKm.Value) ||
                 criteria.RadiusKm.Value < 0.5 || criteria.RadiusKm.Value > 100.0))
            {
                invalidGeoOrSalary = true;
            }
        }

        if (criteria.MinSalary.HasValue && criteria.MinSalary.Value < 0) invalidGeoOrSalary = true;
        if (criteria.MaxSalary.HasValue && criteria.MaxSalary.Value < 0) invalidGeoOrSalary = true;
        if (criteria.MinSalary.HasValue && criteria.MaxSalary.HasValue && criteria.MinSalary.Value > criteria.MaxSalary.Value)
            invalidGeoOrSalary = true;

        var filterResolution = await ResolveLocationAndCategorySlugsAsync(criteria);

        if (invalidGeoOrSalary || filterResolution.LocationNotFound)
        {
            return await BuildSearchResultAsync(
                new List<JobCardViewModel>(), 0, page, pageSize, criteria,
                filterResolution, includeFilterOptions);
        }

        // Parse token tìm kiếm
        var tokens = ParseKeywordTokens(criteria.Keyword);

        // Xây dựng truy vấn nền: BẮT BUỘC WhereVisibleToPublic()
        var query = BuildFilteredQuery(criteria, filterResolution, tokens);

        List<JobCardViewModel> items;
        int totalItems;

        if (isRadiusSearch)
        {
            double centerLat = criteria.Lat!.Value;
            double centerLng = criteria.Lng!.Value;
            double radiusKm = criteria.RadiusKm ?? 10.0;

            var result = await ExecuteRadiusSearchAsync(query, criteria, tokens, centerLat, centerLng, radiusKm, page, pageSize);
            items = result.Items;
            totalItems = result.TotalItems;
        }
        else
        {
            totalItems = await query.CountAsync();

            var orderedQuery = ApplySorting(query, criteria.SortBy, tokens);
            var rawItems = await orderedQuery
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(MapToJobCardSelector())
                .ToListAsync();

            items = rawItems.Select(FinalizeJobCard).ToList();
        }

        return await BuildSearchResultAsync(items, totalItems, page, pageSize, criteria, filterResolution, includeFilterOptions);
    }

    public async Task<JobMapPinsResult> GetMapPinsAsync(JobFilterCriteria criteria, JobMapBounds bounds)
    {
        if (bounds == null)
            throw new ArgumentException("Thiếu thông tin vùng giới hạn bản đồ.");

        if (double.IsNaN(bounds.SwLat) || double.IsInfinity(bounds.SwLat) || bounds.SwLat < -90 || bounds.SwLat > 90 ||
            double.IsNaN(bounds.NeLat) || double.IsInfinity(bounds.NeLat) || bounds.NeLat < -90 || bounds.NeLat > 90 ||
            double.IsNaN(bounds.SwLng) || double.IsInfinity(bounds.SwLng) || bounds.SwLng < -180 || bounds.SwLng > 180 ||
            double.IsNaN(bounds.NeLng) || double.IsInfinity(bounds.NeLng) || bounds.NeLng > 180)
        {
            throw new ArgumentException("Tọa độ khung bản đồ nằm ngoài phạm vi hợp lệ.");
        }

        if (bounds.SwLat > bounds.NeLat || bounds.SwLng > bounds.NeLng)
        {
            throw new ArgumentException("Khung giới hạn bản đồ không hợp lệ: tọa độ Tây Nam (Sw) phải nhỏ hơn hoặc bằng Đông Bắc (Ne).");
        }

        criteria ??= new JobFilterCriteria();
        var filterResolution = await ResolveLocationAndCategorySlugsAsync(criteria);
        if (filterResolution.LocationNotFound)
        {
            return new JobMapPinsResult { Pins = new List<JobMapPinDto>(), Truncated = false };
        }

        var tokens = ParseKeywordTokens(criteria.Keyword);
        var query = BuildFilteredQuery(criteria, filterResolution, tokens);

        // Chỉ lấy tin có địa điểm tọa độ cụ thể nằm trong bounds (loại tin từ xa / thiếu tọa độ)
        query = query.Where(j =>
            j.WorkMode != "Remote" &&
            j.Workplace != null &&
            j.Workplace.Latitude.HasValue &&
            j.Workplace.Longitude.HasValue &&
            j.Workplace.Latitude.Value >= bounds.SwLat &&
            j.Workplace.Latitude.Value <= bounds.NeLat &&
            j.Workplace.Longitude.Value >= bounds.SwLng &&
            j.Workplace.Longitude.Value <= bounds.NeLng);

        var rawPins = await query
            .OrderByDescending(j => j.IsFeatured)
            .ThenByDescending(j => j.PublishedAt ?? j.CreatedAt)
            .ThenBy(j => j.JobId)
            .Select(j => new
            {
                j.JobId,
                j.Title,
                j.Slug,
                CompanyName = j.Company != null ? j.Company.Name : string.Empty,
                CompanyLogo = j.Company != null ? j.Company.Logo : null,
                j.SalaryMin,
                j.SalaryMax,
                j.SalaryUnit,
                j.IsSalaryNegotiable,
                Latitude = j.Workplace!.Latitude!.Value,
                Longitude = j.Workplace!.Longitude!.Value,
                WorkplaceName = j.Workplace.Name,
                j.Workplace.Address,
                j.WorkMode
            })
            .Take(MaxMapPins + 1)
            .ToListAsync();

        bool truncated = rawPins.Count > MaxMapPins;
        var pins = rawPins
            .Take(MaxMapPins)
            .Select(p => new JobMapPinDto
            {
                JobId = p.JobId,
                Title = p.Title,
                Slug = p.Slug,
                CompanyName = p.CompanyName,
                CompanyLogo = p.CompanyLogo,
                FormattedSalary = DisplayHelper.FormatSalary(p.SalaryMin, p.SalaryMax, p.SalaryUnit, p.IsSalaryNegotiable),
                Latitude = p.Latitude,
                Longitude = p.Longitude,
                WorkplaceName = p.WorkplaceName,
                Address = p.Address,
                WorkMode = p.WorkMode
            })
            .ToList();

        return new JobMapPinsResult
        {
            Pins = pins,
            Truncated = truncated
        };
    }

    public async Task<List<JobSuggestItemDto>> SuggestAsync(string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
            return new List<JobSuggestItemDto>();

        string trimmed = prefix.Length > MaxKeywordLength ? prefix[..MaxKeywordLength] : prefix;
        string normalized = SearchTextBuilder.Build(trimmed);
        if (string.IsNullOrEmpty(normalized))
            return new List<JobSuggestItemDto>();

        string cacheKey = $"JobSearch_Suggest_{normalized}";
        if (_cache.TryGetValue(cacheKey, out List<JobSuggestItemDto>? cached) && cached != null)
        {
            return cached;
        }

        var variants = GetTokenVariants(normalized);
        var slugVariants = variants.Select(v => v.Replace(' ', '-')).ToList();

        // 1. Gợi ý tiêu đề việc làm đang hiển thị công khai
        var jobQuery = _context.Jobs
            .AsNoTracking()
            .WhereVisibleToPublic();

        jobQuery = ApplyVariantFilter(jobQuery, variants, slugVariants);

        var jobTitles = await jobQuery
            .OrderByDescending(j => j.IsFeatured)
            .ThenByDescending(j => j.ViewCount)
            .ThenBy(j => j.JobId)
            .Select(j => j.Title)
            .Distinct()
            .Take(5)
            .ToListAsync();

        // 2. Gợi ý kỹ năng đang kích hoạt
        var allActiveSkills = await _categoryService.GetActiveSkillsAsync();
        var matchedSkills = allActiveSkills
            .Where(s =>
            {
                string normName = SearchTextBuilder.Build(s.Name);
                return variants.Any(v => normName.Contains(v, StringComparison.OrdinalIgnoreCase) ||
                                         s.Slug.Contains(v.Replace(' ', '-'), StringComparison.OrdinalIgnoreCase));
            })
            .Take(3)
            .Select(s => s.Name)
            .ToList();

        // 3. Gợi ý công ty đã duyệt
        string compV0 = variants[0];
        string compV1 = variants.Count > 1 ? variants[1] : compV0;
        string compSv0 = slugVariants[0];
        string compSv1 = slugVariants.Count > 1 ? slugVariants[1] : compSv0;

        var matchedCompanies = await _context.Companies
            .AsNoTracking()
            .Where(c => c.Status == "Approved" &&
                        (c.Name.ToLower().Contains(compV0) || c.Name.ToLower().Contains(compV1) ||
                         c.Slug.Contains(compSv0) || c.Slug.Contains(compSv1)))
            .OrderBy(c => c.Name)
            .Select(c => c.Name)
            .Take(2)
            .ToListAsync();

        var suggestions = new List<JobSuggestItemDto>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddItems(IEnumerable<string> texts, string type)
        {
            foreach (var t in texts)
            {
                if (suggestions.Count >= MaxSuggestCount) break;
                if (!string.IsNullOrWhiteSpace(t) && seen.Add(t.Trim()))
                {
                    suggestions.Add(new JobSuggestItemDto { Text = t.Trim(), Type = type });
                }
            }
        }

        AddItems(jobTitles, "job");
        AddItems(matchedSkills, "skill");
        AddItems(matchedCompanies, "company");

        _cache.Set(cacheKey, suggestions, TimeSpan.FromMinutes(2));
        return suggestions;
    }

    public async Task<JobDetailViewModel?> GetJobDetailAsync(int jobId, string? slug = null)
    {
        if (jobId <= 0) return null;

        var job = await _context.Jobs
            .AsNoTracking()
            .WhereVisibleToPublic()
            .Where(j => j.JobId == jobId)
            .Select(j => new JobDetailViewModel
            {
                JobId = j.JobId,
                Title = j.Title,
                Slug = j.Slug,
                Description = j.Description,
                Requirements = j.Requirements,
                SalaryMin = j.SalaryMin,
                SalaryMax = j.SalaryMax,
                SalaryUnit = j.SalaryUnit,
                IsSalaryNegotiable = j.IsSalaryNegotiable,
                ExperienceLevel = j.ExperienceLevel,
                EducationLevel = j.EducationLevel,
                WorkMode = j.WorkMode,
                Headcount = j.Headcount,
                ExpiresAt = j.ExpiresAt,
                PublishedAt = j.PublishedAt,
                CreatedAt = j.CreatedAt,
                ViewCount = j.ViewCount,
                IsFeatured = j.IsFeatured,
                CategoryId = j.CategoryId,
                CategoryName = j.Category != null ? j.Category.Name : string.Empty,
                CategorySlug = j.Category != null ? j.Category.Slug : string.Empty,
                JobTypeId = j.JobTypeId,
                JobTypeName = j.JobType != null ? j.JobType.Name : string.Empty,
                CompanyId = j.CompanyId,
                CompanyName = j.Company != null ? j.Company.Name : string.Empty,
                CompanySlug = j.Company != null ? j.Company.Slug : string.Empty,
                CompanyLogo = j.Company != null ? j.Company.Logo : null,
                CompanyWebsite = j.Company != null ? j.Company.Website : null,
                CompanySize = j.Company != null ? j.Company.CompanySize : string.Empty,
                CompanyAddress = j.Company != null ? j.Company.Address : null,
                CompanyDescription = j.Company != null ? j.Company.Description : null,
                WorkplaceId = j.WorkplaceId,
                WorkplaceName = j.Workplace != null ? j.Workplace.Name : null,
                WorkplaceAddress = j.Workplace != null ? j.Workplace.Address : null,
                ProvinceId = j.Workplace != null ? j.Workplace.ProvinceId : null,
                ProvinceName = j.Workplace != null && j.Workplace.Province != null ? j.Workplace.Province.Name : null,
                DistrictId = j.Workplace != null ? j.Workplace.DistrictId : null,
                DistrictName = j.Workplace != null && j.Workplace.District != null ? j.Workplace.District.Name : null,
                WardId = j.Workplace != null ? j.Workplace.WardId : null,
                WardName = j.Workplace != null && j.Workplace.Ward != null ? j.Workplace.Ward.Name : null,
                Latitude = j.Workplace != null ? j.Workplace.Latitude : null,
                Longitude = j.Workplace != null ? j.Workplace.Longitude : null,
                Skills = j.JobSkills
                    .Where(js => js.Skill != null)
                    .Select(js => new SkillViewModel
                    {
                        SkillId = js.SkillId,
                        Name = js.Skill!.Name,
                        Slug = js.Skill.Slug
                    })
                    .ToList(),
                Benefits = j.JobBenefits
                    .Where(jb => jb.Benefit != null)
                    .Select(jb => new BenefitViewModel
                    {
                        BenefitId = jb.BenefitId,
                        Name = jb.Benefit!.Name,
                        Slug = jb.Benefit.Slug,
                        Icon = jb.Benefit.Icon
                    })
                    .ToList(),
                Images = j.JobImages
                    .OrderBy(ji => ji.SortOrder)
                    .ThenBy(ji => ji.JobImageId)
                    .Select(ji => new JobImageDto
                    {
                        JobImageId = ji.JobImageId,
                        ImagePath = ji.ImagePath,
                        ThumbnailPath = ji.ThumbnailPath,
                        Caption = ji.Caption,
                        SortOrder = ji.SortOrder
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync();

        if (job == null) return null;

        if (!string.IsNullOrWhiteSpace(slug) &&
            !string.Equals(job.Slug, slug.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        job.FormattedSalary = DisplayHelper.FormatSalary(job.SalaryMin, job.SalaryMax, job.SalaryUnit, job.IsSalaryNegotiable);
        return job;
    }

    public async Task<List<JobCardViewModel>> GetSimilarJobsAsync(int jobId, int count = 6)
    {
        if (jobId <= 0) return new List<JobCardViewModel>();
        int take = Math.Clamp(count, 1, 20);

        var origin = await _context.Jobs
            .AsNoTracking()
            .Where(j => j.JobId == jobId)
            .Select(j => new
            {
                j.CategoryId,
                ProvinceId = j.Workplace != null ? (int?)j.Workplace.ProvinceId : null
            })
            .FirstOrDefaultAsync();

        if (origin == null) return new List<JobCardViewModel>();

        int targetCatId = origin.CategoryId;
        int? targetProvId = origin.ProvinceId;

        var rawItems = await _context.Jobs
            .AsNoTracking()
            .WhereVisibleToPublic()
            .Where(j => j.JobId != jobId)
            .OrderByDescending(j => j.CategoryId == targetCatId ? 1 : 0)
            .ThenByDescending(j => targetProvId.HasValue && j.Workplace != null && j.Workplace.ProvinceId == targetProvId.Value ? 1 : 0)
            .ThenByDescending(j => j.PublishedAt ?? j.CreatedAt)
            .ThenBy(j => j.JobId)
            .Take(take)
            .Select(MapToJobCardSelector())
            .ToListAsync();

        return rawItems.Select(FinalizeJobCard).ToList();
    }

    public async Task<List<JobCardViewModel>> GetFeaturedJobsAsync(int count = 6)
    {
        int take = Math.Clamp(count, 1, 50);

        var rawItems = await _context.Jobs
            .AsNoTracking()
            .WhereVisibleToPublic()
            .OrderByDescending(j => j.IsFeatured)
            .ThenByDescending(j => j.PublishedAt ?? j.CreatedAt)
            .ThenBy(j => j.JobId)
            .Take(take)
            .Select(MapToJobCardSelector())
            .ToListAsync();

        return rawItems.Select(FinalizeJobCard).ToList();
    }

    public async Task<List<JobCardViewModel>> GetRecentJobsAsync(int count = 6)
    {
        int take = Math.Clamp(count, 1, 50);

        var rawItems = await _context.Jobs
            .AsNoTracking()
            .WhereVisibleToPublic()
            .OrderByDescending(j => j.PublishedAt ?? j.CreatedAt)
            .ThenBy(j => j.JobId)
            .Take(take)
            .Select(MapToJobCardSelector())
            .ToListAsync();

        return rawItems.Select(FinalizeJobCard).ToList();
    }

    // ═══════════════════════════════════════════════════════════════
    //  PRIVATE HELPERS — LỌC, PHÂN TÍCH TỪ KHÓA, BÁN KÍNH, RELEVANCE
    // ═══════════════════════════════════════════════════════════════

    private sealed class ResolvedLocations
    {
        public int? ProvinceId { get; set; }
        public string? ProvinceName { get; set; }
        public int? DistrictId { get; set; }
        public string? DistrictName { get; set; }
        public int? WardId { get; set; }
        public string? WardName { get; set; }
        public int? CategoryId { get; set; }
        public bool LocationNotFound { get; set; }
    }

    private sealed record KeywordToken(
        string Normalized,
        string RawLower,
        List<string> Variants,
        List<string> SlugVariants);

    private async Task<ResolvedLocations> ResolveLocationAndCategorySlugsAsync(JobFilterCriteria criteria)
    {
        var res = new ResolvedLocations
        {
            ProvinceId = criteria.ProvinceId > 0 ? criteria.ProvinceId : null,
            DistrictId = criteria.DistrictId > 0 ? criteria.DistrictId : null,
            WardId = criteria.WardId > 0 ? criteria.WardId : null,
            CategoryId = criteria.CategoryId > 0 ? criteria.CategoryId : null
        };

        // Resolve Tỉnh/Thành theo Slug từ cache
        if (res.ProvinceId.HasValue)
        {
            var prov = await _geoService.GetProvinceByIdAsync(res.ProvinceId.Value);
            res.ProvinceName = prov?.Name;
        }
        else if (!string.IsNullOrWhiteSpace(criteria.ProvinceSlug))
        {
            var prov = await _geoService.GetProvinceBySlugAsync(criteria.ProvinceSlug);
            if (prov == null)
            {
                res.LocationNotFound = true;
                return res;
            }
            res.ProvinceId = prov.Id;
            res.ProvinceName = prov.Name;
            criteria.ProvinceId = prov.Id;
        }

        // Resolve Quận/Huyện theo Slug (từ cache, không tải toàn bảng)
        if (!res.DistrictId.HasValue && !string.IsNullOrWhiteSpace(criteria.DistrictSlug))
        {
            var dist = await _geoService.GetDistrictBySlugAsync(criteria.DistrictSlug, res.ProvinceId);
            if (dist == null)
            {
                res.LocationNotFound = true;
                return res;
            }
            res.DistrictId = dist.Id;
            res.DistrictName = dist.Name;
            criteria.DistrictId = dist.Id;
        }

        // Resolve Phường/Xã theo Slug (từ cache, không tải toàn bảng)
        if (!res.WardId.HasValue && !string.IsNullOrWhiteSpace(criteria.WardSlug))
        {
            var ward = await _geoService.GetWardBySlugAsync(criteria.WardSlug, res.DistrictId);
            if (ward == null)
            {
                res.LocationNotFound = true;
                return res;
            }
            res.WardId = ward.Id;
            res.WardName = ward.Name;
            criteria.WardId = ward.Id;
        }

        // Resolve Ngành nghề theo Slug từ cache
        if (!res.CategoryId.HasValue && !string.IsNullOrWhiteSpace(criteria.CategorySlug))
        {
            string catSlug = criteria.CategorySlug.Trim().ToLowerInvariant();
            var cats = await _categoryService.GetActiveCategoriesAsync();
            var matchedCat = cats.FirstOrDefault(c => string.Equals(c.Slug, catSlug, StringComparison.OrdinalIgnoreCase));
            if (matchedCat == null)
            {
                res.LocationNotFound = true;
                return res;
            }
            res.CategoryId = matchedCat.CategoryId;
            criteria.CategoryId = matchedCat.CategoryId;
        }

        return res;
    }

    private IQueryable<tblJob> BuildFilteredQuery(
        JobFilterCriteria criteria,
        ResolvedLocations resolved,
        List<KeywordToken> tokens)
    {
        var query = _context.Jobs
            .AsNoTracking()
            .WhereVisibleToPublic();

        // 1. Địa điểm
        if (resolved.ProvinceId.HasValue)
        {
            int pid = resolved.ProvinceId.Value;
            query = query.Where(j => j.Workplace != null && j.Workplace.ProvinceId == pid);
        }

        if (resolved.DistrictId.HasValue)
        {
            int did = resolved.DistrictId.Value;
            query = query.Where(j => j.Workplace != null && j.Workplace.DistrictId == did);
        }

        if (resolved.WardId.HasValue)
        {
            int wid = resolved.WardId.Value;
            query = query.Where(j => j.Workplace != null && j.Workplace.WardId == wid);
        }

        // 2. Ngành nghề & Hình thức & Thuộc tính
        if (resolved.CategoryId.HasValue)
        {
            int cid = resolved.CategoryId.Value;
            query = query.Where(j => j.CategoryId == cid);
        }

        if (criteria.JobTypeId.HasValue && criteria.JobTypeId.Value > 0)
        {
            int jtid = criteria.JobTypeId.Value;
            query = query.Where(j => j.JobTypeId == jtid);
        }

        if (!string.IsNullOrWhiteSpace(criteria.WorkMode))
        {
            string wm = criteria.WorkMode.Trim();
            query = query.Where(j => j.WorkMode == wm);
        }

        if (!string.IsNullOrWhiteSpace(criteria.ExperienceLevel))
        {
            string exp = criteria.ExperienceLevel.Trim();
            query = query.Where(j => j.ExperienceLevel == exp);
        }

        if (!string.IsNullOrWhiteSpace(criteria.EducationLevel))
        {
            string edu = criteria.EducationLevel.Trim();
            query = query.Where(j => j.EducationLevel == edu);
        }

        // 3. Thời gian đăng tin
        if (criteria.PostedWithinDays.HasValue && criteria.PostedWithinDays.Value > 0)
        {
            var cutoff = DateTime.Now.AddDays(-criteria.PostedWithinDays.Value);
            query = query.Where(j => (j.PublishedAt ?? j.CreatedAt) >= cutoff);
        }

        // 4. Kỹ năng (AND / OR)
        var skillIds = criteria.SkillIds?
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        if (skillIds != null && skillIds.Count > 0)
        {
            bool isOrMatch = string.Equals(criteria.SkillMatch, "any", StringComparison.OrdinalIgnoreCase)
                          || string.Equals(criteria.SkillMatch, "or", StringComparison.OrdinalIgnoreCase);

            if (isOrMatch)
            {
                query = query.Where(j => j.JobSkills.Any(js => skillIds.Contains(js.SkillId)));
            }
            else
            {
                foreach (var skId in skillIds)
                {
                    int targetSkId = skId;
                    query = query.Where(j => j.JobSkills.Any(js => js.SkillId == targetSkId));
                }
            }
        }

        // 5. Lọc khoảng lương chồng lấp (quy đổi USD -> VND)
        if (criteria.MinSalary.HasValue || criteria.MaxSalary.HasValue)
        {
            decimal? reqMin = criteria.MinSalary;
            decimal? reqMax = criteria.MaxSalary;
            decimal rate = _usdToVnd;
            bool includeNeg = criteria.IncludeNegotiable;

            query = query.Where(j =>
                (j.IsSalaryNegotiable || (!j.SalaryMin.HasValue && !j.SalaryMax.HasValue))
                    ? includeNeg
                    : (
                        (!reqMin.HasValue || !j.SalaryMax.HasValue ||
                            (j.SalaryUnit == "USD" ? j.SalaryMax.Value * rate : j.SalaryMax.Value) >= reqMin.Value)
                        &&
                        (!reqMax.HasValue || !j.SalaryMin.HasValue ||
                            (j.SalaryUnit == "USD" ? j.SalaryMin.Value * rate : j.SalaryMin.Value) <= reqMax.Value)
                      )
            );
        }

        // 6. Tìm theo từ khóa (AND mọi token)
        foreach (var token in tokens)
        {
            query = ApplySingleTokenFilter(query, token);
        }

        return query;
    }

    private static List<KeywordToken> ParseKeywordTokens(string? keyword)
    {
        var result = new List<KeywordToken>();
        if (string.IsNullOrWhiteSpace(keyword)) return result;

        string trimmed = keyword.Trim();
        if (trimmed.Length > MaxKeywordLength)
        {
            trimmed = trimmed[..MaxKeywordLength];
        }

        var matches = QuotedTokenRegex.Matches(trimmed);
        foreach (Match m in matches)
        {
            if (result.Count >= MaxTokenCount) break;

            string rawPart = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            string norm = SearchTextBuilder.Build(rawPart);
            if (string.IsNullOrWhiteSpace(norm)) continue;

            var variants = GetTokenVariants(norm);
            var slugVariants = variants
                .Select(v => v.Replace(' ', '-'))
                .Where(v => !string.IsNullOrEmpty(v))
                .Distinct()
                .ToList();

            result.Add(new KeywordToken(norm, rawPart.Trim().ToLowerInvariant(), variants, slugVariants));
        }

        return result;
    }

    private static List<string> GetTokenVariants(string normalizedToken)
    {
        var list = new List<string> { normalizedToken };

        if (normalizedToken == "dotnet")
        {
            list.Add(".net");
        }
        else if (normalizedToken == ".net")
        {
            list.Add("dotnet");
        }
        else if (normalizedToken == "csharp")
        {
            list.Add("c#");
        }
        else if (normalizedToken == "c#")
        {
            list.Add("csharp");
        }

        return list;
    }

    private static IQueryable<tblJob> ApplyVariantFilter(
        IQueryable<tblJob> query,
        List<string> variants,
        List<string> slugVariants)
    {
        if (variants.Count == 1)
        {
            string v = variants[0];
            string sv = slugVariants[0];
            return query.Where(j =>
                j.SearchText.Contains(v) ||
                j.Slug.Contains(sv) ||
                j.Description.ToLower().Contains(v) ||
                j.JobSkills.Any(js => js.Skill != null && (js.Skill.Name.ToLower().Contains(v) || js.Skill.Slug.Contains(sv))));
        }

        string v0 = variants[0];
        string v1 = variants[1];
        string sv0 = slugVariants[0];
        string sv1 = slugVariants[1];
        return query.Where(j =>
            j.SearchText.Contains(v0) || j.SearchText.Contains(v1) ||
            j.Slug.Contains(sv0) || j.Slug.Contains(sv1) ||
            j.Description.ToLower().Contains(v0) || j.Description.ToLower().Contains(v1) ||
            j.JobSkills.Any(js => js.Skill != null &&
                (js.Skill.Name.ToLower().Contains(v0) || js.Skill.Name.ToLower().Contains(v1) ||
                 js.Skill.Slug.Contains(sv0) || js.Skill.Slug.Contains(sv1))));
    }

    private static IQueryable<tblJob> ApplySingleTokenFilter(IQueryable<tblJob> query, KeywordToken token)
    {
        if (token.Variants.Count == 1)
        {
            string v = token.Variants[0];
            string raw = token.RawLower;
            string sv = token.SlugVariants[0];

            return query.Where(j =>
                j.SearchText.Contains(v) ||
                j.Slug.Contains(sv) ||
                j.Title.ToLower().Contains(raw) ||
                j.Description.ToLower().Contains(raw) ||
                j.Description.ToLower().Contains(v) ||
                (j.Company != null && (j.Company.Name.ToLower().Contains(raw) || j.Company.Slug.Contains(sv))) ||
                j.JobSkills.Any(js => js.Skill != null &&
                    (js.Skill.Name.ToLower().Contains(raw) || js.Skill.Name.ToLower().Contains(v) || js.Skill.Slug.Contains(sv))));
        }

        string v0 = token.Variants[0];
        string v1 = token.Variants[1];
        string raw0 = token.RawLower;
        string sv0 = token.SlugVariants[0];
        string sv1 = token.SlugVariants[1];

        return query.Where(j =>
            j.SearchText.Contains(v0) || j.SearchText.Contains(v1) ||
            j.Slug.Contains(sv0) || j.Slug.Contains(sv1) ||
            j.Title.ToLower().Contains(raw0) ||
            j.Description.ToLower().Contains(raw0) || j.Description.ToLower().Contains(v0) || j.Description.ToLower().Contains(v1) ||
            (j.Company != null && (j.Company.Name.ToLower().Contains(raw0) || j.Company.Slug.Contains(sv0) || j.Company.Slug.Contains(sv1))) ||
            j.JobSkills.Any(js => js.Skill != null &&
                (js.Skill.Name.ToLower().Contains(v0) || js.Skill.Name.ToLower().Contains(v1) ||
                 js.Skill.Slug.Contains(sv0) || js.Skill.Slug.Contains(sv1))));
    }

    private IOrderedQueryable<tblJob> ApplySorting(IQueryable<tblJob> query, string? sortBy, List<KeywordToken> tokens)
    {
        decimal rate = _usdToVnd;
        string sort = (sortBy ?? "newest").Trim().ToLowerInvariant();

        if (sort == "relevance" && tokens.Count > 0)
        {
            var scoreExpr = BuildRelevanceScoreExpression(tokens);
            return query
                .OrderByDescending(scoreExpr)
                .ThenByDescending(j => j.IsFeatured)
                .ThenByDescending(j => j.PublishedAt ?? j.CreatedAt)
                .ThenBy(j => j.JobId);
        }

        return sort switch
        {
            "salary_desc" => query
                .OrderByDescending(j => j.IsSalaryNegotiable ? -1m : (j.SalaryMax ?? j.SalaryMin ?? 0m) * (j.SalaryUnit == "USD" ? rate : 1m))
                .ThenByDescending(j => j.PublishedAt ?? j.CreatedAt)
                .ThenBy(j => j.JobId),

            "salary_asc" => query
                .OrderBy(j => j.IsSalaryNegotiable || (!j.SalaryMin.HasValue && !j.SalaryMax.HasValue) ? 1 : 0)
                .ThenBy(j => (j.SalaryMin ?? j.SalaryMax ?? 0m) * (j.SalaryUnit == "USD" ? rate : 1m))
                .ThenBy(j => j.JobId),

            "deadline" => query
                .OrderBy(j => j.ExpiresAt)
                .ThenBy(j => j.JobId),

            _ => query
                .OrderByDescending(j => j.IsFeatured)
                .ThenByDescending(j => j.PublishedAt ?? j.CreatedAt)
                .ThenBy(j => j.JobId)
        };
    }

    private static Expression<Func<tblJob, int>> BuildRelevanceScoreExpression(List<KeywordToken> tokens)
    {
        var param = Expression.Parameter(typeof(tblJob), "j");
        Expression totalScore = Expression.Constant(0);

        foreach (var token in tokens)
        {
            string v0 = token.Variants[0];
            string v1 = token.Variants.Count > 1 ? token.Variants[1] : v0;
            string raw = token.RawLower;
            string sv0 = token.SlugVariants[0];
            string sv1 = token.SlugVariants.Count > 1 ? token.SlugVariants[1] : sv0;

            Expression<Func<tblJob, int>> tokenScoreExpr = j =>
                ((j.Title.ToLower().Contains(raw) || j.Title.ToLower().Contains(v0) || j.Title.ToLower().Contains(v1) ||
                  j.Slug.Contains(sv0) || j.Slug.Contains(sv1)) ? 40 : 0)
                +
                (j.JobSkills.Any(js => js.Skill != null &&
                    (js.Skill.Name.ToLower().Contains(raw) || js.Skill.Name.ToLower().Contains(v0) || js.Skill.Name.ToLower().Contains(v1) ||
                     js.Skill.Slug.Contains(sv0) || js.Skill.Slug.Contains(sv1))) ? 25 : 0)
                +
                (j.Company != null &&
                    (j.Company.Name.ToLower().Contains(raw) || j.Company.Name.ToLower().Contains(v0) ||
                     j.Company.Slug.Contains(sv0) || j.Company.Slug.Contains(sv1)) ? 15 : 0)
                +
                ((j.Description.ToLower().Contains(raw) || j.Description.ToLower().Contains(v0) || j.Description.ToLower().Contains(v1) ||
                  (j.Requirements != null && (j.Requirements.ToLower().Contains(raw) || j.Requirements.ToLower().Contains(v0)))) ? 5 : 0);

            var invoked = new ParameterReplacer(tokenScoreExpr.Parameters[0], param).Visit(tokenScoreExpr.Body)!;
            totalScore = Expression.Add(totalScore, invoked);
        }

        return Expression.Lambda<Func<tblJob, int>>(totalScore, param);
    }

    private sealed class ParameterReplacer : ExpressionVisitor
    {
        private readonly ParameterExpression _source;
        private readonly ParameterExpression _target;

        public ParameterReplacer(ParameterExpression source, ParameterExpression target)
        {
            _source = source;
            _target = target;
        }

        protected override Expression VisitParameter(ParameterExpression node)
            => node == _source ? _target : base.VisitParameter(node);
    }

    private async Task<(List<JobCardViewModel> Items, int TotalItems)> ExecuteRadiusSearchAsync(
        IQueryable<tblJob> baseQuery,
        JobFilterCriteria criteria,
        List<KeywordToken> tokens,
        double centerLat,
        double centerLng,
        double radiusKm,
        int page,
        int pageSize)
    {
        // Loại bỏ tin từ xa / không có tọa độ
        var geoQuery = baseQuery.Where(j =>
            j.WorkMode != "Remote" &&
            j.Workplace != null &&
            j.Workplace.Latitude.HasValue &&
            j.Workplace.Longitude.HasValue);

        // Lọc thô bằng hộp bao (Bounding Box) trong SQL (dùng 110.5 km/độ để không bỏ sót điểm sát biên)
        double latDelta = radiusKm / 110.5;
        double cosLat = Math.Max(0.01, Math.Cos(centerLat * Math.PI / 180.0));
        double lngDelta = radiusKm / (110.5 * cosLat);

        double minLat = centerLat - latDelta;
        double maxLat = centerLat + latDelta;
        double minLng = centerLng - lngDelta;
        double maxLng = centerLng + lngDelta;

        geoQuery = geoQuery.Where(j =>
            j.Workplace!.Latitude!.Value >= minLat &&
            j.Workplace.Latitude.Value <= maxLat &&
            j.Workplace.Longitude!.Value >= minLng &&
            j.Workplace.Longitude.Value <= maxLng);

        // Truy vấn 1: chỉ lấy cột số nhẹ để lọc tinh Haversine + sắp xếp trong RAM
        var orderedGeoQuery = ApplySorting(geoQuery, criteria.SortBy == "nearest" ? "newest" : criteria.SortBy, tokens);
        var candidates = await orderedGeoQuery
            .Select(j => new
            {
                j.JobId,
                Lat = j.Workplace!.Latitude!.Value,
                Lng = j.Workplace!.Longitude!.Value
            })
            .ToListAsync();

        var withinRadius = new List<(int JobId, double DistanceKm, int OriginalOrder)>();
        for (int i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            double dist = CalculateHaversineKm(centerLat, centerLng, c.Lat, c.Lng);
            if (dist <= radiusKm + 1e-6)
            {
                withinRadius.Add((c.JobId, Math.Round(dist, 2), i));
            }
        }

        int totalItems = withinRadius.Count;
        if (totalItems == 0)
        {
            return (new List<JobCardViewModel>(), 0);
        }

        IEnumerable<(int JobId, double DistanceKm, int OriginalOrder)> sorted =
            string.Equals(criteria.SortBy, "nearest", StringComparison.OrdinalIgnoreCase)
                ? withinRadius.OrderBy(x => x.DistanceKm).ThenBy(x => x.JobId)
                : withinRadius.OrderBy(x => x.OriginalOrder);

        var paged = sorted
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        if (paged.Count == 0)
        {
            return (new List<JobCardViewModel>(), totalItems);
        }

        var pagedIds = paged.Select(x => x.JobId).ToList();
        var distLookup = paged.ToDictionary(x => x.JobId, x => x.DistanceKm);
        var orderLookup = paged.Select((x, idx) => new { x.JobId, idx }).ToDictionary(x => x.JobId, x => x.idx);

        // Truy vấn 2: lấy chi tiết đúng các tin của trang hiện tại
        var rawItems = await _context.Jobs
            .AsNoTracking()
            .Where(j => pagedIds.Contains(j.JobId))
            .Select(MapToJobCardSelector())
            .ToListAsync();

        var items = rawItems
            .Select(card =>
            {
                var finalized = FinalizeJobCard(card);
                if (distLookup.TryGetValue(finalized.JobId, out double d))
                {
                    finalized.DistanceKm = d;
                }
                return finalized;
            })
            .OrderBy(c => orderLookup.GetValueOrDefault(c.JobId, int.MaxValue))
            .ToList();

        return (items, totalItems);
    }

    /// <summary>Tính khoảng cách đường chim bay (km) giữa hai tọa độ bằng công thức Haversine.</summary>
    public static double CalculateHaversineKm(double lat1, double lng1, double lat2, double lng2)
    {
        double dLat = (lat2 - lat1) * Math.PI / 180.0;
        double dLng = (lng2 - lng1) * Math.PI / 180.0;
        double radLat1 = lat1 * Math.PI / 180.0;
        double radLat2 = lat2 * Math.PI / 180.0;

        double a = Math.Sin(dLat / 2.0) * Math.Sin(dLat / 2.0) +
                   Math.Cos(radLat1) * Math.Cos(radLat2) *
                   Math.Sin(dLng / 2.0) * Math.Sin(dLng / 2.0);
        double c = 2.0 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1.0 - a));
        return EarthRadiusKm * c;
    }

    private static Expression<Func<tblJob, JobCardViewModel>> MapToJobCardSelector()
    {
        return j => new JobCardViewModel
        {
            JobId = j.JobId,
            Title = j.Title,
            Slug = j.Slug,
            CompanyId = j.CompanyId,
            CompanyName = j.Company != null ? j.Company.Name : string.Empty,
            CompanySlug = j.Company != null ? j.Company.Slug : string.Empty,
            CompanyLogo = j.Company != null ? j.Company.Logo : null,
            CategoryId = j.CategoryId,
            CategoryName = j.Category != null ? j.Category.Name : string.Empty,
            JobTypeName = j.JobType != null ? j.JobType.Name : string.Empty,
            SalaryMin = j.SalaryMin,
            SalaryMax = j.SalaryMax,
            SalaryUnit = j.SalaryUnit,
            IsSalaryNegotiable = j.IsSalaryNegotiable,
            WorkMode = j.WorkMode,
            ExperienceLevel = j.ExperienceLevel,
            EducationLevel = j.EducationLevel,
            ProvinceId = j.Workplace != null ? j.Workplace.ProvinceId : null,
            ProvinceName = j.Workplace != null && j.Workplace.Province != null ? j.Workplace.Province.Name : null,
            DistrictId = j.Workplace != null ? j.Workplace.DistrictId : null,
            DistrictName = j.Workplace != null && j.Workplace.District != null ? j.Workplace.District.Name : null,
            Address = j.Workplace != null ? j.Workplace.Address : null,
            Latitude = j.Workplace != null ? j.Workplace.Latitude : null,
            Longitude = j.Workplace != null ? j.Workplace.Longitude : null,
            IsFeatured = j.IsFeatured,
            ExpiresAt = j.ExpiresAt,
            PublishedAt = j.PublishedAt,
            CreatedAt = j.CreatedAt,
            Skills = j.JobSkills
                .Where(js => js.Skill != null)
                .Select(js => js.Skill!.Name)
                .ToList()
        };
    }

    private static JobCardViewModel FinalizeJobCard(JobCardViewModel card)
    {
        card.FormattedSalary = DisplayHelper.FormatSalary(card.SalaryMin, card.SalaryMax, card.SalaryUnit, card.IsSalaryNegotiable);
        card.LocationDisplay = DisplayHelper.FormatJobLocation(card.WorkMode, card.ProvinceName, card.DistrictName);
        return card;
    }

    private async Task<JobSearchResultViewModel> BuildSearchResultAsync(
        List<JobCardViewModel> items,
        int totalItems,
        int page,
        int pageSize,
        JobFilterCriteria criteria,
        ResolvedLocations resolved,
        bool includeFilterOptions)
    {
        var vm = new JobSearchResultViewModel
        {
            Items = items,
            TotalItems = totalItems,
            Page = page,
            PageSize = pageSize,
            Criteria = criteria,
            SelectedProvinceName = resolved.ProvinceName,
            SelectedDistrictName = resolved.DistrictName,
            SelectedWardName = resolved.WardName
        };

        if (includeFilterOptions)
        {
            vm.AvailableProvinces = await _geoService.GetProvincesAsync();
            vm.AvailableCategories = await _categoryService.GetActiveCategoriesAsync();
            vm.AvailableJobTypes = await _categoryService.GetActiveJobTypesAsync();
            vm.AvailableSkills = await _categoryService.GetActiveSkillsAsync();

            if (resolved.ProvinceId.HasValue)
            {
                vm.AvailableDistricts = await _geoService.GetDistrictsByProvinceIdAsync(resolved.ProvinceId.Value);
            }

            if (resolved.DistrictId.HasValue)
            {
                vm.AvailableWards = await _geoService.GetWardsByDistrictIdAsync(resolved.DistrictId.Value);
            }
        }

        return vm;
    }
}
