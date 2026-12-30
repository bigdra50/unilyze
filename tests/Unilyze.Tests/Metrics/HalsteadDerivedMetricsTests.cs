namespace Unilyze.Tests.Metrics;

public class HalsteadDerivedMetricsTests
{
    static HalsteadMetrics CalcHalstead(string methodCode, string name = "M")
    {
        var code = $"class C {{ {methodCode} }}";
        var body = RoslynTestHelper.GetMethodBody(code, name);
        return HalsteadCalculator.Calculate(body);
    }

    [Fact]
    public void NullBody_AllDerivedZero()
    {
        var result = HalsteadCalculator.Calculate(null);
        Assert.Equal(0, result.Difficulty);
        Assert.Equal(0, result.Effort);
        Assert.Equal(0, result.EstimatedBugs);
    }

    [Fact]
    public void EmptyMethod_AllDerivedZero()
    {
        var result = CalcHalstead("void M() { }");
        Assert.Equal(0, result.Volume);
        Assert.Equal(0, result.Difficulty);
        Assert.Equal(0, result.Effort);
        Assert.Equal(0, result.EstimatedBugs);
    }

    [Fact]
    public void SimpleAssignment_PositiveDerived()
    {
        var result = CalcHalstead("void M() { var x = 1; }");
        Assert.True(result.Difficulty > 0);
        Assert.True(result.Effort > 0);
        Assert.True(result.EstimatedBugs > 0);
    }

    [Fact]
    public void KnownMethod_MatchesHandComputedValues()
    {
        // Operators: = + * return. Operands: r a b c r.
        var result = CalcHalstead("int M() { var r = a + b * c; return r; }");

        Assert.Equal((4, 4, 4, 5),
            (result.UniqueOperators, result.UniqueOperands, result.TotalOperators, result.TotalOperands));
        Assert.Equal(27, result.Volume, 6); // 9 * log2(8)
        Assert.Equal(2.5, result.Difficulty, 6); // 4 / 2 * 5 / 4
        Assert.Equal(67.5, result.Effort, 6); // 2.5 * 27
        Assert.Equal(0.005526, result.EstimatedBugs, 6); // 67.5^(2/3) / 3000
    }

    [Fact]
    public void ComplexMethod_HigherEffort()
    {
        var simple = CalcHalstead("int M() { return 1; }");
        var complex = CalcHalstead("""
            int M() {
                var sum = 0;
                for (var i = 0; i < 10; i++) {
                    if (i % 2 == 0) { sum += i; }
                    else { sum -= i; }
                }
                return sum;
            }
            """);
        Assert.True(complex.Effort > simple.Effort);
        Assert.True(complex.EstimatedBugs > simple.EstimatedBugs);
    }

    [Theory]
    [InlineData("int M(int a, int b) { return a + b; }", 2, 2)]
    [InlineData("int M(int a) { return a + a; }", 1, 2)]
    [InlineData("void M() { Foo.Bar(x); }", 3, 3)]
    [InlineData("void M() { F<int>(x); }", 2, 2)]
    // Names of types are not operands
    [InlineData("void M() { Foo x = (Foo)y; }", 2, 2)]
    [InlineData("void M() { N.Foo<Bar> x = y as Bar; }", 2, 2)]
    [InlineData("void M() { var x = new Foo(); }", 1, 1)]
    public void Operands_CountVariableReferencesButNotTypeNames(string code, int unique, int total)
    {
        var result = CalcHalstead(code);
        Assert.Equal((unique, total), (result.UniqueOperands, result.TotalOperands));
    }
}
