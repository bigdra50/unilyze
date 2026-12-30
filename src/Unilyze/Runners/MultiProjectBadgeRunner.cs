using Unilyze.Output;
using Unilyze.Config;
using Unilyze.Cli;
using Unilyze.Pipeline;
namespace Unilyze.Runners;

internal static class MultiProjectBadgeRunner
{
    public static int Run(string[] args, IReadOnlyDictionary<string, string> opts, IReadOnlyList<string> projectGlobs)
    {
        var cli = new MultiProjectCliContext(opts, projectGlobs);
        var validation = MultiProjectRunnerSupport.ValidateCommon(cli.Opts);
        if (validation is not null)
            return MultiProjectRunnerSupport.Fail(validation, MultiProjectRunnerSupport.ExitUsageError);

        var badgeSetup = TryParseSetup(args, opts, out var setup);
        if (badgeSetup != 0)
            return badgeSetup;

        var matches = MultiProjectRunnerSupport.ResolveProjects(cli.ProjectGlobs);
        var matchError = MultiProjectRunnerSupport.ValidateMatches(matches, cli.OutputDir);
        if (matchError is not null)
            return MultiProjectRunnerSupport.Fail(matchError, MultiProjectRunnerSupport.ExitUsageError);

        try
        {
            return ExecuteMatches(cli, setup, matches);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return MultiProjectRunnerSupport.Fail(ex.Message, MultiProjectRunnerSupport.ExitUsageError);
        }
    }

    static int ExecuteMatches(MultiProjectCliContext cli, BadgeSetup setup, IReadOnlyList<ProjectMatch> matches)
    {
        var tableRows = new List<(MultiProjectSummaryEntry Entry, string MetricValue)>();
        foreach (var match in matches)
        {
            if (BuildProject(cli, setup, match) is not { } work)
                return MultiProjectRunnerSupport.ExitUsageError;

            var badge = BadgeFormatter.Build(setup.Metric, work.Summary, work.DuplicationPercent);
            tableRows.Add((
                MultiProjectSummary.FromAnalysis(
                    work.Name, work.ProjectRoot, work.Result, work.Summary, work.GateLabel),
                badge.Message));
            WriteOutput(badge, work.Name, setup, cli.OutputDir, matches.Count);
        }

        MultiProjectRunnerSupport.WriteSummaryIfNeeded(cli.OutputDir, tableRows.Select(r => r.Entry).ToList());

        if (matches.Count > 1 || cli.OutputDir is not null)
            MultiProjectSummary.PrintBadgeTable(tableRows);

        var failed = tableRows.Where(r => r.Entry.Gate == "fail").ToList();
        foreach (var (entry, _) in failed)
            Console.Error.WriteLine($"gate failed: project {entry.Name}");
        return failed.Count > 0 ? MultiProjectRunnerSupport.ExitGateFailed : 0;
    }

    static ProjectWorkResult? BuildProject(MultiProjectCliContext cli, BadgeSetup setup, ProjectMatch match)
    {
        var (name, projectRoot) = match;
        var config = UnilyzeConfig.LoadMerged(projectRoot);
        var references = ProgramHelpers.LoadReferenceAnalysisSettings(projectRoot, cli.Opts);
        var options = AnalysisBuildOptions.FromConfig(projectRoot, config, references) with
        {
            RequestedLevel = setup.RequestedLevel
        };
        var result = AnalysisPipeline.Build(options);

        var effectiveBaseline = setup.BaselinePath ?? config.Baseline;
        if (!MultiProjectRunnerSupport.TryApplyPostProcessing(
                cli.Opts, config, projectRoot, ref result, effectiveBaseline))
            return null;

        var summary = StatuslineFormatter.ComputeSummary(
            result,
            effectiveBaseline is not null,
            setup.UseCodeHealthV1);
        double? duplicationPercent = setup.Metric == BadgeMetric.Dup
            ? BadgeDupRunner.Analyze(projectRoot, config).DuplicationPercent
            : null;
        var gate = BadgeGate.Evaluate(
            setup.Metric, summary, setup.FailUnder, setup.FailOver, duplicationPercent);
        if (gate.Outcome == GateOutcome.UsageError)
        {
            Console.Error.WriteLine(gate.Message);
            return null;
        }

        var gateLabel = gate.Outcome == GateOutcome.Fail ? "fail" : "pass";
        return new ProjectWorkResult(
            name, projectRoot, result, summary, options.EffectiveAnalysisConfig, gateLabel, duplicationPercent);
    }

    static void WriteOutput(
        ShieldsBadge badge, string name, BadgeSetup setup, string? outputDir, int matchCount)
    {
        var content = setup.Format == BadgeFormat.Svg
            ? BadgeSvgRenderer.Render(badge)
            : BadgeFormatter.Serialize(badge);

        if (outputDir is null)
        {
            if (matchCount == 1)
                Console.Write(content);
            return;
        }

        var extension = setup.Format == BadgeFormat.Svg ? ".svg" : ".json";
        MultiProjectRunnerSupport.WriteProjectOutput(
            outputDir, $"{name}-{setup.Metric.ToString().ToLowerInvariant()}", extension, content);
    }

    static int TryParseSetup(string[] args, IReadOnlyDictionary<string, string> opts, out BadgeSetup setup)
    {
        setup = default!;
        foreach (var gateFlag in new[] { "--fail-under", "--fail-over" })
        {
            if (ProgramHelpers.HasFlagWithoutValue(args, gateFlag))
                return MultiProjectRunnerSupport.Fail($"{gateFlag} requires a value.", MultiProjectRunnerSupport.ExitUsageError);
        }

        var metricStr = opts.GetValueOrDefault("--metric");
        var formatStr = opts.GetValueOrDefault("--format");

        if (!BadgeFormatter.TryParseMetric(metricStr, out var metric))
        {
            Console.Error.WriteLine($"Unknown metric: '{metricStr}'. Valid metrics: codehealth, mi, smells, energy, dup");
            return MultiProjectRunnerSupport.ExitUsageError;
        }

        if (!BadgeFormatter.TryParseFormat(formatStr, out var format))
        {
            Console.Error.WriteLine($"Unknown format: '{formatStr}'. Valid formats: json, svg");
            return MultiProjectRunnerSupport.ExitUsageError;
        }

        if (!AnalysisLevelOption.TryParseRequested(opts.GetValueOrDefault("--level"), out var requestedLevel))
            return MultiProjectRunnerSupport.ExitUsageError;

        var optionCheck = BadgeGate.ValidateOptions(
            metric, opts.GetValueOrDefault("--fail-under"), opts.GetValueOrDefault("--fail-over"));
        if (optionCheck.Outcome == GateOutcome.UsageError)
            return MultiProjectRunnerSupport.Fail(optionCheck.Message, MultiProjectRunnerSupport.ExitUsageError);

        setup = new BadgeSetup(
            metric,
            format,
            requestedLevel,
            opts.GetValueOrDefault("--fail-under"),
            opts.GetValueOrDefault("--fail-over"),
            opts.GetValueOrDefault("--baseline"),
            opts.ContainsKey("--codehealth-v1"));
        return 0;
    }
}
