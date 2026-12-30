namespace Unilyze.Tests.Detectors;

public class CodeSmellDetectorTests
{
    static TypeMetrics MakeTypeMetrics(
        int lineCount = 100, int methodCount = 5, double avgCogCC = 3.0,
        int maxCogCC = 5, IReadOnlyList<MethodMetrics>? methods = null)
    {
        methods ??= [];
        return new TypeMetrics(
            "TestClass", "TestNs", "TestAssembly",
            lineCount, methodCount, 1,
            avgCogCC, maxCogCC,
            3.0, 5,
            0, 8.0,
            methods);
    }

    static TypeNodeInfo MakeTypeInfo(int lineCount = 100)
    {
        return new TypeNodeInfo(
            "TestClass", "TestNs", "class",
            ["public"], null, [], [], [], [], [], null,
            "TestAssembly", "test.cs", false, lineCount);
    }

    [Fact]
    public void NoSmells_WhenBelowThresholds()
    {
        var metrics = MakeTypeMetrics();
        var typeInfo = MakeTypeInfo();
        var smells = CodeSmellDetector.Detect(metrics, typeInfo, lcom: 0.3);
        Assert.Empty(smells);
    }

    // Each pair sits on both sides of a threshold; a null severity means the kind is not reported.
    [Theory]
    [InlineData(nameof(CodeSmellKind.GodClass), 499, 19, null)]
    [InlineData(nameof(CodeSmellKind.GodClass), 500, 5, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.GodClass), 100, 20, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.GodClass), 999, 20, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.GodClass), 1000, 20, nameof(SmellSeverity.Critical))]
    public void TypeSize_Boundaries(string kind, int lineCount, int methodCount, string? severity)
    {
        var smells = CodeSmellDetector.Detect(
            MakeTypeMetrics(lineCount, methodCount), MakeTypeInfo(lineCount), lcom: null);
        AssertSeverity(smells, kind, severity);
    }

    [Theory]
    [InlineData(nameof(CodeSmellKind.LowCohesion), 0.79, null, null, null)]
    [InlineData(nameof(CodeSmellKind.LowCohesion), 0.80, null, null, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.HighCoupling), null, 14, null, null)]
    [InlineData(nameof(CodeSmellKind.HighCoupling), null, 15, null, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.HighCoupling), null, 24, null, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.HighCoupling), null, 25, null, nameof(SmellSeverity.Critical))]
    [InlineData(nameof(CodeSmellKind.DeepInheritance), null, null, 4, null)]
    [InlineData(nameof(CodeSmellKind.DeepInheritance), null, null, 5, nameof(SmellSeverity.Warning))]
    public void TypeMetric_Boundaries(string kind, double? lcom, int? cbo, int? dit, string? severity)
    {
        var smells = CodeSmellDetector.Detect(MakeTypeMetrics(), MakeTypeInfo(), lcom, cbo, dit);
        AssertSeverity(smells, kind, severity);
    }

    [Theory]
    [InlineData(nameof(CodeSmellKind.LongMethod), 3, 2, 1, 2, 79, null)]
    [InlineData(nameof(CodeSmellKind.LongMethod), 3, 2, 1, 2, 80, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.LongMethod), 24, 1, 1, 1, 149, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.LongMethod), 1, 1, 1, 1, 150, nameof(SmellSeverity.Critical))]
    [InlineData(nameof(CodeSmellKind.LongMethod), 24, 1, 1, 1, 10, null)]
    [InlineData(nameof(CodeSmellKind.LongMethod), 25, 1, 1, 1, 10, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.LongMethod), 40, 1, 1, 1, 10, nameof(SmellSeverity.Critical))]
    [InlineData(nameof(CodeSmellKind.DeepNesting), 1, 1, 3, 1, 10, null)]
    [InlineData(nameof(CodeSmellKind.DeepNesting), 3, 2, 4, 2, 20, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.DeepNesting), 3, 2, 6, 2, 20, nameof(SmellSeverity.Critical))]
    [InlineData(nameof(CodeSmellKind.ExcessiveParameters), 1, 1, 1, 5, 10, null)]
    [InlineData(nameof(CodeSmellKind.ExcessiveParameters), 1, 1, 1, 6, 10, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.HighComplexity), 1, 14, 1, 1, 10, null)]
    [InlineData(nameof(CodeSmellKind.HighComplexity), 1, 15, 1, 1, 10, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.HighComplexity), 14, 1, 1, 1, 10, null)]
    [InlineData(nameof(CodeSmellKind.HighComplexity), 15, 1, 1, 1, 10, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.HighComplexity), 24, 1, 1, 1, 10, nameof(SmellSeverity.Warning))]
    [InlineData(nameof(CodeSmellKind.HighComplexity), 25, 1, 1, 1, 10, null)] // LongMethod reports it instead
    public void Method_Boundaries(
        string kind, int cogCc, int cycCc, int nesting, int parameters, int lines, string? severity)
    {
        var metrics = MakeTypeMetrics(methods: [new("M", cogCc, cycCc, nesting, parameters, lines)]);
        AssertSeverity(CodeSmellDetector.Detect(metrics, MakeTypeInfo(), lcom: null), kind, severity);
    }

    // LowMaintainability has no Critical tier.
    [Theory]
    [InlineData(60.0, null)]
    [InlineData(59.9, nameof(SmellSeverity.Warning))]
    [InlineData(19.9, nameof(SmellSeverity.Warning))]
    public void LowMaintainability_Boundaries(double maintainabilityIndex, string? severity)
    {
        var metrics = MakeTypeMetrics(
            methods: [new("M", 1, 1, 1, 1, 10, MaintainabilityIndex: maintainabilityIndex)]);
        var smells = CodeSmellDetector.Detect(metrics, MakeTypeInfo(), lcom: null);
        AssertSeverity(smells, nameof(CodeSmellKind.LowMaintainability), severity);
    }

    static void AssertSeverity(IEnumerable<CodeSmell> smells, string kind, string? severity)
    {
        var actual = smells.SingleOrDefault(s => s.Kind.ToString() == kind);
        Assert.Equal(severity, actual?.Severity.ToString());
    }
}
