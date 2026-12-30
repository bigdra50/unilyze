using Unilyze.Unity;
using Unilyze.Config;
using Unilyze.Detectors;
using Unilyze.Metrics;
using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Pipeline;

internal static class SemanticEnricher
{
    // Test-only hooks: simulate Roslyn-internal failures for fallback-path coverage.
    internal static Func<TypeDeclarationSyntax, bool>? TestSimulateRoslynFailureInCohesion;
    internal static Func<TypeDeclarationSyntax, bool>? TestSimulateRoslynFailureInFeatureDetect;

    readonly record struct CohesionMetrics(double? Lcom, int? Cbo, int? Dit, int? Rfc);

    static readonly IReadOnlySet<CodeSmellKind> NoDisabledRules = new HashSet<CodeSmellKind>();

    private sealed record EnrichmentContext(
        Dictionary<string, IReadOnlyList<TypeDeclarationSyntax>> TypeDeclLookup,
        Dictionary<string, TypeNodeInfo> TypeInfoByKey,
        CompilationResult CompilationResult,
        ConcurrentDictionary<SyntaxTree, SemanticModel> ModelCache,
        string Profile,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>? SmellOverrides,
        IReadOnlySet<CodeSmellKind> InformationalSmellKinds,
        IReadOnlySet<CodeSmellKind> DisabledRuleKinds)
    {
        public static EnrichmentContext Create(
            IReadOnlyList<TypeNodeInfo> allTypes,
            IReadOnlyList<SyntaxTree> syntaxTrees,
            CompilationResult compilationResult,
            string profile,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>? smellOverrides,
            IReadOnlySet<CodeSmellKind>? informationalSmellKinds,
            IReadOnlySet<CodeSmellKind>? disabledRuleKinds,
            int? maxParallelism = null)
        {
            profile = SmellThresholdProfiles.NormalizeProfile(profile);
            informationalSmellKinds ??= new HashSet<CodeSmellKind>();
            disabledRuleKinds ??= NoDisabledRules;
            var treeByPath = SyntaxLookups.BuildTreeLookup(compilationResult, syntaxTrees);

            var typeInfoByKey = new Dictionary<string, TypeNodeInfo>();
            foreach (var t in allTypes)
                typeInfoByKey.TryAdd(TypeIdentity.GetTypeId(t), t);

            var typeDeclLookup = SyntaxLookups.BuildTypeDeclLookup(allTypes, treeByPath);
            var modelCache = new ConcurrentDictionary<SyntaxTree, SemanticModel>();
            PrewarmModelCache(compilationResult, typeDeclLookup, modelCache, maxParallelism);

            return new EnrichmentContext(
                typeDeclLookup, typeInfoByKey, compilationResult, modelCache,
                profile, smellOverrides, informationalSmellKinds, disabledRuleKinds);
        }

        public SemanticModel? GetModel(SyntaxTree tree) =>
            CompilationResult.Compilation is { } compilation
                ? ModelCache.GetOrAdd(tree, static (t, c) => c.GetSemanticModel(t), compilation)
                : null;

        static void PrewarmModelCache(
            CompilationResult compilationResult,
            Dictionary<string, IReadOnlyList<TypeDeclarationSyntax>> typeDeclLookup,
            ConcurrentDictionary<SyntaxTree, SemanticModel> modelCache,
            int? maxParallelism)
        {
            if (compilationResult.Compilation is null)
                return;

            var uniqueTrees = typeDeclLookup.Values.SelectMany(tds => tds).Select(td => td.SyntaxTree).Distinct().ToList();
            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = UnilyzeConfig.ResolveMaxParallelism(maxParallelism)
            };
            Parallel.ForEach(uniqueTrees, parallelOptions, tree =>
            {
                modelCache.GetOrAdd(tree, static (t, c) => c.GetSemanticModel(t), compilationResult.Compilation);
            });
        }
    }

    public static IReadOnlyList<TypeMetrics> Enrich(
        IReadOnlyList<TypeMetrics> typeMetrics,
        IReadOnlyList<TypeNodeInfo> allTypes,
        IReadOnlyList<SyntaxTree> syntaxTrees,
        CompilationResult compilationResult,
        string profile = SmellThresholdProfiles.DefaultProfileName,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, JsonElement>>? smellOverrides = null,
        IReadOnlySet<CodeSmellKind>? informationalSmellKinds = null,
        IReadOnlySet<CodeSmellKind>? disabledRuleKinds = null,
        int? maxParallelism = null)
    {
        var context = EnrichmentContext.Create(
            allTypes, syntaxTrees, compilationResult, profile, smellOverrides,
            informationalSmellKinds, disabledRuleKinds, maxParallelism);

        var result = new TypeMetrics[typeMetrics.Count];
        Parallel.For(0, typeMetrics.Count, i =>
        {
            result[i] = EnrichSingleType(typeMetrics[i], context);
        });

        return result;
    }

    static TypeMetrics EnrichSingleType(TypeMetrics metrics, EnrichmentContext context)
    {
        var key = TypeIdentity.GetTypeId(metrics);
        var typeInfo = context.TypeInfoByKey[key];

        var typeDecls = context.TypeDeclLookup.GetValueOrDefault(key, []);
        var typeDecl = typeDecls.FirstOrDefault();
        var model = typeDecl is not null ? context.GetModel(typeDecl.SyntaxTree) : null;

        var role = UnityContextClassifier.ClassifyRole(typeInfo, typeDecl, model);
        var thresholds = SmellThresholdProfiles.ResolveEffectiveThresholds(
            context.Profile, role, context.SmellOverrides);

        var current = typeDecl is not null
            ? CohesionEnrichment.Apply(metrics, typeDecl, typeInfo, model)
            : metrics;

        var smells = CodeSmellDetector.Detect(
            current, typeInfo, current.Lcom, current.Cbo, current.Dit, thresholds).ToList();

        var informationalCount = ApplyInformationalSmells(
            smells, current, thresholds, context.InformationalSmellKinds);

        var wmc = WmcCalculator.Calculate(typeInfo.Members);
        var unityContext = ClassifyUnityContext(typeDecls, context);
        smells.RemoveAll(s => context.DisabledRuleKinds.Contains(s.Kind));

        var suppressionIndex = typeDecl is not null
            ? SuppressionIndex.Build(typeDecl)
            : SuppressionIndex.Empty;
        smells = ApplyInlineSuppressionToMetricSmells(smells, suppressionIndex);

        foreach (var decl in typeDecls)
            smells.AddRange(DetectFeatureSmells(decl, metrics.FilePath, unityContext, context));

        return StampEnrichedMetrics(current, smells, wmc, informationalCount, unityContext);
    }

    // The declarations of a partial type together decide which of its methods are hot paths.
    static UnityTypeContext ClassifyUnityContext(
        IReadOnlyList<TypeDeclarationSyntax> typeDecls, EnrichmentContext context)
    {
        var parts = typeDecls
            .Select(td => UnityContextClassifier.Classify(td, context.GetModel(td.SyntaxTree)))
            .ToList();
        return new UnityTypeContext(
            parts.Any(p => p.IsMonoBehaviour),
            parts.SelectMany(p => p.HotPathMethodNames).ToHashSet(StringComparer.Ordinal));
    }

    // Line numbers, and so suppression comments, only mean something within one declaration's file.
    static IEnumerable<CodeSmell> DetectFeatureSmells(
        TypeDeclarationSyntax typeDecl,
        string? typeFilePath,
        UnityTypeContext unityContext,
        EnrichmentContext context)
    {
        var detected = FeatureDetection.Run(typeDecl, context.GetModel(typeDecl.SyntaxTree), unityContext)
            .Where(d => !context.DisabledRuleKinds.Contains(d.Kind))
            .ToList();
        if (detected.Count == 0)
            return [];

        var filePath = typeDecl.SyntaxTree.FilePath;
        return SmellMerging.Convert(
            detected, SuppressionIndex.Build(typeDecl), filePath == typeFilePath ? null : filePath);
    }

    static int ApplyInformationalSmells(
        List<CodeSmell> smells,
        TypeMetrics metrics,
        EffectiveSmellThresholds thresholds,
        IReadOnlySet<CodeSmellKind> informationalKinds)
    {
        if (!informationalKinds.Contains(CodeSmellKind.LowCohesion)
            || !(metrics.Lcom >= thresholds.LowCohesionLcomWarning))
            return 0;

        smells.RemoveAll(s => s.Kind == CodeSmellKind.LowCohesion);
        return 1;
    }

    static List<CodeSmell> ApplyInlineSuppressionToMetricSmells(
        IReadOnlyList<CodeSmell> smells,
        SuppressionIndex suppressionIndex)
    {
        var updated = new List<CodeSmell>(smells.Count);
        foreach (var smell in smells)
        {
            if (suppressionIndex.IsMetricSmellSuppressed(smell, out var justification))
                updated.Add(smell with { Suppressed = true, SuppressionJustification = justification });
            else
                updated.Add(smell);
        }

        return updated;
    }

    static TypeMetrics StampEnrichedMetrics(
        TypeMetrics current,
        IReadOnlyList<CodeSmell> smells,
        int wmc,
        int informationalCount,
        UnityTypeContext unityContext)
    {
        var boxingCount = SmellMerging.CountActive(smells, CodeSmellKind.BoxingAllocation);
        var closureCount = SmellMerging.CountActive(smells, CodeSmellKind.ClosureCapture);
        var paramsCount = SmellMerging.CountActive(smells, CodeSmellKind.ParamsArrayAllocation);

        return current with
        {
            Wmc = wmc,
            BoxingCount = boxingCount > 0 ? boxingCount : null,
            ClosureCaptureCount = closureCount > 0 ? closureCount : null,
            ParamsAllocationCount = paramsCount > 0 ? paramsCount : null,
            CodeSmells = smells.Count > 0 ? smells : null,
            InformationalCount = informationalCount > 0 ? informationalCount : null,
            HotPathMethodCount = unityContext.IsMonoBehaviour
                ? unityContext.HotPathMethodNames.Count
                : null
        };
    }

    static class CohesionEnrichment
    {
        public static TypeMetrics Apply(
            TypeMetrics metrics,
            TypeDeclarationSyntax typeDecl,
            TypeNodeInfo typeInfo,
            SemanticModel? model)
        {
            var cohesion = Calculate(typeDecl, typeInfo, ref model);

            var current = model is not null
                ? RecalculateCycCC(metrics, typeDecl, model)
                : metrics;

            return current with
            {
                Lcom = cohesion.Lcom,
                Cbo = cohesion.Cbo,
                Dit = cohesion.Dit,
                Rfc = cohesion.Rfc,
            };
        }

        static CohesionMetrics Calculate(
            TypeDeclarationSyntax typeDecl,
            TypeNodeInfo typeInfo,
            ref SemanticModel? model)
        {
            double? lcom = null;
            int? cbo = null;
            int? dit = null;
            int? rfc = null;

            try
            {
                if (TestSimulateRoslynFailureInCohesion?.Invoke(typeDecl) == true)
                    throw new NullReferenceException("Simulated Roslyn internal error");

                lcom = LcomCalculator.Calculate(typeDecl, model);
                cbo = CboCalculator.Calculate(typeDecl, model);
                rfc = RfcCalculator.Calculate(typeDecl, model);

                if (model is not null)
                    dit = DitCalculator.Calculate(typeDecl, model);
            }
            catch (Exception)
            {
                lcom = LcomCalculator.Calculate(typeDecl, model: null);
                cbo = CboCalculator.Calculate(typeDecl, model: null);
                rfc = RfcCalculator.Calculate(typeDecl, model: null);
                model = null;
            }

            dit ??= ResolveDitFallback(typeInfo);
            return new CohesionMetrics(lcom, cbo, dit, rfc);
        }

        static int ResolveDitFallback(TypeNodeInfo typeInfo)
        {
            if (typeInfo.Kind is "interface" or "struct" or "record struct")
                return 0;
            return typeInfo.BaseType != null ? 1 : 0;
        }

        static TypeMetrics RecalculateCycCC(
            TypeMetrics metrics,
            TypeDeclarationSyntax typeDecl,
            SemanticModel model)
        {
            var methodDeclsById = BuildMethodDeclLookup(typeDecl, TypeIdentity.GetTypeId(metrics));
            var anyChanged = false;
            var updatedMethods = new List<MethodMetrics>(metrics.Methods.Count);
            foreach (var mm in metrics.Methods)
            {
                var updated = RecalculateMethodCycCC(mm, methodDeclsById, model);
                anyChanged |= !ReferenceEquals(updated, mm);
                updatedMethods.Add(updated);
            }

            if (!anyChanged) return metrics;

            return metrics with
            {
                Methods = updatedMethods,
                AverageCyclomaticComplexity = Math.Round(
                    updatedMethods.Average(m => (double)m.CyclomaticComplexity), 1),
                MaxCyclomaticComplexity = updatedMethods.Max(m => m.CyclomaticComplexity)
            };
        }

        // Key by the syntactic memberId (typeId|Method:signature), not the bare name, so
        // overloads bind to their own declaration. Keying by name made every overload pick up
        // the first declaration's body, skewing the CycCC this class emits.
        static Dictionary<string, MethodDeclarationSyntax> BuildMethodDeclLookup(
            TypeDeclarationSyntax typeDecl, string typeId)
        {
            var methodDeclsById = new Dictionary<string, MethodDeclarationSyntax>(StringComparer.Ordinal);
            foreach (var member in typeDecl.Members)
            {
                if (member is MethodDeclarationSyntax method)
                    methodDeclsById.TryAdd(MemberIdentity.CreateMethodId(typeId, method), method);
            }
            return methodDeclsById;
        }

        static MethodMetrics RecalculateMethodCycCC(
            MethodMetrics mm,
            Dictionary<string, MethodDeclarationSyntax> methodDeclsById,
            SemanticModel model)
        {
            if (mm.MemberId is null || !methodDeclsById.TryGetValue(mm.MemberId, out var methodDecl))
                return mm;

            var body = (SyntaxNode?)methodDecl.Body ?? methodDecl.ExpressionBody;
            var newCycCC = CyclomaticComplexity.Calculate(body, model);
            return newCycCC == mm.CyclomaticComplexity ? mm : mm with { CyclomaticComplexity = newCycCC };
        }
    }

    static class FeatureDetection
    {
        public static IReadOnlyList<DetectedSmell> Run(
            TypeDeclarationSyntax td,
            SemanticModel? mdl,
            UnityTypeContext unityContext)
        {
            try
            {
                if (TestSimulateRoslynFailureInFeatureDetect?.Invoke(td) == true)
                    throw new NullReferenceException("Simulated Roslyn internal error");

                var detected = SmellDetectorRegistry.All.SelectMany(d => d.Detect(td, mdl)).ToList();
                return StampHotPathMembership(detected, unityContext);
            }
            catch (Exception)
            {
                return [];
            }
        }

        static IReadOnlyList<DetectedSmell> StampHotPathMembership(
            List<DetectedSmell> detected,
            UnityTypeContext context)
        {
            if (!context.IsMonoBehaviour)
                return detected;

            for (var i = 0; i < detected.Count; i++)
            {
                var smell = detected[i];
                if (!IsHotPathSmell(context, smell))
                    continue;

                detected[i] = ShouldEscalateHotPathSmell(smell)
                    ? smell with { Severity = SmellSeverity.Critical, InHotPath = true }
                    : smell with { InHotPath = true };
            }

            return detected;
        }

        static bool IsHotPathSmell(UnityTypeContext context, DetectedSmell smell)
        {
            if (smell.Kind is CodeSmellKind.ExpensiveUnityApiInHotPath
                or CodeSmellKind.LinqInHotPath
                or CodeSmellKind.CollectionAllocationInHotPath
                or CodeSmellKind.StringConcatenationInHotPath)
                return true;

            return smell.MethodName is not null
                && context.HotPathMethodNames.Contains(smell.MethodName)
                && smell.Kind is (
                    CodeSmellKind.WeakTemporization
                    or CodeSmellKind.ClosureCapture
                    or CodeSmellKind.BoxingAllocation
                    or CodeSmellKind.ParamsArrayAllocation);
        }

        static bool ShouldEscalateHotPathSmell(DetectedSmell smell)
            => smell.Kind is CodeSmellKind.BoxingAllocation
                or CodeSmellKind.ClosureCapture
                or CodeSmellKind.ParamsArrayAllocation;
    }

    static class SmellMerging
    {
        public static List<CodeSmell> Convert(
            IReadOnlyList<DetectedSmell> detected,
            SuppressionIndex suppressionIndex,
            string? sourceFile)
        {
            var allSmells = new List<CodeSmell>(detected.Count);
            foreach (var d in detected)
            {
                var suppressed = suppressionIndex.IsDetectorSmellSuppressed(d, out var justification);
                allSmells.Add(new CodeSmell(
                    d.Kind, d.Severity, d.TypeName, d.MethodName, d.Message, d.Line,
                    Suppressed: suppressed ? true : null,
                    SuppressionJustification: justification,
                    InHotPath: d.InHotPath,
                    SourceFile: sourceFile));
            }
            return allSmells;
        }

        public static int CountActive(IReadOnlyList<CodeSmell> smells, CodeSmellKind kind)
            => smells.Count(s => s.Kind == kind && s.Suppressed != true);
    }
}
