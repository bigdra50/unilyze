namespace Unilyze.Tests.Diff;

public sealed class DiffGateTests
{
    static StatuslineFormatter.Summary Summary(
        double avgHealth = 9.0,
        double minHealth = 9.0,
        int warnings = 0,
        int criticals = 0) =>
        new(avgHealth, minHealth, warnings, criticals, 10, 80.0, 0, 0);

    [Fact]
    public void EvaluateRegression_NoChange_NoRegression()
    {
        var s = Summary();
        var result = DiffGate.EvaluateRegression(s, s);
        Assert.False(result.HasRegression);
        Assert.Null(result.Reason);
    }

    [Fact]
    public void EvaluateRegression_AllImproved_NoRegression()
    {
        var before = Summary(avgHealth: 7.0, minHealth: 5.0, warnings: 4, criticals: 1);
        var after = Summary(avgHealth: 8.0, minHealth: 6.0, warnings: 2, criticals: 0);
        Assert.False(DiffGate.EvaluateRegression(before, after).HasRegression);
    }

    [Theory]
    [InlineData("min CodeHealth 7.2 -> 6.8", 7.2, 6.8)]
    [InlineData("avg CodeHealth 8.5 -> 8", 5.0, 5.0, 8.5, 8.0)]
    [InlineData("warning smells 3 -> 5", 9.0, 9.0, 9.0, 9.0, 3, 5)]
    [InlineData("critical smells 0 -> 2", 9.0, 9.0, 9.0, 9.0, 0, 0, 0, 2)]
    public void EvaluateRegression_OneValueWorsened_Regresses(
        string reason,
        double minBefore, double minAfter,
        double avgBefore = 9.0, double avgAfter = 9.0,
        int warningsBefore = 0, int warningsAfter = 0,
        int criticalsBefore = 0, int criticalsAfter = 0)
    {
        var result = DiffGate.EvaluateRegression(
            Summary(avgBefore, minBefore, warningsBefore, criticalsBefore),
            Summary(avgAfter, minAfter, warningsAfter, criticalsAfter));
        Assert.True(result.HasRegression);
        Assert.Contains(reason, result.Reason);
    }

    [Fact]
    public void EvaluateRegression_TinyHealthFloatNoise_NoRegression()
    {
        // Below the epsilon threshold; must not count as a regression.
        var before = Summary(minHealth: 7.0, avgHealth: 8.0);
        var after = Summary(minHealth: 7.0 - 0.00001, avgHealth: 8.0 - 0.00001);
        Assert.False(DiffGate.EvaluateRegression(before, after).HasRegression);
    }

    [Fact]
    public void EvaluateRegression_MinCheckedBeforeAvg()
    {
        // Both regress; min is reported first.
        var before = Summary(avgHealth: 8.5, minHealth: 7.0);
        var after = Summary(avgHealth: 8.0, minHealth: 6.0);
        var result = DiffGate.EvaluateRegression(before, after);
        Assert.True(result.HasRegression);
        Assert.Contains("min CodeHealth", result.Reason);
    }
}
