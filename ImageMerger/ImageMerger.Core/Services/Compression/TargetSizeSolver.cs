using ImageMerger.Models;

namespace ImageMerger.Services.Compression;

/// <summary>Kết quả chọn bậc nén cho một giới hạn dung lượng.</summary>
/// <param name="StepIndex">Chỉ số bậc trong <see cref="CompressionLadder.Steps"/>.</param>
/// <param name="Estimate">Dung lượng ước tính ở bậc này.</param>
/// <param name="Fits">
/// <c>false</c> khi bậc nhẹ nhất vẫn vượt giới hạn: app không nén thêm (chữ sẽ mờ), mà báo cho người dùng.
/// </param>
public sealed record TargetSizeResult(int StepIndex, SizeEstimate Estimate, bool Fits)
{
    public CompressionStep Step => CompressionLadder.Steps[StepIndex];
}

/// <summary>
/// Chọn bậc nén nét nhất mà file vẫn nằm trong giới hạn (BUILD_PLAN.md Phase T).
///
/// Nhắm tới <see cref="SafetyMargin"/> × giới hạn thay vì đúng giới hạn, vì ước tính có sai số.
/// Dung lượng giảm dần theo bậc nên tìm nhị phân: 7 bậc chỉ cần tối đa khoảng 5 lần ước tính.
/// Bản mẫu và bpp được <see cref="ISizeEstimator"/> cache, nên mỗi lần ước tính sau lần đầu rất nhanh.
/// </summary>
public sealed class TargetSizeSolver(ISizeEstimator estimator)
{
    /// <summary>Nhắm tới 90% giới hạn. Bước kiểm tra sau khi xuất lo phần ước tính còn sai.</summary>
    public const double SafetyMargin = 0.9;

    /// <param name="sources">Danh sách trang theo đúng thứ tự xuất.</param>
    /// <param name="limitBytes">Giới hạn của cổng nộp (1 MB = 1.000.000 byte).</param>
    /// <param name="firstStepIndex">
    /// Bậc nét nhất được phép thử. Bình thường là 0; khi file xuất ra vẫn vượt giới hạn thì gọi lại với bậc kế tiếp.
    /// </param>
    /// <param name="cancellationToken">Huỷ khi danh sách hoặc giới hạn đổi.</param>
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

        // Trường hợp hay gặp nhất: không cần nén thêm, chỉ một lần ước tính.
        if ((await EstimateAt(first)).Bytes <= target) return new TargetSizeResult(first, estimates[first], Fits: true);

        // Bậc nhẹ nhất vẫn vượt mức nhắm: dùng bậc nhẹ nhất. Vẫn tính là "vừa" nếu chưa vượt giới hạn thật,
        // vì phần biên an toàn chỉ để phòng sai số, không nên vì nó mà báo "không vừa".
        SizeEstimate lightest = await EstimateAt(last);
        if (lightest.Bytes > target) return new TargetSizeResult(last, lightest, Fits: lightest.Bytes <= limitBytes);

        // Tìm nhị phân: bậc "tooBig" luôn vượt mức nhắm, bậc "fits" luôn vừa.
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
