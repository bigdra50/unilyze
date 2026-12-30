using Unilyze.Findings;
using Unilyze.Diff;
using Unilyze.History;
using Unilyze.Discovery;
using Unilyze.Output;
using Unilyze.Config;
using Unilyze.Metrics;
using Unilyze.Cli;
using Unilyze.Pipeline;
using System.Globalization;
using System.Text.Json;

namespace Unilyze.Runners;

internal static class DiffRunner
{
    private sealed record DiffSummaries(
        StatuslineFormatter.Summary? Before,
        StatuslineFormatter.Summary? After);

    private sealed record RegressionGateResult(
        DiffGateResult? Gate,
        int GateExit);

    private sealed record DiffOutputContext(
        DiffCliInput Input,
        string BeforePath,
        string AfterPath,
        string AfterJson,
        string DiffJson,
        AnalysisResult After,
        DiffResult Diff,
        DiffSummaries Summaries,
        RegressionGateResult RegressionGate,
        int VersionExit,
        int DeltaExit);

    private sealed record DiffCliInput(
        string? BaseRef,
        string? Output,
        OutputFormat Format,
        bool NoOpen,
        bool FailOnRegression,
        bool FailOnVersionMismatch,
        bool ChangedOnly,
        bool UseCodeHealthV1,
        double? FailOnDeltaBelow,
        string? PathOverride,
        AnalysisLevel? RequestedLevel,
        IReadOnlyList<string> Positional);

    public static int Run(string[] args)
    {
        if (args.Length == 0 || CliArgValidationSupport.IsHelpRequest(args))
            return PrintUsage();

        var usageError = CliArgValidation.ValidateDiffArgs(args);
        if (usageError != 0)
            return usageError;

        if (ProgramHelpers.HasFlagWithoutValue(args, "--base-ref"))
        {
            Console.Error.WriteLine("--base-ref requires a value");
            return 1;
        }
        if (ProgramHelpers.HasFlagWithoutValue(args, "--fail-on-delta-below"))
        {
            Console.Error.WriteLine("--fail-on-delta-below requires a value");
            return 1;
        }

        var parseError = TryParseDiffCliInput(args, out var input);
        if (parseError != 0)
            return parseError;

        try
        {
            return input.BaseRef != null
                ? ExecuteBaseRefDiff(input, input.BaseRef)
                : ExecuteFileDiff(input);
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException or IOException
                                 or UnauthorizedAccessException or GitWorktreeException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    static int TryParseDiffCliInput(string[] args, out DiffCliInput input)
    {
        var opts = ProgramHelpers.ParseOptions(args);
        if (!AnalysisLevelOption.TryParseRequested(opts.GetValueOrDefault("--level"), out var requestedLevel))
        {
            input = null!;
            return 1;
        }

        var output = opts.GetValueOrDefault("-o") ?? opts.GetValueOrDefault("--output");
        var formatStr = opts.GetValueOrDefault("-f") ?? opts.GetValueOrDefault("--format");
        var formatError = TryResolveDiffFormat(formatStr, output, out var format);
        if (formatError != 0)
        {
            input = null!;
            return formatError;
        }
        var deltaError = TryParseDeltaThreshold(
            opts.GetValueOrDefault("--fail-on-delta-below"), out var failOnDeltaBelow);
        if (deltaError != 0)
        {
            input = null!;
            return deltaError;
        }

        input = new DiffCliInput(
            opts.GetValueOrDefault("--base-ref"),
            output,
            format,
            opts.ContainsKey("--no-open"),
            opts.ContainsKey("--fail-on-regression"),
            opts.ContainsKey("--fail-on-version-mismatch"),
            opts.ContainsKey("--changed-only"),
            opts.ContainsKey("--codehealth-v1"),
            failOnDeltaBelow,
            opts.GetValueOrDefault("-p") ?? opts.GetValueOrDefault("--path"),
            requestedLevel,
            CliArgValidationSupport.ExtractPositionalArgs(args, CliArgValidation.DiffValueOptions));
        return 0;
    }

    static int TryParseDeltaThreshold(string? value, out double? threshold)
    {
        threshold = null;
        if (value == null)
            return 0;

        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            || !double.IsFinite(parsed)
            || parsed is < 0 or > 1)
        {
            Console.Error.WriteLine("--fail-on-delta-below must be a number from 0 to 1");
            return 1;
        }

        threshold = parsed;
        return 0;
    }

    static int TryResolveDiffFormat(string? formatStr, string? output, out OutputFormat format)
    {
        format = OutputFormat.Json;
        try
        {
            format = ProgramHelpers.ResolveFormat(formatStr, output);
        }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        if (format == OutputFormat.Sarif)
        {
            Console.Error.WriteLine("Diff does not support SARIF output. Use json or html.");
            return 1;
        }

        if (formatStr == null && output == null)
            format = OutputFormat.Json;

        return 0;
    }

    static int ExecuteBaseRefDiff(DiffCliInput input, string baseRef)
    {
        if (input.Positional.Count != 1)
        {
            Console.Error.WriteLine(
                "Usage: unilyze diff --base-ref <git-ref> <after.json> [-p path] [--level syntax|core|full|complete] ...");
            return 1;
        }

        var after = AnalysisResult.Load(input.Positional[0]);
        var projectPath = input.PathOverride ?? after.ProjectPath;
        using var session = GitWorktreeSession.Create(projectPath, baseRef);
        var before = AnalyzeBaseRef(session.ResolveProjectPath(projectPath), input.RequestedLevel);
        return RunComparison(input, $"base-ref:{baseRef}", before, input.Positional[0], after);
    }

    static int ExecuteFileDiff(DiffCliInput input)
    {
        if (input.Positional.Count < 2)
        {
            Console.Error.WriteLine(
                "Usage: unilyze diff <before.json> <after.json> [-o output.{json,html}] [-f html] [--no-open] [--fail-on-regression] [--changed-only]");
            return 1;
        }

        var (beforePath, afterPath) = (input.Positional[0], input.Positional[1]);
        return RunComparison(
            input, beforePath, AnalysisResult.Load(beforePath), afterPath, AnalysisResult.Load(afterPath));
    }

    static AnalysisResult AnalyzeBaseRef(string baseProjectPath, AnalysisLevel? requestedLevel)
    {
        var projectRoot = ProgramHelpers.ResolveProjectRoot(baseProjectPath);
        var config = UnilyzeConfig.LoadMerged(projectRoot, []);
        var references = ReferenceAnalysisSettings.LoadMerged(projectRoot);
        return AnalysisPipeline.Build(
            AnalysisBuildOptions.FromConfig(baseProjectPath, config, references) with { RequestedLevel = requestedLevel });
    }

    static AnalysisResult ApplyWorkingTreeTriage(AnalysisResult result, string projectPath)
    {
        if (!Directory.Exists(projectPath))
            return result;

        var projectRoot = ProgramHelpers.ResolveProjectRoot(projectPath);

        var config = UnilyzeConfig.LoadMerged(projectRoot);
        var triagePath = TriageApplication.ResolvePath(new Dictionary<string, string>(), config, projectRoot);
        TriageApplication.TryApply(result, triagePath, out var updated);
        return updated;
    }

    static int RunComparison(
        DiffCliInput input, string beforeLabel, AnalysisResult before, string afterPath, AnalysisResult after)
    {
        // The HTML viewer gets the snapshot as it was given, without the changes made below.
        var afterJson = File.ReadAllText(afterPath);
        before = ApplyWorkingTreeTriage(before, after.ProjectPath);
        after = ApplyWorkingTreeTriage(after, after.ProjectPath);

        WarnIfAnalysisLevelsDiffer(before, after);
        WarnIfProfilesDiffer(before, after);
        WarnIfReferenceOptionsDiffer(before, after);

        var versionExit = EvaluateVersionMismatch(before, after, input.FailOnVersionMismatch);

        before = CodeHealthVersionSelector.Select(before, input.UseCodeHealthV1);
        after = CodeHealthVersionSelector.Select(after, input.UseCodeHealthV1);

        var diff = DiffCalculator.Compare(before, after);
        var diffJson = JsonSerializer.Serialize(diff, AnalysisJsonContext.Default.DiffResult);

        PrintSummary(diff);
        var deltaExit = EvaluateDeltaGate(diff.DeltaScore, input.FailOnDeltaBelow);

        var summaries = ComputeSummariesIfNeeded(before, after, input.FailOnRegression, input.Format);
        var regressionGate = EvaluateRegressionGate(summaries, input.FailOnRegression);

        return WriteFormattedOutput(new DiffOutputContext(
            input, beforeLabel, afterPath, afterJson, diffJson, after, diff,
            summaries, regressionGate, versionExit, deltaExit));
    }

    static int EvaluateDeltaGate(double deltaScore, double? threshold)
    {
        if (threshold == null || deltaScore >= threshold.Value)
            return 0;

        Console.Error.WriteLine(
            $"deltaScore gate failed: {deltaScore.ToString("0.###", CultureInfo.InvariantCulture)} "
            + $"is below {threshold.Value.ToString("0.###", CultureInfo.InvariantCulture)}");
        return 2;
    }

    static void WarnIfProfilesDiffer(AnalysisResult before, AnalysisResult after)
    {
        var beforeProfile = before.Profile ?? SmellThresholdProfiles.DefaultProfileName;
        var afterProfile = after.Profile ?? SmellThresholdProfiles.DefaultProfileName;
        if (beforeProfile != afterProfile)
        {
            Console.Error.WriteLine(
                $"Warning: profiles differ (before: {beforeProfile}, after: {afterProfile}). "
                + "Smell counts and thresholds may not be comparable.");
        }
    }

    static void WarnIfReferenceOptionsDiffer(AnalysisResult before, AnalysisResult after)
    {
        if (before.ResolveNuget != after.ResolveNuget
            || before.IncludeGenerated != after.IncludeGenerated
            || !string.Equals(before.TargetFramework, after.TargetFramework, StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine(
                "Warning: reference-analysis opt-ins differ "
                + $"(before: resolveNuget={before.ResolveNuget ?? false}, includeGenerated={before.IncludeGenerated ?? false}, tfm={before.TargetFramework ?? "auto"}; "
                + $"after: resolveNuget={after.ResolveNuget ?? false}, includeGenerated={after.IncludeGenerated ?? false}, tfm={after.TargetFramework ?? "auto"}). "
                + "Semantic metrics (CBO, DIT, boxing) may not be comparable.");
        }
    }

    static void WarnIfAnalysisLevelsDiffer(AnalysisResult before, AnalysisResult after)
    {
        if (before.AnalysisLevel != after.AnalysisLevel)
        {
            Console.Error.WriteLine(
                $"Warning: analysis levels differ (before: {before.AnalysisLevel ?? "unknown"}, "
                + $"after: {after.AnalysisLevel ?? "unknown"}). Metric deltas may be unreliable.");
        }
    }

    static int EvaluateVersionMismatch(AnalysisResult before, AnalysisResult after, bool failOnVersionMismatch)
    {
        if (before.MetricsVersion != after.MetricsVersion)
        {
            Console.Error.WriteLine(
                $"Warning: metrics versions differ (before: {ToolVersionInfo.FormatMetricsVersion(before.MetricsVersion)}, "
                + $"after: {ToolVersionInfo.FormatMetricsVersion(after.MetricsVersion)}). Metric deltas may be unreliable.");
            if (failOnVersionMismatch)
                return 2;
        }

        return 0;
    }

    static DiffSummaries ComputeSummariesIfNeeded(
        AnalysisResult before,
        AnalysisResult after,
        bool failOnRegression,
        OutputFormat format)
    {
        if (!failOnRegression && format != OutputFormat.Markdown)
            return new DiffSummaries(null, null);

        return new DiffSummaries(
            StatuslineFormatter.ComputeSummary(before),
            StatuslineFormatter.ComputeSummary(after));
    }

    static RegressionGateResult EvaluateRegressionGate(DiffSummaries summaries, bool failOnRegression)
    {
        if (!failOnRegression)
            return new RegressionGateResult(null, 0);

        var gate = DiffGate.EvaluateRegression(summaries.Before!, summaries.After!);
        if (!gate.HasRegression)
            return new RegressionGateResult(gate, 0);

        Console.Error.WriteLine(gate.Reason);
        return new RegressionGateResult(gate, 2);
    }

    static int WriteFormattedOutput(DiffOutputContext ctx)
    {
        if (ctx.Input.Format == OutputFormat.Html)
            return WriteHtmlOutput(ctx);

        if (ctx.Input.Format == OutputFormat.Markdown)
            return WriteMarkdownOutput(ctx);

        return WriteJsonOutput(ctx);
    }

    static int WriteHtmlOutput(DiffOutputContext ctx)
    {
        var htmlPath = ctx.Input.Output ?? Path.Combine(
            Path.GetTempPath(),
            $"unilyze-diff-{Path.GetFileNameWithoutExtension(ctx.BeforePath)}-{Path.GetFileNameWithoutExtension(ctx.AfterPath)}.html");

        var html = HtmlFormatter.Generate(ctx.AfterJson, ctx.After.ProjectPath, ctx.DiffJson);
        File.WriteAllText(htmlPath, html);
        Console.Error.WriteLine($"Written to {htmlPath}");

        if (ctx.Input.Output == null && !ctx.Input.NoOpen)
            ProgramHelpers.TryOpenInBrowser(htmlPath);

        return ResolveExitCode(ctx);
    }

    static int WriteMarkdownOutput(DiffOutputContext ctx)
    {
        var markdown = MarkdownDiffFormatter.Generate(
            ctx.Diff, ctx.Summaries.Before!, ctx.Summaries.After!,
            ctx.RegressionGate.Gate,
            ctx.Input.FailOnDeltaBelow);
        ProgramHelpers.WriteOutput(markdown, ctx.Input.Output);
        return ResolveExitCode(ctx);
    }

    static int WriteJsonOutput(DiffOutputContext ctx)
    {
        var jsonOutput = ctx.Input.ChangedOnly
            ? JsonSerializer.Serialize(ctx.Diff with { Unchanged = Array.Empty<TypeDiff>() }, AnalysisJsonContext.Default.DiffResult)
            : ctx.DiffJson;
        ProgramHelpers.WriteOutput(jsonOutput, ctx.Input.Output);
        return ResolveExitCode(ctx);
    }

    static int ResolveExitCode(DiffOutputContext ctx) =>
        ctx.RegressionGate.GateExit != 0 || ctx.VersionExit != 0 || ctx.DeltaExit != 0 ? 2 : 0;

    static void PrintSummary(DiffResult diff)
    {
        Console.Error.WriteLine($"Diff: {diff.BeforePath} -> {diff.AfterPath}");
        Console.Error.WriteLine($"  Improved:  {diff.Summary.ImprovedCount}");
        Console.Error.WriteLine($"  Degraded:  {diff.Summary.DegradedCount}");
        Console.Error.WriteLine($"  Unchanged: {diff.Summary.UnchangedCount}");
        Console.Error.WriteLine($"  Added:     {diff.Summary.AddedCount}");
        Console.Error.WriteLine($"  Removed:   {diff.Summary.RemovedCount}");
        Console.Error.WriteLine(
            $"  DeltaScore: {diff.DeltaScore.ToString("0.###", CultureInfo.InvariantCulture)} "
            + $"({diff.LowRiskChangeCount} low / {diff.HighRiskChangeCount} high risk)");

        if (diff.Degraded.Count > 0)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine("Degraded types:");
            foreach (var t in diff.Degraded)
                Console.Error.WriteLine($"  {t.TypeKey}");
        }

        if (diff.Improved.Count > 0)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine("Improved types:");
            foreach (var t in diff.Improved)
                Console.Error.WriteLine($"  {t.TypeKey}");
        }
    }

    static int PrintUsage()
    {
        Console.WriteLine("""
            unilyze diff - Compare two analysis snapshots

            Usage:
              unilyze diff <before.json> <after.json>                   Output diff JSON to stdout
              unilyze diff <before.json> <after.json> -o out.json       Save diff JSON to file
              unilyze diff <before.json> <after.json> -o out.html       Render diff as interactive HTML viewer
              unilyze diff <before.json> <after.json> -f html           Render HTML to temp dir and open in browser
              unilyze diff <before.json> <after.json> -f markdown       Output GFM markdown to stdout (CI / PR comments)
              unilyze diff <before.json> <after.json> --fail-on-regression  Exit 2 if quality regressed (CI gate)
              unilyze diff <before.json> <after.json> --fail-on-version-mismatch  Exit 2 if metricsVersion differs
              unilyze diff <before.json> <after.json> --codehealth-v1            Compare legacy CodeHealth v1
              unilyze diff <before.json> <after.json> --changed-only             Omit unchanged types from JSON output
              unilyze diff <before.json> <after.json> --fail-on-delta-below 0.8 Exit 2 if deltaScore is below 0.8
              unilyze diff --base-ref <git-ref> <after.json>            Analyze base ref in a temp worktree and diff

            Options:
              -o, --output             Output file path (format inferred from extension: .html or .json)
              -f, --format             Output format: json, html, markdown (default: json when no -o specified)
              -p, --path               Project path for base analysis (default: after snapshot projectPath)
                  --base-ref           Git ref for baseline; analyzes it in a temporary worktree (one after.json positional)
                  --level              Pin analysis level for base side: syntax, core, full, complete
                  --no-open            When generating HTML, do not auto-open in browser
                  --fail-on-regression Exit 2 when avg/min CodeHealth dropped or smells (warning/critical) increased
                  --fail-on-version-mismatch Exit 2 when metricsVersion differs between snapshots
                  --codehealth-v1           Use codeHealthV1 for score deltas and regression gates
                  --changed-only       Omit unchanged types from JSON output (summary counts preserved)
                  --fail-on-delta-below Exit 2 when deltaScore is below the given value (0..1)
              -h, --help               Show this help

            Exit codes:
              0  Success / no regression
              1  Usage error
              2  A configured diff quality gate failed

            CI PR gate (single command):
              git fetch origin main   # or use fetch-depth: 0 in checkout
              unilyze -p . -o after.json
              unilyze diff --base-ref origin/main after.json -f markdown --fail-on-regression
            """);
        return 0;
    }
}
