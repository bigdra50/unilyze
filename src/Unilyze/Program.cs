using Unilyze.Findings;
using Unilyze.Output;
using Unilyze.Config;
using Unilyze.Runners;
using Unilyze.Cli;
using Unilyze.Pipeline;
using System.Text.Json;

if (args.Length >= 1)
{
    if (!args[0].StartsWith('-') && CliArgValidation.ValidateTopLevelCommand(args[0]) is not 0 and var topLevelError)
        return topLevelError;

    int? exitCode = args[0] switch
    {
        "diff" => DiffRunner.Run(args[1..]),
        "hotspot" => HotspotRunner.Run(args[1..]),
        "dup" => DupRunner.Run(args[1..]),
        "trend" => TrendRunner.Run(args[1..]),
        "metrics" => MetricsRunner.Run(args[1..]),
        "schema" => SchemaRunner.Run(args[1..]),
        "statusline" => StatuslineRunner.Run(args[1..]),
        "badge" => BadgeRunner.Run(args[1..]),
        "config" => ConfigRunner.Run(args[1..]),
        "query" => QueryRunner.Run(args[1..]),
        "baseline" => BaselineRunner.Run(args[1..]),
        "calibrate" => CalibrateRunner.Run(args[1..]),
        "triage" => TriageRunner.Run(args[1..]),
        "mcp" => McpRunner.Run(args[1..]),
        "serve" => ServeRunner.Run(args[1..]),
        "skills" => SkillInstaller.Run(args),
        _ => null,
    };
    if (exitCode is { } code)
        return code;
}

var opts = ProgramHelpers.ParseOptions(args);

if (opts.ContainsKey("-h") || opts.ContainsKey("--help") || (args.Length == 1 && args[0] is "help"))
    return PrintUsage();
if (opts.ContainsKey("-v") || opts.ContainsKey("--version") || (args.Length == 1 && args[0] is "version"))
    return PrintVersion();

var analyzeUsageError = CliArgValidation.ValidateAnalyzeOptions(args);
if (analyzeUsageError != 0)
    return analyzeUsageError;
if (ProgramHelpers.HasFlagWithoutValue(args, "--baseline"))
{
    Console.Error.WriteLine("--baseline requires a file path.");
    return 1;
}
if (ProgramHelpers.HasFlagWithoutValue(args, "--triage"))
{
    Console.Error.WriteLine("--triage requires a file path.");
    return 1;
}
var projectGlobs = ProgramHelpers.ParseMultiValueOption(args, "--projects");
var path = opts.GetValueOrDefault("-p") ?? opts.GetValueOrDefault("--path") ?? ".";
var input = opts.GetValueOrDefault("-i") ?? opts.GetValueOrDefault("--input");
var incremental = opts.ContainsKey("--incremental");
if (incremental && input != null)
{
    Console.Error.WriteLine("--incremental cannot be combined with -i/--input.");
    return 1;
}
foreach (var option in new[] { "--baseline", "--triage" })
{
    if (input != null && opts.ContainsKey(option))
    {
        Console.Error.WriteLine($"{option} cannot be combined with -i/--input.");
        return 1;
    }
}
var output = opts.GetValueOrDefault("-o") ?? opts.GetValueOrDefault("--output");
var prefix = opts.GetValueOrDefault("--prefix");
var assembly = opts.GetValueOrDefault("-a") ?? opts.GetValueOrDefault("--assembly");
var formatStr = opts.GetValueOrDefault("-f") ?? opts.GetValueOrDefault("--format");
var noOpen = opts.ContainsKey("--no-open");
var includeApiSurface = opts.ContainsKey("--include-api-surface");
var cliExcludeDirs = ProgramHelpers.ParseMultiValueOption(args, "--exclude-dir");
var cliProfile = opts.GetValueOrDefault("--profile");

if (!AnalysisLevelOption.TryParseRequested(opts.GetValueOrDefault("--level"), out var requestedLevel))
    return 1;

OutputFormat format;
try { format = ProgramHelpers.ResolveFormat(formatStr, output); }
catch (ArgumentException ex) { Console.Error.WriteLine(ex.Message); return 1; }

if (projectGlobs.Count > 0)
{
    return MultiProjectAnalyzeRunner.Run(new AnalyzeRunContext(
        new MultiProjectCliContext(opts, projectGlobs),
        requestedLevel,
        format,
        cliExcludeDirs,
        cliProfile,
        prefix,
        assembly));
}

try
{
    string json;
    AnalysisResult result;
    var thresholds = EffectiveSmellThresholds.Default;

    if (input != null)
    {
        json = File.ReadAllText(input);
        result = JsonSerializer.Deserialize(json, AnalysisJsonContext.Default.AnalysisResult)
                 ?? throw new InvalidOperationException("Failed to parse JSON input");
    }
    else
    {
        var projectRoot = ProgramHelpers.ResolveProjectRoot(path);
        var config = UnilyzeConfig.LoadMerged(projectRoot, cliExcludeDirs, cliProfile);
        var referenceSettings = ProgramHelpers.LoadReferenceAnalysisSettings(projectRoot, opts);
        var options = AnalysisBuildOptions.FromConfig(path, config, referenceSettings) with
        {
            Prefix = prefix,
            AssemblyFilter = assembly,
            RequestedLevel = requestedLevel,
            IncludeApiSurface = includeApiSurface,
            Incremental = incremental,
        };
        thresholds = options.EffectiveAnalysisConfig.Thresholds;
        result = AnalysisPipeline.Build(options);

        var baselinePath = ProgramHelpers.ResolveBaselineOption(opts, config);
        var baselineError = ProgramHelpers.TryApplyBaseline(result, projectRoot, baselinePath, out result);
        if (baselineError is 1)
            return 1;

        var triagePath = TriageApplication.ResolvePath(opts, config, projectRoot);
        var triageError = TriageApplication.TryApply(result, triagePath, out result);
        if (triageError is 1)
            return 1;

        json = JsonSerializer.Serialize(result, AnalysisJsonContext.Default.AnalysisResult);
    }

    if (format == OutputFormat.Html)
    {
        var htmlPath = output ?? Path.Combine(Path.GetTempPath(), $"unilyze-{Path.GetFileName(result.ProjectPath)}.html");

        var html = HtmlFormatter.Generate(json, result.ProjectPath);
        File.WriteAllText(htmlPath, html);
        Console.Error.WriteLine($"Written to {htmlPath}");

        var jsonPath = Path.ChangeExtension(htmlPath, ".json");
        File.WriteAllText(jsonPath, json);
        Console.Error.WriteLine($"Written to {jsonPath}");

        if (output == null && !noOpen)
            ProgramHelpers.TryOpenInBrowser(htmlPath);

        return 0;
    }

    if (format == OutputFormat.Json)
        return ProgramHelpers.WriteOutput(json, output);

    if (format == OutputFormat.Sarif)
    {
        var sarif = SarifFormatter.Generate(result, thresholds);
        return ProgramHelpers.WriteOutput(sarif, output);
    }

    Console.Error.WriteLine($"Unsupported format: '{format.ToString().ToLower()}'");
    return 1;
}
catch (JsonException ex)
{
    Console.Error.WriteLine($"Invalid JSON input: {ex.Message}");
    return 1;
}
catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

static int PrintVersion()
{
    Console.WriteLine($"unilyze {typeof(TypeAnalyzer).Assembly.GetName().Version?.ToString(3) ?? "0.1.0"}");
    return 0;
}

static int PrintUsage()
{
    Console.WriteLine("""
unilyze - Static analyzer for Unity projects

Usage:
  unilyze                                  Analyze current directory and open in browser
  unilyze diff <before.json> <after.json>  Compare two analysis snapshots
  unilyze hotspot                          Identify refactoring hotspots (git churn x complexity)
  unilyze dup                              Detect duplicated code (token-normalized clone detection)
  unilyze query --worst 5 -i snapshot.json Per-type evidence packs for agent grounding
  unilyze trend <dir-of-jsons>             Show quality trend across multiple snapshots
  unilyze serve -p <path>                  Serve a live viewer that re-analyzes on source change
  unilyze -p <path>                        Analyze project and open in browser
  unilyze -p <path> --no-open              Analyze project and write HTML/JSON without opening a browser
  unilyze -p <path> -o graph.html          Save HTML viewer (+ JSON) to file
  unilyze -p <path> -f json                Output JSON to stdout
  unilyze -p <path> -f sarif -o report.sarif  Output SARIF for GitHub Code Scanning
  unilyze --projects 'packages/*' -o out/    Analyze multiple projects (per-project JSON + summary.json)
  unilyze -i result.json -o graph.html     Generate HTML from existing JSON
  unilyze skills install --claude           Install skills for AI coding tools
  unilyze badge -p <path> -o badge.json    Output shields.io endpoint badge JSON

Options:
  -p, --path         Unity project root or Assets directory (default: .)
                     A folder without a project marker that holds one Unity project directly below it resolves to that project
      --projects     Glob of project roots to analyze (repeatable; requires -o <dir> when multiple match)
  -i, --input        Use existing JSON instead of analyzing
  -o, --output       Output file path (format inferred from extension: .html, .json, .sarif)
  -f, --format       Output format: html, json, sarif (default: html)
  -a, --assembly     Filter by assembly name (exact or suffix match, e.g. "Domain" matches "App.Domain")
      --prefix       Filter asmdef names by prefix (auto-detected from common dot-prefix if omitted)
      --exclude-dir  Exclude directory from analysis (repeatable, relative to project root)
      --level        Pin analysis level: syntax, core, full, complete
                     (caps auto-resolved level; fails if the level cannot be reached)
      --baseline     Suppress known smells from a baseline file (see 'unilyze baseline create')
      --triage       Override triage verdict file (default: auto-discover <project>/.unilyze/triage.json)
      --no-triage    Disable triage verdict application
      --include-api-surface
                     Emit per-type API surface (doc comments, public signatures, identifiers)
      --resolve-nuget  Resolve NuGet package compile-time assemblies from obj/project.assets.json
      --include-generated
                     Include EmitCompilerGeneratedFiles output (obj/<Config>/<TFM>/generated) in compilation only
      --tfm            Target framework for NuGet/generated-source resolution (default: csproj first TFM)
      --incremental    Reuse syntax-level parse cache in <project>/.unilyze/cache/ (requires --level syntax)
      --profile      Built-in smell threshold profile (default: default; unity for Unity role-aware thresholds)
      --no-open      Do not open the generated HTML in a browser
  -v, --version      Show version
  -h, --help         Show this help

Configuration:
  Settings are loaded from (all scopes merged additively):
    Global:  $XDG_CONFIG_HOME/unilyze/config.json (default: ~/.config/unilyze/config.json)
    Project: <project-root>/.unilyze.json
  Example .unilyze.json:
    { "excludeDirs": ["Assets/Plugins", "Assets/ThirdParty"], "profile": "unity" }
  Inline suppression (see README "Suppressing findings"):
    // unilyze-disable-next-line UNI014 -- reason
    // unilyze-disable UNI002

Subcommands:
  baseline        Snapshot and suppress known code smells (run 'unilyze baseline --help')
  calibrate       Derive smell-threshold candidates from analysis snapshots
  dup             Detect duplicated code (run 'unilyze dup --help')
  triage          Persist per-finding verdicts (run 'unilyze triage --help')
  mcp             MCP server over stdio for agent integration (run 'unilyze mcp --help')
  serve           Live code-quality viewer over a loopback HTTP server (run 'unilyze serve --help')
  badge           Output shields.io endpoint badge JSON
  config          Manage configuration (run 'unilyze config --help' for details)
  metrics         Show metric definitions and code smell thresholds
  query           Per-type evidence packs for agent grounding (run 'unilyze query --help')
  schema          Show JSON output field reference
  skills          Manage skills for AI coding tools (run 'unilyze skills' for details)
  statusline      Output compact code health for status line display

Exit codes (all commands):
  0  Success / gate passed
  1  Usage error (unknown subcommand/option, invalid argument, file not found, etc.)
  2  Quality gate failed (badge/diff with --fail-under, --fail-over, or --fail-on-regression)
""");
    return 0;
}
