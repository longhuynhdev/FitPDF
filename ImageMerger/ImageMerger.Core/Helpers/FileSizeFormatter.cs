using System.Globalization;

namespace ImageMerger.Helpers;

/// <summary>
/// Hiển thị dung lượng file cho người dùng.
/// - 1 MB = 1.000.000 byte (không phải 1024 × 1024), giống cách các cổng nộp thường ghi giới hạn.
///   Số này lớn hơn số Explorer hiện khoảng 5%, nên file "vừa 20 MB" ở đây cũng vừa với cổng tính theo cách còn lại.
/// - Luôn dùng dấu phẩy thập phân kiểu Việt Nam (14,2 MB), không phụ thuộc ngôn ngữ của máy.
/// </summary>
public static class FileSizeFormatter
{
    public const long BytesPerMegabyte = 1_000_000;
    public const long BytesPerKilobyte = 1_000;

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>Ví dụ: 3,1 MB, 240 KB, 512 B.</summary>
    public static string Format(long bytes) => bytes switch
    {
        >= BytesPerMegabyte => string.Format(Vietnamese, "{0:0.0} MB", bytes / (double)BytesPerMegabyte),
        >= BytesPerKilobyte => string.Format(Vietnamese, "{0:0} KB", bytes / (double)BytesPerKilobyte),
        _ => $"{bytes} B",
    };

    /// <summary>Số MB gọn, bỏ ",0" thừa. Dùng cho giới hạn và vạch chia: 20 MB, 2,5 MB, 0,5 MB.</summary>
    public static string FormatMegabytes(double megabytes) =>
        string.Format(Vietnamese, "{0:0.#} MB", megabytes);

    /// <summary>Chỉ con số, không có đơn vị (vạch chia trên thước): 0; 0,5; 1,25; 15.</summary>
    public static string FormatNumber(double value) =>
        value.ToString("0.##", Vietnamese);
}
