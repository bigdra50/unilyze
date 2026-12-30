using Unilyze.Metrics;
using Unilyze.Pipeline;

namespace Unilyze.History;

/// <summary>
/// Finds the files of a saved analysis in the project given with <c>-p</c>. Snapshot paths may be
/// relative to the directory the analysis ran in, or belong to another checkout.
/// </summary>
internal static class HotspotSnapshotPaths
{
    public static IReadOnlyList<TypeMetrics> Resolve(
        IReadOnlyList<TypeMetrics> typeMetrics,
        string snapshotProjectPath,
        string repoPath,
        string projectRoot) =>
        typeMetrics
            .Select(tm => tm.FilePath is { Length: > 0 } filePath
                ? tm with { FilePath = Resolve(filePath, snapshotProjectPath, repoPath, projectRoot) ?? filePath }
                : tm)
            .ToList();

    internal static string? Resolve(
        string filePath,
        string snapshotProjectPath,
        string repoPath,
        string projectRoot)
    {
        if (ExistsUnder(filePath, repoPath))
            return Path.GetFullPath(filePath);

        return PathsInProject(
                HotspotPathHelper.NormalizePath(filePath),
                HotspotPathHelper.NormalizePath(snapshotProjectPath))
            .Select(relative => Path.GetFullPath(Path.Combine(projectRoot, relative)))
            .FirstOrDefault(File.Exists);
    }

    // The analysis may have run in any ancestor of its project, so "game/Assets/A.cs" of the
    // project "/repo/game" can be "Assets/A.cs" as well as "game/Assets/A.cs" inside the project.
    static IEnumerable<string> PathsInProject(string file, string snapshotProject)
    {
        if (file.StartsWith(snapshotProject + "/", StringComparison.OrdinalIgnoreCase))
        {
            yield return file[(snapshotProject.Length + 1)..];
            yield break;
        }

        for (var slash = snapshotProject.IndexOf('/'); slash >= 0; slash = snapshotProject.IndexOf('/', slash + 1))
        {
            var prefix = snapshotProject[(slash + 1)..] + "/";
            if (prefix.Length > 1 && file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                yield return file[prefix.Length..];
        }

        if (!Path.IsPathRooted(file))
            yield return file;
    }

    internal static bool ExistsUnder(string? file, string directory) =>
        File.Exists(file)
        && HotspotPathHelper.NormalizePath(Path.GetFullPath(file)).StartsWith(
            HotspotPathHelper.NormalizePath(Path.GetFullPath(directory)) + "/", StringComparison.OrdinalIgnoreCase);
}
