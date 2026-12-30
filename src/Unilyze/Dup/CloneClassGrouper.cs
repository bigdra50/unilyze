namespace Unilyze.Dup;

internal static class CloneClassGrouper
{
    public static IReadOnlyList<CloneClass> GroupIntoClasses(
        IReadOnlyList<CloneTokenRange> ranges,
        IReadOnlyList<(string FilePath, IReadOnlyList<NormalizedToken> Tokens)> files)
    {
        var fileLookup = files.ToDictionary(f => f.FilePath, f => f.Tokens, StringComparer.Ordinal);
        var groups = ranges
            .GroupBy(r => r, new SameTokensComparer(fileLookup))
            .Select(g => g.ToList())
            .OrderByDescending(g => g[0].Length);

        var classes = new List<CloneClass>();
        foreach (var group in KeepUncovered(groups))
        {
            var occurrences = MergeOverlappingOccurrences(group)
                .Select(range => BuildOccurrence(range, fileLookup[range.FilePath]))
                .ToList();
            classes.Add(new CloneClass(classes.Count + 1, group[0].Length, occurrences));
        }

        return classes;
    }

    // Skips a group when each of its ranges lies inside a range of one longer group:
    // it would only repeat a part of that clone.
    static IEnumerable<List<CloneTokenRange>> KeepUncovered(IEnumerable<List<CloneTokenRange>> longestFirst)
    {
        var keptByFile = new Dictionary<string, List<(CloneTokenRange Range, int Group)>>(StringComparer.Ordinal);
        var keptCount = 0;

        foreach (var group in longestFirst)
        {
            HashSet<int>? covering = null;
            foreach (var range in group)
            {
                var containing = keptByFile.GetValueOrDefault(range.FilePath, [])
                    .Where(kept => kept.Range.Contains(range))
                    .Select(kept => kept.Group);
                if (covering is null)
                    covering = containing.ToHashSet();
                else
                    covering.IntersectWith(containing);
                if (covering.Count == 0)
                    break;
            }

            if (covering is { Count: > 0 })
                continue;

            foreach (var range in group)
            {
                if (!keptByFile.TryGetValue(range.FilePath, out var kept))
                    keptByFile[range.FilePath] = kept = [];
                kept.Add((range, keptCount));
            }

            keptCount++;
            yield return group;
        }
    }

    // Repeating text (a data table) matches at many shifted positions. Show such a run as one
    // occurrence, unless the clone lies entirely within it: then show the parts that repeat.
    static List<CloneTokenRange> MergeOverlappingOccurrences(List<CloneTokenRange> group)
    {
        var sorted = group
            .OrderBy(r => r.FilePath, StringComparer.Ordinal)
            .ThenBy(r => r.StartIndex)
            .ToList();
        var merged = new List<CloneTokenRange>();
        var separate = new List<CloneTokenRange>();

        foreach (var range in sorted)
        {
            if (merged.Count > 0 && Overlaps(merged[^1], range))
                merged[^1] = merged[^1] with { EndIndexExclusive = range.EndIndexExclusive };
            else
                merged.Add(range);

            if (separate.Count == 0 || !Overlaps(separate[^1], range))
                separate.Add(range);
        }

        return merged.Count >= 2 ? merged : separate;
    }

    static bool Overlaps(CloneTokenRange previous, CloneTokenRange next) =>
        previous.FilePath == next.FilePath && next.StartIndex < previous.EndIndexExclusive;

    static CloneOccurrence BuildOccurrence(CloneTokenRange range, IReadOnlyList<NormalizedToken> tokens) =>
        new(range.FilePath,
            tokens[range.StartIndex].StartLine,
            tokens[range.EndIndexExclusive - 1].EndLine,
            range);

    sealed class SameTokensComparer(IReadOnlyDictionary<string, IReadOnlyList<NormalizedToken>> files)
        : IEqualityComparer<CloneTokenRange>
    {
        public bool Equals(CloneTokenRange x, CloneTokenRange y)
        {
            if (x.Length != y.Length)
                return false;

            var left = files[x.FilePath];
            var right = files[y.FilePath];
            for (var i = 0; i < x.Length; i++)
            {
                if (left[x.StartIndex + i].Text != right[y.StartIndex + i].Text)
                    return false;
            }

            return true;
        }

        public int GetHashCode(CloneTokenRange range)
        {
            var hash = new HashCode();
            var tokens = files[range.FilePath];
            for (var i = range.StartIndex; i < range.EndIndexExclusive; i++)
                hash.Add(tokens[i].Text);
            return hash.ToHashCode();
        }
    }
}
