namespace ImageMerger.Services.PhoneReceive;

/// <summary>
/// Quản lý file tạm nhận từ điện thoại: mỗi file nằm trong một thư mục con tên GUID của <see cref="RootFolder"/>
/// (không bao giờ trùng tên mà vẫn giữ tên gốc để hiển thị).
///
/// Chỉ xoá file nằm đúng trong cấu trúc này, nên không bao giờ đụng tới file người dùng thêm từ máy.
/// Xoá thất bại (file đang được đọc, ví dụ khi tạo thumbnail) thì bỏ qua: lần dọn sau sẽ xoá.
/// </summary>
public sealed class ReceivedFileStore
{
    /// <param name="rootFolder">Thư mục gốc, ví dụ <c>TemporaryFolder\PhoneReceive</c>.</param>
    public ReceivedFileStore(string rootFolder)
    {
        RootFolder = Path.GetFullPath(rootFolder);
    }

    public string RootFolder { get; }

    /// <summary>Tạo thư mục con mới và trả về đường dẫn để ghi file vào.</summary>
    /// <param name="safeFileName">Tên file đã làm sạch (xem <see cref="FileNameSanitizer"/>).</param>
    public string CreatePath(string safeFileName)
    {
        string folder = Path.Combine(RootFolder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, safeFileName);
    }

    /// <summary><c>true</c> nếu <paramref name="path"/> có dạng <c>RootFolder\&lt;thư mục con&gt;\&lt;file&gt;</c>.</summary>
    public bool Contains(string path)
    {
        string? fileFolder = Path.GetDirectoryName(Path.GetFullPath(path));
        string? parent = fileFolder is null ? null : Path.GetDirectoryName(fileFolder);
        return string.Equals(parent, RootFolder, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Xoá file (cùng thư mục con của nó) nếu file thuộc store này. Không ném lỗi.</summary>
    public void TryDelete(string path)
    {
        if (!Contains(path)) return;
        TryDeleteFolder(Path.GetDirectoryName(Path.GetFullPath(path))!);
    }

    /// <summary>Xoá mọi file đã nhận. Không ném lỗi; file đang bị khoá thì để lại.</summary>
    public void Clear()
    {
        if (!Directory.Exists(RootFolder)) return;

        foreach (string folder in Directory.EnumerateDirectories(RootFolder))
        {
            TryDeleteFolder(folder);
        }
    }

    private static void TryDeleteFolder(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // File đang mở ở nơi khác hoặc đã bị xoá: bỏ qua, lần dọn sau (khởi động/tắt app) sẽ xử lý.
        }
    }
}
