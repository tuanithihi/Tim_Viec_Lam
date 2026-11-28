using TimViecLam.Models.ViewModels;

namespace TimViecLam.Services;

/// <summary>
/// Giao diện dịch vụ dữ liệu địa giới hành chính (Tỉnh, Quận, Phường) kèm bộ nhớ đệm.
/// </summary>
public interface IGeoService
{
    /// <summary>Lấy danh sách toàn bộ 63 Tỉnh/Thành phố.</summary>
    Task<List<GeoItemDto>> GetProvincesAsync();

    /// <summary>Lấy danh sách Quận/Huyện theo mã Tỉnh/Thành.</summary>
    Task<List<GeoItemDto>> GetDistrictsByProvinceIdAsync(int provinceId);

    /// <summary>Lấy danh sách Phường/Xã theo mã Quận/Huyện.</summary>
    Task<List<GeoItemDto>> GetWardsByDistrictIdAsync(int districtId);

    /// <summary>Tìm Tỉnh/Thành phố theo Slug từ cache (không truy vấn lặp).</summary>
    Task<GeoItemDto?> GetProvinceBySlugAsync(string slug);

    /// <summary>Tìm Quận/Huyện theo Slug (có cache, không tải toàn bộ bảng).</summary>
    Task<GeoItemDto?> GetDistrictBySlugAsync(string slug, int? provinceId = null);

    /// <summary>Tìm Phường/Xã theo Slug (có cache, không tải toàn bộ bảng).</summary>
    Task<GeoItemDto?> GetWardBySlugAsync(string slug, int? districtId = null);

    /// <summary>Lấy tên Tỉnh/Thành phố theo ID từ cache.</summary>
    Task<GeoItemDto?> GetProvinceByIdAsync(int provinceId);

    /// <summary>Lấy danh sách phân trang Tỉnh/Thành phố cho trang quản trị.</summary>
    Task<PagedResult<LocationProvinceViewModel>> GetPagedProvincesAsync(string? search, int page, int pageSize);
}
