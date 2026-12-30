using System.Security.Cryptography;
using System.Text;
using Unilyze.Config;
using Unilyze.Findings;

namespace Unilyze.Serve;

/// <summary>
/// A content-independent fingerprint of every analysis input under the project root
/// (path + size + last-write time). The periodic reconcile compares fingerprints to
/// recover changes that FileSystemWatcher dropped (buffer overflow, atomic renames,
/// OS quirks); a differing fingerprint means "re-analyze".
/// </summary>
internal static class ServeInputFingerprint
{
    public static string Compute(
        string projectRoot,
        IReadOnlyCollection<string>? explicitInputPaths = null)
    {
        var entries = ComputeStamps(projectRoot, explicitInputPaths)
            .Select(stamp => stamp.Key + "|" + stamp.Value)
            .ToList();
        entries.Sort(StringComparer.Ordinal);

        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join('\n', entries)));
        return Convert.ToHexString(bytes);
    }

    /// <summary>
    /// The per-input stamp map underlying <see cref="Compute"/>: key = a stable input
    /// identity (project-relative path for files, <c>explicit:&lt;name&gt;</c> for external
    /// inputs), value = <c>size|mtimeTicks</c> (or <c>missing</c>/<c>unavailable</c>).
    /// serve diffs two stamp maps across successive analyses to learn which files changed.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ComputeStamps(
        string projectRoot,
        IReadOnlyCollection<string>? explicitInputPaths = null)
    {
        var stamps = new Dictionary<string, string>(StringComparer.Ordinal);
        EnumerateRelevantFiles(projectRoot, stamps);
        foreach (var (name, stamp) in StampExplicitInputs(projectRoot, explicitInputPaths))
            stamps[name] = stamp;
        return stamps;
    }

    /// <summary>The config, baseline and triage files that analysis reads, wherever they are.</summary>
    public static IReadOnlyList<string> ResolveExplicitInputPaths(
        string projectRoot,
        IReadOnlyList<string> excludeDirs,
        string? profile = null)
    {
        var paths = new List<string>
        {
            UnilyzeConfig.GetGlobalConfigPath(),
            UnilyzeConfig.GetProjectConfigPath(projectRoot),
        };
        var config = UnilyzeConfig.LoadMerged(projectRoot, excludeDirs, profile);
        if (config.Baseline is { } baselinePath)
            paths.Add(BaselineFile.ResolvePath(projectRoot, baselinePath));
        paths.Add(config.Triage is { } triagePath
            ? TriageFile.ResolvePath(projectRoot, triagePath)
            : TriageFile.DefaultPath(projectRoot));
        return paths;
    }

    public static IReadOnlyDictionary<string, string> StampExplicitInputs(
        string projectRoot,
        IReadOnlyCollection<string>? explicitInputPaths)
    {
        var stamps = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in (explicitInputPaths ?? []).Distinct(SourcePathBoundary.PathComparer))
        {
            var fullPath = Path.GetFullPath(path);
            try
            {
                var info = new FileInfo(fullPath);
                var name = Path.GetRelativePath(projectRoot, fullPath).Replace('\\', '/');
                stamps["explicit:" + name] = info.Exists
                    ? $"{info.Length}|{info.LastWriteTimeUtc.Ticks}"
                    : "missing";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                stamps["explicit:" + fullPath] = "unavailable";
            }
        }

        return stamps;
    }

    // A folder this user may not read (e.g. root-owned container data) holds no inputs either.
    static readonly EnumerationOptions AllReadableFiles = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
    };

    static void EnumerateRelevantFiles(string projectRoot, Dictionary<string, string> stamps)
    {
        if (!Directory.Exists(projectRoot))
            return;

        foreach (var file in Directory.EnumerateFiles(projectRoot, "*", AllReadableFiles))
        {
            if (!ServeInputFilter.IsRelevant(file, projectRoot))
                continue;

            try
            {
                var info = new FileInfo(file);
                var rel = Path.GetRelativePath(projectRoot, file).Replace('\\', '/');
                stamps[rel] = $"{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // File vanished mid-scan; skip it (the next reconcile will catch up).
            }
        }
    }
}
