using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TimViecLam.Areas.Admin.Data;
using TimViecLam.Models;
using TimViecLam.Services;

namespace TimViecLam.Tests.Sprint4B;

/// <summary>
/// Đồng hồ giả kế thừa TimeProvider cho phép tua thời gian kiểm thử cửa sổ 30 phút của ViewCount.
/// </summary>
internal sealed class MutableTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;

    public MutableTimeProvider(DateTimeOffset initialUtcNow)
    {
        _utcNow = initialUtcNow;
    }

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}

/// <summary>
/// Kiểm thử tích hợp toàn bộ route công khai, chi tiết việc làm, ViewCount, XSS, Công ty, Blog và Liên hệ (Sprint 4B).
/// </summary>
public class Sprint4B_PublicRoutesAndFeaturesTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public Sprint4B_PublicRoutesAndFeaturesTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static async Task<string> ExtractAntiForgeryTokenAsync(HttpClient client, string url)
    {
        var html = await client.GetStringAsync(url);
        var match = Regex.Match(html, @"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""");
        if (!match.Success)
        {
            match = Regex.Match(html, @"value=""([^""]+)""[^>]*name=""__RequestVerificationToken""");
        }
        Assert.True(match.Success, $"Không tìm thấy __RequestVerificationToken trong HTML của {url}");
        return match.Groups[1].Value;
    }

    private (int PublishedJobId, string PublishedJobSlug, int PendingJobId, int RejectedJobId, int DraftJobId, int ExpiredJobId, string ApprovedCompSlug, string PendingCompSlug, string SuspendedCompSlug, string PublishedPostSlug, string DraftPostSlug)
        EnsureTestEntities(IServiceProvider sp)
    {
        using var scope = sp.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<DataContext>();

        var cat = ctx.JobCategories.First();
        var jt = ctx.JobTypes.First();
        var compApproved = ctx.Companies.First(c => c.Status == "Approved");
        var wp = ctx.Workplaces.First(w => w.CompanyId == compApproved.CompanyId);

        // Đảm bảo có tin chuẩn & các tin trạng thái đặc biệt
        var pubJob = ctx.Jobs.First(j => j.ApprovalStatus == "Published" && j.ExpiresAt > DateTime.Now && j.CompanyId == compApproved.CompanyId);

        tblJob GetOrCreateJob(string slug, string title, string status, DateTime expires, string desc = "<p>Mô tả chuẩn</p>")
        {
            var existing = ctx.Jobs.FirstOrDefault(j => j.Slug == slug);
            if (existing != null) return existing;
            var j = new tblJob
            {
                CompanyId = compApproved.CompanyId,
                WorkplaceId = wp.WorkplaceId,
                CategoryId = cat.CategoryId,
                JobTypeId = jt.JobTypeId,
                Title = title,
                Slug = slug,
                Description = desc,
                WorkMode = "OnSite",
                ExpiresAt = expires,
                ApprovalStatus = status,
                SearchText = SearchTextBuilder.BuildFromParts(title, compApproved.Name),
                PublishedAt = status == "Published" ? DateTime.Now : null
            };
            ctx.Jobs.Add(j);
            ctx.SaveChanges();
            return j;
        }

        var pendingJob = GetOrCreateJob("s4b-pending-job", "Tin Pending 4B", "Pending", DateTime.Now.AddDays(20));
        var rejectedJob = GetOrCreateJob("s4b-rejected-job", "Tin Rejected 4B", "Rejected", DateTime.Now.AddDays(20));
        var draftJob = GetOrCreateJob("s4b-draft-job", "Tin Draft 4B", "Draft", DateTime.Now.AddDays(20));
        var expiredJob = GetOrCreateJob("s4b-expired-job", "Tin Expired 4B", "Expired", DateTime.Now.AddDays(-5));

        tblCompany GetOrCreateCompany(string username, string slug, string status)
        {
            var c = ctx.Companies.FirstOrDefault(x => x.Slug == slug);
            if (c != null) return c;
            var u = new tblUser { Username = username, Email = $"{username}@test4b.vn", PasswordHash = "h", Role = "Employer", IsActive = true };
            ctx.Users.Add(u);
            ctx.SaveChanges();
            c = new tblCompany { UserId = u.UserId, Name = $"Company {slug}", Slug = slug, Status = status };
            ctx.Companies.Add(c);
            ctx.SaveChanges();
            return c;
        }

        var compPending = GetOrCreateCompany("emp_s4b_pend", "s4b-pending-company", "Pending");
        var compSuspended = GetOrCreateCompany("emp_s4b_susp", "s4b-suspended-company", "Suspended");

        var pubPost = ctx.Posts.First(p => p.IsPublished);
        var draftPost = ctx.Posts.FirstOrDefault(p => p.Slug == "s4b-unpublished-blog");
        if (draftPost == null)
        {
            draftPost = new tblPost
            {
                Title = "Bài viết nháp chưa xuất bản",
                Slug = "s4b-unpublished-blog",
                Summary = "Tóm tắt",
                Content = "<p>Nội dung nháp</p>",
                IsPublished = false
            };
            ctx.Posts.Add(draftPost);
            ctx.SaveChanges();
        }

        return (pubJob.JobId, pubJob.Slug, pendingJob.JobId, rejectedJob.JobId, draftJob.JobId, expiredJob.JobId,
            compApproved.Slug, compPending.Slug, compSuspended.Slug, pubPost.Slug, draftPost.Slug);
    }

    [Fact]
    public async Task AC_S4B_1_AllPublicRoutesReturn200_WrongSlug301_Missing404()
    {
        var ids = EnsureTestEntities(_factory.Services);
        var client = _factory.CreateClient();
        var noRedirectClient = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        foreach (var route in new[]
        {
            "/",
            "/viec-lam",
            "/viec-lam/ha-noi",
            "/viec-lam/ha-noi/cau-giay",
            $"/viec/{ids.PublishedJobSlug}-{ids.PublishedJobId}",
            "/cong-ty",
            $"/cong-ty/{ids.ApprovedCompSlug}",
            "/lien-he",
            "/blog",
            $"/blog/{ids.PublishedPostSlug}"
        })
        {
            var res = await client.GetAsync(route);
            Assert.True(res.StatusCode == HttpStatusCode.OK, $"Route {route} trả về {(int)res.StatusCode} thay vì 200");
        }

        // Slug sai + id đúng -> 301 về URL chuẩn
        var wrongSlugRes = await noRedirectClient.GetAsync($"/viec/slug-hoan-toan-sai-{ids.PublishedJobId}");
        Assert.Equal(HttpStatusCode.MovedPermanently, wrongSlugRes.StatusCode);
        Assert.Equal($"/viec/{ids.PublishedJobSlug}-{ids.PublishedJobId}", wrongSlugRes.Headers.Location?.ToString());

        // Id không tồn tại -> 404
        var notFoundRes = await client.GetAsync("/viec/khong-ton-tai-999999");
        Assert.Equal(HttpStatusCode.NotFound, notFoundRes.StatusCode);
    }

    [Fact]
    public async Task AC_S4B_2_NonPublicJobsReturn404_ExpiredJobReturns200WithBannerAndNoIndex()
    {
        var ids = EnsureTestEntities(_factory.Services);
        var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/viec/s4b-pending-job-{ids.PendingJobId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/viec/s4b-rejected-job-{ids.RejectedJobId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/viec/s4b-draft-job-{ids.DraftJobId}")).StatusCode);

        var expiredRes = await client.GetAsync($"/viec/s4b-expired-job-{ids.ExpiredJobId}");
        Assert.Equal(HttpStatusCode.OK, expiredRes.StatusCode);
        var html = await expiredRes.Content.ReadAsStringAsync();
        Assert.Contains("đã hết hạn", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("noindex", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AC_S4B_3_And_5_FilterFieldNames_PaginationPreservesFilters_Chips_EmptyAndOverflowPage()
    {
        EnsureTestEntities(_factory.Services);
        var client = _factory.CreateClient();

        // 1. Kiểm tra tên field khớp JobFilterCriteria và giữ filter khi phân trang / chip bỏ lọc
        using (var scope = _factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<DataContext>();
            var cat = ctx.JobCategories.First();
            var prov = ctx.Provinces.First(p => p.Slug == "ha-noi");
            var future = DateTime.Now.AddDays(20);
            var jt = ctx.JobTypes.First();
            var wp = ctx.Workplaces.First(w => w.ProvinceId == prov.ProvinceId);
            var comp = ctx.Companies.First(c => c.CompanyId == wp.CompanyId && c.Status == "Approved");

            // Bổ sung đủ > 12 tin khớp từ khóa "FilterTest4B" để sinh trang 2
            for (int i = 1; i <= 15; i++)
            {
                string slug = $"filter-test-4b-{i}";
                if (!ctx.Jobs.Any(j => j.Slug == slug))
                {
                    ctx.Jobs.Add(new tblJob
                    {
                        CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
                        Title = $"FilterTest4B Engineer {i}", Slug = slug, Description = "Mô tả",
                        SalaryMin = 15_000_000m, SalaryMax = 25_000_000m, SalaryUnit = "VND",
                        WorkMode = "OnSite", ExpiresAt = future, ApprovalStatus = "Published",
                        SearchText = $"filtertest4b engineer {i}", PublishedAt = DateTime.Now
                    });
                }
            }
            await ctx.SaveChangesAsync();

            var filterUrl = $"/viec-lam?Keyword=FilterTest4B&ProvinceId={prov.ProvinceId}&CategoryId={cat.CategoryId}&MinSalary=5000000&PageSize=5";
            var res = await client.GetAsync(filterUrl);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var html = await res.Content.ReadAsStringAsync();

            // Đúng tên trường khớp JobFilterCriteria
            foreach (var fieldName in new[]
            {
                "name=\"Keyword\"", "name=\"ProvinceId\"", "name=\"DistrictId\"", "name=\"WardId\"",
                "name=\"CategoryId\"", "name=\"JobTypeId\"", "name=\"WorkMode\"",
                "name=\"ExperienceLevel\"", "name=\"EducationLevel\"", "name=\"MinSalary\"",
                "name=\"MaxSalary\"", "name=\"IncludeNegotiable\"", "name=\"PostedWithinDays\"",
                "name=\"SortBy\"", "name=\"ViewMode\""
            })
            {
                Assert.Contains(fieldName, html);
            }

            // Link phân trang sang trang 2 giữ lại toàn bộ filter
            Assert.Contains("Page=2", html);
            Assert.Contains("Keyword=FilterTest4B", html);
            Assert.Contains($"ProvinceId={prov.ProvinceId}", html);
            Assert.Contains($"CategoryId={cat.CategoryId}", html);
            Assert.Contains("MinSalary=5000000", html);

            // Chip bộ lọc có liên kết bỏ từng tiêu chí
            Assert.Contains("Từ khóa: FilterTest4B", html);
            Assert.Contains("Bỏ lọc từ khóa", html);
        }

        // 2. AC-S4B.5: Trạng thái rỗng khi 0 kết quả & page=9999 không lỗi
        var emptyRes = await client.GetAsync("/viec-lam?Keyword=khongtontaixyz987654");
        Assert.Equal(HttpStatusCode.OK, emptyRes.StatusCode);
        var emptyHtml = await emptyRes.Content.ReadAsStringAsync();
        Assert.Contains("Không tìm thấy tin tuyển dụng phù hợp", emptyHtml);

        var overflowRes = await client.GetAsync("/viec-lam?Page=9999");
        Assert.Equal(HttpStatusCode.OK, overflowRes.StatusCode);
        var overflowHtml = await overflowRes.Content.ReadAsStringAsync();
        Assert.Contains("Không tìm thấy tin tuyển dụng phù hợp", overflowHtml);
    }

    [Fact]
    public async Task AC_S4B_4_XssPayloadInJobTitleAndDescription_IsEncodedAndSanitized()
    {
        var client = _factory.CreateClient();
        int xssJobId;
        string xssSlug = "s4b-xss-test-job";

        using (var scope = _factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<DataContext>();
            var existing = ctx.Jobs.FirstOrDefault(j => j.Slug == xssSlug);
            if (existing == null)
            {
                var comp = ctx.Companies.First(c => c.Status == "Approved");
                var cat = ctx.JobCategories.First();
                var jt = ctx.JobTypes.First();
                existing = new tblJob
                {
                    CompanyId = comp.CompanyId,
                    CategoryId = cat.CategoryId,
                    JobTypeId = jt.JobTypeId,
                    Title = "Dev <script>alert(1)</script> Senior",
                    Slug = xssSlug,
                    Description = "<p>An toàn <b>Bold</b></p><script>alert('xss')</script><img src=x onerror=\"alert(2)\">",
                    Requirements = "<a href=\"javascript:alert(3)\">BadLink</a><ul><li>Good</li></ul>",
                    WorkMode = "Remote",
                    ExpiresAt = DateTime.Now.AddDays(20),
                    ApprovalStatus = "Published",
                    SearchText = "dev senior xss4b",
                    PublishedAt = DateTime.Now
                };
                ctx.Jobs.Add(existing);
                await ctx.SaveChangesAsync();
            }
            xssJobId = existing.JobId;
        }

        var detailRes = await client.GetAsync($"/viec/{xssSlug}-{xssJobId}");
        Assert.Equal(HttpStatusCode.OK, detailRes.StatusCode);
        var html = await detailRes.Content.ReadAsStringAsync();

        Assert.DoesNotContain("<script>alert(1)</script>", html);
        Assert.DoesNotContain("<script>alert('xss')</script>", html);
        Assert.DoesNotContain("onerror=", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:alert", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("<b>Bold</b>", html);
        Assert.Contains("<ul><li>Good</li></ul>", html);
    }

    [Fact]
    public async Task AC_S4B_6_ViewCount_Session30Min_FakeClock_And_BotExclusion()
    {
        var fakeClock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.FromHours(7)));

        using var customFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                foreach (var d in services.Where(d => d.ServiceType == typeof(TimeProvider)).ToList())
                {
                    services.Remove(d);
                }
                services.AddSingleton<TimeProvider>(fakeClock);
            });
        });

        int targetJobId;
        string targetSlug = "s4b-viewcount-test";
        using (var scope = customFactory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<DataContext>();
            var job = ctx.Jobs.FirstOrDefault(j => j.Slug == targetSlug);
            if (job == null)
            {
                var comp = ctx.Companies.First(c => c.Status == "Approved");
                var cat = ctx.JobCategories.First();
                var jt = ctx.JobTypes.First();
                job = new tblJob
                {
                    CompanyId = comp.CompanyId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
                    Title = "ViewCount Test Job", Slug = targetSlug, Description = "<p>Test</p>",
                    WorkMode = "Remote", ExpiresAt = fakeClock.GetLocalNow().DateTime.AddDays(10),
                    ApprovalStatus = "Published", SearchText = "viewcount test", ViewCount = 0,
                    PublishedAt = fakeClock.GetLocalNow().DateTime
                };
                ctx.Jobs.Add(job);
                await ctx.SaveChangesAsync();
            }
            else
            {
                job.ViewCount = 0;
                await ctx.SaveChangesAsync();
            }
            targetJobId = job.JobId;
        }

        // Client giữ cookie session
        var client = customFactory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");

        // Request 1 -> ViewCount = 1
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/viec/{targetSlug}-{targetJobId}")).StatusCode);
        // Request 2 trong vòng 30 phút (cùng session) -> ViewCount vẫn = 1
        fakeClock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/viec/{targetSlug}-{targetJobId}")).StatusCode);

        using (var scope = customFactory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<DataContext>();
            Assert.Equal(1, ctx.Jobs.AsNoTracking().First(j => j.JobId == targetJobId).ViewCount);
        }

        // Tua đồng hồ giả quá 30 phút (15 + 16 = 31 phút từ lần đầu) -> tăng lên 2
        fakeClock.Advance(TimeSpan.FromMinutes(16));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/viec/{targetSlug}-{targetJobId}")).StatusCode);

        // Request bằng Googlebot -> không tăng (vẫn = 2)
        var botClient = customFactory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        botClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)");
        Assert.Equal(HttpStatusCode.OK, (await botClient.GetAsync($"/viec/{targetSlug}-{targetJobId}")).StatusCode);

        using (var scope = customFactory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<DataContext>();
            Assert.Equal(2, ctx.Jobs.AsNoTracking().First(j => j.JobId == targetJobId).ViewCount);
        }
    }

    [Fact]
    public async Task AC_S4B_10_ContactForm_SaveValid_RejectInvalidHoneypotAndRateLimit()
    {
        using var isolatedFactory = _factory.WithWebHostBuilder(_ => { });
        var client = isolatedFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true,
            AllowAutoRedirect = false
        });

        // 1. Gửi thiếu trường bắt buộc -> 400 BadRequest, không lưu
        var token1 = await ExtractAntiForgeryTokenAsync(client, "/lien-he");
        var badRes = await client.PostAsync("/lien-he", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token1,
            ["FullName"] = "",
            ["Email"] = "invalid-email",
            ["Subject"] = "Hi",
            ["Message"] = "short"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);

        // 2. Honeypot có giá trị -> 400 BadRequest, không lưu
        var token2 = await ExtractAntiForgeryTokenAsync(client, "/lien-he");
        var hpRes = await client.PostAsync("/lien-he", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token2,
            ["FullName"] = "Bot User",
            ["Email"] = "bot@spam.vn",
            ["Subject"] = "Spam subject",
            ["Message"] = "Noi dung spam du 10 ky tu",
            ["WebsiteUrl"] = "https://spam.example.com"
        }));
        Assert.Equal(HttpStatusCode.BadRequest, hpRes.StatusCode);

        // 3. Gửi hợp lệ -> Redirect 302 và lưu được vào tblContact
        var token3 = await ExtractAntiForgeryTokenAsync(client, "/lien-he");
        var uniqueEmail = $"contact_{Guid.NewGuid():N}@test.vn";
        var okRes = await client.PostAsync("/lien-he", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token3,
            ["FullName"] = "Nguyễn Văn Test",
            ["Email"] = uniqueEmail,
            ["Phone"] = "0912345678",
            ["Subject"] = "Hỗ trợ tìm việc làm",
            ["Message"] = "Tôi cần hỗ trợ kiểm tra hồ sơ ứng tuyển trên hệ thống.",
            ["WebsiteUrl"] = ""
        }));
        Assert.Equal(HttpStatusCode.Redirect, okRes.StatusCode);

        using (var scope = isolatedFactory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<DataContext>();
            var saved = await ctx.Contacts.FirstOrDefaultAsync(c => c.Email == uniqueEmail);
            Assert.NotNull(saved);
            Assert.Equal("Nguyễn Văn Test", saved!.FullName);
        }

        // 4. Vượt rate limit (> 8 POST / phút) -> 429 TooManyRequests
        HttpStatusCode lastStatus = HttpStatusCode.OK;
        for (int i = 0; i < 12; i++)
        {
            var r = await client.PostAsync("/lien-he", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token3,
                ["FullName"] = "Rate Test",
                ["Email"] = "rate@test.vn",
                ["Subject"] = "Rate limit test",
                ["Message"] = "Noi dung kiem thu gioi han tan suat."
            }));
            lastStatus = r.StatusCode;
            if (lastStatus == HttpStatusCode.TooManyRequests) break;
        }
        Assert.Equal(HttpStatusCode.TooManyRequests, lastStatus);
    }

    [Fact]
    public async Task AC_S4B_11_AutocompleteSuggest_KeToanAndEmpty()
    {
        var client = _factory.CreateClient();

        var res = await client.GetAsync("/api/jobs/suggest?q=" + Uri.EscapeDataString("ke toan"));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        var suggestions = json.GetProperty("suggestions").EnumerateArray()
            .Select(x => x.GetProperty("text").GetString() ?? string.Empty)
            .ToList();
        Assert.Contains(suggestions, s => s.Contains("Kế toán", StringComparison.OrdinalIgnoreCase));

        var emptyRes = await client.GetAsync("/api/jobs/suggest?q=");
        Assert.Equal(HttpStatusCode.OK, emptyRes.StatusCode);
        var emptyJson = JsonDocument.Parse(await emptyRes.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(0, emptyJson.GetProperty("suggestions").GetArrayLength());
    }

    [Fact]
    public async Task AC_S4B_12_CompanyDirectoryAndDetail_OnlyApproved_SuspendedAndPendingReturn404()
    {
        var ids = EnsureTestEntities(_factory.Services);
        var client = _factory.CreateClient();

        var listRes = await client.GetAsync("/cong-ty");
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        var listHtml = await listRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain(ids.PendingCompSlug, listHtml);
        Assert.DoesNotContain(ids.SuspendedCompSlug, listHtml);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/cong-ty/{ids.ApprovedCompSlug}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/cong-ty/{ids.PendingCompSlug}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/cong-ty/{ids.SuspendedCompSlug}")).StatusCode);
    }

    [Fact]
    public async Task AC_S4B_13_Blog_UnpublishedReturns404_MaliciousContentSanitizedOnRender()
    {
        var ids = EnsureTestEntities(_factory.Services);
        var client = _factory.CreateClient();

        // Bài chưa xuất bản -> 404
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/blog/{ids.DraftPostSlug}")).StatusCode);

        // Chèn bài có nội dung độc hại trực tiếp vào DB
        string xssPostSlug = "s4b-xss-blog-post";
        using (var scope = _factory.Services.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<DataContext>();
            if (!ctx.Posts.Any(p => p.Slug == xssPostSlug))
            {
                ctx.Posts.Add(new tblPost
                {
                    Title = "Blog bảo mật XSS",
                    Slug = xssPostSlug,
                    Summary = "Tóm tắt",
                    Content = "<p>Nội dung sạch</p><script>alert('blogxss')</script><img src=x onerror=\"alert(9)\">",
                    IsPublished = true,
                    PublishedAt = DateTime.Now
                });
                await ctx.SaveChangesAsync();
            }
        }

        var blogRes = await client.GetAsync($"/blog/{xssPostSlug}");
        Assert.Equal(HttpStatusCode.OK, blogRes.StatusCode);
        var html = await blogRes.Content.ReadAsStringAsync();

        Assert.Contains("Nội dung sạch", html);
        Assert.DoesNotContain("<script>alert('blogxss')</script>", html);
        Assert.DoesNotContain("onerror=", html, StringComparison.OrdinalIgnoreCase);
    }
}
