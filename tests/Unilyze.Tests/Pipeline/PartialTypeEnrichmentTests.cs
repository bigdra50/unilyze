using System.Text.Json.Nodes;

namespace Unilyze.Tests.Pipeline;

public sealed class PartialTypeEnrichmentTests : IDisposable
{
    readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"unilyze-partial-{Guid.NewGuid():N}");

    public PartialTypeEnrichmentTests()
    {
        Directory.CreateDirectory(_tempDir);
        WriteFile("App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>
            """);
    }

    public void Dispose() => Directory.Delete(_tempDir, recursive: true);

    void WriteFile(string name, string content) => File.WriteAllText(Path.Combine(_tempDir, name), content);

    AnalysisResult Analyze() => AnalysisPipeline.Build(_tempDir, null, null);

    [Fact]
    public void BaseClassInLaterDeclaration_IsKept()
    {
        WriteFile("A.cs", "public interface IFoo { } public class Base { } public partial class P : IFoo { }");
        WriteFile("B.cs", "public interface IBar { } public partial class P : Base, IBar { }");

        var result = Analyze();

        var type = result.Types.Single(t => t.Name == "P");
        Assert.Equal("Base", type.BaseType);
        Assert.Equal(["IBar", "IFoo"], type.Interfaces.Order());
        Assert.Contains(result.Dependencies,
            d => d is { FromType: "P", ToType: "Base", Kind: DependencyKind.Inheritance });
    }

    [Fact]
    public void SmellsInEveryDeclaration_AreReportedAtTheirOwnFile()
    {
        WriteFile("A.cs", """
            public partial class Q { void A1(int i) { object o = i; } }
            public partial class Q { void A2(int i) { object o = i; } }
            """);
        WriteFile("B.cs", """
            public partial class Q
            {
                void B1(int i) { object o = i; }
                // unilyze-disable-next-line UNI011 -- ok
                void B2(int i) { object o = i; }
            }
            """);

        var result = Analyze();

        var metrics = result.TypeMetrics!.Single(t => t.TypeName == "Q");
        Assert.Equal(
            ["A1::1", "A2::2", "B1:B.cs:3", "B2:B.cs:5:suppressed"],
            metrics.CodeSmells!
                .Where(s => s.Kind == CodeSmellKind.BoxingAllocation)
                .Select(s => $"{s.MethodName}:{(s.FileRef is { } f ? Path.GetFileName(result.SourceTable![f]) : "")}:{s.Line}"
                    + (s.Suppressed == true ? ":suppressed" : ""))
                .Order(StringComparer.Ordinal));
        Assert.Equal(3, metrics.BoxingCount);

        var sarif = JsonNode.Parse(SarifFormatter.Generate(result))!["runs"]![0]!["results"]!.AsArray();
        var location = sarif.Single(r => r!["message"]!["text"]!.ToString().Contains("Q.B1"))!
            ["locations"]![0]!["physicalLocation"]!;
        Assert.Equal("B.cs", location["artifactLocation"]!["uri"]!.ToString());

        var smells = QueryEvidenceAssembler.Build(result, [metrics]).Types.Single().Smells;
        Assert.EndsWith("B.cs:3", smells.Single(s => s.MethodName == "B1").Anchor);
    }

    [Fact]
    public void MethodMetricSmell_IsReportedAtTheFileOfTheMethod()
    {
        const string parameters = "int a, int b, int c, int d, int e, int f, int g, int h, int i";
        WriteFile("A.cs", $"public partial class Q {{ void A1({parameters}) {{ }} }}");
        WriteFile("B.cs", $"public partial class Q\n{{\n    void B1({parameters}) {{ }}\n}}");

        var result = Analyze();

        var metrics = result.TypeMetrics!.Single(t => t.TypeName == "Q");
        Assert.Equal(
            ["A.cs:1", "B.cs:3"],
            metrics.CodeSmells!
                .Where(s => s.Kind == CodeSmellKind.ExcessiveParameters)
                .Select(s => $"{Path.GetFileName(result.GetFilePath(metrics, s))}:{s.Line}")
                .Order(StringComparer.Ordinal));
    }
}
