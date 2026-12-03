namespace ImageMerger.ViewModels;

/// <summary>Kiểu của câu trạng thái dưới đồng hồ dung lượng: quyết định icon đi kèm.</summary>
public enum StatusTone
{
    /// <summary>Không có câu trạng thái (chưa có trang).</summary>
    None,

    /// <summary>Dấu tích xanh: nộp được.</summary>
    Ok,

    /// <summary>Vòng xoay: đang tính.</summary>
    Busy,

    /// <summary>Chữ "i" xám: thông tin, không phải lỗi (ví dụ chưa ước tính được).</summary>
    Info,

    /// <summary>Dấu chấm than đỏ: vượt giới hạn hoặc cần sửa gì đó.</summary>
    Warning,
}
