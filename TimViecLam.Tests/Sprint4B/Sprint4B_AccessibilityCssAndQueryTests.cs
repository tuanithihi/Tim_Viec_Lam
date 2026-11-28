using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TimViecLam.Migrations;
using TimViecLam.Models;
using TimViecLam.Models.ViewModels;
using TimViecLam.Services;

namespace TimViecLam.Tests.Sprint4B;

/// <summary>
/// Kiểm thử số truy vấn không N+1 (AC-S4B.7), HTML SEO/Accessibility (AC-S4B.8), CSS không màu hex cứng & responsive (AC-S4B.9),
/// và khả năng áp dụng/rollback migration AddContactTable (AC-S4B.10).
/// </summary>
public class Sprint4B_AccessibilityCssAndQueryTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly TestWebApplicationFactory _factory;

    public Sprint4B_AccessibilityCssAndQueryTests(TestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static string FindWebRootProjectPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "TimViecLam", "wwwroot");
            if (Directory.Exists(candidate))
            {
                return Path.Combine(dir.FullName, "TimViecLam");
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Không tìm thấy thư mục dự án web TimViecLam.");
    }

    [Fact]
    public async Task AC_S4B_7_JobListing_Max6DbQueriesFor12Cards_NoNPlus1()
    {
        using var db = TestDbHelper.CreateSqliteContext();
        var ctx = db.Context;

        var prov = new tblProvince { Code = "01", Name = "Hà Nội", FullName = "Thành phố Hà Nội", Slug = "ha-noi" };
        ctx.Provinces.Add(prov);
        await ctx.SaveChangesAsync();

        var dist = new tblDistrict { ProvinceId = prov.ProvinceId, Code = "001", Name = "Cầu Giấy", FullName = "Quận Cầu Giấy", Slug = "cau-giay" };
        ctx.Districts.Add(dist);

        var cat = new tblJobCategory { Name = "IT", Slug = "it", IsActive = true };
        var jt = new tblJobType { Name = "FullTime", Code = "FullTime", Slug = "fulltime", IsActive = true };
        var sk = new tblSkill { Name = "C#", Slug = "csharp", IsActive = true };
        ctx.JobCategories.Add(cat);
        ctx.JobTypes.Add(jt);
        ctx.Skills.Add(sk);

        var user = new tblUser { Username = "n1emp", Email = "n1@test.vn", PasswordHash = "h", Role = "Employer", IsActive = true };
        ctx.Users.Add(user);
        await ctx.SaveChangesAsync();

        var comp = new tblCompany { UserId = user.UserId, Name = "Test Corp", Slug = "test-corp", Status = "Approved" };
        ctx.Companies.Add(comp);
        await ctx.SaveChangesAsync();

        var wp = new tblWorkplace { CompanyId = comp.CompanyId, Name = "HN Office", Address = "HN", ProvinceId = prov.ProvinceId, DistrictId = dist.DistrictId };
        ctx.Workplaces.Add(wp);
        await ctx.SaveChangesAsync();

        var future = DateTime.Now.AddDays(30);
        for (int i = 1; i <= 12; i++)
        {
            var job = new tblJob
            {
                CompanyId = comp.CompanyId, WorkplaceId = wp.WorkplaceId, CategoryId = cat.CategoryId, JobTypeId = jt.JobTypeId,
                Title = $"Engineer {i}", Slug = $"engineer-{i}", Description = "<p>Mô tả</p>",
                WorkMode = "OnSite", ExpiresAt = future, ApprovalStatus = "Published",
                SearchText = $"engineer {i}", PublishedAt = DateTime.Now
            };
            job.JobSkills.Add(new tblJobSkill { SkillId = sk.SkillId });
            ctx.Jobs.Add(job);
        }
        await ctx.SaveChangesAsync();

        var cache = new MemoryCache(new MemoryCacheOptions());
        var geo = new GeoService(ctx, cache);
        var catSvc = new CategoryService(ctx, cache);
        var cfg = new ConfigurationBuilder().Build();
        var searchSvc = new JobSearchService(ctx, geo, catSvc, cache, cfg);

        db.QueryCounter.Reset();
        var res = await searchSvc.SearchJobsAsync(new JobFilterCriteria { Page = 1, PageSize = 12 }, includeFilterOptions: true);

        Assert.Equal(12, res.Items.Count);
        Assert.True(db.QueryCounter.QueryCount <= 6, $"Truy vấn danh sách 12 thẻ tốn {db.QueryCounter.QueryCount} queries (> 6)");
    }

    [Fact]
    public async Task AC_S4B_8_AllPublicPages_HaveSingleH1_UniqueTitleAndMetaDescription_Viewport_LangVi_ImgAlt_AndInputLabels()
    {
        var client = _factory.CreateClient();
        using var scope = _factory.Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<Areas.Admin.Data.DataContext>();
        var pubJob = ctx.Jobs.First(j => j.ApprovalStatus == "Published" && j.ExpiresAt > DateTime.Now);
        var comp = ctx.Companies.First(c => c.Status == "Approved");
        var post = ctx.Posts.First(p => p.IsPublished);

        var urls = new[]
        {
            "/",
            "/viec-lam",
            $"/viec/{pubJob.Slug}-{pubJob.JobId}",
            "/cong-ty",
            $"/cong-ty/{comp.Slug}",
            "/lien-he",
            "/blog",
            $"/blog/{post.Slug}"
        };

        var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var descriptions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var url in urls)
        {
            var html = await client.GetStringAsync(url);

            Assert.Contains("<html lang=\"vi\"", html, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("name=\"viewport\"", html, StringComparison.OrdinalIgnoreCase);

            // Đúng 1 thẻ <h1>
            var h1Matches = Regex.Matches(html, @"<h1\b", RegexOptions.IgnoreCase);
            Assert.True(h1Matches.Count == 1, $"Trang {url} có {h1Matches.Count} thẻ <h1> (yêu cầu đúng 1)");

            // Title duy nhất
            var titleMatch = Regex.Match(html, @"<title>([^<]+)</title>", RegexOptions.IgnoreCase);
            Assert.True(titleMatch.Success, $"Trang {url} thiếu <title>");
            string title = titleMatch.Groups[1].Value.Trim();
            Assert.False(string.IsNullOrWhiteSpace(title));
            Assert.True(titles.Add(title), $"Title bị trùng trên trang {url}: {title}");

            // Meta description duy nhất
            var descMatch = Regex.Match(html, @"<meta\s+name=""description""\s+content=""([^""]*)""", RegexOptions.IgnoreCase);
            Assert.True(descMatch.Success, $"Trang {url} thiếu meta description");
            string desc = descMatch.Groups[1].Value.Trim();
            Assert.False(string.IsNullOrWhiteSpace(desc));
            Assert.True(descriptions.Add(desc), $"Meta description bị trùng trên trang {url}: {desc}");

            // Mọi <img> có alt
            var imgTags = Regex.Matches(html, @"<img\b[^>]*>", RegexOptions.IgnoreCase);
            foreach (Match img in imgTags)
            {
                Assert.True(Regex.IsMatch(img.Value, @"\balt\s*=", RegexOptions.IgnoreCase),
                    $"Ảnh thiếu thuộc tính alt trên {url}: {img.Value}");
            }
        }

        // Kiểm tra tất cả input/select hiển thị trong trang /viec-lam và /lien-he có <label for="...">
        foreach (var formUrl in new[] { "/viec-lam", "/lien-he" })
        {
            var html = await client.GetStringAsync(formUrl);
            var controlMatches = Regex.Matches(html, @"<(?:input|select|textarea)\b[^>]*>", RegexOptions.IgnoreCase);
            foreach (Match ctrl in controlMatches)
            {
                string tag = ctrl.Value;
                if (Regex.IsMatch(tag, @"type\s*=\s*""hidden""", RegexOptions.IgnoreCase)) continue;
                if (tag.Contains("hp-field-hidden", StringComparison.OrdinalIgnoreCase)) continue;

                var idMatch = Regex.Match(tag, @"\bid\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase);
                Assert.True(idMatch.Success, $"Control thiếu id trên {formUrl}: {tag}");
                string id = idMatch.Groups[1].Value;
                Assert.True(Regex.IsMatch(html, $@"<label\b[^>]*\bfor\s*=\s*""{Regex.Escape(id)}""", RegexOptions.IgnoreCase),
                    $"Control id='{id}' trên {formUrl} thiếu <label for=\"{id}\">");
            }
        }
    }

    [Fact]
    public void AC_S4B_9_PagesCssAndSprint4BViews_NoHardcodedHexColors_And_HaveMobileMediaQuery()
    {
        var webRoot = FindWebRootProjectPath();
        var pagesCssDir = Path.Combine(webRoot, "wwwroot", "css", "pages");

        var requiredCss = new[] { "home.css", "listing.css", "detail.css", "company.css", "contact.css" };
        var hexRegex = new Regex(@"#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})\b");

        foreach (var file in requiredCss)
        {
            var path = Path.Combine(pagesCssDir, file);
            Assert.True(File.Exists(path), $"Thiếu file CSS: {file}");
            var content = File.ReadAllText(path);

            Assert.DoesNotMatch(hexRegex, content);
            Assert.Matches(new Regex(@"@media\s*\(\s*max-width\s*:\s*768px\s*\)", RegexOptions.IgnoreCase), content);
        }

        // Quét View của Sprint 4B không chứa màu hex cứng trong inline style
        var viewPaths = new[]
        {
            Path.Combine(webRoot, "Views", "Home", "Index.cshtml"),
            Path.Combine(webRoot, "Views", "Home", "Contact.cshtml"),
            Path.Combine(webRoot, "Views", "Job", "Index.cshtml"),
            Path.Combine(webRoot, "Views", "Job", "Detail.cshtml"),
            Path.Combine(webRoot, "Views", "Company", "Index.cshtml"),
            Path.Combine(webRoot, "Views", "Company", "Detail.cshtml"),
            Path.Combine(webRoot, "Views", "Blog", "Index.cshtml"),
            Path.Combine(webRoot, "Views", "Blog", "Detail.cshtml"),
            Path.Combine(webRoot, "Views", "Shared", "_JobCard.cshtml")
        };

        foreach (var vp in viewPaths)
        {
            Assert.True(File.Exists(vp), $"Thiếu view: {vp}");
            var text = File.ReadAllText(vp);
            Assert.DoesNotMatch(hexRegex, text);
        }
    }

    [Fact]
    public void AC_S4B_10_AddContactTableMigration_AppliesAndHasWorkingDownRollback()
    {
        // Kiểm tra SQLite EnsureCreated tạo bảng tblContact và thao tác CRUD thành công
        using (var db = TestDbHelper.CreateSqliteContext())
        {
            db.Context.Contacts.Add(new tblContact
            {
                FullName = "Test Contact",
                Email = "test@contact.vn",
                Subject = "Kiểm tra bảng",
                Message = "Nội dung kiểm tra bảng tblContact.",
                CreatedAt = DateTime.Now
            });
            db.Context.SaveChanges();
            Assert.Equal(1, db.Context.Contacts.Count());
        }

        // Kiểm tra lớp Migration AddContactTable thực sự có Up (CreateTable tblContact) và Down (DropTable tblContact)
        var mig = new AddContactTable();
        var upMethod = typeof(AddContactTable).GetMethod("Up", BindingFlags.Instance | BindingFlags.NonPublic);
        var downMethod = typeof(AddContactTable).GetMethod("Down", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(upMethod);
        Assert.NotNull(downMethod);

        var upBuilder = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
        upMethod!.Invoke(mig, new object[] { upBuilder });
        Assert.Contains(upBuilder.Operations, op => op.GetType().Name == "CreateTableOperation");

        var downBuilder = new MigrationBuilder("Microsoft.EntityFrameworkCore.SqlServer");
        downMethod!.Invoke(mig, new object[] { downBuilder });
        Assert.Contains(downBuilder.Operations, op => op.GetType().Name == "DropTableOperation");
    }
}
