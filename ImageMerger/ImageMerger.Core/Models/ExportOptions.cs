namespace ImageMerger.Models;

/// <summary>Resolved PDF export settings; exporters read <see cref="Quality"/> and <see cref="MaxWidth"/> directly.</summary>
public sealed record ExportOptions
{
    /// <summary>UI state only; ignored by exporters.</summary>
    public CompressionPreset Preset { get; init; } = CompressionPreset.Balanced;

    public int Quality { get; init; } = 85;

    /// <summary>Maximum image width in pixels; <c>null</c> keeps original size.</summary>
    public int? MaxWidth { get; init; }

    /// <summary>Only affects page layout, not the encoded image data, so size estimation ignores it.</summary>
    public PageMode PageMode { get; init; } = PageMode.UniformWidth;

    /// <summary>
    /// Whether images embedded in source PDFs are re-encoded with <see cref="Quality"/> and <see cref="MaxWidth"/>.
    /// The sharpest settings copy PDF pages untouched, so a file that already fits is never degraded.
    /// </summary>
    public bool RecompressesPdfImages => Quality < PresetSettings.Original.PdfQuality || MaxWidth is not null;
}
