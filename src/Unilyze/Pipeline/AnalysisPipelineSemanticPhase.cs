using Unilyze.DI;
using Unilyze.Unity;
using Unilyze.Discovery;
using Unilyze.Incremental;
using Unilyze.Metrics;
using Unilyze.Cli;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Unilyze.Pipeline;

internal static class AnalysisPipelineSemanticPhase
{
    public static (
        List<TypeNodeInfo> Types,
        List<TypeDependency> Dependencies,
        List<TypeMetrics> TypeMetrics,
        IReadOnlyDictionary<string, CouplingInfo> CouplingMap)
        Run(
            List<TypeNodeInfo> allTypes,
            List<SyntaxTree> allSyntaxTrees,
            CompilationResult compilationResult,
            AnalysisBuildOptions options,
            PipelineDiscoverState discover)
    {
        allTypes = BaseTypeResolver.ResolveTypeRelationships(allTypes, allSyntaxTrees, compilationResult).ToList();

        var deps = DependencyBuilder.Build(allTypes).ToList();
        AppendDiRegistrationDependencies(deps, allSyntaxTrees, compilationResult, allTypes);
        AppendSerializedReferenceDependencies(deps, discover, allTypes, options);

        var typeMetrics = CodeHealthCalculator.ComputeTypeMetrics(allTypes);
        var couplingMap = CouplingMetricsCalculator.Calculate(deps, allTypes);
        typeMetrics = typeMetrics.Select(m => SyntaxCacheMetrics.ApplyCouplingFields(m, couplingMap)).ToList();

        var config = options.EffectiveAnalysisConfig;
        typeMetrics = SemanticEnricher.Enrich(
            typeMetrics, allTypes, allSyntaxTrees, compilationResult,
            config.Profile, config.SmellOverrides, config.InformationalSmellKinds,
            config.DisabledRuleKinds, options.EffectiveMaxParallelism);
        allTypes = TypeRoleStamper.ApplyRoles(allTypes, allSyntaxTrees, compilationResult).ToList();

        return (allTypes, deps, typeMetrics.ToList(), couplingMap);
    }

    internal static void AppendDiRegistrationDependencies(
        List<TypeDependency> deps,
        IReadOnlyList<SyntaxTree> syntaxTrees,
        CompilationResult compilationResult,
        IReadOnlyList<TypeNodeInfo> allTypes)
    {
        var diRegistrations = DIContainerAnalyzer.Analyze(syntaxTrees, compilationResult.Compilation);
        var diTypeIndex = DITypeIdIndex.Build(allTypes);
        foreach (var reg in diRegistrations)
        {
            var fromTypeId = diTypeIndex.Resolve(reg.ServiceType, reg.ServiceTypeQualified);
            var toTypeId = diTypeIndex.Resolve(reg.ImplementationType, reg.ImplementationTypeQualified);
            deps.Add(new TypeDependency(
                reg.ServiceType, reg.ImplementationType, DependencyKind.DIRegistration, fromTypeId, toTypeId));
        }
    }

    internal static void AppendSerializedReferenceDependencies(
        List<TypeDependency> deps,
        PipelineDiscoverState discover,
        IReadOnlyList<TypeNodeInfo> allTypes,
        AnalysisBuildOptions options)
    {
        if (discover.ProjectKind != "unity")
            return;

        var assetsDir = ProgramHelpers.ResolveAssetsDir(discover.ProjectRoot);
        var excludeDirectories = AnalysisPipelineDiscovery.MergeExcludeDirectories(
            DefaultExcludes.ResolveProjectPaths(discover.ProjectRoot), options.ExcludeDirectories);
        var serializedDeps = SerializedReferenceResolver.Resolve(
            assetsDir,
            allTypes,
            excludeDirectories,
            options.ApplyAnyDepthExcludes);
        deps.AddRange(serializedDeps);
    }
}
