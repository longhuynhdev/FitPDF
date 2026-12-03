namespace ImageMerger.Models;

/// <summary>Chất lượng nhìn thấy được của một bậc nén, để hiển thị bằng chữ thay cho con số quality.</summary>
public enum QualityGrade
{
    /// <summary>"Rất nét": chữ và con dấu rõ như bản gốc.</summary>
    VerySharp,

    /// <summary>"Nét": đã nén, vẫn đọc rõ.</summary>
    Sharp,

    /// <summary>"Đủ đọc": nén mạnh, chữ vẫn đọc được.</summary>
    Readable,
}

/// <summary>Một bậc trong thang nén tự động (xem <see cref="CompressionLadder"/>).</summary>
/// <param name="Quality">Quality JPEG bên trong PDF, 1–100.</param>
/// <param name="MaxWidth">Chiều rộng tối đa; <c>null</c> = giữ nguyên.</param>
/// <param name="Grade">Mô tả chất lượng bằng chữ cho người dùng.</param>
public sealed record CompressionStep(int Quality, int? MaxWidth, QualityGrade Grade)
{
    /// <summary>Tuỳ chọn cụ thể cho exporter và bộ ước tính.</summary>
    public ExportOptions ToOptions() => new()
    {
        Preset = CompressionPreset.Custom, // không thuộc preset nào; exporter không đọc trường này
        Quality = Quality,
        MaxWidth = MaxWidth,
    };
}

/// <summary>
/// Thang nén tự động (BUILD_PLAN.md Phase T), xếp từ nét nhất đến nhẹ nhất: dung lượng giảm dần theo bậc,
/// nên tìm nhị phân được.
///
/// Phối hợp giảm quality và giảm độ phân giải: với giấy tờ có chữ, quality quá thấp làm chữ nhoè và có vệt khối JPEG,
/// còn giảm độ phân giải vừa phải vẫn đọc được.
///
/// GIÁ TRỊ TẠM: các bậc và mốc "Rất nét / Nét / Đủ đọc" cần thử lại với ảnh giấy tờ thật.
/// </summary>
public static class CompressionLadder
{
    public static IReadOnlyList<CompressionStep> Steps { get; } =
    [
        new(95, null, QualityGrade.VerySharp),
        new(85, null, QualityGrade.VerySharp),
        new(85, 2560, QualityGrade.Sharp),
        new(80, 2048, QualityGrade.Sharp),
        new(75, 1600, QualityGrade.Sharp),
        new(70, 1280, QualityGrade.Readable),
        new(65, 1024, QualityGrade.Readable),
    ];
}
