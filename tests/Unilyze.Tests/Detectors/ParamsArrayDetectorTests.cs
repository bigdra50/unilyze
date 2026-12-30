using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Tests.Detectors;

public class ParamsArrayDetectorTests
{
    static IReadOnlyList<ParamsAllocation> Detect(string code, string typeName = "C")
    {
        var model = RoslynTestHelper.CreateSemanticModel(code);
        var typeDecl = model.SyntaxTree.GetRoot()
            .DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .First(td => td.Identifier.Text == typeName);
        return ParamsArrayDetector.Detect(typeDecl, model);
    }

    [Theory]
    [InlineData("params object[] args", "\"a\", \"b\", \"c\"", 3)]
    [InlineData("params object[] args", "", 0)]
    [InlineData("string fmt, params object[] args", "\"format\", 1, 2", 2)]
    public void ParamsExpansion_Detected(string parameters, string arguments, int argCount)
    {
        var results = Detect($$"""
            class Helper {
                public static void Log({{parameters}}) { }
            }
            class C {
                void Foo() {
                    Helper.Log({{arguments}});
                }
            }
            """);
        Assert.Equal(argCount, Assert.Single(results).ArgCount);
    }

    [Fact]
    public void ParamsCallWithArrayArg_NotDetected()
    {
        var code = """
            class Helper {
                public static void Log(params object[] args) { }
            }
            class C {
                void Foo() {
                    var arr = new object[] { "a", "b" };
                    Helper.Log(arr);
                }
            }
            """;
        var results = Detect(code);
        Assert.Empty(results);
    }

    [Fact]
    public void NonParamsMethod_NotDetected()
    {
        var code = """
            class Helper {
                public static void Log(string msg) { }
            }
            class C {
                void Foo() {
                    Helper.Log("hello");
                }
            }
            """;
        var results = Detect(code);
        Assert.Empty(results);
    }

    [Fact]
    public void SemanticModelNull_ReturnsEmpty()
    {
        var typeDecl = RoslynTestHelper.GetType(
            "class C { void Foo() { } }", "C");
        var results = ParamsArrayDetector.Detect(typeDecl, model: null);
        Assert.Empty(results);
    }

    [Fact]
    public void PropertyGetter_ParamsCall_Detected()
    {
        var code = """
            class Helper {
                public static void Log(params object[] args) { }
            }
            class C {
                public object Value {
                    get {
                        Helper.Log("a", "b", "c");
                        return null;
                    }
                }
            }
            """;
        var results = Detect(code);
        Assert.Single(results);
        Assert.Equal("get_Value", results[0].MethodName);
        Assert.Equal(3, results[0].ArgCount);
    }

    [Fact]
    public void LocalFunction_ParamsCall_Detected()
    {
        var code = """
            class Helper {
                public static void Log(params object[] args) { }
            }
            class C {
                void Foo() {
                    void Local() {
                        Helper.Log(1, 2);
                    }
                    Local();
                }
            }
            """;
        var results = Detect(code);
        Assert.Single(results);
        Assert.Equal("Foo.Local", results[0].MethodName);
        Assert.Equal(2, results[0].ArgCount);
    }

    [Fact]
    public void ParamsSpan_DoesNotAllocateArray_NotDetected()
    {
        var results = Detect("""
            class C {
                static void P(params System.ReadOnlySpan<int> a) { }
                void Foo() { P(1, 2); }
            }
            """);
        Assert.Empty(results);
    }

    [Theory]
    [InlineData("System.Collections.Generic.List<int>")]
    [InlineData("System.Collections.Generic.IEnumerable<int>")]
    [InlineData("System.Collections.Generic.IReadOnlyList<int>")]
    public void ParamsCollection_DetectsOnlyTheImplicitAllocation(string type)
    {
        var results = Detect($$"""
            class C {
                static void P(params {{type}} a) { }
                void Foo(System.Collections.Generic.List<int> list) { P(1, 2); P(list); }
            }
            """);
        Assert.Equal(2, Assert.Single(results).ArgCount);
    }
}
