namespace ImageMerger.Models;

public sealed record PresetSettings(int PdfQuality, int? MaxWidth)
{
    public static PresetSettings Original { get; } = new(95, MaxWidth: null);

    public static PresetSettings Balanced { get; } = new(85, MaxWidth: 2048);

    public static PresetSettings Compact { get; } = new(70, MaxWidth: 1280);

    public static PresetSettings For(CompressionPreset preset) => preset switch
    {
        CompressionPreset.Original => Original,
        CompressionPreset.Balanced => Balanced,
        CompressionPreset.Compact => Compact,
        _ => throw new ArgumentOutOfRangeException(nameof(preset), "Custom preset has no fixed settings."),
    };
}
