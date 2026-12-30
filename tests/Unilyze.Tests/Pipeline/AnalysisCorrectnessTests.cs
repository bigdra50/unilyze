namespace Unilyze.Tests.Pipeline;

public sealed class AnalysisCorrectnessTests
{
    static AnalysisResult Analyze(string code)
    {
        var dir = Directory.CreateTempSubdirectory("unilyze-correctness-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "App.csproj"),
                """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""");
            File.WriteAllText(Path.Combine(dir, "A.cs"), code);
            return AnalysisPipeline.Build(dir, null, null);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Cycles_SameNameInDifferentNamespaces_AreDifferentTypes()
    {
        const string sameNames = """
            namespace A { public class Foo { public B.Bar F; } }
            namespace B { public class Bar { public C.Foo F; } }
            namespace C { public class Foo { } }
            """;

        Assert.Empty(Analyze(sameNames).CyclicDependencies ?? []);

        var realCycle = Assert.Single(
            Analyze(sameNames.Replace("public class Foo { }", "public class Foo { public B.Bar G; }")).CyclicDependencies!);
        Assert.Equal(["Bar", "Foo"], realCycle.Cycle.Order());
    }

    [Fact]
    public void Lcom_ConstIsNotAnInstanceField()
    {
        var result = Analyze("class K { const int Max = 3; void M1() { } void M2() { } }");
        Assert.Null(result.TypeMetrics!.Single().Lcom);
    }

    [Fact]
    public void ExpressionBodiedIndexer_IsChecked()
    {
        var result = Analyze("class K { static object W(object o) => o; public object this[int i] => W(i); }");
        Assert.Contains(result.TypeMetrics!.Single().CodeSmells!,
            s => s is { Kind: CodeSmellKind.BoxingAllocation, MethodName: "this_get" });
    }

    [Theory]
    [InlineData("System.Collections.Generic.List<Foo>[]")]
    [InlineData("System.Collections.Generic.List<Foo>?[,][]?")]
    [InlineData("System.Collections.Generic.Dictionary<int, Foo[]>[]")]
    [InlineData("Foo[]")]
    public void ArrayElementTypes_AreDependencies(string fieldType)
    {
        var result = Analyze($"public class Foo {{ }} public class User {{ public {fieldType} F; }}");
        Assert.Contains(result.Dependencies, d => d is { FromType: "User", ToType: "Foo", Kind: DependencyKind.FieldType });
    }
}
