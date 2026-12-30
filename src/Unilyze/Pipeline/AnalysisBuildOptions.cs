using Unilyze.Discovery;
using Unilyze.Config;
using Unilyze.Detectors;
namespace Unilyze.Pipeline;

internal sealed record AnalysisBuildOptions(
    string Path,
    string? Prefix = null,
    string? AssemblyFilter = null,
    IReadOnlyList<string>? ExcludeDirectories = null,
    AnalysisLevel? RequestedLevel = null,
    bool ExcludeGeneratedCode = true,
    bool ApplyAnyDepthExcludes = true,
    bool IncludeApiSurface = false,
    IAnalysisLogSink? LogSink = null,
    ResolvedAnalysisConfig? AnalysisConfig = null,
    int? MaxParallelism = null,
    bool ResolveNuget = false,
    bool IncludeGenerated = false,
    string? TargetFramework = null,
    bool Incremental = false)
{
    static readonly ResolvedAnalysisConfig DefaultAnalysisConfig = new(
        EffectiveSmellThresholds.Default,
        SmellThresholdProfiles.DefaultProfileName,
        new HashSet<CodeSmellKind>(),
        DisableCycles: false,
        InformationalSmellKinds: new HashSet<CodeSmellKind>(),
        SmellOverrides: null);

    public static AnalysisBuildOptions FromConfig(
        string path, UnilyzeConfig config, ReferenceAnalysisSettings references = default) =>
        new(path,
            ExcludeDirectories: config.ExcludeDirs,
            ExcludeGeneratedCode: !config.DisableGeneratedCodeExcludes,
            ApplyAnyDepthExcludes: !config.DisableDefaultExcludes,
            AnalysisConfig: config.ResolveAnalysisConfig(),
            MaxParallelism: config.MaxParallelism,
            ResolveNuget: references.ResolveNuget,
            IncludeGenerated: references.IncludeGenerated,
            TargetFramework: references.TargetFramework);

    public ResolvedAnalysisConfig EffectiveAnalysisConfig => AnalysisConfig ?? DefaultAnalysisConfig;

    public IAnalysisLogSink EffectiveLog => LogSink ?? new ConsoleAnalysisLogSink(quiet: false);

    public AnalysisLevel EffectiveCap => RequestedLevel ?? AnalysisLevel.Complete;

    public int EffectiveMaxParallelism => UnilyzeConfig.ResolveMaxParallelism(MaxParallelism);
}
