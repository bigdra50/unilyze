using Unilyze.Output;
using Unilyze.Config;
using Unilyze.Cli;
using Unilyze.Pipeline;
using System.Text.Json;

namespace Unilyze.Runners;

internal static class MultiProjectAnalyzeRunner
{
    public static int Run(AnalyzeRunContext context)
    {
        var validation = MultiProjectRunnerSupport.ValidateCommon(context.Cli.Opts);
        if (validation is not null)
            return MultiProjectRunnerSupport.Fail(validation, MultiProjectRunnerSupport.ExitUsageError);

        if (context.Format == OutputFormat.Html)
            return MultiProjectRunnerSupport.Fail(
                "HTML output is not supported with --projects. Use -f json or -f sarif.",
                MultiProjectRunnerSupport.ExitUsageError);

        var matches = MultiProjectRunnerSupport.ResolveProjects(context.Cli.ProjectGlobs);
        var matchError = MultiProjectRunnerSupport.ValidateMatches(matches, context.Cli.OutputDir);
        if (matchError is not null)
            return MultiProjectRunnerSupport.Fail(matchError, MultiProjectRunnerSupport.ExitUsageError);

        try
        {
            return ExecuteMatches(context, matches);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return MultiProjectRunnerSupport.Fail(ex.Message, MultiProjectRunnerSupport.ExitUsageError);
        }
    }

    static int ExecuteMatches(AnalyzeRunContext context, IReadOnlyList<ProjectMatch> matches)
    {
        var entries = new List<MultiProjectSummaryEntry>();

        foreach (var match in matches)
        {
            var work = AnalyzeProject(context, match);
            if (work is null)
                return MultiProjectRunnerSupport.ExitUsageError;

            entries.Add(MultiProjectSummary.FromAnalysis(work.Name, work.ProjectRoot, work.Result, work.Summary));
            WriteOutput(work, context.Format, context.Cli.OutputDir, matches.Count);
        }

        MultiProjectRunnerSupport.WriteSummaryIfNeeded(context.Cli.OutputDir, entries);
        return 0;
    }

    static ProjectWorkResult? AnalyzeProject(AnalyzeRunContext context, ProjectMatch match)
    {
        var (name, projectRoot) = match;
        var config = UnilyzeConfig.LoadMerged(projectRoot, context.CliExcludeDirs, context.CliProfile);
        var references = ProgramHelpers.LoadReferenceAnalysisSettings(projectRoot, context.Cli.Opts);
        var options = AnalysisBuildOptions.FromConfig(projectRoot, config, references) with
        {
            Prefix = context.Prefix,
            AssemblyFilter = context.Assembly,
            RequestedLevel = context.RequestedLevel,
        };
        var result = AnalysisPipeline.Build(options);

        if (!MultiProjectRunnerSupport.TryApplyPostProcessing(context.Cli.Opts, config, projectRoot, ref result))
            return null;

        var baselinePath = ProgramHelpers.ResolveBaselineOption(context.Cli.Opts, config);
        var summary = StatuslineFormatter.ComputeSummary(result, baselinePath is not null);
        return new ProjectWorkResult(name, projectRoot, result, summary, options.EffectiveAnalysisConfig);
    }

    static void WriteOutput(ProjectWorkResult work, OutputFormat format, string? outputDir, int matchCount)
    {
        var content = format == OutputFormat.Sarif
            ? SarifFormatter.Generate(work.Result, work.Resolved.Thresholds, work.Name)
            : JsonSerializer.Serialize(work.Result, AnalysisJsonContext.Default.AnalysisResult);

        if (outputDir is not null)
        {
            var extension = format == OutputFormat.Sarif ? ".sarif" : ".json";
            MultiProjectRunnerSupport.WriteProjectOutput(outputDir, work.Name, extension, content);
            return;
        }

        if (matchCount == 1)
            Console.Write(content);
    }
}
