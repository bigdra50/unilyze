using System.IO.Enumeration;

namespace Unilyze.Discovery;

/// <summary>
/// Internal directory glob matcher supporting <c>*</c> and <c>**</c> segments.
/// No external globbing dependency — Roslyn is the only runtime dependency.
/// </summary>
internal static class DirectoryGlobMatcher
{
    public static IReadOnlyList<(string Pattern, string Path)> Expand(IEnumerable<string> patterns)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var matches = new List<(string Pattern, string Path)>();

        foreach (var pattern in patterns)
        {
            foreach (var path in ExpandPattern(pattern))
            {
                if (seen.Add(path))
                    matches.Add((pattern, path));
            }
        }

        return matches.OrderBy(m => m.Path, StringComparer.Ordinal).ToList();
    }

    static IEnumerable<string> ExpandPattern(string pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
            yield break;

        var wildcardIndex = pattern.IndexOf('*');
        if (wildcardIndex < 0)
        {
            var path = Path.GetFullPath(pattern);
            if (Directory.Exists(path))
                yield return path;
            yield break;
        }

        var baseDir = ResolveGlobBaseDir(pattern, wildcardIndex);
        var globPart = pattern[GetFirstWildcardSegmentStart(pattern, wildcardIndex)..];
        var segments = globPart.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var match in MatchSegments(baseDir, segments, 0))
            yield return Path.GetFullPath(match);
    }

    static string ResolveGlobBaseDir(string pattern, int wildcardIndex)
    {
        var dirPart = pattern[..GetFirstWildcardSegmentStart(pattern, wildcardIndex)];
        return string.IsNullOrEmpty(dirPart)
            ? Directory.GetCurrentDirectory()
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(dirPart));
    }

    static int GetFirstWildcardSegmentStart(string pattern, int wildcardIndex) =>
        pattern.LastIndexOfAny(['/', '\\'], wildcardIndex) + 1;

    static IEnumerable<string> MatchSegments(string currentDir, string[] segments, int index)
    {
        if (index >= segments.Length)
            return [currentDir];

        var segment = segments[index];
        return segment == "**"
            ? MatchDoubleStar(currentDir, segments, index)
            : MatchLiteralSegment(currentDir, segments, index, segment);
    }

    static IEnumerable<string> MatchDoubleStar(string currentDir, string[] segments, int index)
    {
        if (!Directory.Exists(currentDir))
            yield break;

        foreach (var match in MatchSegments(currentDir, segments, index + 1))
            yield return match;

        foreach (var child in Directory.EnumerateDirectories(currentDir))
        {
            foreach (var match in MatchSegments(child, segments, index))
                yield return match;
        }
    }

    static IEnumerable<string> MatchLiteralSegment(
        string currentDir,
        string[] segments,
        int index,
        string segment)
    {
        if (!Directory.Exists(currentDir))
            yield break;

        foreach (var child in Directory.EnumerateDirectories(currentDir))
        {
            var name = Path.GetFileName(child);
            if (!FileSystemName.MatchesSimpleExpression(segment, name, ignoreCase: false))
                continue;

            foreach (var match in MatchSegments(child, segments, index + 1))
                yield return match;
        }
    }

    public static string DeriveProjectName(string pattern, string matchPath)
    {
        var wildcardIndex = pattern.IndexOf('*');
        if (wildcardIndex < 0)
            return SanitizeName(Path.GetFileName(matchPath));

        var globBase = ResolveGlobBaseDir(pattern, wildcardIndex);
        var relative = Path.GetRelativePath(globBase, Path.GetFullPath(matchPath));
        // ** also matches the directory that it starts from.
        return SanitizeName(relative == "." ? Path.GetFileName(globBase) : relative);
    }

    /// <summary>The directory in front of the first wildcard, or null when there is no wildcard.</summary>
    public static string? GetGlobBase(string pattern)
    {
        var wildcardIndex = pattern.IndexOf('*');
        return wildcardIndex < 0 ? null : ResolveGlobBaseDir(pattern, wildcardIndex);
    }

    static string SanitizeName(string relativePath)
        => relativePath
            .Replace(Path.DirectorySeparatorChar, '-')
            .Replace(Path.AltDirectorySeparatorChar, '-');
}
