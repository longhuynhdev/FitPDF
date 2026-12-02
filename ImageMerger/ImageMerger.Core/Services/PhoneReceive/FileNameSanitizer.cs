namespace ImageMerger.Services.PhoneReceive;

/// <summary>
/// Làm sạch tên file do điện thoại gửi lên trước khi ghi xuống đĩa.
/// Tên này do client tự đặt nên không tin được, ví dụ <c>..\..\Windows\abc</c>.
/// </summary>
public static class FileNameSanitizer
{
    private const int MaxLength = 100;
    private const string Fallback = "anh";

    /// <summary>Tên thiết bị của Windows: không đặt được làm tên file, kể cả khi có đuôi (<c>CON.jpg</c>).</summary>
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Trả về một tên file an toàn (không chứa thư mục), không bao giờ rỗng.</summary>
    public static string Sanitize(string? name)
    {
        // GetFileName bỏ hết phần thư mục ("a/b\c.jpg" → "c.jpg"), chặn path traversal.
        string result = Path.GetFileName(name ?? "");

        char[] invalid = Path.GetInvalidFileNameChars();
        result = string.Concat(result.Select(c => invalid.Contains(c) ? '_' : c));

        // Windows không cho tên kết thúc bằng dấu chấm hoặc khoảng trắng.
        result = result.Trim().TrimEnd('.');

        if (result.Length > MaxLength)
        {
            string extension = Path.GetExtension(result);
            if (extension.Length > 10) extension = "";
            result = Path.GetFileNameWithoutExtension(result)[..(MaxLength - extension.Length)] + extension;
        }

        if (result.Length == 0 || result.All(c => c == '.')) return Fallback;

        return ReservedNames.Contains(Path.GetFileNameWithoutExtension(result)) ? "_" + result : result;
    }
}
