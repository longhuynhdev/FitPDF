namespace ImageMerger.Models;

public enum QualityGrade
{
    VerySharp,
    Sharp,
    Readable,
}

public sealed record CompressionStep(int Quality, int? MaxWidth, QualityGrade Grade)
{
    public ExportOptions ToOptions() => new()
    {
        Preset = CompressionPreset.Custom,
        Quality = Quality,
        MaxWidth = MaxWidth,
    };
}

/// <summary>
/// Auto-compression steps ordered from sharpest to lightest (monotonically decreasing size for binary search).
/// Balances quality and resolution to avoid unreadable JPEG artifacts on text documents.
/// Note: step thresholds are provisional and need tuning on real document photos.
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
