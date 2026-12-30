namespace Unilyze.Tests.Metrics;

public class MaintainabilityIndexTests
{
    static HalsteadMetrics CalcHalstead(string methodCode, string name = "M")
    {
        var code = $"class C {{ {methodCode} }}";
        var body = RoslynTestHelper.GetMethodBody(code, name);
        return HalsteadCalculator.Calculate(body);
    }

    // --- Halstead tests ---

    [Fact]
    public void Halstead_OperatorCounting()
    {
        // a + b * c → operators include +, *, =
        var result = CalcHalstead("int M() { var r = a + b * c; return r; }");
        Assert.True(result.UniqueOperators >= 3); // =, +, *, return
        Assert.True(result.TotalOperators >= 3);
    }

    [Fact]
    public void Halstead_LiteralsCounted()
    {
        // Multiple literals of different types
        var result = CalcHalstead("""void M() { var a = 1; var b = "hello"; var c = true; }""");
        Assert.True(result.UniqueOperands >= 3); // 1, "hello", true (plus a, b, c)
        Assert.True(result.TotalOperands >= 6);
    }

    [Fact]
    public void Halstead_KeywordOperators()
    {
        var result = CalcHalstead("""
            int M() {
                if (true) return 1;
                for (var i = 0; i < 10; i++) { }
                return 0;
            }
            """);
        // if, for, return (x2) are keyword operators
        Assert.True(result.TotalOperators >= 4);
    }

    // --- MI formula tests ---

    [Fact]
    public void MI_EmptyMethod_ReturnsHundred()
    {
        // HV = 0 → MI = 100
        var mi = HalsteadCalculator.ComputeMaintainabilityIndex(0, 1, 1);
        Assert.Equal(100.0, mi);
    }

    [Fact]
    public void MI_Formula_KnownValues()
    {
        // HV = 100, CC = 10, LoC = 50
        // MI = max(0, (171 - 5.2*ln(100) - 0.23*10 - 16.2*ln(50)) * 100/171)
        // ln(100) ≈ 4.605, ln(50) ≈ 3.912
        // = max(0, (171 - 23.946 - 2.3 - 63.374) * 100/171)
        // = max(0, 81.38 * 100/171)
        // ≈ 47.59
        var mi = HalsteadCalculator.ComputeMaintainabilityIndex(100, 10, 50);
        Assert.Equal(47.59, mi, 2);
    }

    [Fact]
    public void MI_NeverNegative()
    {
        // Extremely complex: HV = 1_000_000, CC = 500, LoC = 10_000
        var mi = HalsteadCalculator.ComputeMaintainabilityIndex(1_000_000, 500, 10_000);
        Assert.True(mi >= 0);
    }

    // --- Integration tests ---

    [Fact]
    public void MI_TypeMetrics_Aggregation()
    {
        var code = """
            namespace Test;
            class MyClass {
                int Add(int a, int b) { return a + b; }
                int Sub(int a, int b) { return a - b; }
            }
            """;
        var types = RoslynTestHelper.ExtractTypesFromCode(code);
        var metrics = CodeHealthCalculator.ComputeTypeMetrics(types);

        Assert.Single(metrics);
        var type = metrics[0];
        Assert.NotNull(type.AverageMaintainabilityIndex);
        Assert.NotNull(type.MinMaintainabilityIndex);
        Assert.True(type.AverageMaintainabilityIndex > 0);
        Assert.True(type.MinMaintainabilityIndex <= type.AverageMaintainabilityIndex);
    }
}
