using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimViecLam.Areas.Admin.Data;
using TimViecLam.Helpers;
using TimViecLam.Models;
using TimViecLam.Models.ViewModels;
using TimViecLam.Services;

namespace TimViecLam.Tests.Sprint4A;

/// <summary>
/// Kiểm thử bảo mật/đầu vào xấu (AC-S4A.6), FormatSalary (AC-S4A.11) và các endpoint API JSON (AC-S4A.12).
/// </summary>
public class Sprint4A_SecurityHelpersAndApiTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public Sprint4A_SecurityHelpersAndApiTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private void SeedApiTestData()
    {
        using var scope = _factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<DataContext>();
        if (ctx.Jobs.Any()) return;

        var prov = new tblProvince { Code = "01", Name = "Hà Nội", FullName = "Thành phố Hà Nội", Slug = "ha-noi" };
        ctx.Provinces.Add(prov);
        ctx.SaveChanges();

        var dist = new tblDistrict { ProvinceId = prov.ProvinceId, Code = "001", Name = "Cầu Giấy", FullName = "Quận Cầu Giấy", Slug = "cau-giay" };
        ctx.Districts.Add(dist);

        var cat = new tblJobCategory { Name = "Công nghệ thông tin", Slug = "cntt", IsActive = true };
        var jt = new tblJobType { Name = "Toàn thời gian", Code = "FullTime", Slug = "toan-thoi-gian", IsActive = true };
        ctx.JobCategories.Add(cat);
        ctx.JobTypes.Add(jt);

        var skill = new tblSkill { Name = ".NET", Slug = "dotnet", IsActive = true };
        ctx.Skills.Add(skill);

        var user = new tblUser { Username = "apiemp", Email = "apiemp@test.vn", PasswordHash = "h", Role = "Employer", IsActive = true };
        ctx.Users.Add(user);
        ctx.SaveChanges();

        var comp = new tblCompany { UserId = user.UserId, Name = "Tech API Corp", Slug = "tech-api-corp", Status = "Approved" };
        ctx.Companies.Add(comp);
        ctx.SaveChanges();

        var wp = new tblWorkplace
        {
            CompanyId = comp.CompanyId, Name = "VP Cầu Giấy", Address = "10 Phạm Văn Bạch",
            ProvinceId = prov.ProvinceId, DistrictId = dist.DistrictId, Latitude = 21.0285, Longitude = 105.7891
        };
        ctx.Workplaces.Add(wp);
        ctx.SaveChanges();

        var job = new tblJob
        {
            CompanyId = comp.CompanyId,
            WorkplaceId = wp.WorkplaceId,
            CategoryId = cat.CategoryId,
            JobTypeId = jt.JobTypeId,
            Title = "Lập trình viên .NET Senior",
            Slug = "lap-trinh-vien-net-senior",
            Description = "Xây dựng API ASP.NET Core",
            SalaryMin = 20_000_000m,
            SalaryMax = 35_000_000m,
            SalaryUnit = "VND",
            WorkMode = "OnSite",
            ExpiresAt = DateTime.Now.AddDays(30),
            ApprovalStatus = "Published",
            IsFeatured = true,
            SearchText = SearchTextBuilder.BuildFromParts("Lập trình viên .NET Senior", comp.Name, ".NET"),
            PublishedAt = DateTime.Now
        };
        job.JobSkills.Add(new tblJobSkill { SkillId = skill.SkillId });
        ctx.Jobs.Add(job);
        ctx.SaveChanges();
    }

    [Theory]
    [InlineData(15000000, 25000000, "VND", false, "15 - 25 triệu")]
    [InlineData(20000000, null, "VND", false, "Từ 20 triệu")]
    [InlineData(null, 30000000, "VND", false, "Đến 30 triệu")]
    [InlineData(null, null, "VND", true, "Thỏa thuận")]
    [InlineData(15000000, 25000000, "VND", true, "Thỏa thuận")]
    [InlineData(1000, 2000, "USD", false, "1.000 - 2.000 USD")]
    [InlineData(0, 0, "VND", false, "Thỏa thuận")]
    [InlineData(null, null, "VND", false, "Thỏa thuận")]
    [InlineData(25000000, 15000000, "VND", false, "15 - 25 triệu")] // min > max tự xử lý
    [InlineData(20000000, 20000000, "VND", false, "20 triệu")]
    [InlineData(15500000, 25000000, "VND", false, "15,5 - 25 triệu")]
    [InlineData(1500, null, "USD", false, "Từ 1.500 USD")]
    public void AC_S4A_11_FormatSalary_AllExamplesAndEdgeCases(
        int? minI, int? maxI, string unit, bool isNegotiable, string expected)
    {
        decimal? min = minI.HasValue ? Convert.ToDecimal(minI.Value) : null;
        decimal? max = maxI.HasValue ? Convert.ToDecimal(maxI.Value) : null;

        var actual = DisplayHelper.FormatSalary(min, max, unit, isNegotiable);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task AC_S4A_6_BadInputsAndSqlInjection_DoNotThrow500OrCorruptDb()
    {
        SeedApiTestData();
        using var scope = _factory.Services.CreateScope();
        var search = scope.ServiceProvider.GetRequiredService<IJobSearchService>();
        var ctx = scope.ServiceProvider.GetRequiredService<DataContext>();

        int countBefore = await ctx.Jobs.CountAsync();
        string longKeyword = new('a', 5000);

        // 1. Gọi service trực tiếp với đầu vào xấu -> không throw exception
        var r1 = await search.SearchJobsAsync(new JobFilterCriteria { Lat = 999, Lng = 105, RadiusKm = 10 });
        Assert.Empty(r1.Items);

        var r2 = await search.SearchJobsAsync(new JobFilterCriteria { Lat = 21, Lng = 105, RadiusKm = -5 });
        Assert.Empty(r2.Items);

        var r3 = await search.SearchJobsAsync(new JobFilterCriteria { Page = -1, PageSize = 100000 });
        Assert.Equal(1, r3.Page);
        Assert.Equal(50, r3.PageSize);

        var r4 = await search.SearchJobsAsync(new JobFilterCriteria { Keyword = longKeyword });
        Assert.Empty(r4.Items);

        var r5 = await search.SearchJobsAsync(new JobFilterCriteria { Keyword = "'; DROP TABLE tblJob; --" });
        Assert.Empty(r5.Items);

        // DB vẫn còn nguyên vẹn
        Assert.Equal(countBefore, await ctx.Jobs.CountAsync());
    }

    [Fact]
    public async Task AC_S4A_6_And_12_ApiEndpoints_ReturnExpectedStatusAndSchemas()
    {
        SeedApiTestData();
        var client = _factory.CreateClient();

        // 1. GET /api/jobs/search hợp lệ -> 200 OK & đúng schema
        var searchResp = await client.GetAsync("/api/jobs/search?keyword=dotnet&page=-1&pageSize=100000");
        Assert.Equal(HttpStatusCode.OK, searchResp.StatusCode);

        var searchJson = JsonDocument.Parse(await searchResp.Content.ReadAsStringAsync()).RootElement;
        Assert.True(searchJson.TryGetProperty("items", out var itemsProp));
        Assert.True(searchJson.TryGetProperty("totalItems", out var totalProp));
        Assert.True(searchJson.TryGetProperty("page", out var pageProp));
        Assert.True(searchJson.TryGetProperty("pageSize", out var pageSizeProp));
        Assert.True(searchJson.TryGetProperty("totalPages", out _));
        Assert.Equal(1, pageProp.GetInt32());
        Assert.Equal(50, pageSizeProp.GetInt32());
        Assert.True(totalProp.GetInt32() >= 1);
        Assert.Equal(totalProp.GetInt32(), itemsProp.GetArrayLength());

        // 2. GET /api/jobs/search với từ khóa 5000 ký tự và SQL injection -> 200 OK an toàn
        var longKw = new string('x', 5000);
        var badKwResp = await client.GetAsync($"/api/jobs/search?keyword={Uri.EscapeDataString(longKw)}");
        Assert.Equal(HttpStatusCode.OK, badKwResp.StatusCode);

        var sqliResp = await client.GetAsync("/api/jobs/search?keyword=" + Uri.EscapeDataString("'; DROP TABLE tblJob; --"));
        Assert.Equal(HttpStatusCode.OK, sqliResp.StatusCode);

        // 3. GET /api/jobs/search tham số xấu -> 400 BadRequest kèm message
        foreach (var badUrl in new[]
        {
            "/api/jobs/search?lat=999&lng=105&radiusKm=10",
            "/api/jobs/search?lat=21&lng=105&radiusKm=-5",
            "/api/jobs/search?minSalary=30000000&maxSalary=10000000",
            "/api/jobs/search?sortBy=nearest"
        })
        {
            var errResp = await client.GetAsync(badUrl);
            Assert.Equal(HttpStatusCode.BadRequest, errResp.StatusCode);
            var errJson = JsonDocument.Parse(await errResp.Content.ReadAsStringAsync()).RootElement;
            Assert.True(errJson.TryGetProperty("message", out var msgProp));
            Assert.False(string.IsNullOrWhiteSpace(msgProp.GetString()));
        }

        // 4. GET /api/jobs/map hợp lệ -> 200 OK & đúng schema
        var mapResp = await client.GetAsync("/api/jobs/map?swLat=20.9&swLng=105.7&neLat=21.1&neLng=105.9");
        Assert.Equal(HttpStatusCode.OK, mapResp.StatusCode);
        var mapJson = JsonDocument.Parse(await mapResp.Content.ReadAsStringAsync()).RootElement;
        Assert.True(mapJson.TryGetProperty("pins", out var pinsProp));
        Assert.True(mapJson.TryGetProperty("count", out var countProp));
        Assert.True(mapJson.TryGetProperty("truncated", out var truncProp));
        Assert.True(countProp.GetInt32() >= 1);
        Assert.False(truncProp.GetBoolean());
        Assert.Equal(countProp.GetInt32(), pinsProp.GetArrayLength());

        // 5. GET /api/jobs/map thiếu bounds hoặc bounds đảo ngược -> 400 BadRequest
        var mapMissing = await client.GetAsync("/api/jobs/map?swLat=20.9");
        Assert.Equal(HttpStatusCode.BadRequest, mapMissing.StatusCode);

        var mapInverted = await client.GetAsync("/api/jobs/map?swLat=21.5&swLng=105.7&neLat=21.0&neLng=105.9");
        Assert.Equal(HttpStatusCode.BadRequest, mapInverted.StatusCode);

        // 6. GET /api/jobs/suggest -> 200 OK, <= 8 gợi ý
        var sugResp = await client.GetAsync("/api/jobs/suggest?prefix=lap");
        Assert.Equal(HttpStatusCode.OK, sugResp.StatusCode);
        var sugJson = JsonDocument.Parse(await sugResp.Content.ReadAsStringAsync()).RootElement;
        Assert.True(sugJson.TryGetProperty("suggestions", out var sugProp));
        Assert.True(sugProp.GetArrayLength() >= 1 && sugProp.GetArrayLength() <= 8);

        var sugEmptyResp = await client.GetAsync("/api/jobs/suggest?prefix=");
        Assert.Equal(HttpStatusCode.OK, sugEmptyResp.StatusCode);
        var sugEmptyJson = JsonDocument.Parse(await sugEmptyResp.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(0, sugEmptyJson.GetProperty("suggestions").GetArrayLength());
    }
}
