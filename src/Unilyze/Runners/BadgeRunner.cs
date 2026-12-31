using Unilyze.Output;
using Unilyze.Config;
using Unilyze.Cli;
using Unilyze.Pipeline;
namespace Unilyze.Runners;

internal static class BadgeRunner
{
    const int ExitUsageError = 1;
    const int ExitGateFailed = 2;

    public static int Run(string[] args)
    {
        if (CliArgValidationSupport.IsHelpRequest(args))
            return PrintUsage();

        var usageError = CliArgValidation.ValidateBadgeArgs(args);
        if (usageError != 0)
            return usageError;

        var opts = ProgramHelpers.ParseOptions(args);
        if (TryParseSetup(args, opts) is not { } setup)
            return ExitUsageError;

        var projectGlobs = ProgramHelpers.ParseMultiValueOption(args, "--projects");
        if (projectGlobs.Count > 0)
            return MultiProjectBadgeRunner.Run(setup, opts, projectGlobs);

        var path = opts.GetValueOrDefault("-p") ?? opts.GetValueOrDefault("--path") ?? ".";
        var output = opts.GetValueOrDefault("-o") ?? opts.GetValueOrDefault("--output");

        try
        {
            var fullPath = ProgramHelpers.ResolveProjectRoot(path);
            var config = UnilyzeConfig.LoadMerged(fullPath);
            ShieldsBadge badge;
            double? duplicationPercent = null;
            StatuslineFormatter.Summary summary;

            if (setup.Metric == BadgeMetric.Dup)
            {
                var dup = BadgeDupRunner.Analyze(fullPath, config);
                badge = dup.Badge;
                summary = dup.Summary;
                duplicationPercent = dup.DuplicationPercent;
            }
            else
            {
                var standard = BadgeStandardRunner.TryAnalyze(
                    fullPath,
                    config,
                    opts,
                    setup.Metric,
                    setup.RequestedLevel,
                    setup.BaselinePath,
                    setup.UseCodeHealthV1,
                    out var standardExit);
                if (standard is null)
                    return standardExit;
                badge = standard.Badge;
                summary = standard.Summary;
            }

            var content = setup.Format == BadgeFormat.Svg ? BadgeSvgRenderer.Render(badge) : BadgeFormatter.Serialize(badge);

            // Emit the badge unchanged (backward compatible) before evaluating the gate.
            ProgramHelpers.WriteOutput(content, output);

            var gate = BadgeGate.Evaluate(
                setup.Metric, summary, setup.FailUnder, setup.FailOver, duplicationPercent);
            return gate.Outcome switch
            {
                GateOutcome.UsageError => Fail(gate.Message, ExitUsageError),
                GateOutcome.Fail => Fail(gate.Message, ExitGateFailed),
                _ => 0
            };
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    static BadgeSetup? TryParseSetup(string[] args, IReadOnlyDictionary<string, string> opts)
    {
        // ParseOptions drops a value-taking flag that has no value token, which
        // would silently skip the gate (false green in CI). Reject it explicitly.
        foreach (var flag in new[] { "--baseline", "--fail-under", "--fail-over" })
        {
            if (ProgramHelpers.HasFlagWithoutValue(args, flag))
                return Reject(flag == "--baseline" ? "--baseline requires a file path." : $"{flag} requires a value.");
        }

        var metricStr = opts.GetValueOrDefault("--metric");
        if (!BadgeFormatter.TryParseMetric(metricStr, out var metric))
            return Reject($"Unknown metric: '{metricStr}'. Valid metrics: codehealth, mi, smells, energy, dup");

        var formatStr = opts.GetValueOrDefault("--format");
        if (!BadgeFormatter.TryParseFormat(formatStr, out var format))
            return Reject($"Unknown format: '{formatStr}'. Valid formats: json, svg");

        if (!AnalysisLevelOption.TryParseRequested(opts.GetValueOrDefault("--level"), out var requestedLevel))
            return null;

        // Fail fast on incompatible gate flags before running analysis.
        var failUnder = opts.GetValueOrDefault("--fail-under");
        var failOver = opts.GetValueOrDefault("--fail-over");
        var optionCheck = BadgeGate.ValidateOptions(metric, failUnder, failOver);
        if (optionCheck.Outcome == GateOutcome.UsageError)
            return Reject(optionCheck.Message);

        return new BadgeSetup(
            metric,
            format,
            requestedLevel,
            failUnder,
            failOver,
            opts.GetValueOrDefault("--baseline"),
            opts.ContainsKey("--codehealth-v1"));
    }

    static BadgeSetup? Reject(string? message)
    {
        Fail(message, ExitUsageError);
        return null;
    }

    static int Fail(string? message, int exitCode)
    {
        if (!string.IsNullOrEmpty(message))
            Console.Error.WriteLine(message);
        return exitCode;
    }

    static int PrintUsage()
    {
        Console.WriteLine("""
            unilyze badge - Output shields.io endpoint badge JSON

            Usage:
              unilyze badge                                    Analyze current directory
              unilyze badge -p <path>                          Analyze specified project
              unilyze badge -p <path> --metric codehealth      Code health badge (default)
              unilyze badge -p <path> --metric mi              (reference metric — see docs/metrics.md)
              unilyze badge -p <path> --metric smells          Code smells badge
              unilyze badge -p <path> --metric energy          Energy pressure proxy badge
              unilyze badge -p <path> --metric dup             Duplication badge
              unilyze badge -p <path> -o badge.json            Write JSON to file
              unilyze badge -p <path> --format svg -o codehealth.svg   SVG badge (works in private repos via relative path)
              unilyze badge --metric codehealth --fail-under 7  Exit 2 if min CodeHealth < 7 (CI gate)
              unilyze badge --metric codehealth --codehealth-v1    Display and gate with legacy CodeHealth v1
              unilyze badge --metric mi --fail-under 70         Exit 2 if average MI < 70
              unilyze badge --metric smells --fail-over 5       Exit 2 if warnings > 5 (or any critical)
              unilyze badge --metric energy --fail-over 1.0     Exit 2 if hot-path smell density > 1.0
              unilyze badge --metric dup --fail-over 3          Exit 2 if duplication > 3%
              unilyze badge --projects 'packages/*' --metric codehealth --fail-under 7 -o out/
                                                           Per-project badges + summary table on stderr

            Options:
              -p, --path     Project root (default: .)
              --projects     Glob of project roots (repeatable; requires -o <dir> when multiple match)
              -o, --output   Output file path (default: stdout)
              --metric       Badge metric: codehealth, mi, smells, energy, dup (default: codehealth)
              --format       Output format: json, svg (default: json)
              --level        Pin analysis level: syntax, core, full, complete
              --fail-under   Quality gate for codehealth/mi: fail if value below threshold
                             (codehealth: min CodeHealth, mi: average MI)
              --fail-over    Quality gate for smells: fail if warning count above count
                             (any critical smell always fails)
                             Quality gate for energy: fail if hot-path smell density is above threshold
                             Quality gate for dup: fail if duplication percent above threshold
              --baseline     Suppress known smells from a baseline file before gating
              --codehealth-v1 Use legacy CodeHealth v1 for codehealth display and gates
              -h, --help     Show this help

            Exit codes:
              0  Success / gate passed
              1  Usage error (e.g. --fail-under with --metric smells)
              2  Quality gate failed

            Output format (shields.io endpoint JSON or flat SVG):
              { "schemaVersion": 1, "label": "...", "message": "...", "color": "...", "analysisLevel": "..." }
              shields.io ignores the extra analysisLevel field.
              SVG: single-line shields.io flat badge (use --format svg);
                   the analysis level is embedded as a leading XML comment.
            """);
        return 0;
    }
}
