namespace ImageMerger.Helpers;

/// <summary>
/// Case-insensitive natural sort comparer (e.g., "img2" before "img10").
/// </summary>
public sealed class NaturalStringComparer : IComparer<string?>
{
    public static NaturalStringComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                int result = CompareNumberRun(x, ref i, y, ref j);
                if (result != 0) return result;
            }
            else
            {
                int result = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                if (result != 0) return result;
                i++;
                j++;
            }
        }

        int lengthResult = (x.Length - i).CompareTo(y.Length - j);
        return lengthResult != 0 ? lengthResult : string.CompareOrdinal(x, y);
    }

    // Compare trimmed length then digits to avoid integer overflow on arbitrarily long numbers.
    private static int CompareNumberRun(string x, ref int i, string y, ref int j)
    {
        int startX = i, startY = j;
        while (i < x.Length && char.IsAsciiDigit(x[i])) i++;
        while (j < y.Length && char.IsAsciiDigit(y[j])) j++;

        ReadOnlySpan<char> numX = x.AsSpan(startX, i - startX).TrimStart('0');
        ReadOnlySpan<char> numY = y.AsSpan(startY, j - startY).TrimStart('0');

        if (numX.Length != numY.Length) return numX.Length.CompareTo(numY.Length);
        int digits = numX.SequenceCompareTo(numY);
        if (digits != 0) return digits;

        // Equal numeric value: fewer leading zeros comes first ("1" < "01").
        return (i - startX).CompareTo(j - startY);
    }
}
