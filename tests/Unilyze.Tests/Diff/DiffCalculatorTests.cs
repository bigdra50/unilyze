using System.Text.Json;
using System.Text.Json.Nodes;

namespace Unilyze.Tests.Diff;

public class DiffCalculatorTests
{
    static TypeMetrics MakeTypeMetrics(
        string typeName = "TestClass",
        string ns = "TestNs",
        string assembly = "TestAssembly",
        int lineCount = 100,
        int methodCount = 5,
        double avgCogCC = 3.0,
        int maxCogCC = 5,
        double avgCycCC = 3.0,
        int maxCycCC = 5,
        int maxNestingDepth = 2,
        int excessiveParams = 0,
        double codeHealth = 8.0,
        double? lcom = null,
        IReadOnlyList<MethodMetrics>? methods = null,
        IReadOnlyList<CodeSmell>? smells = null,
        string? qualifiedName = null,
        string? typeId = null)
    {
        methods ??= [];
        return new TypeMetrics(
            typeName, ns, assembly,
            lineCount, methodCount, maxNestingDepth,
            avgCogCC, maxCogCC, avgCycCC, maxCycCC,
            excessiveParams, codeHealth,
            methods,
            Lcom: lcom,
            CodeSmells: smells,
            QualifiedName: qualifiedName ?? (string.IsNullOrEmpty(ns) ? typeName : $"{ns}.{typeName}"),
            TypeId: typeId ?? (string.IsNullOrEmpty(ns) ? $"{assembly}::{typeName}" : $"{assembly}::{ns}.{typeName}"));
    }

    static AnalysisResult MakeResult(
        IReadOnlyList<TypeMetrics>? typeMetrics = null,
        string projectPath = "/project")
    {
        return new AnalysisResult(
            projectPath,
            DateTimeOffset.UtcNow,
            [], [], [],
            typeMetrics);
    }

    // --- Basic classification ---

    [Fact]
    public void IdenticalResults_AllUnchanged()
    {
        var metrics = new[] { MakeTypeMetrics() };
        var before = MakeResult(metrics);
        var after = MakeResult(metrics);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(0, diff.Summary.ImprovedCount);
        Assert.Equal(0, diff.Summary.DegradedCount);
        Assert.Equal(1, diff.Summary.UnchangedCount);
        Assert.Empty(diff.Improved);
        Assert.Empty(diff.Degraded);
        var unchanged = Assert.Single(diff.Unchanged);
        Assert.DoesNotContain(unchanged.DoubleDeltas, d => d.Name == "Lcom");
        Assert.DoesNotContain(unchanged.IntDeltas, d => d.Name == "Cbo");
        Assert.Equal(1.0, diff.DeltaScore);
        Assert.Equal(0, diff.LowRiskChangeCount);
        Assert.Equal(0, diff.HighRiskChangeCount);
    }

    [Fact]
    public void ChangedLowRiskTypeAndMethod_DeltaScoreIsOne()
    {
        var before = MakeResult([MakeTypeMetrics(
            lineCount: 40,
            methods: [new MethodMetrics("Run", 2, 2, 1, 0, 10)])]);
        var after = MakeResult([MakeTypeMetrics(
            lineCount: 41,
            methods: [new MethodMetrics("Run", 3, 2, 1, 0, 11)])]);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(1.0, diff.DeltaScore);
        Assert.Equal(2, diff.LowRiskChangeCount);
        Assert.Equal(0, diff.HighRiskChangeCount);
    }

    [Fact]
    public void ChangedHighRiskMethod_LowersDeltaScore()
    {
        var before = MakeResult([MakeTypeMetrics(
            methods: [new MethodMetrics("Run", 2, 2, 1, 0, 10)])]);
        var after = MakeResult([MakeTypeMetrics(
            lineCount: 101,
            methods: [new MethodMetrics("Run", 15, 8, 4, 0, 80)])]);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(0.5, diff.DeltaScore);
        Assert.Equal(1, diff.LowRiskChangeCount);
        Assert.Equal(1, diff.HighRiskChangeCount);
    }

    [Fact]
    public void AddedHighRiskTypeAndMethod_AreBothCounted()
    {
        var after = MakeResult([MakeTypeMetrics(
            lineCount: 500,
            maxCogCC: 15,
            maxNestingDepth: 4,
            methods: [new MethodMetrics("Run", 15, 8, 4, 0, 80)])]);

        var diff = DiffCalculator.Compare(MakeResult([]), after);

        Assert.Equal(0.0, diff.DeltaScore);
        Assert.Equal(0, diff.LowRiskChangeCount);
        Assert.Equal(2, diff.HighRiskChangeCount);
    }

    [Fact]
    public void OverloadsWithSameParameterCount_InDifferentOrder_AreUnchanged()
    {
        var first = new MethodMetrics("Convert", 2, 2, 1, 1, 10);
        var second = new MethodMetrics("Convert", 4, 3, 2, 1, 20);
        var before = MakeResult([MakeTypeMetrics(methods: [first, second])]);
        var after = MakeResult([MakeTypeMetrics(methods: [second, first])]);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(1.0, diff.DeltaScore);
        Assert.Equal(0, diff.LowRiskChangeCount);
        Assert.Equal(0, diff.HighRiskChangeCount);
    }

    [Fact]
    public void ImprovedType_LowerCogCC()
    {
        var before = MakeResult([MakeTypeMetrics(avgCogCC: 10.0, maxCogCC: 15)]);
        var after = MakeResult([MakeTypeMetrics(avgCogCC: 5.0, maxCogCC: 8)]);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(1, diff.Summary.ImprovedCount);
        Assert.Single(diff.Improved);
        Assert.Equal(ChangeStatus.Improved, diff.Improved[0].Status);
    }

    [Fact]
    public void DegradedType_HigherCogCC()
    {
        var before = MakeResult([MakeTypeMetrics(avgCogCC: 3.0, maxCogCC: 5)]);
        var after = MakeResult([MakeTypeMetrics(avgCogCC: 10.0, maxCogCC: 20)]);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(1, diff.Summary.DegradedCount);
        Assert.Single(diff.Degraded);
        Assert.Equal(ChangeStatus.Degraded, diff.Degraded[0].Status);
    }

    [Fact]
    public void MixedDeltas_AnyDegradation_IsDegraded()
    {
        // CodeHealth improved, but CogCC degraded
        var before = MakeResult([MakeTypeMetrics(codeHealth: 6.0, avgCogCC: 3.0)]);
        var after = MakeResult([MakeTypeMetrics(codeHealth: 9.0, avgCogCC: 8.0)]);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(1, diff.Summary.DegradedCount);
        Assert.Single(diff.Degraded);
    }

    [Fact]
    public void ImprovedType_HigherCodeHealth()
    {
        var before = MakeResult([MakeTypeMetrics(codeHealth: 5.0)]);
        var after = MakeResult([MakeTypeMetrics(codeHealth: 9.0)]);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(1, diff.Summary.ImprovedCount);
        Assert.Single(diff.Improved);
    }

    // --- Type addition/removal ---

    [Fact]
    public void AddedType_InAddedGroup()
    {
        var before = MakeResult([]);
        var after = MakeResult([MakeTypeMetrics(typeName: "NewClass")]);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(1, diff.Summary.AddedCount);
        Assert.Single(diff.Added);
        Assert.Equal("TestNs.NewClass", diff.Added[0].TypeKey);
    }

    [Fact]
    public void RemovedType_InRemovedGroup()
    {
        var before = MakeResult([MakeTypeMetrics(typeName: "OldClass")]);
        var after = MakeResult([]);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(1, diff.Summary.RemovedCount);
        Assert.Single(diff.Removed);
        Assert.Equal("TestNs.OldClass", diff.Removed[0].TypeKey);
    }

    // --- Method-level diffs ---

    [Fact]
    public void MethodImproved_TracksMethodDelta()
    {
        var beforeMethods = new[]
        {
            new MethodMetrics("ProcessInput", 15, 8, 4, 2, 30)
        };
        var afterMethods = new[]
        {
            new MethodMetrics("ProcessInput", 7, 4, 2, 2, 20)
        };
        var before = MakeResult([MakeTypeMetrics(
            avgCogCC: 15.0, maxCogCC: 15,
            avgCycCC: 8.0, maxCycCC: 8,
            methods: beforeMethods)]);
        var after = MakeResult([MakeTypeMetrics(
            avgCogCC: 7.0, maxCogCC: 7,
            avgCycCC: 4.0, maxCycCC: 4,
            methods: afterMethods)]);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Single(diff.Improved);
        var typeDiff = diff.Improved[0];
        Assert.Single(typeDiff.MethodDiffs);
        var methodDiff = typeDiff.MethodDiffs[0];
        Assert.Equal("ProcessInput", methodDiff.MethodName);
        Assert.Equal(ChangeStatus.Improved, methodDiff.Status);

        var cogCCDelta = methodDiff.IntDeltas.First(d => d.Name == "CognitiveComplexity");
        Assert.Equal(15, cogCCDelta.Before);
        Assert.Equal(7, cogCCDelta.After);
        Assert.Equal(-8, cogCCDelta.Delta);
    }

    // --- Smell changes ---

    [Fact]
    public void SmellResolved_ShowsAsResolved()
    {
        var smell = new CodeSmell(CodeSmellKind.HighComplexity, SmellSeverity.Warning, "TestClass", "ProcessInput", "High complexity");
        var before = MakeResult([MakeTypeMetrics(
            avgCogCC: 15.0, maxCogCC: 15,
            smells: [smell])]);
        var after = MakeResult([MakeTypeMetrics(
            avgCogCC: 5.0, maxCogCC: 5)]);

        var diff = DiffCalculator.Compare(before, after);

        var typeDiff = diff.Improved.Concat(diff.Degraded).Concat(diff.Unchanged).First();
        Assert.NotNull(typeDiff.SmellChanges);
        Assert.Contains(typeDiff.SmellChanges, sc => sc.IsResolved && sc.Smell.Kind == CodeSmellKind.HighComplexity);
    }

    [Fact]
    public void SmellAdded_ShowsAsAdded()
    {
        var smell = new CodeSmell(CodeSmellKind.GodClass, SmellSeverity.Critical, "TestClass", null, "God class detected");
        var before = MakeResult([MakeTypeMetrics()]);
        var after = MakeResult([MakeTypeMetrics(lineCount: 600, smells: [smell])]);

        var diff = DiffCalculator.Compare(before, after);

        var typeDiff = diff.Improved.Concat(diff.Degraded).Concat(diff.Unchanged).First();
        Assert.NotNull(typeDiff.SmellChanges);
        Assert.Contains(typeDiff.SmellChanges, sc => !sc.IsResolved && sc.Smell.Kind == CodeSmellKind.GodClass);
    }

    // --- Edge cases ---

    [Fact]
    public void NullTypeMetrics_EmptyDiff()
    {
        var before = MakeResult();
        var after = MakeResult();

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(0, diff.Summary.ImprovedCount);
        Assert.Equal(0, diff.Summary.DegradedCount);
        Assert.Equal(0, diff.Summary.UnchangedCount);
        Assert.Equal(0, diff.Summary.AddedCount);
        Assert.Equal(0, diff.Summary.RemovedCount);
    }

    [Fact]
    public void NamespaceMatching_NoCollision()
    {
        var before = MakeResult([
            MakeTypeMetrics(typeName: "Service", ns: "App.Domain"),
            MakeTypeMetrics(typeName: "Service", ns: "App.Infra"),
        ]);
        var after = MakeResult([
            MakeTypeMetrics(typeName: "Service", ns: "App.Domain", avgCogCC: 1.0, maxCogCC: 1),
            MakeTypeMetrics(typeName: "Service", ns: "App.Infra"),
        ]);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(1, diff.Summary.ImprovedCount);
        Assert.Equal(1, diff.Summary.UnchangedCount);
        Assert.Equal("App.Domain.Service", diff.Improved[0].TypeKey);
    }

    [Fact]
    public void TypeIdMatching_AvoidsAssemblyCollision()
    {
        var before = MakeResult([
            MakeTypeMetrics(typeName: "Service", ns: "App.Core", assembly: "AsmA", typeId: "AsmA::App.Core.Service"),
            MakeTypeMetrics(typeName: "Service", ns: "App.Core", assembly: "AsmB", typeId: "AsmB::App.Core.Service"),
        ]);
        var after = MakeResult([
            MakeTypeMetrics(typeName: "Service", ns: "App.Core", assembly: "AsmA", avgCogCC: 1.0, maxCogCC: 1, typeId: "AsmA::App.Core.Service"),
            MakeTypeMetrics(typeName: "Service", ns: "App.Core", assembly: "AsmB", typeId: "AsmB::App.Core.Service"),
        ]);

        var diff = DiffCalculator.Compare(before, after);

        Assert.Equal(1, diff.Summary.ImprovedCount);
        Assert.Single(diff.Improved);
        Assert.Equal("AsmA", diff.Improved[0].Assembly);
        Assert.Equal(1, diff.Summary.UnchangedCount);
    }

    // --- JSON serialization ---

    [Fact]
    public void SerializesToJson_WithGrouping()
    {
        var before = MakeResult([MakeTypeMetrics(avgCogCC: 10.0, maxCogCC: 15)], "/before");
        var after = MakeResult([MakeTypeMetrics(avgCogCC: 5.0, maxCogCC: 8)], "/after");

        var diff = DiffCalculator.Compare(before, after);
        var json = JsonSerializer.Serialize(diff, AnalysisJsonContext.Default.DiffResult);
        var doc = JsonNode.Parse(json)!;

        Assert.Equal("/before", doc["beforePath"]!.GetValue<string>());
        Assert.Equal("/after", doc["afterPath"]!.GetValue<string>());
        Assert.NotNull(doc["summary"]);
        Assert.Equal(1, doc["summary"]!["improvedCount"]!.GetValue<int>());
        var improved = Assert.Single(doc["improved"]!.AsArray());
        Assert.Equal("Improved", improved!["status"]!.GetValue<string>());
    }

    // --- One metric changes ---

    public static TheoryData<string, double, double, bool> SingleMetricChanges => new()
    {
        { nameof(TypeMetrics.AverageMaintainabilityIndex), 60.0, 80.0, true },
        { nameof(TypeMetrics.AverageMaintainabilityIndex), 80.0, 60.0, false },
        { nameof(TypeMetrics.MinMaintainabilityIndex), 40.0, 55.0, true },
        { nameof(TypeMetrics.Lcom), 0.8, 0.3, true },
        { nameof(TypeMetrics.Lcom), 0.3, 0.9, false },
        { nameof(TypeMetrics.Instability), 0.9, 0.4, true },
        { nameof(TypeMetrics.Cbo), 10, 4, true },
        { nameof(TypeMetrics.Dit), 1, 5, false },
    };

    [Theory]
    [MemberData(nameof(SingleMetricChanges))]
    public void SingleMetricChange_ClassifiesTypeAndReportsDelta(
        string metric, double beforeValue, double afterValue, bool improved)
    {
        var diff = DiffCalculator.Compare(
            MakeResult([WithMetric(metric, beforeValue)]),
            MakeResult([WithMetric(metric, afterValue)]));

        Assert.Equal(improved ? 1 : 0, diff.Summary.ImprovedCount);
        Assert.Equal(improved ? 0 : 1, diff.Summary.DegradedCount);
        var type = Assert.Single(improved ? diff.Improved : diff.Degraded);
        var deltas = type.DoubleDeltas.Select(d => (d.Name, d.Before, d.After, d.Delta))
            .Concat(type.IntDeltas.Select(d => (d.Name, (double)d.Before, (double)d.After, (double)d.Delta)));
        var (_, before, after, delta) = deltas.Single(d => d.Item1 == metric);
        Assert.Equal(beforeValue, before);
        Assert.Equal(afterValue, after);
        Assert.Equal(afterValue - beforeValue, delta, precision: 9);
    }

    static TypeMetrics WithMetric(string metric, double value) => metric switch
    {
        nameof(TypeMetrics.AverageMaintainabilityIndex) => MakeTypeMetrics() with { AverageMaintainabilityIndex = value },
        nameof(TypeMetrics.MinMaintainabilityIndex) => MakeTypeMetrics() with { MinMaintainabilityIndex = value },
        nameof(TypeMetrics.Lcom) => MakeTypeMetrics(lcom: value),
        nameof(TypeMetrics.Instability) => MakeTypeMetrics() with { Instability = value },
        nameof(TypeMetrics.Cbo) => MakeTypeMetrics() with { Cbo = (int)value },
        nameof(TypeMetrics.Dit) => MakeTypeMetrics() with { Dit = (int)value },
        _ => throw new ArgumentOutOfRangeException(nameof(metric)),
    };

    // --- Optional metrics: null handling ---

    [Fact]
    public void OptionalMetrics_NullOnOneSide_NotIncluded()
    {
        // before has Lcom, after does not → delta not generated
        var before = MakeResult([MakeTypeMetrics(lcom: 0.5)]);
        var after = MakeResult([MakeTypeMetrics(lcom: null)]);

        var diff = DiffCalculator.Compare(before, after);

        var allDiffs = diff.Improved.Concat(diff.Degraded).Concat(diff.Unchanged).ToList();
        Assert.Single(allDiffs);
        Assert.DoesNotContain(allDiffs[0].DoubleDeltas, d => d.Name == "Lcom");
    }
}
