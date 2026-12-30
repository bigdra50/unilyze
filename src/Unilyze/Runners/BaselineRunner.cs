using Unilyze.Findings;
using Unilyze.Config;
using Unilyze.Cli;
using Unilyze.Pipeline;
namespace Unilyze.Runners;

internal static class BaselineRunner
{
    public static int Run(string[] args)
    {
        if (args.Length == 0 || CliArgValidationSupport.IsHelpRequest(args))
            return PrintUsage();

        var usageError = CliArgValidation.ValidateBaselineArgs(args);
        if (usageError != 0)
            return usageError;

        return Create(args[1..]);
    }

    static int Create(string[] args)
    {
        var opts = ProgramHelpers.ParseOptions(args);
        var path = opts.GetValueOrDefault("-p") ?? opts.GetValueOrDefault("--path") ?? ".";
        var output = opts.GetValueOrDefault("-o") ?? opts.GetValueOrDefault("--output");

        if (!AnalysisLevelOption.TryParseRequested(opts.GetValueOrDefault("--level"), out var requestedLevel))
            return 1;

        try
        {
            var projectRoot = ProgramHelpers.ResolveProjectRoot(path);
            var outputPath = Path.GetFullPath(
                Path.Combine(projectRoot, output ?? Path.Combine(".unilyze", "baseline.json")));

            var config = UnilyzeConfig.LoadMerged(projectRoot);
            var references = ReferenceAnalysisSettings.LoadMerged(projectRoot);
            var result = AnalysisPipeline.Build(
                AnalysisBuildOptions.FromConfig(projectRoot, config, references) with { RequestedLevel = requestedLevel });

            var baseline = BaselineFile.FromAnalysis(result);
            BaselineFile.Save(outputPath, baseline);
            Console.Error.WriteLine($"Written to {outputPath}");
            Console.Error.WriteLine(
                $"Baseline: {baseline.Fingerprints.Count} fingerprint(s), "
                + $"{baseline.Fingerprints.Sum(entry => entry.Count)} smell occurrence(s).");
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    static int PrintUsage()
    {
        Console.WriteLine("""
            unilyze baseline - Snapshot current code smells for zero-new-violations workflows

            Usage:
              unilyze baseline create                         Analyze current directory
              unilyze baseline create -p <path>               Analyze specified project
              unilyze baseline create -p <path> -o file.json  Write baseline to a custom path

            Options:
              -p, --path     Project root (default: .)
              -o, --output   Output file (default: <project>/.unilyze/baseline.json)
              --level        Pin analysis level: syntax, core, full, complete
              -h, --help     Show this help

            Exit codes:
              0  Success
              1  Usage error or analysis failure
            """);
        return 0;
    }
}
