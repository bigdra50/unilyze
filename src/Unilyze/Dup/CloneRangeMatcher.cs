namespace Unilyze.Dup;

internal static class CloneRangeMatcher
{
    // Every returned range has the same tokens as at least one other returned range. Ranges may
    // overlap: a file can share different parts of itself with different files.
    public static List<CloneTokenRange> CollectMaximalRanges(
        IReadOnlyList<(string FilePath, IReadOnlyList<NormalizedToken> Tokens)> files,
        Dictionary<ulong, List<(string File, int Start)>> buckets,
        int minTokens)
    {
        var fileLookup = files.ToDictionary(f => f.FilePath, f => f.Tokens, StringComparer.Ordinal);
        var ranges = new List<CloneTokenRange>();
        var seen = new HashSet<(string File, int Start, int End)>();

        foreach (var bucket in buckets.Values)
            CollectFromBucket(bucket, fileLookup, minTokens, ranges, seen);

        return ranges;
    }

    static void CollectFromBucket(
        List<(string File, int Start)> bucket,
        IReadOnlyDictionary<string, IReadOnlyList<NormalizedToken>> fileLookup,
        int minTokens,
        List<CloneTokenRange> ranges,
        HashSet<(string File, int Start, int End)> seen)
    {
        if (bucket.Count < 2)
            return;

        for (var i = 0; i < bucket.Count; i++)
        {
            for (var j = i + 1; j < bucket.Count; j++)
                TryCollectPair(bucket[i], bucket[j], fileLookup, minTokens, ranges, seen);
        }
    }

    static void TryCollectPair(
        (string File, int Start) left,
        (string File, int Start) right,
        IReadOnlyDictionary<string, IReadOnlyList<NormalizedToken>> fileLookup,
        int minTokens,
        List<CloneTokenRange> ranges,
        HashSet<(string File, int Start, int End)> seen)
    {
        if (left.File == right.File && WindowsOverlap(left.Start, right.Start, minTokens))
            return;

        // The pair one token to the left finds the same match
        if (CanExtendLeft(fileLookup, left, right))
            return;

        if (!SequencesMatch(fileLookup, left, right, minTokens))
            return;

        var length = ExtendRight(fileLookup, left, right, minTokens);
        var leftRange = new CloneTokenRange(left.File, left.Start, left.Start + length);
        var rightRange = new CloneTokenRange(right.File, right.Start, right.Start + length);

        if (leftRange.FilePath == rightRange.FilePath && RangesOverlap(leftRange, rightRange))
            return;

        TryAddRange(ranges, seen, leftRange);
        TryAddRange(ranges, seen, rightRange);
    }

    static void TryAddRange(
        List<CloneTokenRange> ranges,
        HashSet<(string File, int Start, int End)> seen,
        CloneTokenRange range)
    {
        var key = (range.FilePath, range.StartIndex, range.EndIndexExclusive);
        if (!seen.Add(key))
            return;
        ranges.Add(range);
    }

    static bool SequencesMatch(
        IReadOnlyDictionary<string, IReadOnlyList<NormalizedToken>> fileLookup,
        (string File, int Start) left,
        (string File, int Start) right,
        int length)
    {
        var leftTokens = fileLookup[left.File];
        var rightTokens = fileLookup[right.File];
        for (var offset = 0; offset < length; offset++)
        {
            if (leftTokens[left.Start + offset].Text != rightTokens[right.Start + offset].Text)
                return false;
        }

        return true;
    }

    static bool CanExtendLeft(
        IReadOnlyDictionary<string, IReadOnlyList<NormalizedToken>> fileLookup,
        (string File, int Start) left,
        (string File, int Start) right) =>
        left.Start > 0 && right.Start > 0
        && fileLookup[left.File][left.Start - 1].Text == fileLookup[right.File][right.Start - 1].Text;

    static int ExtendRight(
        IReadOnlyDictionary<string, IReadOnlyList<NormalizedToken>> fileLookup,
        (string File, int Start) left,
        (string File, int Start) right,
        int length)
    {
        var leftTokens = fileLookup[left.File];
        var rightTokens = fileLookup[right.File];
        while (left.Start + length < leftTokens.Count && right.Start + length < rightTokens.Count
               && leftTokens[left.Start + length].Text == rightTokens[right.Start + length].Text)
            length++;
        return length;
    }

    static bool WindowsOverlap(int leftStart, int rightStart, int length) =>
        leftStart < rightStart + length && rightStart < leftStart + length;

    static bool RangesOverlap(CloneTokenRange left, CloneTokenRange right) =>
        left.FilePath == right.FilePath
        && left.StartIndex < right.EndIndexExclusive
        && right.StartIndex < left.EndIndexExclusive;
}
