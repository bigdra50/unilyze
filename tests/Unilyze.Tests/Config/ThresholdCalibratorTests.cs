namespace Unilyze.Tests.Config;

public sealed class ThresholdCalibratorTests
{
    static AnalysisResult MakeSnapshot(
        string name,
        IReadOnlyList<(int TypeLoc, int MethodCount, IReadOnlyList<(int Loc, int Cyc, int Cog, int Nest, int Params)> Methods)> types,
        int metricsVersion = AnalysisResult.CurrentMetricsVersion)
    {
        var typeMetrics = types.Select((t, i) =>
        {
            var methods = t.Methods;
            return new TypeMetrics(
                $"Type{i}",
                "Ns",
                "Asm",
                t.TypeLoc,
                t.MethodCount,
                // The calibrator reads the methods, not these type-level aggregates.
                0, 0, 0, 0, 0, 0,
                8.0,
                methods.Select((m, j) => new MethodMetrics(
                    $"M{j}",
                    m.Cog,
                    m.Cyc,
                    m.Nest,
                    m.Params,
                    m.Loc)).ToList());
        }).ToList();

        return new AnalysisResult(
            name,
            DateTimeOffset.UtcNow,
            [],
            [],
            [],
            typeMetrics,
            MetricsVersion: metricsVersion,
            ToolVersion: "test");
    }

    [Fact]
    public void WeightedPercentile_SingleValue_ReturnsValue()
    {
        var samples = new List<(double Value, double Weight)> { (42, 1.0) };
        Assert.Equal(42, ThresholdCalibrator.WeightedPercentile(samples, 70));
    }

    [Fact]
    public void WeightedPercentile_Ties_UsesCumulativeWeight()
    {
        var samples = new List<(double Value, double Weight)>
        {
            (10, 0.25),
            (10, 0.25),
            (20, 0.25),
            (30, 0.25),
        };

        Assert.Equal(10, ThresholdCalibrator.WeightedPercentile(samples, 25));
        Assert.Equal(10, ThresholdCalibrator.WeightedPercentile(samples, 50));
        Assert.Equal(20, ThresholdCalibrator.WeightedPercentile(samples, 75));
    }

    [Fact]
    public void Calibrate_TwoSystems_PoolsWithEqualWeight()
    {
        var a = MakeSnapshot("system-a", [
            (10, 1, [(10, 20, 20, 1, 1)]),
        ]);
        var b = MakeSnapshot("system-b", [
            (1000, 1, [(1000, 2, 2, 1, 1)]),
        ]);

        var result = ThresholdCalibrator.Calibrate([
            ("a.json", a),
            ("b.json", b),
        ]);

        Assert.Equal(2, result.Sources.Count);
        Assert.Equal(AnalysisResult.CurrentMetricsVersion, result.MetricsVersion);
        // Half of the weight belongs to the small system, although it holds 1% of the lines.
        Assert.Equal([20, 20, 20], result.Metrics.CyclomaticComplexity.Percentiles);
        Assert.Contains("LongMethod", result.UnilyzeConfigFragment.Smells.Keys);
    }

    [Fact]
    public void Calibrate_SingleSnapshot_Throws()
    {
        var snapshot = MakeSnapshot("only", [(50, 1, [(10, 1, 1, 0, 1)])]);
        var ex = Assert.Throws<InvalidOperationException>(() =>
            ThresholdCalibrator.Calibrate([("only.json", snapshot)]));
        Assert.Contains("At least two", ex.Message);
    }

    [Fact]
    public void Calibrate_MetricsVersionMismatch_Throws()
    {
        var current = MakeSnapshot("current", [(50, 1, [(10, 1, 1, 0, 1)])]);
        var older = MakeSnapshot("older", [(50, 1, [(10, 1, 1, 0, 1)])], metricsVersion: 2);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            ThresholdCalibrator.Calibrate([
                ("current.json", current),
                ("older.json", older),
            ]));
        Assert.Contains("metricsVersion mismatch", ex.Message);
    }

    [Fact]
    public void Calibrate_EmptyMethodTypes_SkipsGracefully()
    {
        var withMethods = MakeSnapshot("with", [(40, 1, [(15, 3, 4, 1, 1)])]);
        var emptyMethods = MakeSnapshot("empty", [(40, 0, [])]);

        var result = ThresholdCalibrator.Calibrate([
            ("with.json", withMethods),
            ("empty.json", emptyMethods),
        ]);

        Assert.Equal(2, result.Sources.Count);
        Assert.Equal(0, result.Sources[1].MethodCount);
    }

    [Fact]
    public void Calibrate_ParameterCount_Uses809095Percentiles()
    {
        var a = MakeSnapshot("a", [(100, 3, [(10, 1, 1, 0, 1), (10, 1, 1, 0, 2), (10, 1, 1, 0, 3)])]);
        var b = MakeSnapshot("b", [(100, 3, [(10, 1, 1, 0, 2), (10, 1, 1, 0, 3), (10, 1, 1, 0, 4)])]);

        var result = ThresholdCalibrator.Calibrate([
            ("a.json", a),
            ("b.json", b),
        ]);

        Assert.Equal([80, 90, 95], result.Metrics.ParameterCount.PercentileLevels);
    }
}
