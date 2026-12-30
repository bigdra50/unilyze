using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Tests.Unity;

public class UnityContextClassifierTests
{
    const string UnityStub = """
        namespace UnityEngine
        {
            public class MonoBehaviour { }
        }
        """;

    static (TypeDeclarationSyntax TypeDecl, SemanticModel? Model) Parse(
        string code,
        string typeName = "Player",
        bool semantic = true)
    {
        var fullCode = semantic ? UnityStub + code : code;
        if (semantic)
        {
            var model = RoslynTestHelper.CreateSemanticModel(fullCode);
            var typeDecl = model.SyntaxTree.GetRoot()
                .DescendantNodes()
                .OfType<TypeDeclarationSyntax>()
                .First(td => td.Identifier.Text == typeName);
            return (typeDecl, model);
        }

        var typeDeclOnly = RoslynTestHelper.GetType(fullCode, typeName);
        return (typeDeclOnly, null);
    }

    [Theory]
    [InlineData("""
        namespace UnityEngine { public class ScriptableObject { } }
        class Player : UnityEngine.ScriptableObject { }
        """, true, nameof(TypeRole.ScriptableObject))]
    [InlineData("""
        namespace UnityEditor { public class Editor { } }
        class Player : UnityEditor.Editor { }
        """, true, nameof(TypeRole.EditorExtension))]
    [InlineData("[CustomEditor(typeof(object))] class Player { }", false, nameof(TypeRole.EditorExtension))]
    [InlineData("class Player { }", true, nameof(TypeRole.PlainCSharp))]
    public void ClassifyRole_FromBaseTypeOrAttribute(string code, bool semantic, string role)
    {
        var (typeDecl, model) = Parse(code, semantic: semantic);

        Assert.Equal(role, UnityContextClassifier.ClassifyRole(typeDecl, model).ToString());
    }

    // Without a semantic model only the direct base name is visible.
    [Theory]
    [InlineData("class Player : UnityEngine.MonoBehaviour { }", true, true)]
    [InlineData("class BaseView : UnityEngine.MonoBehaviour { } class Player : BaseView { }", true, true)]
    [InlineData("class Player : MonoBehaviour { }", false, true)]
    [InlineData("class BaseView : MonoBehaviour { } class Player : BaseView { }", false, false)]
    [InlineData("class Player { }", true, false)]
    public void Classify_IsMonoBehaviour(string code, bool semantic, bool expected)
    {
        var (typeDecl, model) = Parse(code, semantic: semantic);

        Assert.Equal(expected, UnityContextClassifier.Classify(typeDecl, model).IsMonoBehaviour);
    }

    [Fact]
    public void Classify_CoroutineMethod_IsHotPath()
    {
        var (typeDecl, model) = Parse("""
            using System.Collections;
            class Player : UnityEngine.MonoBehaviour
            {
                IEnumerator MyCoroutine() { yield break; }
            }
            """);

        var context = UnityContextClassifier.Classify(typeDecl, model);

        Assert.True(context.IsMonoBehaviour);
        Assert.Contains("MyCoroutine", context.HotPathMethodNames);
    }

    [Fact]
    public void Classify_LifecycleMethods_AreNotHotPath()
    {
        var (typeDecl, model) = Parse("""
            class Player : UnityEngine.MonoBehaviour
            {
                void Awake() { }
                void Start() { }
                void Update() { }
            }
            """);

        var context = UnityContextClassifier.Classify(typeDecl, model);

        Assert.Contains("Update", context.HotPathMethodNames);
        Assert.DoesNotContain("Awake", context.HotPathMethodNames);
        Assert.DoesNotContain("Start", context.HotPathMethodNames);
    }

    [Fact]
    public void Classify_AllBuiltInHotPathMethods_AreCollected()
    {
        var (typeDecl, model) = Parse("""
            class Player : UnityEngine.MonoBehaviour
            {
                void Update() { }
                void FixedUpdate() { }
                void LateUpdate() { }
                void OnGUI() { }
            }
            """);

        var context = UnityContextClassifier.Classify(typeDecl, model);

        Assert.Contains("Update", context.HotPathMethodNames);
        Assert.Contains("FixedUpdate", context.HotPathMethodNames);
        Assert.Contains("LateUpdate", context.HotPathMethodNames);
        Assert.Contains("OnGUI", context.HotPathMethodNames);
    }
}
