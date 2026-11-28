using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TimViecLam.Areas.Admin.Data;
using TimViecLam.Models;
using TimViecLam.Models.ViewModels;
using TimViecLam.Services;

namespace TimViecLam.Tests.Sprint4A;

/// <summary>
/// Kiểm thử tìm kiếm công khai, hiển thị công khai, từ khóa không dấu, lương chồng lấp, relevance và chi tiết/tin tương tự.
/// </summary>
public class Sprint4A_SearchFilterAndVisibilityTests
{
    private static (IJobSearchService Search, ICompanyService CompanySvc, IMemoryCache Cache) CreateServices(
        DataContext context,
        decimal usdToVnd = 25000m)
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        var geo = new GeoService(context, cache);
        var cat = new CategoryService(context, cache);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Search:UsdToVnd"] = usdToVnd.ToString(System.Globalization.CultureInfo.InvariantCulture)
            })
            .Build();

        var search = new JobSearchService(context, geo, cat, cache, config);
        var audit = new AuditLogService(context, NullLogger<AuditLogService>.Instance);
        var fileUpload = new Mock<IFileUploadService>().Object;
        var companySvc = new CompanyService(context, fileUpload, audit, NullLogger<CompanyService>.Instance);

        return (search, companySvc, cache);
    }

    private static (tblJobCategory Cat, tblJobType Type, tblProvince Prov, tblDistrict Dist, tblCompany CompApproved, tblWorkplace WpHn) SeedBaseLookup(DataContext ctx)
    {
        var prov = new tblProvince { Code = "01", Name = "Hà Nội", FullName = "Thành phố Hà Nội", Slug = "ha-noi" };
        ctx.Provinces.Add(prov);
        ctx.SaveChanges();

        var dist = new tblDistrict { ProvinceId = prov.ProvinceId, Code = "001", Name = "Cầu Giấy", FullName = "Quận Cầu Giấy", Slug = "cau-giay" };
        ctx.Districts.Add(dist);

        var cat = new tblJobCategory { Name = "Công nghệ thông tin", Slug = "cong-nghe-thong-tin", IsActive = true };
        var cat2 = new tblJobCategory { Name = "Kế toán", Slug = "ke-toan", IsActive = true };
        ctx.JobCategories.AddRange(cat, cat2);

        var jobType = new tblJobType { Name = "Toàn thời gian", Code = "FullTime", Slug = "toan-thoi-gian", IsActive = true };
        ctx.JobTypes.Add(jobType);

        var user1 = new tblUser { Username = "emp1", Email = "emp1@test.vn", PasswordHash = "hash", Role = "Employer", IsActive = true };
        var user2 = new tblUser { Username = "emp2", Email = "emp2@test.vn", PasswordHash = "hash", Role = "Employer", IsActive = true };
        var user3 = new tblUser { Username = "emp3", Email = "emp3@test.vn", PasswordHash = "hash", Role = "Employer", IsActive = true };
        ctx.Users.AddRange(user1, user2, user3);
        ctx.SaveChanges();

        var compApproved = new tblCompany { UserId = user1.UserId, Name = "FPT Software", Slug = "fpt-software", Status = "Approved" };
        var compPending = new tblCompany { UserId = user2.UserId, Name = "Pending Corp", Slug = "pending-corp", Status = "Pending" };
        var compSuspended = new tblCompany { UserId = user3.UserId, Name = "Suspended Corp", Slug = "suspended-corp", Status = "Suspended" };
        ctx.Companies.AddRange(compApproved, compPending, compSuspended);
        ctx.SaveChanges();

        var wpHn = new tblWorkplace
        {
            CompanyId = compApproved.CompanyId,
            Name = "Trụ sở Cầu Giấy",
            Address = "10 Phạm Văn Bạch",
            ProvinceId = prov.ProvinceId,
            DistrictId = dist.DistrictId,
            Latitude = 21.028511,
            Longitude = 105.789123
        };
        ctx.Workplaces.Add(wpHn);
        ctx.SaveChanges();

        return (cat, jobType, prov, dist, compApproved, wpHn);
    }

    [Fact]
    public async Task AC_S4A_1_VisibilityRules_And_CompanySuspendUnsuspendRegression()
    {
        using var db = TestDbHelper.CreateSqliteContext();
        var ctx = db.Context;
        var (cat, jt, _, _, compApproved, wpHn) = SeedBaseLookup(ctx);

        var compPending = ctx.Companies.First(c => c.Status == "Pending");
        var compSuspended = ctx.Companies.First(c => c.Status == "Suspended");

        tblJob MakeJob(string slug, tblCompany comp, tblWorkplace? wp, string status, DateTime expires) => new()
        {
            CompanyId = comp.CompanyId,
            WorkplaceId = wp?.WorkplaceId,
            CategoryId = cat.CategoryId,
            JobTypeId = jt.JobTypeId,
            Title = $"Job {slug}",
            Slug = slug,
            Description = "Mô tả công việc",
            WorkMode = wp == null ? "Remote" : "OnSite",
            ExpiresAt = expires,
            ApprovalStatus = status,
            SearchText = $"job {slug}",
            PublishedAt = status == "Published" ? DateTime.Now : null
        };

        var future = DateTime.Now.AddDays(15);
        var past = DateTime.Now.AddDays(-1);

        var visibleJob = MakeJob("visible-ok", compApproved, wpHn, "Published", future);
        var draftJob = MakeJob("draft-job", compApproved, wpHn, "Draft", future);
        var pendingJob = MakeJob("pending-job", compApproved, wpHn, "Pending", future);
        var rejectedJob = MakeJob("rejected-job", compApproved, wpHn, "Rejected", future);
        var expiredStatusJob = MakeJob("expired-status-job", compApproved, wpHn, "Expired", future);
        var closedJob = MakeJob("closed-job", compApproved, wpHn, "Closed", future);
        var pastPublishedJob = MakeJob("past-published-job", compApproved, wpHn, "Published", past);
        var pendingCompJob = MakeJob("pending-comp-job", compPending, null, "Published", future);
        var suspendedCompJob = MakeJob("suspended-comp-job", compSuspended, null, "Published", future);

        ctx.Jobs.AddRange(visibleJob, draftJob, pendingJob, rejectedJob, expiredStatusJob, closedJob, pastPublishedJob, pendingCompJob, suspendedCompJob);
        await ctx.SaveChangesAsync();

        var (search, companySvc, _) = CreateServices(ctx);

        // 1. Chỉ có visible-ok xuất hiện trong tìm kiếm, map pins và detail
        var searchRes = await search.SearchJobsAsync(new JobFilterCriteria { PageSize = 50 });
        Assert.Single(searchRes.Items);
        Assert.Equal("visible-ok", searchRes.Items[0].Slug);

        var mapRes = await search.GetMapPinsAsync(new JobFilterCriteria(), new JobMapBounds { SwLat = 20, SwLng = 104, NeLat = 22, NeLng = 107 });
        Assert.Single(mapRes.Pins);
        Assert.Equal(visibleJob.JobId, mapRes.Pins[0].JobId);

        Assert.NotNull(await search.GetJobDetailAsync(visibleJob.JobId));
        Assert.Null(await search.GetJobDetailAsync(draftJob.JobId));
        Assert.Null(await search.GetJobDetailAsync(pendingJob.JobId));
        Assert.Null(await search.GetJobDetailAsync(rejectedJob.JobId));
        Assert.Null(await search.GetJobDetailAsync(expiredStatusJob.JobId));
        Assert.Null(await search.GetJobDetailAsync(closedJob.JobId));
        Assert.Null(await search.GetJobDetailAsync(pastPublishedJob.JobId));
        Assert.Null(await search.GetJobDetailAsync(pendingCompJob.JobId));
        Assert.Null(await search.GetJobDetailAsync(suspendedCompJob.JobId));

        // 2. Suspend công ty -> tin biến mất ngay khỏi search, map pins, detail
        var suspResult = await companySvc.SuspendCompanyAsync(compApproved.CompanyId, "Vi phạm quy định");
        Assert.True(suspResult.Success);

        var afterSuspend = await search.SearchJobsAsync(new JobFilterCriteria());
        Assert.Empty(afterSuspend.Items);
        var mapAfterSuspend = await search.GetMapPinsAsync(new JobFilterCriteria(), new JobMapBounds { SwLat = 20, SwLng = 104, NeLat = 22, NeLng = 107 });
        Assert.Empty(mapAfterSuspend.Pins);
        Assert.Null(await search.GetJobDetailAsync(visibleJob.JobId));

        // 3. Unsuspend công ty -> tin xuất hiện trở lại ngay
        var unsuspResult = await companySvc.UnsuspendCompanyAsync(compApproved.CompanyId);
        Assert.True(unsuspResult.Success);

        var afterUnsuspend = await search.SearchJobsAsync(new JobFilterCriteria());
        Assert.Single(afterUnsuspend.Items);
        Assert.Equal(visibleJob.JobId, afterUnsuspend.Items[0].JobId);
        Assert.NotNull(await search.GetJobDetailAsync(visibleJob.JobId));
    }

    [Fact]
    public async Task AC_S4A_2_AccentInsensitiveSearch_And_DotnetAlias_And_QuotedPhrase()
    {
        using var db = TestDbHelper.CreateSqliteContext();
        var ctx = db.Context;
        var (cat, jt, _, _, comp, wp) = SeedBaseLookup(ctx);

        var skDotnet = new tblSkill { Name = ".NET", Slug = "dotnet", IsActive = true };
        var skJava = new tblSkill { Name = "Java", Slug = "java", IsActive = true };
        ctx.Skills.AddRange(skDotnet, skJava);
        await ctx.SaveChangesAsync();

        var job1 = new tblJob
        {
            CompanyId = comp.CompanyId,
            WorkplaceId = wp.WorkplaceId,
            CategoryId = cat.CategoryId,
            JobTypeId = jt.JobTypeId,
            Title = "Lập trình viên Backend Senior",
            Slug = "lap-trinh-vien-backend-senior",
            Description = "Phát triển hệ thống lớn",
            WorkMode = "OnSite",
            ExpiresAt = DateTime.Now.AddDays(30),
            ApprovalStatus = "Published",
            SearchText = SearchTextBuilder.BuildFromParts("Lập trình viên Backend Senior", comp.Name, ".NET"),
            PublishedAt = DateTime.Now
        };
        job1.JobSkills.Add(new tblJobSkill { SkillId = skDotnet.SkillId });

        var job2 = new tblJob
        {
            CompanyId = comp.CompanyId,
            WorkplaceId = wp.WorkplaceId,
            CategoryId = cat.CategoryId,
            JobTypeId = jt.JobTypeId,
            Title = "Kỹ sư Java và lập trình hệ thống viên chức",
            Slug = "ky-su-java-he-thong",
            Description = "Tham gia dự án ngân hàng",
            WorkMode = "OnSite",
            ExpiresAt = DateTime.Now.AddDays(30),
            ApprovalStatus = "Published",
            SearchText = SearchTextBuilder.BuildFromParts("Kỹ sư Java và lập trình hệ thống viên chức", comp.Name, "Java"),
            PublishedAt = DateTime.Now
        };
        job2.JobSkills.Add(new tblJobSkill { SkillId = skJava.SkillId });

        ctx.Jobs.AddRange(job1, job2);
        await ctx.SaveChangesAsync();

        var (search, _, _) = CreateServices(ctx);

        // Không dấu và có dấu cho cùng kết quả
        var noAccent = await search.SearchJobsAsync(new JobFilterCriteria { Keyword = "lap trinh vien" });
        var withAccent = await search.SearchJobsAsync(new JobFilterCriteria { Keyword = "Lập trình viên" });

        Assert.Equal(noAccent.TotalItems, withAccent.TotalItems);
        Assert.Equal(
            noAccent.Items.Select(i => i.JobId).OrderBy(x => x),
            withAccent.Items.Select(i => i.JobId).OrderBy(x => x));
        Assert.Contains(noAccent.Items, i => i.JobId == job1.JobId);

        // Cụm ngoặc kép chỉ khớp chính xác chuỗi liên tiếp "lap trinh vien" -> loại job2 (chỉ có "lap trinh" và "vien" tách rời)
        var exactPhrase = await search.SearchJobsAsync(new JobFilterCriteria { Keyword = "\"lap trinh vien\"" });
        Assert.Single(exactPhrase.Items);
        Assert.Equal(job1.JobId, exactPhrase.Items[0].JobId);

        // Tìm "dotnet" khớp tin có kỹ năng ".NET" theo giả định
        var dotnetRes = await search.SearchJobsAsync(new JobFilterCriteria { Keyword = "dotnet" });
        Assert.Single(dotnetRes.Items);
        Assert.Equal(job1.JobId, dotnetRes.Items[0].JobId);
    }

    [Fact]
    public async Task AC_S4A_3_AllTokensMustMatch_AndLogic()
    {
        using var db = TestDbHelper.CreateSqliteContext();
        var ctx = db.Context;
        var (cat, jt, _, _, comp, wp) = SeedBaseLookup(ctx);

        var jobKeToanOnly = new tblJob
        {
            CompanyId = comp.CompanyId,
            WorkplaceId = wp.WorkplaceId,
            CategoryId = cat.CategoryId,
            JobTypeId = jt.JobTypeId,
            Title = "Nhân viên Kế toán tổng hợp",
            Slug = "nhan-vien-ke-toan-tong-hop",
            Description = "Làm báo cáo tài chính",
            WorkMode = "OnSite",
            ExpiresAt = DateTime.Now.AddDays(20),
            ApprovalStatus = "Published",
            SearchText = SearchTextBuilder.BuildFromParts("Nhân viên Kế toán tổng hợp", comp.Name),
            PublishedAt = DateTime.Now
        };

        var jobKeToanTruong = new tblJob
        {
            CompanyId = comp.CompanyId,
            WorkplaceId = wp.WorkplaceId,
            CategoryId = cat.CategoryId,
            JobTypeId = jt.JobTypeId,
            Title = "Kế toán trưởng",
            Slug = "ke-toan-truong",
            Description = "Quản lý phòng kế toán",
            WorkMode = "OnSite",
            ExpiresAt = DateTime.Now.AddDays(20),
            ApprovalStatus = "Published",
            SearchText = SearchTextBuilder.BuildFromParts("Kế toán trưởng", comp.Name),
            PublishedAt = DateTime.Now
        };

        ctx.Jobs.AddRange(jobKeToanOnly, jobKeToanTruong);
        await ctx.SaveChangesAsync();

        var (search, _, _) = CreateServices(ctx);

        var res = await search.SearchJobsAsync(new JobFilterCriteria { Keyword = "kế toán trưởng" });
        Assert.Single(res.Items);
        Assert.Equal(jobKeToanTruong.JobId, res.Items[0].JobId);
    }

    [Fact]
    public async Task AC_S4A_4_SalaryOverlap_Boundaries_Negotiable_And_UsdConversion()
    {
        using var db = TestDbHelper.CreateSqliteContext();
        var ctx = db.Context;
        var (cat, jt, _, _, comp, wp) = SeedBaseLookup(ctx);

        tblJob MakeSalaryJob(string slug, decimal? min, decimal? max, string unit = "VND", bool neg = false) => new()
        {
            CompanyId = comp.CompanyId,
            WorkplaceId = wp.WorkplaceId,
            CategoryId = cat.CategoryId,
            JobTypeId = jt.JobTypeId,
            Title = $"Salary {slug}",
            Slug = slug,
            Description = "Mô tả",
            SalaryMin = min,
            SalaryMax = max,
            SalaryUnit = unit,
            IsSalaryNegotiable = neg,
            WorkMode = "OnSite",
            ExpiresAt = DateTime.Now.AddDays(30),
            ApprovalStatus = "Published",
            SearchText = $"salary {slug}",
            PublishedAt = DateTime.Now
        };

        var j15To25 = MakeSalaryJob("15-25", 15_000_000m, 25_000_000m);
        var jFrom20 = MakeSalaryJob("from-20", 20_000_000m, null);
        var jTo30 = MakeSalaryJob("to-30", null, 30_000_000m);
        var jNegotiable = MakeSalaryJob("negotiable", null, null, "VND", true);
        var jUsd1kTo2k = MakeSalaryJob("usd-1k-2k", 1000m, 2000m, "USD", false); // = 25tr - 50tr VND

        ctx.Jobs.AddRange(j15To25, jFrom20, jTo30, jNegotiable, jUsd1kTo2k);
        await ctx.SaveChangesAsync();

        var (search, _, _) = CreateServices(ctx, usdToVnd: 25000m);

        // Ca 1: Lọc đúng biên trên của j15To25 (Min=25tr) -> j15To25 (max=25 >= 25), jFrom20 (max=∞), jTo30 (max=30 >= 25), jUsd (25..50tr) đều khớp; jNegotiable bị loại khi IncludeNegotiable=false
        var case1 = await search.SearchJobsAsync(new JobFilterCriteria { MinSalary = 25_000_000m, IncludeNegotiable = false });
        Assert.Equal(4, case1.TotalItems);
        Assert.DoesNotContain(case1.Items, i => i.JobId == jNegotiable.JobId);

        // Ca 2: IncludeNegotiable = true -> gồm cả jNegotiable
        var case2 = await search.SearchJobsAsync(new JobFilterCriteria { MinSalary = 25_000_000m, IncludeNegotiable = true });
        Assert.Equal(5, case2.TotalItems);
        Assert.Contains(case2.Items, i => i.JobId == jNegotiable.JobId);

        // Ca 3: Filter [10tr, 15tr] -> khớp j15To25 (biên dưới bằng đúng 15tr) và jTo30 (min=0 <= 15tr); loại jFrom20 (20 > 15) và jUsd (25 > 15)
        var case3 = await search.SearchJobsAsync(new JobFilterCriteria { MinSalary = 10_000_000m, MaxSalary = 15_000_000m, IncludeNegotiable = false });
        Assert.Equal(2, case3.TotalItems);
        Assert.Contains(case3.Items, i => i.JobId == j15To25.JobId);
        Assert.Contains(case3.Items, i => i.JobId == jTo30.JobId);

        // Ca 4: Filter [35tr, 45tr] -> khớp jFrom20 (max=∞) và jUsd (25..50tr); loại j15To25 và jTo30
        var case4 = await search.SearchJobsAsync(new JobFilterCriteria { MinSalary = 35_000_000m, MaxSalary = 45_000_000m, IncludeNegotiable = false });
        Assert.Equal(2, case4.TotalItems);
        Assert.Contains(case4.Items, i => i.JobId == jFrom20.JobId);
        Assert.Contains(case4.Items, i => i.JobId == jUsd1kTo2k.JobId);

        // Ca 5: Filter MaxSalary = 18tr (không Min) -> khớp j15To25 (15 <= 18) và jTo30 (min=0 <= 18)
        var case5 = await search.SearchJobsAsync(new JobFilterCriteria { MaxSalary = 18_000_000m, IncludeNegotiable = false });
        Assert.Equal(2, case5.TotalItems);

        // Ca 6: Filter MinSalary = 55tr -> chỉ còn jFrom20 (max=∞), loại jUsd (max=50tr < 55tr)
        var case6 = await search.SearchJobsAsync(new JobFilterCriteria { MinSalary = 55_000_000m, IncludeNegotiable = false });
        Assert.Single(case6.Items);
        Assert.Equal(jFrom20.JobId, case6.Items[0].JobId);
    }

    [Fact]
    public async Task AC_S4A_13_RelevanceRanking_TitleGreaterThanSkillGreaterThanCompanyGreaterThanDescription()
    {
        using var db = TestDbHelper.CreateSqliteContext();
        var ctx = db.Context;
        var (cat, jt, _, _, comp, wp) = SeedBaseLookup(ctx);

        var userCompMatch = new tblUser { Username = "pycomp", Email = "py@test.vn", PasswordHash = "h", Role = "Employer", IsActive = true };
        ctx.Users.Add(userCompMatch);
        await ctx.SaveChangesAsync();

        var compPython = new tblCompany { UserId = userCompMatch.UserId, Name = "Python Studio", Slug = "python-studio", Status = "Approved" };
        ctx.Companies.Add(compPython);
        var skPython = new tblSkill { Name = "Python", Slug = "python", IsActive = true };
        ctx.Skills.Add(skPython);
        await ctx.SaveChangesAsync();

        var baseTime = DateTime.Now.AddDays(-1);

        var jDescOnly = new tblJob
        {
            CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
            Title = "Lập trình viên Backend", Slug = "backend-1", Description = "Yêu cầu biết Python cơ bản",
            WorkMode = "OnSite", ExpiresAt = DateTime.Now.AddDays(20), ApprovalStatus = "Published",
            SearchText = "lap trinh vien backend fpt software python", PublishedAt = baseTime
        };

        var jCompOnly = new tblJob
        {
            CompanyId = compPython.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
            Title = "Chuyên viên Kiểm thử", Slug = "qa-2", Description = "Kiểm thử ứng dụng",
            WorkMode = "OnSite", ExpiresAt = DateTime.Now.AddDays(20), ApprovalStatus = "Published",
            SearchText = "chuyen vien kiem thu python studio", PublishedAt = baseTime
        };

        var jSkillOnly = new tblJob
        {
            CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
            Title = "Kỹ sư Dữ liệu", Slug = "data-3", Description = "Phân tích dữ liệu lớn",
            WorkMode = "OnSite", ExpiresAt = DateTime.Now.AddDays(20), ApprovalStatus = "Published",
            SearchText = "ky su du lieu fpt software python", PublishedAt = baseTime
        };
        jSkillOnly.JobSkills.Add(new tblJobSkill { SkillId = skPython.SkillId });

        var jTitle = new tblJob
        {
            CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
            Title = "Senior Python Developer", Slug = "senior-python-developer", Description = "Phát triển API",
            WorkMode = "OnSite", ExpiresAt = DateTime.Now.AddDays(20), ApprovalStatus = "Published",
            SearchText = "senior python developer fpt software", PublishedAt = baseTime
        };

        // Cố tình add ngược thứ tự
        ctx.Jobs.AddRange(jDescOnly, jCompOnly, jSkillOnly, jTitle);
        await ctx.SaveChangesAsync();

        var (search, _, _) = CreateServices(ctx);
        var res = await search.SearchJobsAsync(new JobFilterCriteria { Keyword = "python", SortBy = "relevance" });

        Assert.Equal(4, res.TotalItems);
        Assert.Equal(new[] { jTitle.JobId, jSkillOnly.JobId, jCompOnly.JobId, jDescOnly.JobId },
            res.Items.Select(x => x.JobId).ToArray());
    }

    [Fact]
    public async Task AC_S4A_14_DetailAndSimilarJobs_RespectPublicVisibilityAndExcludeSelf()
    {
        using var db = TestDbHelper.CreateSqliteContext();
        var ctx = db.Context;
        var (cat, jt, _, _, comp, wp) = SeedBaseLookup(ctx);
        var otherCat = ctx.JobCategories.First(c => c.Slug == "ke-toan");

        var future = DateTime.Now.AddDays(20);
        var mainJob = new tblJob
        {
            CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
            Title = "Main IT Job", Slug = "main-it-job", Description = "Mô tả", WorkMode = "OnSite",
            ExpiresAt = future, ApprovalStatus = "Published", SearchText = "main it job", PublishedAt = DateTime.Now
        };
        var sameCatPublic = new tblJob
        {
            CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
            Title = "Similar IT Job", Slug = "similar-it-job", Description = "Mô tả", WorkMode = "OnSite",
            ExpiresAt = future, ApprovalStatus = "Published", SearchText = "similar it job", PublishedAt = DateTime.Now
        };
        var sameCatDraft = new tblJob
        {
            CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
            Title = "Draft IT Job", Slug = "draft-it-job", Description = "Mô tả", WorkMode = "OnSite",
            ExpiresAt = future, ApprovalStatus = "Draft", SearchText = "draft it job"
        };
        var otherCatPublic = new tblJob
        {
            CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = otherCat.CategoryId, JobTypeId = jt.JobTypeId,
            Title = "Other Cat Job", Slug = "other-cat-job", Description = "Mô tả", WorkMode = "OnSite",
            ExpiresAt = future, ApprovalStatus = "Published", SearchText = "other cat job", PublishedAt = DateTime.Now
        };

        ctx.Jobs.AddRange(mainJob, sameCatPublic, sameCatDraft, otherCatPublic);
        await ctx.SaveChangesAsync();

        var (search, _, _) = CreateServices(ctx);

        // Detail: đúng slug ok, sai slug -> null, tin Draft -> null
        var detailOk = await search.GetJobDetailAsync(mainJob.JobId, "main-it-job");
        Assert.NotNull(detailOk);
        Assert.Equal("Main IT Job", detailOk!.Title);
        Assert.Null(await search.GetJobDetailAsync(mainJob.JobId, "wrong-slug"));
        Assert.Null(await search.GetJobDetailAsync(sameCatDraft.JobId));

        // Similar: không chứa mainJob và không chứa sameCatDraft; ưu tiên sameCatPublic đứng đầu
        var similar = await search.GetSimilarJobsAsync(mainJob.JobId, 5);
        Assert.DoesNotContain(similar, s => s.JobId == mainJob.JobId);
        Assert.DoesNotContain(similar, s => s.JobId == sameCatDraft.JobId);
        Assert.Equal(2, similar.Count);
        Assert.Equal(sameCatPublic.JobId, similar[0].JobId);

        // Featured & Recent đều chỉ trả tin công khai
        var featured = await search.GetFeaturedJobsAsync(10);
        var recent = await search.GetRecentJobsAsync(10);
        Assert.DoesNotContain(featured, f => f.JobId == sameCatDraft.JobId);
        Assert.DoesNotContain(recent, r => r.JobId == sameCatDraft.JobId);
        Assert.Equal(3, recent.Count);
    }

    [Fact]
    public async Task AC_S4A_SkillMatchAndOr_And_PostedWithinDaysFilter()
    {
        using var db = TestDbHelper.CreateSqliteContext();
        var ctx = db.Context;
        var (cat, jt, _, _, comp, wp) = SeedBaseLookup(ctx);

        var skCSharp = new tblSkill { Name = "C#", Slug = "csharp", IsActive = true };
        var skSql = new tblSkill { Name = "SQL", Slug = "sql", IsActive = true };
        ctx.Skills.AddRange(skCSharp, skSql);
        await ctx.SaveChangesAsync();

        var future = DateTime.Now.AddDays(30);
        var jobBothRecent = new tblJob
        {
            CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
            Title = "Fullstack C# SQL", Slug = "fullstack-cs-sql", Description = "d", WorkMode = "OnSite",
            ExpiresAt = future, ApprovalStatus = "Published", SearchText = "fullstack c# sql", PublishedAt = DateTime.Now.AddDays(-1)
        };
        jobBothRecent.JobSkills.Add(new tblJobSkill { SkillId = skCSharp.SkillId });
        jobBothRecent.JobSkills.Add(new tblJobSkill { SkillId = skSql.SkillId });

        var jobOneOld = new tblJob
        {
            CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
            Title = "Backend C# Old", Slug = "backend-cs-old", Description = "d", WorkMode = "OnSite",
            ExpiresAt = future, ApprovalStatus = "Published", SearchText = "backend c#", PublishedAt = DateTime.Now.AddDays(-20)
        };
        jobOneOld.JobSkills.Add(new tblJobSkill { SkillId = skCSharp.SkillId });

        ctx.Jobs.AddRange(jobBothRecent, jobOneOld);
        await ctx.SaveChangesAsync();

        var (search, _, _) = CreateServices(ctx);

        var andRes = await search.SearchJobsAsync(new JobFilterCriteria
        {
            SkillIds = new List<int> { skCSharp.SkillId, skSql.SkillId },
            SkillMatch = "all"
        }, includeFilterOptions: false);
        Assert.Single(andRes.Items);
        Assert.Equal(jobBothRecent.JobId, andRes.Items[0].JobId);

        var orRes = await search.SearchJobsAsync(new JobFilterCriteria
        {
            SkillIds = new List<int> { skCSharp.SkillId, skSql.SkillId },
            SkillMatch = "any"
        }, includeFilterOptions: false);
        Assert.Equal(2, orRes.TotalItems);

        var within7 = await search.SearchJobsAsync(new JobFilterCriteria
        {
            PostedWithinDays = 7
        }, includeFilterOptions: false);
        Assert.Single(within7.Items);
        Assert.Equal(jobBothRecent.JobId, within7.Items[0].JobId);
    }
}
