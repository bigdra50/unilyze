using System.Diagnostics;
using System.Text.Json;

namespace Unilyze.Tests.Runners;

public sealed class BaselineE2eTests : TempDirectoryTest
{
    static (int ExitCode, string StdOut, string StdErr) Run(params string[] args)
        => IncrementalCliHelper.Run(args);

    [Fact]
    public void Baseline_CreateThenAnalyze_ReportsZeroNewSmells()
    {
        WriteProjectWithLongMethod(_tempDir, "OriginalLongMethod");
        var baselinePath = Path.Combine(_tempDir, "baseline.json");

        var (createExit, _, createErr) = Run("baseline", "create", "-p", _tempDir, "-o", baselinePath);
        Assert.Equal(0, createExit);
        Assert.Contains("Written to", createErr);
        Assert.True(File.Exists(baselinePath));

        var (analyzeExit, stdout, analyzeErr) = Run("-p", _tempDir, "-f", "json", "--baseline", baselinePath);
        Assert.Equal(0, analyzeExit);
        Assert.Contains("suppressed", analyzeErr, StringComparison.OrdinalIgnoreCase);

        var doc = JsonDocument.Parse(stdout);
        Assert.True(doc.RootElement.TryGetProperty("suppressedCount", out var suppressed));
        Assert.True(suppressed.GetInt32() > 0);

        var baselinedSmells = doc.RootElement
            .GetProperty("typeMetrics")
            .EnumerateArray()
            .SelectMany(type => type.GetProperty("codeSmells").EnumerateArray())
            .Where(smell => smell.TryGetProperty("baselined", out var baselined) && baselined.GetBoolean())
            .ToList();
        Assert.NotEmpty(baselinedSmells);

        var unsuppressed = doc.RootElement
            .GetProperty("typeMetrics")
            .EnumerateArray()
            .SelectMany(type => type.TryGetProperty("codeSmells", out var smells)
                ? smells.EnumerateArray()
                : [])
            .Count(smell => !smell.TryGetProperty("baselined", out var baselined) || !baselined.GetBoolean());
        Assert.Equal(0, unsuppressed);
    }

    [Fact]
    public void Baseline_NewSmellAfterCreate_ReportsOnlyNewViolation()
    {
        WriteProjectWithLongMethod(_tempDir, "OriginalLongMethod");
        var baselinePath = Path.Combine(_tempDir, "baseline.json");

        var (createExit, _, createErr) = Run("baseline", "create", "-p", _tempDir, "-o", baselinePath);
        Assert.Equal(0, createExit);
        Assert.Contains("Written to", createErr);
        Assert.True(File.Exists(baselinePath));

        AppendProjectWithLongMethod(_tempDir, "AddedType", "AddedLongMethod");

        var (analyzeExit, stdout, _) = Run("-p", _tempDir, "-f", "json", "--baseline", baselinePath);
        Assert.Equal(0, analyzeExit);

        var newSmells = docSmellsWithoutBaseline(stdout);
        var newLongMethods = newSmells
            .Where(smell => smell.GetProperty("kind").GetString() == "LongMethod")
            .ToList();
        Assert.Single(newLongMethods);
        Assert.Equal("AddedLongMethod", newLongMethods[0].GetProperty("methodName").GetString());

        var (badgePassExit, _, _) = Run(
            "badge", "-p", _tempDir, "--metric", "smells", "--fail-over", "0", "--baseline", baselinePath);
        Assert.Equal(2, badgePassExit);
    }

    [Fact]
    public void Baseline_BadgeGate_PassesImmediatelyAfterCreate()
    {
        WriteProjectWithLongMethod(_tempDir, "OriginalLongMethod");
        var baselinePath = Path.Combine(_tempDir, "baseline.json");
        Assert.Equal(0, Run("baseline", "create", "-p", _tempDir, "-o", baselinePath).ExitCode);

        var (exitCode, _, _) = Run(
            "badge", "-p", _tempDir, "--metric", "smells", "--fail-over", "0", "--baseline", baselinePath);
        Assert.Equal(0, exitCode);
    }

    [Fact]
    public void Baseline_MissingFile_ExitsUsageError()
    {
        WriteProjectWithLongMethod(_tempDir, "OriginalLongMethod");
        var (exitCode, _, stderr) = Run("-p", _tempDir, "-f", "json", "--baseline", "missing.json");
        Assert.Equal(1, exitCode);
        Assert.Contains("Baseline file not found", stderr);
    }

    static List<JsonElement> docSmellsWithoutBaseline(string json)
    {
        var doc = JsonDocument.Parse(json);
        return doc.RootElement
            .GetProperty("typeMetrics")
            .EnumerateArray()
            .SelectMany(type => type.TryGetProperty("codeSmells", out var smells)
                ? smells.EnumerateArray()
                : [])
            .Where(smell => !smell.TryGetProperty("baselined", out var baselined) || !baselined.GetBoolean())
            .ToList();
    }

    static void WriteProjectWithLongMethod(string tempDir, params string[] methodNames)
    {
        var methods = string.Join("\n\n", methodNames.Select(BuildLongMethod));
        var csFile = Path.Combine(tempDir, "Sample.cs");
        File.WriteAllText(csFile, $$"""
            namespace Sample;

            public class SmellyType
            {
            {{methods}}
            }
            """);
    }

    static void AppendProjectWithLongMethod(string tempDir, string typeName, string methodName)
    {
        var csFile = Path.Combine(tempDir, $"{typeName}.cs");
        File.WriteAllText(csFile, $$"""
            namespace Sample;

            public class {{typeName}}
            {
            {{BuildLongMethod(methodName)}}
            }
            """);
    }

    static string BuildLongMethod(string methodName)
    {
        var body = string.Join("\n", Enumerable.Range(1, 85).Select(i => $"        x += {i};"));
        return $$"""
                public int {{methodName}}(int seed)
                {
                    var x = seed;
            {{body}}
                    return x;
                }
            """;
    }
}
