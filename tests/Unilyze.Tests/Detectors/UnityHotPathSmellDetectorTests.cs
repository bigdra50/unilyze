using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Tests.Detectors;

public class UnityHotPathSmellDetectorTests
{
    const string UnityStub = """
        namespace UnityEngine
        {
            public class MonoBehaviour { }
            public class Component { }
            public class Camera { public static Camera main; }
            public class Object
            {
                public static T FindObjectOfType<T>() => default;
            }
        }
        """;

    static readonly ISmellDetector[] Detectors =
    [
        new ExpensiveUnityApiInHotPathDetector(),
        new LinqInHotPathDetector(),
        new CollectionAllocationInHotPathDetector(),
        new StringConcatenationInHotPathDetector(),
    ];

    static (TypeDeclarationSyntax TypeDecl, SemanticModel? Model) Parse(
        string code,
        string typeName = "Player",
        bool semantic = true)
    {
        var fullCode = semantic ? UnityStub + code : code;
        if (semantic)
        {
            var tree = RoslynTestHelper.ParseCode(fullCode);
            var compilation = CSharpCompilation.Create(
                "Test",
                [tree],
                [
                    MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                    MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
                ],
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var model = compilation.GetSemanticModel(tree);
            var typeDecl = tree.GetRoot()
                .DescendantNodes()
                .OfType<TypeDeclarationSyntax>()
                .First(td => td.Identifier.Text == typeName);
            return (typeDecl, model);
        }

        var typeDeclOnly = RoslynTestHelper.GetType(fullCode, typeName);
        return (typeDeclOnly, null);
    }

    static List<DetectedSmell> DetectSmells(
        string code,
        string typeName = "Player",
        bool semantic = true)
    {
        var (typeDecl, model) = Parse(code, typeName, semantic);
        return Detectors.SelectMany(d => d.Detect(typeDecl, model)).ToList();
    }

    static List<DetectedSmell> Filter(List<DetectedSmell> smells, CodeSmellKind kind) =>
        smells.Where(s => s.Kind == kind).ToList();

    [Theory]
    [InlineData(nameof(CodeSmellKind.ExpensiveUnityApiInHotPath), "GetComponent<UnityEngine.Component>();")]
    [InlineData(nameof(CodeSmellKind.ExpensiveUnityApiInHotPath), "GetComponentInChildren<UnityEngine.Component>();")]
    [InlineData(nameof(CodeSmellKind.ExpensiveUnityApiInHotPath), "UnityEngine.Object.FindObjectOfType<UnityEngine.Component>();")]
    [InlineData(nameof(CodeSmellKind.ExpensiveUnityApiInHotPath), "var cam = UnityEngine.Camera.main;")]
    [InlineData(nameof(CodeSmellKind.CollectionAllocationInHotPath), "var list = new System.Collections.Generic.List<int>();")]
    [InlineData(nameof(CodeSmellKind.CollectionAllocationInHotPath), "var arr = new int[3];")]
    [InlineData(nameof(CodeSmellKind.CollectionAllocationInHotPath), "int[] arr = [1, 2];")]
    [InlineData(nameof(CodeSmellKind.StringConcatenationInHotPath), "var s = \"a\" + \"b\";")]
    [InlineData(nameof(CodeSmellKind.StringConcatenationInHotPath), "var s = $\"value {1}\";")]
    [InlineData(nameof(CodeSmellKind.StringConcatenationInHotPath), "var s = string.Format(\"{0}\", 1);")]
    public void Detect_StatementInUpdate_ReportsSmell(string kind, string statement)
    {
        var smells = Filter(DetectSmells($$"""
            class Player : UnityEngine.MonoBehaviour
            {
                void Update()
                {
                    {{statement}}
                }
            }
            """), Enum.Parse<CodeSmellKind>(kind));

        var smell = Assert.Single(smells);
        Assert.Equal("Update", smell.MethodName);
        Assert.Equal(SmellSeverity.Warning, smell.Severity);
        Assert.True(smell.Line > 0);
    }

    [Fact]
    public void Detect_LinqInUpdate_ReportsLinqInHotPath()
    {
        var smells = Filter(DetectSmells("""
            using System.Linq;
            class Player : UnityEngine.MonoBehaviour
            {
                void Update()
                {
                    var xs = new[] { 1, 2 }.Where(x => x > 0).ToList();
                }
            }
            """), CodeSmellKind.LinqInHotPath);

        Assert.NotEmpty(smells);
        Assert.All(smells, s => Assert.Equal("Update", s.MethodName));
        Assert.True(smells[0].Line > 0);
    }

    [Theory]
    [InlineData("Awake")]
    [InlineData("Start")]
    public void Detect_GetComponentInSetupMethod_DoesNotReport(string method)
    {
        var smells = Filter(DetectSmells($$"""
            class Player : UnityEngine.MonoBehaviour
            {
                void {{method}}()
                {
                    GetComponent<UnityEngine.Component>();
                }
            }
            """), CodeSmellKind.ExpensiveUnityApiInHotPath);

        Assert.Empty(smells);
    }

    [Fact]
    public void Detect_GetComponentInPlainClass_DoesNotReport()
    {
        var smells = Filter(DetectSmells("""
            class PlainClass
            {
                void Update()
                {
                    GetComponent<object>();
                }

                void GetComponent<T>() { }
            }
            """, typeName: "PlainClass"), CodeSmellKind.ExpensiveUnityApiInHotPath);

        Assert.Empty(smells);
    }

    [Fact]
    public void Detect_GetComponentOnNonUnityType_DoesNotReport()
    {
        var smells = Filter(DetectSmells("""
            class Helper
            {
                public void GetComponent<T>() { }
            }

            class Player : UnityEngine.MonoBehaviour
            {
                void Update()
                {
                    new Helper().GetComponent<int>();
                }
            }
            """), CodeSmellKind.ExpensiveUnityApiInHotPath);

        Assert.Empty(smells);
    }

    [Fact]
    public void Detect_SyntaxOnly_GetComponentInUpdate_ReportsByName()
    {
        var smells = Filter(DetectSmells("""
            class MonoBehaviour { }
            class Player : MonoBehaviour
            {
                void Update()
                {
                    GetComponent<object>();
                }

                void GetComponent<T>() { }
            }
            """, semantic: false), CodeSmellKind.ExpensiveUnityApiInHotPath);

        Assert.Single(smells);
        Assert.Equal("Update", smells[0].MethodName);
    }

    [Theory]
    [InlineData("\"a\" + n + \"b\" + n", 1)]
    [InlineData("\"a\" + (n + \"b\") + n", 1)]
    [InlineData("\"a\" + F(\"b\" + n)", 2)]
    public void Detect_ConcatChain_ReportsOncePerConcatCall(string expression, int expected)
    {
        var smells = Filter(DetectSmells($$"""
            class Player : UnityEngine.MonoBehaviour
            {
                static string F(string s) => s;
                void Update() { int n = 1; var s = {{expression}}; }
            }
            """), CodeSmellKind.StringConcatenationInHotPath);

        Assert.Equal(expected, smells.Count);
    }
}
