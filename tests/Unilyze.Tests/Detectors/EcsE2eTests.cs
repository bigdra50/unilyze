using System.Diagnostics;
using System.Text.Json.Nodes;
using static Unilyze.Tests.Helpers.IncrementalCliHelper;

namespace Unilyze.Tests.Detectors;

public sealed class EcsE2eTests : TempDirectoryTest
{
    public EcsE2eTests()
    {
        WriteEcsProject();
    }

    [Fact]
    public void E2E_DetectsUni024AndUni025_OnOffenders()
    {
        var (exitCode, stdout, _) = Run("-p", _tempDir, "-f", "sarif");
        Assert.Equal(0, exitCode);

        var doc = JsonNode.Parse(stdout)!;
        var ruleIds = doc["runs"]![0]!["results"]!
            .AsArray()
            .Select(r => r!["ruleId"]!.GetValue<string>())
            .ToList();

        Assert.Contains("UNI024", ruleIds);
        Assert.Contains("UNI025", ruleIds);
        Assert.DoesNotContain(ruleIds, id => id is "UNI026");
    }

    [Fact]
    public void E2E_AnnotatedAndManagedClass_NoUni024Uni025()
    {
        var cleanDir = Path.Combine(_tempDir, "clean");
        Directory.CreateDirectory(cleanDir);
        WriteCleanEcsProject(cleanDir);

        var (exitCode, stdout, _) = Run("-p", cleanDir, "-f", "sarif");
        Assert.Equal(0, exitCode);

        var doc = JsonNode.Parse(stdout)!;
        var ruleIds = doc["runs"]![0]!["results"]!
            .AsArray()
            .Select(r => r!["ruleId"]!.GetValue<string>())
            .Where(id => id is "UNI024" or "UNI025")
            .ToList();

        Assert.Empty(ruleIds);
    }

    [Fact]
    public void E2E_BurstCoverageAppearsInJson()
    {
        var (exitCode, stdout, _) = Run("-p", _tempDir, "-f", "json");
        Assert.Equal(0, exitCode);

        var doc = JsonNode.Parse(stdout)!;
        var assembly = doc["assemblies"]!.AsArray().FirstOrDefault();
        Assert.NotNull(assembly);
        Assert.NotNull(assembly!["metrics"]!["ecsTypeCount"]);
        Assert.NotNull(assembly["metrics"]!["burstCoverage"]);
    }

    [Fact]
    public void E2E_SelfAnalysis_NoEcsSmellsAndNullBurstCoverage()
    {
        var srcPath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src"));
        var (exitCode, stdout, _) = Run("-p", srcPath, "-f", "json");
        Assert.Equal(0, exitCode);

        var doc = JsonNode.Parse(stdout)!;
        var burstValues = doc["assemblies"]!.AsArray()
            .Select(a => a!["metrics"]!["burstCoverage"])
            .ToList();
        Assert.All(burstValues, v => Assert.True(v is null || v.GetValueKind() == System.Text.Json.JsonValueKind.Null));

        var (sarifExit, sarifOut, _) = Run("-p", srcPath, "-f", "sarif");
        Assert.Equal(0, sarifExit);
        var sarif = JsonNode.Parse(sarifOut)!;
        var ecsRules = sarif["runs"]![0]!["results"]!
            .AsArray()
            .Select(r => r!["ruleId"]!.GetValue<string>())
            .Where(id => id is "UNI024" or "UNI025")
            .ToList();
        Assert.Empty(ecsRules);
    }

    static string WriteStubs(string dir)
    {
        var scriptsDir = Path.Combine(dir, "Assets", "Scripts");
        Directory.CreateDirectory(scriptsDir);
        File.WriteAllText(Path.Combine(scriptsDir, "Stubs.cs"), """
            namespace Unity.Entities {
                public interface ISystem { void OnCreate(ref SystemState s); void OnUpdate(ref SystemState s); }
                public interface IJobEntity { }
                public interface IComponentData { }
                public struct SystemState { }
            }
            namespace Burst { public class BurstCompileAttribute : System.Attribute { } }
            """);
        return scriptsDir;
    }

    void WriteEcsProject()
    {
        var scriptsDir = WriteStubs(_tempDir);
        File.WriteAllText(Path.Combine(scriptsDir, "Offenders.cs"), """
            using Unity.Entities;
            partial struct BadSystem : ISystem {
                public void OnCreate(ref SystemState s) { }
                public void OnUpdate(ref SystemState s) { }
            }
            partial struct BadJob : IJobEntity { }
            struct BadComponent : IComponentData { public string Label; }
            [Burst.BurstCompile]
            partial struct GoodJob : IJobEntity { }
            """);
    }

    static void WriteCleanEcsProject(string dir)
    {
        var scriptsDir = WriteStubs(dir);
        File.WriteAllText(Path.Combine(scriptsDir, "Clean.cs"), """
            using Unity.Entities;
            [Burst.BurstCompile]
            partial struct GoodSystem : ISystem {
                public void OnCreate(ref SystemState s) { }
                public void OnUpdate(ref SystemState s) { }
            }
            class ManagedComponent : IComponentData { public string Label; }
            struct UnmanagedComponent : IComponentData { public int Value; }
            """);
    }
}
