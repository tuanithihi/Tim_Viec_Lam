using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TimViecLam.Areas.Admin.Data;
using TimViecLam.Areas.Admin.Models;
using TimViecLam.Models;
using TimViecLam.Services;

namespace TimViecLam.Areas.Admin.Controllers;

/// <summary>
/// Controller quản lý tài khoản người dùng toàn hệ thống dành cho SuperAdmin.
/// Hỗ trợ: danh sách (tìm kiếm, lọc role, phân trang), thêm, sửa, xóa, vô hiệu hóa tài khoản.
/// </summary>
[Area("Admin")]
[Authorize(Policy = "SuperAdminOnly")]
[Route("Admin/[controller]")]
public class UserController : Controller
{
    private readonly DataContext _context;
    private readonly IPasswordService _passwordService;

    public UserController(DataContext context, IPasswordService passwordService)
    {
        _context = context;
        _passwordService = passwordService;
    }

    // ══════════════════════════════════════════════════════════════
    // GET /Admin/User  — Danh sách người dùng
    // ══════════════════════════════════════════════════════════════

    /// <summary>Danh sách người dùng với tìm kiếm, lọc role và phân trang.</summary>
    [HttpGet("")]
    public async Task<IActionResult> Index(
        [FromQuery] string? search,
        [FromQuery] string? role,
        [FromQuery] string? status,
        [FromQuery] int page = 1)
    {
        const int pageSize = 15;

        var query = _context.Users
            .Include(u => u.Company)
            .AsNoTracking()
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            query = query.Where(u =>
                u.Username.ToLower().Contains(s) ||
                u.Email.ToLower().Contains(s) ||
                (u.FullName != null && u.FullName.ToLower().Contains(s)) ||
                (u.Phone != null && u.Phone.Contains(s)));
        }

        if (!string.IsNullOrWhiteSpace(role))
            query = query.Where(u => u.Role == role);

        if (status == "active")
            query = query.Where(u => u.IsActive);
        else if (status == "inactive")
            query = query.Where(u => !u.IsActive);

        int total = await query.CountAsync();

        var items = await query
            .OrderByDescending(u => u.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        ViewBag.Search = search;
        ViewBag.Role = role;
        ViewBag.Status = status;
        ViewBag.Page = page;
        ViewBag.TotalPages = (int)Math.Ceiling(total / (double)pageSize);
        ViewBag.TotalCount = total;
        return View(items);
    }

    // ══════════════════════════════════════════════════════════════
    // GET /Admin/User/Details/5
    // ══════════════════════════════════════════════════════════════

    /// <summary>Chi tiết tài khoản người dùng.</summary>
    [HttpGet("Details/{id:int}")]
    public async Task<IActionResult> Details(int id)
    {
        var user = await _context.Users
            .Include(u => u.Company)
            .Include(u => u.CandidateProfile)
            .Include(u => u.Applications)
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.UserId == id);

        if (user == null) return NotFound();
        return View(user);
    }

    // ══════════════════════════════════════════════════════════════
    // GET/POST /Admin/User/Create
    // ══════════════════════════════════════════════════════════════

    /// <summary>Form thêm tài khoản mới.</summary>
    [HttpGet("Create")]
    public IActionResult Create() => View(new UserCreateViewModel());

    /// <summary>Xử lý tạo tài khoản mới. Chỉ cho phép tạo Candidate hoặc SuperAdmin.</summary>
    [HttpPost("Create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(UserCreateViewModel vm)
    {
        // Chặn server-side: không cho tạo tài khoản Employer thủ công
        if (vm.Role == "Employer")
        {
            ModelState.AddModelError("Role",
                "Không thể tạo tài khoản Nhà tuyển dụng thủ công. Nhà tuyển dụng phải tự đăng ký và chờ SuperAdmin phê duyệt.");
            return View(vm);
        }

        // Chỉ cho phép 2 vai trò hợp lệ
        if (vm.Role != "Candidate" && vm.Role != "SuperAdmin")
        {
            ModelState.AddModelError("Role", "Vai trò không hợp lệ.");
            return View(vm);
        }

        if (!ModelState.IsValid) return View(vm);

        bool exists = await _context.Users
            .AnyAsync(u => u.Username == vm.Username || u.Email == vm.Email);
        if (exists)
        {
            ModelState.AddModelError("", "Tên đăng nhập hoặc email đã tồn tại.");
            return View(vm);
        }

        var user = new tblUser
        {
            Username = vm.Username.Trim(),
            Email = vm.Email.Trim().ToLower(),
            FullName = vm.FullName?.Trim(),
            Phone = vm.Phone?.Trim(),
            Role = vm.Role,
            IsActive = true,
            CreatedAt = DateTime.Now,
            PasswordHash = _passwordService.HashPassword(vm.Password)
        };

        _context.Users.Add(user);
        await _context.SaveChangesAsync();

        TempData["Success"] = $"Đã tạo tài khoản «{user.Username}» thành công.";
        return RedirectToAction(nameof(Index));
    }

    // ══════════════════════════════════════════════════════════════
    // GET/POST /Admin/User/Edit/5
    // ══════════════════════════════════════════════════════════════

    /// <summary>Form sửa thông tin tài khoản.</summary>
    [HttpGet("Edit/{id:int}")]
    public async Task<IActionResult> Edit(int id)
    {
        var user = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == id);
        if (user == null) return NotFound();

        var vm = new UserEditViewModel
        {
            UserId = user.UserId,
            Username = user.Username,
            Email = user.Email,
            FullName = user.FullName,
            Phone = user.Phone,
            Role = user.Role,
            IsActive = user.IsActive
        };
        return View(vm);
    }

    /// <summary>Xử lý cập nhật tài khoản. Không cho phép chuyển sang vai trò Employer thủ công.</summary>
    [HttpPost("Edit/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, UserEditViewModel vm)
    {
        if (id != vm.UserId) return BadRequest();

        // Không cho phép đổi thành Employer qua form chỉnh sửa
        if (vm.Role == "Employer")
        {
            ModelState.AddModelError("Role",
                "Không thể gán vai trò Nhà tuyển dụng qua form này. Vai trò này do quy trình đăng ký & duyệt tài khoản cấp.");
            return View(vm);
        }

        if (!ModelState.IsValid) return View(vm);

        var user = await _context.Users.FindAsync(id);
        if (user == null) return NotFound();

        // Kiểm tra trùng email/username với tài khoản khác
        bool conflict = await _context.Users.AnyAsync(u =>
            u.UserId != id && (u.Username == vm.Username || u.Email == vm.Email));
        if (conflict)
        {
            ModelState.AddModelError("", "Tên đăng nhập hoặc email đã được tài khoản khác sử dụng.");
            return View(vm);
        }

        user.Username = vm.Username.Trim();
        user.Email = vm.Email.Trim().ToLower();
        user.FullName = vm.FullName?.Trim();
        user.Phone = vm.Phone?.Trim();
        user.Role = vm.Role;
        user.IsActive = vm.IsActive;
        user.UpdatedAt = DateTime.Now;

        // Đổi mật khẩu nếu nhập
        if (!string.IsNullOrWhiteSpace(vm.NewPassword))
            user.PasswordHash = _passwordService.HashPassword(vm.NewPassword);

        await _context.SaveChangesAsync();
        TempData["Success"] = $"Đã cập nhật tài khoản «{user.Username}» thành công.";
        return RedirectToAction(nameof(Index));
    }

    // ══════════════════════════════════════════════════════════════
    // POST /Admin/User/ToggleActive/5
    // ══════════════════════════════════════════════════════════════

    /// <summary>Vô hiệu hoá / kích hoạt lại tài khoản (toggle).</summary>
    [HttpPost("ToggleActive/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ToggleActive(int id)
    {
        var user = await _context.Users.FindAsync(id);
        if (user == null) return NotFound();

        // Không cho phép vô hiệu hoá tài khoản SuperAdmin
        if (user.Role == "SuperAdmin")
        {
            TempData["Error"] = "Không thể vô hiệu hóa tài khoản SuperAdmin.";
            return RedirectToAction(nameof(Index));
        }

        user.IsActive = !user.IsActive;
        user.UpdatedAt = DateTime.Now;
        await _context.SaveChangesAsync();

        TempData["Success"] = user.IsActive
            ? $"Đã kích hoạt lại tài khoản «{user.Username}»."
            : $"Đã vô hiệu hóa tài khoản «{user.Username}».";
        return RedirectToAction(nameof(Index));
    }

    // ══════════════════════════════════════════════════════════════
    // POST /Admin/User/Delete/5
    // ══════════════════════════════════════════════════════════════

    /// <summary>Xóa vĩnh viễn tài khoản (chỉ được phép khi không có hồ sơ ứng tuyển).</summary>
    [HttpPost("Delete/{id:int}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var user = await _context.Users
            .Include(u => u.Applications)
            .FirstOrDefaultAsync(u => u.UserId == id);

        if (user == null) return NotFound();

        if (user.Role == "SuperAdmin")
        {
            TempData["Error"] = "Không thể xóa tài khoản SuperAdmin.";
            return RedirectToAction(nameof(Index));
        }

        if (user.Applications.Count > 0)
        {
            TempData["Error"] = $"Không thể xóa — tài khoản «{user.Username}» đã có {user.Applications.Count} hồ sơ ứng tuyển. Hãy vô hiệu hóa thay vì xóa.";
            return RedirectToAction(nameof(Index));
        }

        string username = user.Username;
        _context.Users.Remove(user);
        await _context.SaveChangesAsync();
        TempData["Success"] = $"Đã xóa tài khoản «{username}».";
        return RedirectToAction(nameof(Index));
    }
}
