namespace Unilyze.Dup;

internal static class CloneReportBuilder
{
    public static CloneSummary BuildSummary(
        IReadOnlyList<FileTokenSequence> files,
        IReadOnlyList<CloneClass> cloneClasses,
        int suppressedPairCount,
        int minTokens)
    {
        var totalLines = files.Sum(f => f.LineCount);
        var totalTokens = files.Sum(f => f.Tokens.Count);
        var duplicatedLineKeys = new HashSet<(string File, int Line)>();
        var duplicatedTokenKeys = new HashSet<(string File, int Token)>();

        foreach (var cloneClass in cloneClasses)
        {
            foreach (var occurrence in cloneClass.Occurrences)
            {
                for (var line = occurrence.StartLine; line <= occurrence.EndLine; line++)
                    duplicatedLineKeys.Add((occurrence.File, line));
                // Clones may overlap, so count each token once, as for lines
                for (var token = occurrence.Tokens.StartIndex; token < occurrence.Tokens.EndIndexExclusive; token++)
                    duplicatedTokenKeys.Add((occurrence.File, token));
            }
        }

        var duplicatedLines = duplicatedLineKeys.Count;
        var duplicationPercent = totalLines > 0
            ? duplicatedLines * 100.0 / totalLines
            : 0.0;

        return new CloneSummary(
            files.Count,
            totalLines,
            totalTokens,
            duplicatedLines,
            duplicatedTokenKeys.Count,
            duplicationPercent,
            cloneClasses.Count,
            suppressedPairCount,
            minTokens);
    }
}
