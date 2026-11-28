using System.Globalization;

namespace TimViecLam.Helpers;

/// <summary>
/// Trợ giúp định dạng hiển thị dữ liệu cho View và API (lương, thời gian, văn bản, ảnh đại diện).
/// </summary>
public static class DisplayHelper
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>Định dạng khoảng mức lương chuẩn hóa theo đơn vị VND hoặc USD.</summary>
    /// <param name="min">Lương tối thiểu.</param>
    /// <param name="max">Lương tối đa.</param>
    /// <param name="unit">Đơn vị tiền tệ ("VND" hoặc "USD").</param>
    /// <param name="isNegotiable">Cờ đánh dấu lương thỏa thuận.</param>
    /// <returns>Chuỗi định dạng thân thiện, ví dụ: "15 - 25 triệu", "Từ 20 triệu", "Đến 30 triệu", "Thỏa thuận", "1.000 - 2.000 USD".</returns>
    public static string FormatSalary(decimal? min, decimal? max, string? unit = "VND", bool isNegotiable = false)
    {
        if (isNegotiable)
        {
            return "Thỏa thuận";
        }

        // Chuẩn hóa biên <= 0 thành null
        decimal? sMin = min.HasValue && min.Value > 0 ? min.Value : null;
        decimal? sMax = max.HasValue && max.Value > 0 ? max.Value : null;

        if (!sMin.HasValue && !sMax.HasValue)
        {
            return "Thỏa thuận";
        }

        // Xử lý trường hợp dữ liệu min > max
        if (sMin.HasValue && sMax.HasValue && sMin.Value > sMax.Value)
        {
            (sMin, sMax) = (sMax, sMin);
        }

        string normalizedUnit = string.IsNullOrWhiteSpace(unit) ? "VND" : unit.Trim().ToUpperInvariant();

        if (normalizedUnit == "USD")
        {
            return FormatUsdSalary(sMin, sMax);
        }

        return FormatVndSalary(sMin, sMax);
    }

    /// <summary>Định dạng mức lương đơn lẻ theo kiểu tiền tệ Việt Nam.</summary>
    /// <param name="amount">Số tiền (đơn vị: VND).</param>
    /// <returns>Chuỗi định dạng, ví dụ: "15 triệu" hoặc "Thỏa thuận".</returns>
    public static string FormatSalary(decimal? amount)
    {
        if (!amount.HasValue || amount <= 0) return "Thỏa thuận";
        return $"{amount.Value.ToString("N0", ViCulture)} ₫";
    }

    private static string FormatUsdSalary(decimal? min, decimal? max)
    {
        static string Fmt(decimal val) => val.ToString("#,##0.##", ViCulture);

        if (min.HasValue && max.HasValue)
        {
            if (min.Value == max.Value)
            {
                return $"{Fmt(min.Value)} USD";
            }
            return $"{Fmt(min.Value)} - {Fmt(max.Value)} USD";
        }

        if (min.HasValue)
        {
            return $"Từ {Fmt(min.Value)} USD";
        }

        return $"Đến {Fmt(max!.Value)} USD";
    }

    private static string FormatVndSalary(decimal? min, decimal? max)
    {
        static string FmtMillion(decimal val) => (val / 1_000_000m).ToString("#,##0.##", ViCulture);
        static string FmtSmall(decimal val) => $"{val.ToString("#,##0", ViCulture)} ₫";

        if (min.HasValue && max.HasValue)
        {
            if (min.Value >= 1_000_000m && max.Value >= 1_000_000m)
            {
                if (min.Value == max.Value)
                {
                    return $"{FmtMillion(min.Value)} triệu";
                }
                return $"{FmtMillion(min.Value)} - {FmtMillion(max.Value)} triệu";
            }

            if (min.Value == max.Value)
            {
                return min.Value >= 1_000_000m ? $"{FmtMillion(min.Value)} triệu" : FmtSmall(min.Value);
            }

            string minStr = min.Value >= 1_000_000m ? $"{FmtMillion(min.Value)} triệu" : FmtSmall(min.Value);
            string maxStr = max.Value >= 1_000_000m ? $"{FmtMillion(max.Value)} triệu" : FmtSmall(max.Value);
            return $"{minStr} - {maxStr}";
        }

        if (min.HasValue)
        {
            return min.Value >= 1_000_000m
                ? $"Từ {FmtMillion(min.Value)} triệu"
                : $"Từ {FmtSmall(min.Value)}";
        }

        return max!.Value >= 1_000_000m
            ? $"Đến {FmtMillion(max.Value)} triệu"
            : $"Đến {FmtSmall(max.Value)}";
    }

    /// <summary>Rút gọn chuỗi nếu vượt quá độ dài tối đa.</summary>
    /// <param name="text">Chuỗi đầu vào.</param>
    /// <param name="maxLength">Độ dài tối đa (mặc định 150).</param>
    public static string Truncate(string? text, int maxLength = 150)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        if (text.Length <= maxLength) return text;
        return text[..maxLength].TrimEnd() + "…";
    }

    /// <summary>Trả về URL avatar mặc định nếu avatar là null/rỗng.</summary>
    public static string AvatarUrl(string? avatar, string defaultPath = "/images/avatar-default.svg")
        => string.IsNullOrWhiteSpace(avatar) ? defaultPath : avatar;

    /// <summary>Định dạng chuỗi hiển thị địa điểm làm việc ngắn gọn cho thẻ việc làm.</summary>
    public static string FormatJobLocation(string? workMode, string? provinceName, string? districtName)
    {
        if (string.Equals(workMode, "Remote", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(provinceName))
        {
            return "Làm việc từ xa (Remote)";
        }

        if (!string.IsNullOrWhiteSpace(districtName) && !string.IsNullOrWhiteSpace(provinceName))
        {
            return $"{districtName}, {provinceName}";
        }

        return !string.IsNullOrWhiteSpace(provinceName) ? provinceName : "Toàn quốc";
    }

    /// <summary>Hiển thị khoảng thời gian đăng tin dạng "x ngày trước".</summary>
    public static string TimeAgo(DateTime? dateTime)
    {
        if (!dateTime.HasValue) return string.Empty;
        var span = DateTime.UtcNow - dateTime.Value.ToUniversalTime();
        if (span.TotalMinutes < 1) return "vừa xong";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} phút trước";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours} giờ trước";
        if (span.TotalDays < 30) return $"{(int)span.TotalDays} ngày trước";
        if (span.TotalDays < 365) return $"{(int)(span.TotalDays / 30)} tháng trước";
        return $"{(int)(span.TotalDays / 365)} năm trước";
    }
}
