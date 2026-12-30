using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Tests.Detectors;

public class ClosureDetectorTests
{
    static IReadOnlyList<ClosureCapture> DetectSemantic(string code, string typeName = "C")
    {
        var model = RoslynTestHelper.CreateSemanticModel(code);
        var typeDecl = model.SyntaxTree.GetRoot()
            .DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .First(td => td.Identifier.Text == typeName);
        return ClosureDetector.Detect(typeDecl, model);
    }

    static IReadOnlyList<ClosureCapture> DetectSyntactic(string code, string typeName = "C")
    {
        var typeDecl = RoslynTestHelper.GetType(code, typeName);
        return ClosureDetector.Detect(typeDecl, model: null);
    }

    [Fact]
    public void NoCapturedVariables_ReturnsEmpty()
    {
        var code = """
            using System;
            class C {
                void Foo() {
                    Action<int> a = x => Console.WriteLine(x);
                }
            }
            """;
        var results = DetectSemantic(code);
        Assert.Empty(results);
    }

    [Fact]
    public void CapturesOuterVariable_Detected()
    {
        var code = """
            using System;
            class C {
                void Foo() {
                    int count = 0;
                    Action a = () => Console.WriteLine(count);
                }
            }
            """;
        var results = DetectSemantic(code);
        Assert.Single(results);
        Assert.Contains("count", results[0].CapturedVariables);
    }

    [Fact]
    public void CapturesThis_WhenAccessingInstanceMember()
    {
        var code = """
            using System;
            class C {
                int _field;
                void Foo() {
                    Action a = () => Console.WriteLine(_field);
                }
            }
            """;
        var results = DetectSemantic(code);
        Assert.Single(results);
        Assert.Contains("this", results[0].CapturedVariables);
    }

    [Fact]
    public void LambdaUsesOnlyItsOwnParameters_ReturnsEmpty()
    {
        var code = """
            using System;
            class C {
                void Foo() {
                    Func<int, int> f = x => x * 2;
                }
            }
            """;
        var results = DetectSemantic(code);
        Assert.Empty(results);
    }

    [Fact]
    public void SyntacticFallback_CapturesParameter()
    {
        var code = """
            using System;
            class C {
                void Foo(int count) {
                    Action a = () => Console.WriteLine(count);
                }
            }
            """;
        var results = DetectSyntactic(code);
        Assert.Single(results);
        Assert.Contains("count", results[0].CapturedVariables);
    }

    [Fact]
    public void SyntacticFallback_NoCapturedVariables_ReturnsEmpty()
    {
        var code = """
            using System;
            class C {
                void Foo() {
                    Func<int, int> f = x => x * 2;
                }
            }
            """;
        var results = DetectSyntactic(code);
        Assert.Empty(results);
    }

    [Fact]
    public void FieldInitializer_CapturesOuterVariable_Detected()
    {
        var code = """
            using System;
            class C {
                static int count = 0;
                Action a = () => Console.WriteLine(count);
            }
            """;
        var results = DetectSyntactic(code);
        Assert.Single(results);
        Assert.Equal("a.init", results[0].MethodName);
        Assert.Contains("count", results[0].CapturedVariables);
    }

    [Fact]
    public void LocalFunction_CapturesOuterVariable_Detected()
    {
        var code = """
            using System;
            class C {
                void Foo() {
                    int count = 0;
                    void Local() {
                        Action a = () => Console.WriteLine(count);
                    }
                    Local();
                }
            }
            """;
        var results = DetectSemantic(code);
        Assert.Single(results);
        Assert.Equal("Foo.Local", results[0].MethodName);
        Assert.Contains("count", results[0].CapturedVariables);
    }

    [Theory]
    [InlineData("x => x.Name", "")]
    [InlineData("x => x.GetName()", "")]
    [InlineData("x => new D { Name = x.Name }.Name", "")]
    [InlineData("x => x?.Name", "")]
    [InlineData("x => Make()", "")]
    [InlineData("x => nameof(Field)", "")]
    [InlineData("x => Do()", "this")]
    [InlineData("x => this.Do()", "this")]
    [InlineData("x => Field", "this")]
    [InlineData("x => this.Field", "this")]
    [InlineData("x => base.ToString()", "this")]
    [InlineData("x => Other.Name", "this")]
    [InlineData("x => outer.Name", "outer")]
    [InlineData("x => x is { Name: \"\" } ? \"\" : Make()", "")]
    [InlineData("x => Missing(outer, Field)", "outer,this")]
    [InlineData("x => { Missing m = null; Func<string> g = () => x.Name + m; return g(); }", "m,x")]
    public void MemberAccess_CapturesOnlyWhatTheReceiverNeeds(string lambda, string expected)
    {
        var results = DetectSemantic($$"""
            using System;
            class D { public string Name = ""; public string GetName() => Name; }
            class C {
                string Field = "";
                D Other = new D();
                string Do() => "";
                static string Make() => "";
                void Foo(D outer) { Func<D, string> f = {{lambda}}; }
            }
            """);
        Assert.Equal(expected, string.Join(",", results.SelectMany(r => r.CapturedVariables)));
    }
}
