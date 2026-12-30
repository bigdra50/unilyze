using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Tests.Detectors;

public class AsyncFlowAnalyzerTests
{
    static AsyncFlowResult Analyze(string code, string typeName = "C")
    {
        var typeDecl = RoslynTestHelper.GetType(code, typeName);
        return AsyncFlowAnalyzer.Analyze(typeDecl, model: null);
    }

    static AsyncFlowResult AnalyzeSemantic(string code, string typeName = "C")
    {
        var model = RoslynTestHelper.CreateSemanticModel(code);
        var typeDecl = model.SyntaxTree.GetRoot()
            .DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .First(td => td.Identifier.Text == typeName);
        return AsyncFlowAnalyzer.Analyze(typeDecl, model);
    }

    // --- AsyncVoidMethod tests ---

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AsyncVoidMethod_Detected(bool semantic)
    {
        var code = """
            class C {
                async void Bad() { }
            }
            """;
        var result = semantic ? AnalyzeSemantic(code) : Analyze(code);
        var occurrence = Assert.Single(result.AsyncVoidMethods);
        Assert.Equal("Bad", occurrence.MethodName);
    }

    [Fact]
    public void AsyncVoidLocalFunction_Detected()
    {
        var code = """
            class C {
                void Foo() {
                    async void LocalBad() { }
                }
            }
            """;
        var result = AnalyzeSemantic(code);
        var occurrence = Assert.Single(result.AsyncVoidMethods);
        Assert.Equal("LocalBad", occurrence.MethodName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AsyncVoidEventHandler_NotDetected(bool semantic)
    {
        var code = """
            using System;
            class C {
                async void OnClick(object sender, EventArgs e) { }
            }
            """;
        var result = semantic ? AnalyzeSemantic(code) : Analyze(code);
        Assert.Empty(result.AsyncVoidMethods);
    }

    [Fact]
    public void AsyncVoidEventHandler_CustomEventArgs_NotDetected_Semantic()
    {
        var code = """
            using System;
            class MyArgs : EventArgs { }
            class C {
                async void OnClick(object sender, MyArgs e) { }
            }
            """;
        var result = AnalyzeSemantic(code);
        Assert.Empty(result.AsyncVoidMethods);
    }

    [Fact]
    public void AsyncVoidUnityMessage_NotDetected_Semantic()
    {
        var code = """
            namespace UnityEngine { public class MonoBehaviour {} }
            class C : UnityEngine.MonoBehaviour {
                async void Start() { }
            }
            """;
        var result = AnalyzeSemantic(code);
        Assert.Empty(result.AsyncVoidMethods);
    }

    [Fact]
    public void AsyncVoidUnityMessage_NotDetected_SyntaxOnly()
    {
        var code = """
            class C : MonoBehaviour {
                async void Start() { }
            }
            """;
        var result = Analyze(code);
        Assert.Empty(result.AsyncVoidMethods);
    }

    [Fact]
    public void AsyncVoidStart_OnNonMonoBehaviour_Detected()
    {
        var code = """
            class C {
                async void Start() { }
            }
            """;
        var result = AnalyzeSemantic(code);
        var occurrence = Assert.Single(result.AsyncVoidMethods);
        Assert.Equal("Start", occurrence.MethodName);
    }

    [Fact]
    public void AsyncTaskMethod_NotDetected()
    {
        var code = """
            using System.Threading.Tasks;
            class C {
                async Task Good() { await Task.CompletedTask; }
            }
            """;
        var result = AnalyzeSemantic(code);
        Assert.Empty(result.AsyncVoidMethods);
    }

    // --- BlockingTaskWait semantic tests ---

    [Theory]
    [InlineData("var task = Task.CompletedTask;", "var x = task.Result;", "Result")]
    [InlineData("var task = Task.CompletedTask;", "task.Wait();", "Wait")]
    [InlineData("var task = Task.CompletedTask;", "task.GetAwaiter().GetResult();", "GetAwaiter().GetResult()")]
    [InlineData("Task<int> task = Task.FromResult(1);", "var x = task.Result;", "Result")]
    [InlineData("ValueTask<int> task = new ValueTask<int>(1);", "task.Wait();", "Wait")]
    public void BlockingWait_Detected_Semantic(string declaration, string statement, string pattern)
    {
        var result = AnalyzeSemantic($$"""
            using System.Threading.Tasks;
            class C {
                void Foo() {
                    {{declaration}}
                    {{statement}}
                }
            }
            """);
        var wait = Assert.Single(result.BlockingWaits);
        Assert.Equal("Foo", wait.MethodName);
        Assert.Equal(pattern, wait.Pattern);
    }

    [Fact]
    public void BlockingWait_UniTask_Detected_Semantic()
    {
        var code = """
            namespace Cysharp.Threading.Tasks {
                public struct UniTask {
                    public UniTaskAwaiter GetAwaiter() => default;
                }
                public struct UniTaskAwaiter {
                    public bool IsCompleted => true;
                    public void GetResult() { }
                }
            }
            class C {
                void Foo() {
                    Cysharp.Threading.Tasks.UniTask task = default;
                    task.GetAwaiter().GetResult();
                }
            }
            """;
        var model = RoslynTestHelper.CreateSemanticModel(code);
        var errors = model.Compilation.GetDiagnostics()
            .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
            .ToList();
        Assert.Empty(errors);

        var typeDecl = model.SyntaxTree.GetRoot()
            .DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .First(td => td.Identifier.Text == "C");
        var result = AsyncFlowAnalyzer.Analyze(typeDecl, model);
        var wait = Assert.Single(result.BlockingWaits);
        Assert.Equal("GetAwaiter().GetResult()", wait.Pattern);
    }

    [Fact]
    public void BlockingWait_SyntaxOnly_GetAwaiterGetResult_Reported()
    {
        var code = """
            class C {
                void Foo() {
                    var task = GetTask();
                    task.GetAwaiter().GetResult();
                }
                object GetTask() => null!;
            }
            """;
        var result = Analyze(code);
        var wait = Assert.Single(result.BlockingWaits);
        Assert.Equal("GetAwaiter().GetResult()", wait.Pattern);
    }

    [Theory]
    [InlineData("var x = task.Result;")]
    [InlineData("task.Wait();")]
    public void BlockingWait_SyntaxOnly_ResultAndWait_NotReported(string statement)
    {
        var result = Analyze($$"""
            class C {
                void Foo() {
                    var task = GetTask();
                    {{statement}}
                }
                object GetTask() => null!;
            }
            """);
        Assert.Empty(result.BlockingWaits);
    }

    [Fact]
    public void BlockingWait_CustomResultProperty_NotDetected_Semantic()
    {
        var code = """
            class Box { public int Result; }
            class C {
                void Foo() {
                    var box = new Box();
                    var x = box.Result;
                }
            }
            """;
        var result = AnalyzeSemantic(code);
        Assert.Empty(result.BlockingWaits);
    }

    // --- Smell detector + SARIF wiring ---

    [Fact]
    public void AsyncFlowSmellDetector_BlockingTaskWait_LineMatchesOccurrence()
    {
        var code = """
            using System.Threading.Tasks;
            class C {
                void Foo() {
                    var task = Task.CompletedTask;
                    task.Wait();
                }
            }
            """;
        var model = RoslynTestHelper.CreateSemanticModel(code);
        var typeDecl = model.SyntaxTree.GetRoot()
            .DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .First(td => td.Identifier.Text == "C");
        var detected = new AsyncFlowSmellDetector().Detect(typeDecl, model).Single();

        Assert.Equal(CodeSmellKind.BlockingTaskWait, detected.Kind);
        Assert.NotNull(detected.Line);

        var flow = AsyncFlowAnalyzer.Analyze(typeDecl, model);
        Assert.Equal(flow.BlockingWaits[0].Line, detected.Line);
    }

    [Fact]
    public void NestedTypeOccurrences_AreNotCountedForOuterType()
    {
        const string code = """
            using System.Threading.Tasks;
            class Outer {
                class Inner {
                    async void Bad() { Task.Delay(1).GetAwaiter().GetResult(); }
                }
            }
            """;

        var outer = Analyze(code, "Outer");
        var inner = Analyze(code, "Inner");

        Assert.Empty(outer.AsyncVoidMethods);
        Assert.Empty(outer.BlockingWaits);
        Assert.Single(inner.AsyncVoidMethods);
        Assert.Single(inner.BlockingWaits);
    }
}
