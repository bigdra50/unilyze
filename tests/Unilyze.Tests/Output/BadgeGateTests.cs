namespace Unilyze.Tests.Output;

public sealed class BadgeGateTests
{
    static StatuslineFormatter.Summary Summary(
        double avgHealth = 9.0,
        double minHealth = 9.0,
        int warnings = 0,
        int criticals = 0,
        int typeCount = 10,
        double avgMi = 80.0,
        int miBearingCount = 10,
        int hotPathSmells = 0,
        int hotPathMethods = 0) =>
        new(
            avgHealth,
            minHealth,
            warnings,
            criticals,
            typeCount,
            avgMi,
            0,
            0,
            miBearingCount,
            HotPathSmellCount: hotPathSmells,
            HotPathMethodCount: hotPathMethods);

    [Fact]
    public void Evaluate_NoGateFlags_Passes()
    {
        var result = BadgeGate.Evaluate(BadgeMetric.CodeHealth, Summary(minHealth: 1.0), null, null);
        Assert.Equal(GateOutcome.Pass, result.Outcome);
    }

    // --- codehealth (gates on min) ---

    [Fact]
    public void Evaluate_CodeHealth_MinBelowThreshold_Fails()
    {
        var result = BadgeGate.Evaluate(BadgeMetric.CodeHealth, Summary(minHealth: 6.8), "7.2", null);
        Assert.Equal(GateOutcome.Fail, result.Outcome);
        Assert.Contains("min CodeHealth", result.Message);
        Assert.Contains("6.8", result.Message);
        Assert.Contains("7.2", result.Message);
    }

    [Theory]
    [InlineData(7.0)]
    [InlineData(8.5)]
    public void Evaluate_CodeHealth_MinAtOrAboveThreshold_Passes(double minHealth)
    {
        var result = BadgeGate.Evaluate(BadgeMetric.CodeHealth, Summary(minHealth: minHealth), "7", null);
        Assert.Equal(GateOutcome.Pass, result.Outcome);
    }

    [Fact]
    public void Evaluate_CodeHealth_UsesMinNotAverage()
    {
        // High average but low min must still fail.
        var result = BadgeGate.Evaluate(BadgeMetric.CodeHealth, Summary(avgHealth: 9.5, minHealth: 4.0), "7", null);
        Assert.Equal(GateOutcome.Fail, result.Outcome);
    }

    // --- mi (gates on average) ---

    [Fact]
    public void Evaluate_Mi_AverageBelowThreshold_Fails()
    {
        var result = BadgeGate.Evaluate(BadgeMetric.Mi, Summary(avgMi: 65.0), "70", null);
        Assert.Equal(GateOutcome.Fail, result.Outcome);
        Assert.Contains("average MI", result.Message);
    }

    [Theory]
    [InlineData(70.0)]
    [InlineData(85.0)]
    public void Evaluate_Mi_AverageAtOrAboveThreshold_Passes(double avgMi)
    {
        var result = BadgeGate.Evaluate(BadgeMetric.Mi, Summary(avgMi: avgMi), "70", null);
        Assert.Equal(GateOutcome.Pass, result.Outcome);
    }

    // --- smells (gates on warning count via --fail-over) ---

    [Fact]
    public void Evaluate_Smells_WarningsOverThreshold_Fails()
    {
        var result = BadgeGate.Evaluate(BadgeMetric.Smells, Summary(warnings: 6), null, "5");
        Assert.Equal(GateOutcome.Fail, result.Outcome);
        Assert.Contains("warning smell", result.Message);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(3)]
    public void Evaluate_Smells_WarningsAtOrUnderThreshold_Passes(int warnings)
    {
        var result = BadgeGate.Evaluate(BadgeMetric.Smells, Summary(warnings: warnings), null, "5");
        Assert.Equal(GateOutcome.Pass, result.Outcome);
    }

    [Fact]
    public void Evaluate_Smells_CriticalPresent_FailsRegardlessOfThreshold()
    {
        // Warnings within budget, but a critical smell always fails.
        var result = BadgeGate.Evaluate(BadgeMetric.Smells, Summary(warnings: 0, criticals: 1), null, "100");
        Assert.Equal(GateOutcome.Fail, result.Outcome);
        Assert.Contains("critical smell", result.Message);
    }

    [Fact]
    public void Evaluate_Smells_ZeroThreshold_AnyWarningFails()
    {
        var passes = BadgeGate.Evaluate(BadgeMetric.Smells, Summary(warnings: 0), null, "0");
        Assert.Equal(GateOutcome.Pass, passes.Outcome);

        var fails = BadgeGate.Evaluate(BadgeMetric.Smells, Summary(warnings: 1), null, "0");
        Assert.Equal(GateOutcome.Fail, fails.Outcome);
    }

    // --- usage errors (incompatible combinations / bad values) ---

    [Theory]
    [InlineData(BadgeMetric.CodeHealth)]
    [InlineData(BadgeMetric.Mi)]
    internal void Evaluate_FailOverOnThresholdMetric_IsUsageError(BadgeMetric metric)
    {
        var result = BadgeGate.Evaluate(metric, Summary(), null, "5");
        Assert.Equal(GateOutcome.UsageError, result.Outcome);
    }

    [Theory]
    [InlineData(BadgeMetric.Smells)]
    [InlineData(BadgeMetric.Energy)]
    [InlineData(BadgeMetric.Dup)]
    internal void Evaluate_FailUnderOnCountMetric_IsUsageError(BadgeMetric metric)
    {
        var result = BadgeGate.Evaluate(metric, Summary(hotPathMethods: 1), "3", null, duplicationPercent: 1.0);
        Assert.Equal(GateOutcome.UsageError, result.Outcome);
    }

    [Fact]
    public void Evaluate_FailUnderNonNumeric_IsUsageError()
    {
        var result = BadgeGate.Evaluate(BadgeMetric.CodeHealth, Summary(), "abc", null);
        Assert.Equal(GateOutcome.UsageError, result.Outcome);
    }

    [Theory]
    [InlineData("xyz")]
    [InlineData("-1")]
    public void Evaluate_FailOverInvalid_IsUsageError(string value)
    {
        var result = BadgeGate.Evaluate(BadgeMetric.Smells, Summary(), null, value);
        Assert.Equal(GateOutcome.UsageError, result.Outcome);
    }

    [Fact]
    public void Evaluate_Energy_AboveThresholdFails()
    {
        var result = BadgeGate.Evaluate(
            BadgeMetric.Energy,
            Summary(hotPathSmells: 3, hotPathMethods: 2),
            null,
            "1.0");

        Assert.Equal(GateOutcome.Fail, result.Outcome);
        Assert.Contains("energy pressure 1.5 > 1", result.Message);
    }

    [Fact]
    public void Evaluate_Energy_AtThresholdPasses()
    {
        var result = BadgeGate.Evaluate(
            BadgeMetric.Energy,
            Summary(hotPathSmells: 2, hotPathMethods: 2),
            null,
            "1.0");

        Assert.Equal(GateOutcome.Pass, result.Outcome);
    }

    [Fact]
    public void Evaluate_Energy_NoHotPathMethodsFailsAsUnavailable()
    {
        var result = BadgeGate.Evaluate(BadgeMetric.Energy, Summary(), null, "1.0");

        Assert.Equal(GateOutcome.Fail, result.Outcome);
        Assert.Contains("metric unavailable", result.Message);
        Assert.Contains("hot-path methods", result.Message);
    }

    // --- fail-closed when the metric is unavailable (no data) ---

    [Theory]
    [InlineData(BadgeMetric.CodeHealth, "7", null)]
    [InlineData(BadgeMetric.Mi, "70", null)]
    [InlineData(BadgeMetric.Smells, null, "5")]
    internal void Evaluate_ZeroTypes_FailsAsUnavailable(BadgeMetric metric, string? failUnder, string? failOver)
    {
        var result = BadgeGate.Evaluate(metric, Summary(typeCount: 0, miBearingCount: 0), failUnder, failOver);
        Assert.Equal(GateOutcome.Fail, result.Outcome);
        Assert.Contains("metric unavailable", result.Message);
        Assert.Contains("0 types analyzed", result.Message);
    }

    [Fact]
    public void Evaluate_Mi_NoMethodBearingTypes_FailsAsUnavailable()
    {
        // Types exist (e.g. only records/markers) but none have a defined MI.
        var result = BadgeGate.Evaluate(BadgeMetric.Mi, Summary(typeCount: 5, avgMi: 0.0, miBearingCount: 0), "70", null);
        Assert.Equal(GateOutcome.Fail, result.Outcome);
        Assert.Contains("metric unavailable", result.Message);
        Assert.Contains("method-bearing", result.Message);
    }

    [Fact]
    public void Evaluate_ZeroTypes_NoGateFlags_StillPasses()
    {
        // No gate requested: an empty project must not be forced to fail.
        var result = BadgeGate.Evaluate(BadgeMetric.CodeHealth, Summary(typeCount: 0, miBearingCount: 0), null, null);
        Assert.Equal(GateOutcome.Pass, result.Outcome);
    }

    [Fact]
    public void Evaluate_Dup_OverThreshold_Fails()
    {
        var result = BadgeGate.Evaluate(
            BadgeMetric.Dup,
            new StatuslineFormatter.Summary(0, 0, 0, 0, 10, 0, 0, 0),
            null,
            "3.5",
            duplicationPercent: 4.2);
        Assert.Equal(GateOutcome.Fail, result.Outcome);
    }
}
