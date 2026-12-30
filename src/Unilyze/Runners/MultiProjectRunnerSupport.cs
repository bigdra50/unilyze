using Unilyze.Findings;
using Unilyze.Discovery;
using Unilyze.Output;
using Unilyze.Config;
using Unilyze.Cli;
using Unilyze.Pipeline;
namespace Unilyze.Runners;

internal static class MultiProjectRunnerSupport
{
    internal const int ExitUsageError = 1;
    internal const int ExitGateFailed = 2;

    internal static string? ValidateCommon(IReadOnlyDictionary<string, string> opts, IReadOnlyList<string> projectGlobs)
    {
        if (projectGlobs.Count == 0)
            return null;

        if (opts.ContainsKey("-p") || opts.ContainsKey("--path"))
            return "--projects cannot be combined with -p/--path.";

        if (opts.ContainsKey("-i") || opts.ContainsKey("--input"))
            return "--projects cannot be combined with -i/--input.";

        return null;
    }

    // summary.json is written next to the per-project files.
    const string ReservedName = "summary";

    internal static IReadOnlyList<ProjectMatch> ResolveProjects(IReadOnlyList<string> projectGlobs)
    {
        var matches = DirectoryGlobMatcher.Expand(projectGlobs);
        var matchedDirs = matches.Select(m => m.Path).ToHashSet(StringComparer.Ordinal);
        var projects = new List<ProjectMatch>();
        foreach (var (pattern, path) in matches)
        {
            var root = ProgramHelpers.ResolveProjectRoot(path);
            // A glob asks for projects below its fixed part, not for one that holds all of its matches.
            if (DirectoryGlobMatcher.GetGlobBase(pattern) is { } globBase
                && path != root
                && (globBase == root || IsStrictlyBelow(globBase, root)))
            {
                if (matchedDirs.Contains(root) || !ContainsSources(path))
                    continue;
                root = path;
            }

            if (projects.All(p => p.ProjectRoot != root))
                projects.Add(new ProjectMatch(DirectoryGlobMatcher.DeriveProjectName(pattern, root), root));
        }

        return MakeNamesUnique(projects);
    }

    static bool IsStrictlyBelow(string path, string root) =>
        path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    static bool ContainsSources(string dir) => Directory.EnumerateFiles(
        dir, "*.cs", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Any();

    // Each name becomes a file name, so names that differ only in case clash too. A clash is
    // resolved with as many parent directory names as it takes.
    static List<ProjectMatch> MakeNamesUnique(List<ProjectMatch> projects)
    {
        for (var depth = 2; ; depth++)
        {
            var clashing = projects
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1 || string.Equals(g.Key, ReservedName, StringComparison.OrdinalIgnoreCase))
                .SelectMany(g => g)
                .ToHashSet();
            if (clashing.Count == 0)
                return projects;

            var renamed = projects
                .Select(p => clashing.Contains(p) ? p with { Name = LastSegments(p.ProjectRoot, depth) } : p)
                .ToList();
            if (renamed.SequenceEqual(projects))
                return NumberNames(projects, clashing);
            projects = renamed;
        }
    }

    static string LastSegments(string path, int count)
    {
        var segments = path.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        return string.Join('-', segments.TakeLast(count)).Replace(":", "", StringComparison.Ordinal);
    }

    // Only for paths that differ in nothing but case, or a project at the file system root.
    static List<ProjectMatch> NumberNames(List<ProjectMatch> projects, HashSet<ProjectMatch> clashing)
    {
        var used = projects.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return projects
            .Select(p => clashing.Contains(p) ? p with { Name = FirstUnused(LastSegments(p.ProjectRoot, 1), used) } : p)
            .ToList();
    }

    static string FirstUnused(string name, HashSet<string> used)
    {
        for (var i = 1; ; i++)
        {
            if (used.Add($"{name}-{i}"))
                return $"{name}-{i}";
        }
    }

    internal static string? ValidateMatches(IReadOnlyList<ProjectMatch> matches, string? outputDir)
    {
        if (matches.Count == 0)
            return "No directories matched --projects glob.";
        if (matches.Count > 1 && outputDir is null)
            return "--projects requires -o <dir> when more than one project matches.";
        return null;
    }

    internal static bool TryApplyPostProcessing(
        IReadOnlyDictionary<string, string> opts,
        UnilyzeConfig config,
        string projectRoot,
        ref AnalysisResult result,
        string? baselineOverride = null)
    {
        var baselinePath = baselineOverride ?? ProgramHelpers.ResolveBaselineOption(opts, config);
        if (ProgramHelpers.TryApplyBaseline(result, projectRoot, baselinePath, out result) is 1)
            return false;

        var triagePath = TriageApplication.ResolvePath(opts, config, projectRoot);
        return TriageApplication.TryApply(result, triagePath, out result) is not 1;
    }

    internal static void WriteSummaryIfNeeded(
        string? outputDir,
        string toolVersion,
        IReadOnlyList<MultiProjectSummaryEntry> entries)
    {
        if (outputDir is null)
            return;

        var summaryPath = Path.Combine(outputDir, "summary.json");
        var summaryDoc = new MultiProjectSummaryDocument(toolVersion, entries);
        File.WriteAllText(summaryPath, MultiProjectSummary.Serialize(summaryDoc));
        Console.Error.WriteLine($"Written to {summaryPath}");
    }

    internal static void WriteProjectOutput(string outputDir, string baseName, string extension, string content)
    {
        Directory.CreateDirectory(outputDir);
        var outputFile = Path.Combine(outputDir, $"{baseName}{extension}");
        File.WriteAllText(outputFile, content);
        Console.Error.WriteLine($"Written to {outputFile}");
    }

    internal static int HandleIoException(Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        return ExitUsageError;
    }

    internal static string ToolVersion()
        => typeof(TypeAnalyzer).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";

    internal static int Fail(string? message, int exitCode)
    {
        if (!string.IsNullOrEmpty(message))
            Console.Error.WriteLine(message);
        return exitCode;
    }

    internal static string MetricSlug(BadgeMetric metric) => metric switch
    {
        BadgeMetric.CodeHealth => "codehealth",
        BadgeMetric.Mi => "mi",
        BadgeMetric.Smells => "smells",
        BadgeMetric.Energy => "energy",
        BadgeMetric.Dup => "dup",
        _ => "badge",
    };
}
