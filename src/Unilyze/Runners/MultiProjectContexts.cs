using Unilyze.Discovery;
using Unilyze.Output;
using Unilyze.Config;
using Unilyze.Pipeline;
namespace Unilyze.Runners;

internal sealed record ProjectMatch(string Name, string ProjectRoot);

internal sealed record ProjectWorkResult(
    string Name,
    string ProjectRoot,
    AnalysisResult Result,
    StatuslineFormatter.Summary Summary,
    ResolvedAnalysisConfig Resolved,
    string? GateLabel = null,
    double? DuplicationPercent = null);

internal sealed record MultiProjectCliContext(
    IReadOnlyDictionary<string, string> Opts,
    IReadOnlyList<string> ProjectGlobs)
{
    public string? OutputDir => Opts.GetValueOrDefault("-o") ?? Opts.GetValueOrDefault("--output");
}

internal sealed record AnalyzeRunContext(
    MultiProjectCliContext Cli,
    AnalysisLevel? RequestedLevel,
    OutputFormat Format,
    IReadOnlyList<string> CliExcludeDirs,
    string? CliProfile,
    string? Prefix,
    string? Assembly);

internal readonly record struct BadgeSetup(
    BadgeMetric Metric,
    BadgeFormat Format,
    AnalysisLevel? RequestedLevel,
    string? FailUnder,
    string? FailOver,
    string? BaselinePath,
    bool UseCodeHealthV1);
