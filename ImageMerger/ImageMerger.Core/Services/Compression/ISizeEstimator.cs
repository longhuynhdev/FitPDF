using ImageMerger.Models;

namespace ImageMerger.Services.Compression;

/// <summary>
/// Estimated PDF size. <paramref name="UncorrectedBytes"/> and <paramref name="TypicalScale"/>
/// (weighted geometric mean of output-to-sample pixel ratio) are for calibration logging.
/// </summary>
public sealed record SizeEstimate(long Bytes, long UncorrectedBytes, double TypicalScale);

public interface ISizeEstimator
{
    Task<SizeEstimate> EstimateAsync(
        IReadOnlyList<ImageSourceInfo> sources,
        ExportOptions options,
        CancellationToken cancellationToken);
}
