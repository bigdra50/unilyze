using Unilyze.Findings;
using Unilyze.Discovery;
using Unilyze.Output;
using Unilyze.Config;
using Unilyze.Cli;
using Unilyze.Pipeline;
namespace Unilyze.Runners;

internal static class BadgeStandardRunner
{
    internal sealed record Result(ShieldsBadge Badge, StatuslineFormatter.Summary Summary);

    internal static Result? TryAnalyze(
        string fullPath,
        UnilyzeConfig config,
        IReadOnlyDictionary<string, string> opts,
        BadgeMetric metric,
        AnalysisLevel? requestedLevel,
        string? baselinePath,
        bool useCodeHealthV1,
        out int exitCode)
    {
        exitCode = 0;
        var resolved = config.ResolveAnalysisConfig();
        var referenceSettings = ProgramHelpers.LoadReferenceAnalysisSettings(fullPath, opts);
        var result = AnalysisPipeline.Build(
            fullPath, null, null, config.ExcludeDirs, requestedLevel,
            excludeGeneratedCode: !config.DisableGeneratedCodeExcludes,
            applyAnyDepthExcludes: !config.DisableDefaultExcludes,
            analysisConfig: resolved,
            maxParallelism: config.MaxParallelism,
            resolveNuget: referenceSettings.ResolveNuget,
            includeGenerated: referenceSettings.IncludeGenerated,
            targetFramework: referenceSettings.TargetFramework);

        var effectiveBaseline = baselinePath ?? config.Baseline;
        var baselineError = ProgramHelpers.TryApplyBaseline(result, fullPath, effectiveBaseline, out result);
        if (baselineError is 1)
        {
            exitCode = 1;
            return null;
        }

        var triagePath = TriageApplication.ResolvePath(opts, config, fullPath);
        var triageError = TriageApplication.TryApply(result, triagePath, out result);
        if (triageError is 1)
        {
            exitCode = 1;
            return null;
        }

        var excludeBaselined = effectiveBaseline is not null;
        var summary = StatuslineFormatter.ComputeSummary(result, excludeBaselined, useCodeHealthV1);
        return new Result(BadgeFormatter.Build(metric, summary), summary);
    }
}
