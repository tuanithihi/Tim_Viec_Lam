using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using TimViecLam.Areas.Admin.Data;
using TimViecLam.Models;
using TimViecLam.Models.ViewModels;
using TimViecLam.Services;

namespace TimViecLam.Tests.Sprint4A;

/// <summary>
/// Kiểm thử tìm kiếm theo bán kính Haversine, phân trang ổn định, ghim bản đồ và đếm số lượng truy vấn SQL (N+1, slug lookup).
/// </summary>
public class Sprint4A_GeoRadiusMapAndQueryCountTests
{
    private static (IJobSearchService Search, IMemoryCache Cache) CreateSearch(DataContext ctx)
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        var geo = new GeoService(ctx, cache);
        var cat = new CategoryService(ctx, cache);
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Search:UsdToVnd"] = "25000" })
            .Build();
        return (new JobSearchService(ctx, geo, cat, cache, cfg), cache);
    }

    private static (tblCompany Comp, tblJobCategory Cat, tblJobType Type, tblProvince ProvHn, tblDistrict DistCg, tblProvince ProvHcm, tblDistrict DistQ1)
        SeedGeoLookup(DataContext ctx)
    {
        var provHn = new tblProvince { Code = "01", Name = "Hà Nội", FullName = "Thành phố Hà Nội", Slug = "ha-noi" };
        var provHcm = new tblProvince { Code = "79", Name = "TP. Hồ Chí Minh", FullName = "Thành phố Hồ Chí Minh", Slug = "tp-ho-chi-minh" };
        ctx.Provinces.AddRange(provHn, provHcm);
        ctx.SaveChanges();

        var distCg = new tblDistrict { ProvinceId = provHn.ProvinceId, Code = "005", Name = "Cầu Giấy", FullName = "Quận Cầu Giấy", Slug = "cau-giay" };
        var distQ1 = new tblDistrict { ProvinceId = provHcm.ProvinceId, Code = "760", Name = "Quận 1", FullName = "Quận 1", Slug = "quan-1" };
        ctx.Districts.AddRange(distCg, distQ1);

        var cat = new tblJobCategory { Name = "IT", Slug = "it", IsActive = true };
        ctx.JobCategories.Add(cat);
        var jt = new tblJobType { Name = "FullTime", Code = "FullTime", Slug = "fulltime", IsActive = true };
        ctx.JobTypes.Add(jt);

        var user = new tblUser { Username = "emp_geo", Email = "empgeo@test.vn", PasswordHash = "h", Role = "Employer", IsActive = true };
        ctx.Users.Add(user);
        ctx.SaveChanges();

        var comp = new tblCompany { UserId = user.UserId, Name = "GeoTech", Slug = "geotech", Status = "Approved" };
        ctx.Companies.Add(comp);
        ctx.SaveChanges();

        return (comp, cat, jt, provHn, distCg, provHcm, distQ1);
    }

    [Fact]
    public async Task AC_S4A_5_RadiusSearch_HaversineAccuracy_ExcludesOutsideAndRemote()
    {
        using var db = TestDbHelper.CreateSqliteContext();
        var ctx = db.Context;
        var (comp, cat, jt, provHn, distCg, provHcm, distQ1) = SeedGeoLookup(ctx);

        // Tâm tìm kiếm: Hồ Hoàn Kiếm, Hà Nội (21.028511, 105.854444)
        const double centerLat = 21.028511;
        const double centerLng = 105.854444;

        // Điểm 1 (gần ~0.7 km): Tràng Tiền (21.024500, 105.859500)
        // Điểm 2 (~6.78 km): FPT Tower Cầu Giấy (21.028511, 105.789123)
        // Điểm 3 (~1145 km): Quận 1 TP.HCM (10.771654, 106.704321)
        var wpNear = new tblWorkplace { CompanyId = comp.CompanyId, Name = "WP Gần", Address = "Tràng Tiền", ProvinceId = provHn.ProvinceId, DistrictId = distCg.DistrictId, Latitude = 21.024500, Longitude = 105.859500 };
        var wpMid = new tblWorkplace { CompanyId = comp.CompanyId, Name = "WP Trung bình", Address = "Cầu Giấy", ProvinceId = provHn.ProvinceId, DistrictId = distCg.DistrictId, Latitude = 21.028511, Longitude = 105.789123 };
        var wpFar = new tblWorkplace { CompanyId = comp.CompanyId, Name = "WP Xa", Address = "Quận 1", ProvinceId = provHcm.ProvinceId, DistrictId = distQ1.DistrictId, Latitude = 10.771654, Longitude = 106.704321 };
        ctx.Workplaces.AddRange(wpNear, wpMid, wpFar);
        await ctx.SaveChangesAsync();

        var future = DateTime.Now.AddDays(20);
        var jNear = new tblJob { CompanyId = comp.CompanyId, WorkplaceId = wpNear.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId, Title = "Job Near", Slug = "job-near", Description = "d", WorkMode = "OnSite", ExpiresAt = future, ApprovalStatus = "Published", SearchText = "job near", PublishedAt = DateTime.Now };
        var jMid = new tblJob { CompanyId = comp.CompanyId, WorkplaceId = wpMid.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId, Title = "Job Mid", Slug = "job-mid", Description = "d", WorkMode = "OnSite", ExpiresAt = future, ApprovalStatus = "Published", SearchText = "job mid", PublishedAt = DateTime.Now };
        var jFar = new tblJob { CompanyId = comp.CompanyId, WorkplaceId = wpFar.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId, Title = "Job Far", Slug = "job-far", Description = "d", WorkMode = "OnSite", ExpiresAt = future, ApprovalStatus = "Published", SearchText = "job far", PublishedAt = DateTime.Now };
        var jRemote = new tblJob { CompanyId = comp.CompanyId, WorkplaceId = null, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId, Title = "Job Remote", Slug = "job-remote", Description = "d", WorkMode = "Remote", ExpiresAt = future, ApprovalStatus = "Published", SearchText = "job remote", PublishedAt = DateTime.Now };
        ctx.Jobs.AddRange(jNear, jMid, jFar, jRemote);
        await ctx.SaveChangesAsync();

        var (search, _) = CreateSearch(ctx);

        // Bán kính 10 km -> có jNear và jMid, sắp xếp nearest -> jNear trước, jMid sau; loại jFar và jRemote
        var res10 = await search.SearchJobsAsync(new JobFilterCriteria
        {
            Lat = centerLat,
            Lng = centerLng,
            RadiusKm = 10,
            SortBy = "nearest"
        });

        Assert.Equal(2, res10.TotalItems);
        Assert.Equal(jNear.JobId, res10.Items[0].JobId);
        Assert.Equal(jMid.JobId, res10.Items[1].JobId);
        Assert.DoesNotContain(res10.Items, i => i.JobId == jRemote.JobId || i.JobId == jFar.JobId);

        // Kiểm tra sai số Haversine <= 1% cho jMid (đã biết ~6.78 km)
        double expectedKm = JobSearchService.CalculateHaversineKm(centerLat, centerLng, 21.028511, 105.789123);
        Assert.InRange(expectedKm, 6.7, 6.9);
        Assert.NotNull(res10.Items[1].DistanceKm);
        double relativeErr = Math.Abs(res10.Items[1].DistanceKm!.Value - expectedKm) / expectedKm;
        Assert.True(relativeErr <= 0.01, $"Sai số vượt 1%: {relativeErr:P2}");

        // Bán kính 5 km -> loại jMid (~6.78 km), chỉ còn jNear
        var res5 = await search.SearchJobsAsync(new JobFilterCriteria
        {
            Lat = centerLat,
            Lng = centerLng,
            RadiusKm = 5,
            SortBy = "nearest"
        });
        Assert.Single(res5.Items);
        Assert.Equal(jNear.JobId, res5.Items[0].JobId);

        // Điểm ngay trên biên: dùng đúng khoảng cách thực tế làm RadiusKm -> bao gồm điểm biên nhất quán
        var resExactBoundary = await search.SearchJobsAsync(new JobFilterCriteria
        {
            Lat = centerLat,
            Lng = centerLng,
            RadiusKm = expectedKm,
            SortBy = "nearest"
        });
        Assert.Contains(resExactBoundary.Items, i => i.JobId == jMid.JobId);
    }

    [Fact]
    public async Task AC_S4A_7_Pagination_AllPagesSumToTotalItems_NoDuplicatesOrMissing()
    {
        using var db = TestDbHelper.CreateSqliteContext();
        var ctx = db.Context;
        var (comp, cat, jt, provHn, distCg, _, _) = SeedGeoLookup(ctx);

        var wp = new tblWorkplace { CompanyId = comp.CompanyId, Name = "WP", Address = "HN", ProvinceId = provHn.ProvinceId, DistrictId = distCg.DistrictId, Latitude = 21.02, Longitude = 105.80 };
        ctx.Workplaces.Add(wp);
        await ctx.SaveChangesAsync();

        var future = DateTime.Now.AddDays(30);
        var sharedTime = DateTime.Now;
        for (int i = 1; i <= 23; i++)
        {
            ctx.Jobs.Add(new tblJob
            {
                CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
                Title = $"Job {i}", Slug = $"job-{i}", Description = "d", WorkMode = "OnSite",
                ExpiresAt = future, ApprovalStatus = "Published", SearchText = $"job {i}",
                PublishedAt = sharedTime // cố tình cùng timestamp để test secondary key JobId ổn định
            });
        }
        await ctx.SaveChangesAsync();

        var (search, _) = CreateSearch(ctx);

        var collectedIds = new List<int>();
        int totalPages = 0;
        int totalItems = 0;

        for (int page = 1; page <= 4; page++)
        {
            var res = await search.SearchJobsAsync(new JobFilterCriteria { Page = page, PageSize = 7, SortBy = "newest" }, includeFilterOptions: false);
            totalItems = res.TotalItems;
            totalPages = res.TotalPages;
            collectedIds.AddRange(res.Items.Select(x => x.JobId));
        }

        Assert.Equal(23, totalItems);
        Assert.Equal(4, totalPages);
        Assert.Equal(23, collectedIds.Count);
        Assert.Equal(23, collectedIds.Distinct().Count()); // không trùng, không thiếu

        // Trang vượt TotalPages trả mảng rỗng
        var overflow = await search.SearchJobsAsync(new JobFilterCriteria { Page = 10, PageSize = 7 }, includeFilterOptions: false);
        Assert.Empty(overflow.Items);
        Assert.Equal(23, overflow.TotalItems);
    }

    [Fact]
    public async Task AC_S4A_8_MapPins_Bounds_500CapTruncated_And_InvertedBoundsThrows()
    {
        using var db = TestDbHelper.CreateSqliteContext();
        var ctx = db.Context;
        var (comp, cat, jt, provHn, distCg, _, _) = SeedGeoLookup(ctx);

        var wpIn = new tblWorkplace { CompanyId = comp.CompanyId, Name = "Trong hộp", Address = "HN", ProvinceId = provHn.ProvinceId, DistrictId = distCg.DistrictId, Latitude = 21.028, Longitude = 105.80 };
        var wpOut = new tblWorkplace { CompanyId = comp.CompanyId, Name = "Ngoài hộp", Address = "HCM", ProvinceId = provHn.ProvinceId, DistrictId = distCg.DistrictId, Latitude = 10.77, Longitude = 106.70 };
        ctx.Workplaces.AddRange(wpIn, wpOut);
        await ctx.SaveChangesAsync();

        var future = DateTime.Now.AddDays(30);
        for (int i = 1; i <= 510; i++)
        {
            ctx.Jobs.Add(new tblJob
            {
                CompanyId = comp.CompanyId, WorkplaceId = wpIn.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
                Title = $"Pin {i}", Slug = $"pin-{i}", Description = "d", WorkMode = "OnSite",
                ExpiresAt = future, ApprovalStatus = "Published", SearchText = $"pin {i}", PublishedAt = DateTime.Now
            });
        }
        ctx.Jobs.Add(new tblJob
        {
            CompanyId = comp.CompanyId, WorkplaceId = wpOut.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
            Title = "Pin Out", Slug = "pin-out", Description = "d", WorkMode = "OnSite",
            ExpiresAt = future, ApprovalStatus = "Published", SearchText = "pin out", PublishedAt = DateTime.Now
        });
        await ctx.SaveChangesAsync();

        var (search, _) = CreateSearch(ctx);
        var boundsHn = new JobMapBounds { SwLat = 20.9, SwLng = 105.7, NeLat = 21.1, NeLng = 105.9 };

        var pinsRes = await search.GetMapPinsAsync(new JobFilterCriteria(), boundsHn);
        Assert.Equal(500, pinsRes.Count);
        Assert.True(pinsRes.Truncated);
        Assert.All(pinsRes.Pins, p => Assert.InRange(p.Latitude, 20.9, 21.1));

        // Hộp đảo ngược (Sw > Ne) -> ném ArgumentException (để API trả 400)
        await Assert.ThrowsAsync<ArgumentException>(() =>
            search.GetMapPinsAsync(new JobFilterCriteria(), new JobMapBounds { SwLat = 21.5, SwLng = 105.7, NeLat = 21.0, NeLng = 105.9 }));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            search.GetMapPinsAsync(new JobFilterCriteria(), new JobMapBounds { SwLat = 20.9, SwLng = 106.5, NeLat = 21.1, NeLng = 105.9 }));
    }

    [Fact]
    public async Task AC_S4A_9_QueryCount_SearchLeq6_MapLeq2_IndependentOfResultCount()
    {
        async Task<(int SearchQueries, int RadiusQueries, int MapQueries)> MeasureAsync(int seedCount)
        {
            using var db = TestDbHelper.CreateSqliteContext();
            var ctx = db.Context;
            var (comp, cat, jt, provHn, distCg, _, _) = SeedGeoLookup(ctx);

            var sk = new tblSkill { Name = "C#", Slug = "csharp", IsActive = true };
            ctx.Skills.Add(sk);
            var wp = new tblWorkplace { CompanyId = comp.CompanyId, Name = "WP", Address = "HN", ProvinceId = provHn.ProvinceId, DistrictId = distCg.DistrictId, Latitude = 21.028, Longitude = 105.80 };
            ctx.Workplaces.Add(wp);
            await ctx.SaveChangesAsync();

            var future = DateTime.Now.AddDays(30);
            for (int i = 1; i <= seedCount; i++)
            {
                var job = new tblJob
                {
                    CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
                    Title = $"Developer {i}", Slug = $"dev-{i}", Description = "Mô tả", WorkMode = "OnSite",
                    ExpiresAt = future, ApprovalStatus = "Published", SearchText = $"developer {i} c#", PublishedAt = DateTime.Now
                };
                job.JobSkills.Add(new tblJobSkill { SkillId = sk.SkillId });
                ctx.Jobs.Add(job);
            }
            await ctx.SaveChangesAsync();

            var (search, _) = CreateSearch(ctx);

            // Reset bộ đếm trước khi thực hiện truy vấn SearchJobsAsync (kể cả khi cache còn trống!)
            db.QueryCounter.Reset();
            var res = await search.SearchJobsAsync(new JobFilterCriteria { Keyword = "developer", Page = 1, PageSize = 12 });
            int searchCount = db.QueryCounter.QueryCount;
            Assert.Equal(seedCount, res.TotalItems);

            db.QueryCounter.Reset();
            var radiusRes = await search.SearchJobsAsync(new JobFilterCriteria { Lat = 21.028, Lng = 105.80, RadiusKm = 10, SortBy = "nearest" });
            int radiusCount = db.QueryCounter.QueryCount;
            Assert.Equal(seedCount, radiusRes.TotalItems);

            db.QueryCounter.Reset();
            var map = await search.GetMapPinsAsync(new JobFilterCriteria(), new JobMapBounds { SwLat = 20.9, SwLng = 105.7, NeLat = 21.1, NeLng = 105.9 });
            int mapCount = db.QueryCounter.QueryCount;
            Assert.Equal(seedCount, map.Count);

            return (searchCount, radiusCount, mapCount);
        }

        var m10 = await MeasureAsync(10);
        var m200 = await MeasureAsync(200);

        Assert.True(m10.SearchQueries <= 6, $"Search 10 bản ghi tốn {m10.SearchQueries} queries (> 6)");
        Assert.True(m200.SearchQueries <= 6, $"Search 200 bản ghi tốn {m200.SearchQueries} queries (> 6)");
        Assert.Equal(m10.SearchQueries, m200.SearchQueries); // không phụ thuộc số kết quả

        Assert.True(m10.RadiusQueries <= 6, $"Radius search 10 bản ghi tốn {m10.RadiusQueries} queries (> 6)");
        Assert.True(m200.RadiusQueries <= 6, $"Radius search 200 bản ghi tốn {m200.RadiusQueries} queries (> 6)");
        Assert.Equal(m10.RadiusQueries, m200.RadiusQueries);

        Assert.True(m10.MapQueries <= 2, $"Map 10 bản ghi tốn {m10.MapQueries} queries (> 2)");
        Assert.True(m200.MapQueries <= 2, $"Map 200 bản ghi tốn {m200.MapQueries} queries (> 2)");
        Assert.Equal(m10.MapQueries, m200.MapQueries);
    }

    [Fact]
    public async Task AC_S4A_10_FilterByProvinceAndDistrictSlug_DoesNotLoadEntireTables()
    {
        using var db = TestDbHelper.CreateSqliteContext();
        var ctx = db.Context;
        var (comp, cat, jt, provHn, distCg, provHcm, distQ1) = SeedGeoLookup(ctx);

        // Thêm thêm nhiều quận để xác minh không tải toàn bộ bảng tblDistrict
        for (int i = 1; i <= 50; i++)
        {
            ctx.Districts.Add(new tblDistrict
            {
                ProvinceId = provHcm.ProvinceId,
                Code = $"79{i:D2}",
                Name = $"Quận giả {i}",
                FullName = $"Quận giả {i}",
                Slug = $"quan-gia-{i}"
            });
        }
        var wpHn = new tblWorkplace { CompanyId = comp.CompanyId, Name = "WP HN", Address = "HN", ProvinceId = provHn.ProvinceId, DistrictId = distCg.DistrictId };
        var wpHcm = new tblWorkplace { CompanyId = comp.CompanyId, Name = "WP HCM", Address = "HCM", ProvinceId = provHcm.ProvinceId, DistrictId = distQ1.DistrictId };
        ctx.Workplaces.AddRange(wpHn, wpHcm);
        await ctx.SaveChangesAsync();

        var future = DateTime.Now.AddDays(30);
        ctx.Jobs.Add(new tblJob { CompanyId = comp.CompanyId, WorkplaceId = wpHn.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId, Title = "HN Job", Slug = "hn-job", Description = "d", WorkMode = "OnSite", ExpiresAt = future, ApprovalStatus = "Published", SearchText = "hn job", PublishedAt = DateTime.Now });
        ctx.Jobs.Add(new tblJob { CompanyId = comp.CompanyId, WorkplaceId = wpHcm.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId, Title = "HCM Job", Slug = "hcm-job", Description = "d", WorkMode = "OnSite", ExpiresAt = future, ApprovalStatus = "Published", SearchText = "hcm job", PublishedAt = DateTime.Now });
        await ctx.SaveChangesAsync();

        var (search, _) = CreateSearch(ctx);

        db.QueryCounter.Reset();
        var res = await search.SearchJobsAsync(new JobFilterCriteria
        {
            DistrictSlug = "cau-giay"
        }, includeFilterOptions: false);

        Assert.Single(res.Items);
        Assert.Equal("HN Job", res.Items[0].Title);

        // Mọi câu SELECT vào tblDistrict phải có WHERE lọc (theo Slug hoặc ProvinceId), không có câu SELECT * FROM tblDistrict không WHERE
        var districtQueries = db.QueryCounter.Commands
            .Where(c => c.Contains("FROM \"tblDistrict\"", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(districtQueries);
        Assert.All(districtQueries, sql => Assert.Contains("WHERE", sql, StringComparison.OrdinalIgnoreCase));

        // Lần gọi thứ 2 với cùng DistrictSlug dùng cache -> 0 query vào tblDistrict
        db.QueryCounter.Reset();
        var res2 = await search.SearchJobsAsync(new JobFilterCriteria { DistrictSlug = "cau-giay" }, includeFilterOptions: false);
        Assert.Single(res2.Items);
        Assert.DoesNotContain(db.QueryCounter.Commands, c => c.Contains("FROM \"tblDistrict\"", StringComparison.OrdinalIgnoreCase));
    }
}
