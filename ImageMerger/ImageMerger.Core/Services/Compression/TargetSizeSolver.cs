using ImageMerger.Models;

namespace ImageMerger.Services.Compression;

/// <summary>Compression step chosen by <see cref="TargetSizeSolver"/>; <c>Fits</c> is false if even the lightest step exceeds the limit.</summary>
public sealed record TargetSizeResult(int StepIndex, SizeEstimate Estimate, bool Fits)
{
    public CompressionStep Step => CompressionLadder.Steps[StepIndex];
}

/// <summary>
/// Binary-searches <see cref="CompressionLadder"/> for the sharpest step within
/// <see cref="SafetyMargin"/> of the limit.
/// </summary>
public sealed class TargetSizeSolver(ISizeEstimator estimator)
{
    // Aim for 90% of the limit to buffer estimation error; post-export retry handles any remaining overshoot.
    public const double SafetyMargin = 0.9;

    public async Task<TargetSizeResult> SolveAsync(
        IReadOnlyList<ImageSourceInfo> sources,
        long limitBytes,
        int firstStepIndex,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<CompressionStep> steps = CompressionLadder.Steps;
        int first = Math.Clamp(firstStepIndex, 0, steps.Count - 1);
        int last = steps.Count - 1;
        long target = (long)(limitBytes * SafetyMargin);

        var estimates = new Dictionary<int, SizeEstimate>();
        async Task<SizeEstimate> EstimateAt(int index)
        {
            if (!estimates.TryGetValue(index, out SizeEstimate? estimate))
            {
                estimate = await estimator.EstimateAsync(sources, steps[index].ToOptions(), cancellationToken);
                estimates[index] = estimate;
            }
            return estimate;
        }

        if ((await EstimateAt(first)).Bytes <= target) return new TargetSizeResult(first, estimates[first], Fits: true);

        // Even the lightest step exceeds the safety target; still report Fits=true if under the actual limit.
        SizeEstimate lightest = await EstimateAt(last);
        if (lightest.Bytes > target) return new TargetSizeResult(last, lightest, Fits: lightest.Bytes <= limitBytes);

        int tooBig = first;
        int fits = last;
        while (fits - tooBig > 1)
        {
            int middle = (tooBig + fits) / 2;
            if ((await EstimateAt(middle)).Bytes <= target) fits = middle;
            else tooBig = middle;
        }
        return new TargetSizeResult(fits, estimates[fits], Fits: true);
    }
}
