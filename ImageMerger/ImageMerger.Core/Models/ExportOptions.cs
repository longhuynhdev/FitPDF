namespace ImageMerger.Models;

/// <summary>Resolved PDF export settings; exporters read <see cref="Quality"/> and <see cref="MaxWidth"/> directly.</summary>
public sealed record ExportOptions
{
    /// <summary>UI state only; ignored by exporters.</summary>
    public CompressionPreset Preset { get; init; } = CompressionPreset.Balanced;

    public int Quality { get; init; } = 85;

    /// <summary>Maximum image width in pixels; <c>null</c> keeps original size.</summary>
    public int? MaxWidth { get; init; }
}
