using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using TimViecLam.Areas.Admin.Data;
using TimViecLam.Extensions;
using TimViecLam.Helpers;
using TimViecLam.Models;
using TimViecLam.Models.ViewModels;

namespace TimViecLam.Services;

/// <summary>
/// Cài đặt dịch vụ cho các trang công khai: Trang chủ, Chi tiết tin tuyển dụng, Công ty, Blog và Liên hệ.
/// </summary>
public class PublicPortalService : IPublicPortalService
{
    private readonly DataContext _context;
    private readonly IJobSearchService _jobSearchService;
    private readonly ICategoryService _categoryService;
    private readonly IGeoService _geoService;
    private readonly IHtmlSanitizerService _sanitizer;
    private readonly TimeProvider _timeProvider;

    private static readonly string[] BotMarkers =
    {
        "bot", "crawler", "spider", "slurp", "bingpreview", "googlebot", "bingbot",
        "yandex", "baiduspider", "duckduckbot", "facebookexternalhit", "twitterbot",
        "linkedinbot", "whatsapp", "telegrambot", "headlesschrome", "phantomjs",
        "curl/", "wget/", "python-requests", "scrapy", "ahrefs", "semrush", "mj12bot"
    };

    public PublicPortalService(
        DataContext context,
        IJobSearchService jobSearchService,
        ICategoryService categoryService,
        IGeoService geoService,
        IHtmlSanitizerService sanitizer,
        TimeProvider timeProvider)
    {
        _context = context;
        _jobSearchService = jobSearchService;
        _categoryService = categoryService;
        _geoService = geoService;
        _sanitizer = sanitizer;
        _timeProvider = timeProvider;
    }

    public async Task<HomeIndexViewModel> GetHomeDataAsync()
    {
        var provinces = await _geoService.GetProvincesAsync();
        var categories = await _categoryService.GetActiveCategoriesAsync();
        var featuredJobs = await _jobSearchService.GetFeaturedJobsAsync(6);
        var recentJobs = await _jobSearchService.GetRecentJobsAsync(6);

        var now = _timeProvider.GetLocalNow().DateTime;

        int totalActiveJobs = await _context.Jobs
            .AsNoTracking()
            .WhereVisibleToPublic()
            .CountAsync();

        int totalApprovedCompanies = await _context.Companies
            .AsNoTracking()
            .CountAsync(c => c.Status == "Approved");

        // Top 6 tỉnh/thành phố có nhiều việc làm công khai nhất
        var provCounts = await _context.Jobs
            .AsNoTracking()
            .WhereVisibleToPublic()
            .Where(j => j.Workplace != null)
            .GroupBy(j => j.Workplace!.ProvinceId)
            .Select(g => new { ProvinceId = g.Key, JobCount = g.Count() })
            .OrderByDescending(x => x.JobCount)
            .Take(6)
            .ToListAsync();

        var provMap = provinces.ToDictionary(p => p.Id);
        var popularProvinces = provCounts
            .Where(x => provMap.ContainsKey(x.ProvinceId))
            .Select(x => new PopularProvinceViewModel
            {
                ProvinceId = x.ProvinceId,
                Name = provMap[x.ProvinceId].Name,
                Slug = provMap[x.ProvinceId].Slug,
                JobCount = x.JobCount
            })
            .ToList();

        // Fallback nếu dữ liệu chưa có nhiều tỉnh -> bổ sung các tỉnh lớn đầu bảng
        if (popularProvinces.Count < 6)
        {
            var existingIds = popularProvinces.Select(p => p.ProvinceId).ToHashSet();
            foreach (var p in provinces.Where(p => !existingIds.Contains(p.Id) &&
                (p.Slug.Contains("ha-noi") || p.Slug.Contains("ho-chi-minh") || p.Slug.Contains("da-nang") ||
                 p.Slug.Contains("hai-phong") || p.Slug.Contains("can-tho") || p.Slug.Contains("binh-duong"))))
            {
                if (popularProvinces.Count >= 6) break;
                popularProvinces.Add(new PopularProvinceViewModel
                {
                    ProvinceId = p.Id,
                    Name = p.Name,
                    Slug = p.Slug,
                    JobCount = 0
                });
            }
        }

        // Top 6 công ty nổi bật (Approved)
        var featuredCompanies = await _context.Companies
            .AsNoTracking()
            .Where(c => c.Status == "Approved")
            .Select(c => new CompanyPublicCardViewModel
            {
                CompanyId = c.CompanyId,
                Name = c.Name,
                Slug = c.Slug,
                Logo = c.Logo,
                CompanySize = c.CompanySize,
                Address = c.Address,
                Website = c.Website,
                ProvinceName = c.Workplaces
                    .OrderByDescending(w => w.IsHeadOffice)
                    .Select(w => w.Province != null ? w.Province.Name : null)
                    .FirstOrDefault(),
                ActiveJobCount = c.Jobs.Count(j => j.ApprovalStatus == "Published" && j.ExpiresAt > now)
            })
            .OrderByDescending(c => c.ActiveJobCount)
            .ThenBy(c => c.CompanyId)
            .Take(6)
            .ToListAsync();

        // 3 bài blog mới nhất đã xuất bản
        var latestPosts = await _context.Posts
            .AsNoTracking()
            .Where(p => p.IsPublished)
            .OrderByDescending(p => p.IsPinned)
            .ThenByDescending(p => p.PublishedAt ?? p.CreatedAt)
            .ThenByDescending(p => p.PostId)
            .Take(3)
            .Select(p => new BlogPostCardViewModel
            {
                PostId = p.PostId,
                Title = p.Title,
                Slug = p.Slug,
                Summary = p.Summary,
                ThumbnailImage = p.ThumbnailImage,
                Category = p.Category,
                PublishedAt = p.PublishedAt ?? p.CreatedAt,
                ViewCount = p.ViewCount,
                IsPinned = p.IsPinned
            })
            .ToListAsync();

        return new HomeIndexViewModel
        {
            Provinces = provinces,
            PopularProvinces = popularProvinces,
            Categories = categories.Take(8).ToList(),
            FeaturedJobs = featuredJobs,
            RecentJobs = recentJobs,
            FeaturedCompanies = featuredCompanies,
            LatestPosts = latestPosts,
            TotalActiveJobs = totalActiveJobs,
            TotalApprovedCompanies = totalApprovedCompanies
        };
    }

    public async Task<JobPublicDetailPageViewModel?> GetPublicJobDetailPageAsync(int jobId)
    {
        if (jobId <= 0) return null;

        var now = _timeProvider.GetLocalNow().DateTime;

        var job = await _context.Jobs
            .AsNoTracking()
            .Where(j => j.JobId == jobId
                     && j.Company != null
                     && j.Company.Status == "Approved"
                     && (j.ApprovalStatus == "Published" || j.ApprovalStatus == "Expired"))
            .Select(j => new
            {
                j.ApprovalStatus,
                Detail = new JobDetailViewModel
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
                }
            })
            .FirstOrDefaultAsync();

        if (job == null) return null;

        // Làm sạch HTML mô tả & yêu cầu trước khi hiển thị để chặn hoàn toàn XSS (AC-S4B.4)
        job.Detail.Description = _sanitizer.Sanitize(job.Detail.Description);
        job.Detail.Requirements = _sanitizer.Sanitize(job.Detail.Requirements);
        job.Detail.CompanyDescription = _sanitizer.Sanitize(job.Detail.CompanyDescription);
        job.Detail.FormattedSalary = DisplayHelper.FormatSalary(
            job.Detail.SalaryMin, job.Detail.SalaryMax, job.Detail.SalaryUnit, job.Detail.IsSalaryNegotiable);

        bool isExpired = string.Equals(job.ApprovalStatus, "Expired", StringComparison.OrdinalIgnoreCase)
                         || job.Detail.ExpiresAt <= now;

        var similarJobs = await _jobSearchService.GetSimilarJobsAsync(jobId, 4);

        return new JobPublicDetailPageViewModel
        {
            Job = job.Detail,
            IsExpired = isExpired,
            ApprovalStatus = job.ApprovalStatus,
            SimilarJobs = similarJobs
        };
    }

    public bool IsBotUserAgent(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent)) return false;
        string ua = userAgent.ToLowerInvariant();
        foreach (var marker in BotMarkers)
        {
            if (ua.Contains(marker)) return true;
        }
        return false;
    }

    public async Task<bool> TrackJobViewIfEligibleAsync(int jobId, HttpContext httpContext)
    {
        if (jobId <= 0 || httpContext == null) return false;

        string? userAgent = httpContext.Request.Headers.UserAgent.ToString();
        if (IsBotUserAgent(userAgent))
        {
            return false;
        }

        long nowTicks = _timeProvider.GetUtcNow().UtcTicks;
        long windowTicks = TimeSpan.FromMinutes(30).Ticks;
        string sessionKey = $"ViewedJob_{jobId}";

        try
        {
            if (httpContext.Session != null)
            {
                string? rawLastTicks = httpContext.Session.GetString(sessionKey);
                if (long.TryParse(rawLastTicks, out long lastTicks) && (nowTicks - lastTicks) < windowTicks)
                {
                    return false; // Đã xem trong vòng 30 phút của phiên hiện tại
                }

                httpContext.Session.SetString(sessionKey, nowTicks.ToString());
            }
        }
        catch (InvalidOperationException)
        {
            // Trường hợp môi trường test chưa bật Session middleware
        }

        // Cập nhật ViewCount bằng ExecuteUpdate trên DB quan hệ; fallback khi chạy test InMemory
        if (string.Equals(_context.Database.ProviderName, "Microsoft.EntityFrameworkCore.InMemory", StringComparison.Ordinal))
        {
            var job = await _context.Jobs.FirstOrDefaultAsync(j => j.JobId == jobId);
            if (job == null) return false;
            job.ViewCount += 1;
            await _context.SaveChangesAsync();
            return true;
        }

        int affected = await _context.Jobs
            .Where(j => j.JobId == jobId)
            .ExecuteUpdateAsync(s => s.SetProperty(j => j.ViewCount, j => j.ViewCount + 1));

        return affected > 0;
    }

    public async Task<CompanyPublicListViewModel> GetPublicCompaniesAsync(
        string? keyword,
        int? provinceId,
        int page = 1,
        int pageSize = 12)
    {
        if (page < 1) page = 1;
        pageSize = Math.Clamp(pageSize, 1, 36);

        var now = _timeProvider.GetLocalNow().DateTime;

        var query = _context.Companies
            .AsNoTracking()
            .Where(c => c.Status == "Approved");

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            string kw = keyword.Trim().ToLowerInvariant();
            string slugKw = SlugHelper.Slugify(keyword);
            query = query.Where(c =>
                c.Name.ToLower().Contains(kw) ||
                c.Slug.Contains(slugKw) ||
                (c.Address != null && c.Address.ToLower().Contains(kw)));
        }

        if (provinceId.HasValue && provinceId.Value > 0)
        {
            int pid = provinceId.Value;
            query = query.Where(c => c.Workplaces.Any(w => w.ProvinceId == pid));
        }

        int totalItems = await query.CountAsync();

        var items = await query
            .Select(c => new CompanyPublicCardViewModel
            {
                CompanyId = c.CompanyId,
                Name = c.Name,
                Slug = c.Slug,
                Logo = c.Logo,
                CompanySize = c.CompanySize,
                Address = c.Address,
                Website = c.Website,
                ProvinceName = c.Workplaces
                    .OrderByDescending(w => w.IsHeadOffice)
                    .Select(w => w.Province != null ? w.Province.Name : null)
                    .FirstOrDefault(),
                ActiveJobCount = c.Jobs.Count(j => j.ApprovalStatus == "Published" && j.ExpiresAt > now)
            })
            .OrderByDescending(c => c.ActiveJobCount)
            .ThenBy(c => c.Name)
            .ThenBy(c => c.CompanyId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var provinces = await _geoService.GetProvincesAsync();

        return new CompanyPublicListViewModel
        {
            Companies = new PagedResult<CompanyPublicCardViewModel>
            {
                Items = items,
                CurrentPage = page,
                PageSize = pageSize,
                TotalItems = totalItems
            },
            Keyword = keyword,
            ProvinceId = provinceId,
            Provinces = provinces
        };
    }

    public async Task<(CompanyPublicDetailViewModel? Company, string? RedirectToSlug)> GetPublicCompanyDetailAsync(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug)) return (null, null);

        string cleanSlug = slug.Trim();
        var now = _timeProvider.GetLocalNow().DateTime;

        var company = await _context.Companies
            .AsNoTracking()
            .Where(c => c.Status == "Approved" && c.Slug == cleanSlug)
            .Select(c => new CompanyPublicDetailViewModel
            {
                CompanyId = c.CompanyId,
                Name = c.Name,
                Slug = c.Slug,
                Logo = c.Logo,
                Website = c.Website,
                CompanySize = c.CompanySize,
                SanitizedDescription = c.Description,
                Phone = c.Phone,
                Email = c.Email,
                Address = c.Address,
                Workplaces = c.Workplaces
                    .OrderByDescending(w => w.IsHeadOffice)
                    .ThenBy(w => w.Name)
                    .Select(w => new CompanyWorkplaceItemDto
                    {
                        Name = w.Name,
                        Address = w.Address,
                        ProvinceName = w.Province != null ? w.Province.Name : null,
                        DistrictName = w.District != null ? w.District.Name : null,
                        IsHeadOffice = w.IsHeadOffice
                    })
                    .ToList()
            })
            .FirstOrDefaultAsync();

        // Hỗ trợ trường hợp URL có dạng cũ {slug}-{id} -> điều hướng 301 về {company.Slug}
        if (company == null)
        {
            int lastDash = cleanSlug.LastIndexOf('-');
            if (lastDash > 0 && int.TryParse(cleanSlug[(lastDash + 1)..], out int parsedId) && parsedId > 0)
            {
                var targetSlug = await _context.Companies
                    .AsNoTracking()
                    .Where(c => c.CompanyId == parsedId && c.Status == "Approved")
                    .Select(c => c.Slug)
                    .FirstOrDefaultAsync();

                if (!string.IsNullOrEmpty(targetSlug))
                {
                    return (null, targetSlug);
                }
            }

            return (null, null);
        }

        company.SanitizedDescription = _sanitizer.Sanitize(company.SanitizedDescription);

        // Danh sách việc làm đang mở của công ty
        var rawJobs = await _context.Jobs
            .AsNoTracking()
            .WhereVisibleToPublic()
            .Where(j => j.CompanyId == company.CompanyId)
            .OrderByDescending(j => j.IsFeatured)
            .ThenByDescending(j => j.PublishedAt ?? j.CreatedAt)
            .ThenBy(j => j.JobId)
            .Select(j => new JobCardViewModel
            {
                JobId = j.JobId,
                Title = j.Title,
                Slug = j.Slug,
                CompanyId = j.CompanyId,
                CompanyName = company.Name,
                CompanySlug = company.Slug,
                CompanyLogo = company.Logo,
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
                ExpiresAt = j.ExpiresAt,
                PublishedAt = j.PublishedAt,
                CreatedAt = j.CreatedAt,
                IsFeatured = j.IsFeatured,
                Skills = j.JobSkills
                    .Where(js => js.Skill != null)
                    .Select(js => js.Skill!.Name)
                    .ToList()
            })
            .ToListAsync();

        foreach (var card in rawJobs)
        {
            card.FormattedSalary = DisplayHelper.FormatSalary(card.SalaryMin, card.SalaryMax, card.SalaryUnit, card.IsSalaryNegotiable);
            card.LocationDisplay = DisplayHelper.FormatJobLocation(card.WorkMode, card.ProvinceName, card.DistrictName);
        }

        company.ActiveJobs = rawJobs;
        return (company, null);
    }

    public async Task<BlogListViewModel> GetPublishedPostsAsync(
        string? keyword,
        string? category,
        int page = 1,
        int pageSize = 9)
    {
        if (page < 1) page = 1;
        pageSize = Math.Clamp(pageSize, 1, 30);

        var query = _context.Posts
            .AsNoTracking()
            .Where(p => p.IsPublished);

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            string kw = keyword.Trim().ToLowerInvariant();
            string slugKw = SlugHelper.Slugify(keyword);
            query = query.Where(p =>
                p.Title.ToLower().Contains(kw) ||
                p.Slug.Contains(slugKw) ||
                (p.Summary != null && p.Summary.ToLower().Contains(kw)));
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            string cat = category.Trim();
            query = query.Where(p => p.Category == cat);
        }

        int totalItems = await query.CountAsync();

        var items = await query
            .OrderByDescending(p => p.IsPinned)
            .ThenByDescending(p => p.PublishedAt ?? p.CreatedAt)
            .ThenByDescending(p => p.PostId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new BlogPostCardViewModel
            {
                PostId = p.PostId,
                Title = p.Title,
                Slug = p.Slug,
                Summary = p.Summary,
                ThumbnailImage = p.ThumbnailImage,
                Category = p.Category,
                PublishedAt = p.PublishedAt ?? p.CreatedAt,
                ViewCount = p.ViewCount,
                IsPinned = p.IsPinned
            })
            .ToListAsync();

        var categories = await _context.Posts
            .AsNoTracking()
            .Where(p => p.IsPublished && p.Category != null && p.Category != "")
            .Select(p => p.Category!)
            .Distinct()
            .OrderBy(c => c)
            .ToListAsync();

        return new BlogListViewModel
        {
            Posts = new PagedResult<BlogPostCardViewModel>
            {
                Items = items,
                CurrentPage = page,
                PageSize = pageSize,
                TotalItems = totalItems
            },
            Keyword = keyword,
            Category = category,
            AvailableCategories = categories
        };
    }

    public async Task<BlogDetailViewModel?> GetPublishedPostDetailAsync(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug)) return null;
        string cleanSlug = slug.Trim();

        var post = await _context.Posts
            .AsNoTracking()
            .Where(p => p.IsPublished && p.Slug == cleanSlug)
            .FirstOrDefaultAsync();

        if (post == null) return null;

        var relatedPosts = await _context.Posts
            .AsNoTracking()
            .Where(p => p.IsPublished && p.PostId != post.PostId)
            .OrderByDescending(p => p.Category == post.Category ? 1 : 0)
            .ThenByDescending(p => p.PublishedAt ?? p.CreatedAt)
            .Take(3)
            .Select(p => new BlogPostCardViewModel
            {
                PostId = p.PostId,
                Title = p.Title,
                Slug = p.Slug,
                Summary = p.Summary,
                ThumbnailImage = p.ThumbnailImage,
                Category = p.Category,
                PublishedAt = p.PublishedAt ?? p.CreatedAt,
                ViewCount = p.ViewCount,
                IsPinned = p.IsPinned
            })
            .ToListAsync();

        return new BlogDetailViewModel
        {
            PostId = post.PostId,
            Title = post.Title,
            Slug = post.Slug,
            Summary = post.Summary,
            SanitizedContent = _sanitizer.Sanitize(post.Content),
            ThumbnailImage = post.ThumbnailImage,
            Category = post.Category,
            PublishedAt = post.PublishedAt ?? post.CreatedAt,
            ViewCount = post.ViewCount,
            MetaTitle = post.MetaTitle,
            MetaDescription = post.MetaDescription,
            RelatedPosts = relatedPosts
        };
    }

    public async Task<(bool Success, string Message)> SaveContactAsync(ContactInputModel model)
    {
        if (model == null)
        {
            return (false, "Dữ liệu liên hệ không hợp lệ.");
        }

        // Kiểm tra honeypot chống spam bot
        if (!string.IsNullOrWhiteSpace(model.WebsiteUrl))
        {
            return (false, "Yêu cầu gửi liên hệ bị từ chối.");
        }

        var entity = new tblContact
        {
            FullName = model.FullName.Trim(),
            Email = model.Email.Trim(),
            Phone = string.IsNullOrWhiteSpace(model.Phone) ? null : model.Phone.Trim(),
            Subject = model.Subject.Trim(),
            Message = model.Message.Trim(),
            IsRead = false,
            CreatedAt = _timeProvider.GetLocalNow().DateTime
        };

        _context.Contacts.Add(entity);
        await _context.SaveChangesAsync();

        return (true, "Cảm ơn bạn đã gửi liên hệ! Chúng tôi sẽ phản hồi trong thời gian sớm nhất.");
    }
}
