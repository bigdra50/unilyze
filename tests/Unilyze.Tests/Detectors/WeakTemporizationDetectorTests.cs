using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Tests.Detectors;

public class WeakTemporizationDetectorTests
{
    const string UnityStub = """
        namespace UnityEngine
        {
            public class MonoBehaviour { }
        }
        """;

    const string NonUnityTransformStub = """
        class CustomTransform
        {
            public Vector3 position;
        }
        struct Vector3
        {
            public static Vector3 zero;
            public static Vector3 operator +(Vector3 a, Vector3 b) => default;
            public static Vector3 operator *(Vector3 a, float b) => default;
        }
        """;

    static (TypeDeclarationSyntax TypeDecl, Microsoft.CodeAnalysis.SemanticModel? Model) Parse(
        string code, string typeName, bool semantic)
    {
        var fullCode = UnityStub + code;
        if (semantic)
        {
            var model = RoslynTestHelper.CreateSemanticModel(fullCode);
            var typeDecl = model.SyntaxTree.GetRoot()
                .DescendantNodes()
                .OfType<TypeDeclarationSyntax>()
                .First(td => td.Identifier.Text == typeName);
            return (typeDecl, model);
        }

        return (RoslynTestHelper.GetType(fullCode, typeName), null);
    }

    static IReadOnlyList<WeakTemporizationFinding> Analyze(string code, string typeName = "Player", bool semantic = false)
    {
        var (typeDecl, model) = Parse(code, typeName, semantic);
        return WeakTemporizationAnalyzer.Analyze(typeDecl, model);
    }

    static IReadOnlyList<DetectedSmell> DetectSmells(string code, string typeName = "Player", bool semantic = false)
    {
        var (typeDecl, model) = Parse(code, typeName, semantic);
        return new WeakTemporizationSmellDetector().Detect(typeDecl, model);
    }

    static string PlayerWith(string method, string body) => $$"""
        class Player : UnityEngine.MonoBehaviour
        {
            Vector3 velocity;
            float speed;
            void {{method}}()
            {
                {{body}}
            }
        }
        """;

    [Theory]
    [InlineData("Update", "transform.position += velocity;")]
    [InlineData("LateUpdate", "transform.position += velocity;")]
    [InlineData("Update", "transform.position = transform.position + velocity;")]
    [InlineData("Update", "transform.Translate(velocity * speed);")]
    public void UnscaledMovement_Flags(string method, string body)
    {
        var findings = Analyze(PlayerWith(method, body));

        Assert.Contains(findings, f => f.MethodName == method);
    }

    [Theory]
    [InlineData("Update", "transform.position += velocity * UnityEngine.Time.deltaTime;")]
    [InlineData("Update", "var step = speed * UnityEngine.Time.deltaTime; transform.position += step;")]
    [InlineData("Update", "transform.Translate(velocity * speed * UnityEngine.Time.deltaTime);")]
    [InlineData("Update", "transform.position = UnityEngine.Vector3.zero;")]
    [InlineData("Update", "transform.position += new UnityEngine.Vector3(UnityEngine.Mathf.Sin(UnityEngine.Time.time), 0, 0);")]
    [InlineData("FixedUpdate", "transform.position += velocity;")]
    [InlineData("Move", "transform.position += velocity;")]
    public void ScaledOrNonFrameMovement_DoesNotFlag(string method, string body)
    {
        Assert.Empty(Analyze(PlayerWith(method, body)));
    }

    [Fact]
    public void NonMonoBehaviour_DoesNotFlag()
    {
        var findings = Analyze("""
            class Player
            {
                UnityEngine.Transform transform = new();
                Vector3 velocity;
                void Update()
                {
                    transform.position += velocity;
                }
            }
            """);

        Assert.Empty(findings);
    }

    [Fact]
    public void SyntaxOnly_DetectsViolation()
    {
        var smells = DetectSmells("""
            class Player : UnityEngine.MonoBehaviour
            {
                Vector3 velocity;
                void Update()
                {
                    transform.position += velocity;
                }
            }
            """, semantic: false);

        var smell = Assert.Single(smells);
        Assert.Equal(CodeSmellKind.WeakTemporization, smell.Kind);
        Assert.Equal(SmellSeverity.Warning, smell.Severity);
    }

    [Fact]
    public void Semantic_UserDefinedTransform_Suppresses()
    {
        var code = UnityStub + NonUnityTransformStub + """
            class Player : UnityEngine.MonoBehaviour
            {
                CustomTransform transform = new();
                Vector3 velocity;
                void Update()
                {
                    transform.position += velocity;
                }
            }
            """;

        var model = RoslynTestHelper.CreateSemanticModel(code);
        var typeDecl = model.SyntaxTree.GetRoot()
            .DescendantNodes()
            .OfType<TypeDeclarationSyntax>()
            .First(td => td.Identifier.Text == "Player");

        var findings = WeakTemporizationAnalyzer.Analyze(typeDecl, model);
        Assert.Empty(findings);
    }
}
