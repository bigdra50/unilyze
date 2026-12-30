using Unilyze.Detectors;
using Unilyze.Pipeline;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Unity;

internal sealed record UnityTypeContext(bool IsMonoBehaviour, IReadOnlySet<string> HotPathMethodNames);

internal static class UnityContextClassifier
{
    static readonly HashSet<string> AlwaysHotPathMethods = new(StringComparer.Ordinal)
    {
        "Update", "FixedUpdate", "LateUpdate", "OnGUI"
    };

    static readonly IReadOnlySet<string> EmptyHotPath = new HashSet<string>();

    public static UnityTypeContext Classify(TypeDeclarationSyntax typeDecl, SemanticModel? model)
    {
        if (!IsMonoBehaviour(typeDecl, model))
            return new UnityTypeContext(false, EmptyHotPath);

        return new UnityTypeContext(true, CollectHotPathMethodNames(typeDecl, model));
    }

    public static TypeRole ClassifyRole(TypeDeclarationSyntax typeDecl, SemanticModel? model)
    {
        if (IsEditorExtension(typeDecl, model))
            return TypeRole.EditorExtension;
        if (IsMonoBehaviour(typeDecl, model))
            return TypeRole.MonoBehaviour;
        if (IsScriptableObject(typeDecl, model))
            return TypeRole.ScriptableObject;
        return TypeRole.PlainCSharp;
    }

    public static TypeRole ClassifyRole(TypeNodeInfo typeInfo, TypeDeclarationSyntax? typeDecl, SemanticModel? model)
    {
        if (typeDecl is not null)
            return ClassifyRole(typeDecl, model);

        if (HasCustomEditorAttribute(typeInfo.Attributes))
            return TypeRole.EditorExtension;
        if (IsDirectBaseName(typeInfo.BaseType, "MonoBehaviour"))
            return TypeRole.MonoBehaviour;
        if (IsDirectBaseName(typeInfo.BaseType, "ScriptableObject"))
            return TypeRole.ScriptableObject;
        return TypeRole.PlainCSharp;
    }

    static bool IsEditorExtension(TypeDeclarationSyntax typeDecl, SemanticModel? model) =>
        HasCustomEditorAttribute(typeDecl.AttributeLists)
        || DerivesFrom(typeDecl, model, "UnityEditor", "Editor", "EditorWindow");

    static bool IsScriptableObject(TypeDeclarationSyntax typeDecl, SemanticModel? model) =>
        DerivesFrom(typeDecl, model, "UnityEngine", "ScriptableObject");

    static bool IsMonoBehaviour(TypeDeclarationSyntax typeDecl, SemanticModel? model) =>
        DerivesFrom(typeDecl, model, "UnityEngine", "MonoBehaviour");

    // Without a semantic model only the names in the base list are known.
    static bool DerivesFrom(TypeDeclarationSyntax typeDecl, SemanticModel? model, string ns, params string[] names)
    {
        if (model?.GetDeclaredSymbol(typeDecl) is not INamedTypeSymbol symbol)
        {
            return typeDecl.BaseList?.Types.Any(
                t => names.Contains(UnityHotPathScanHelpers.GetLastIdentifierSegment(t.Type))) == true;
        }

        for (var current = symbol.BaseType; current is not null; current = current.BaseType)
        {
            if (names.Contains(current.Name) && current.ContainingNamespace?.ToDisplayString() == ns)
                return true;
        }

        return false;
    }

    static bool HasCustomEditorAttribute(SyntaxList<AttributeListSyntax> attributeLists) =>
        attributeLists.SelectMany(list => list.Attributes)
            .Any(attr => IsCustomEditorName(UnityHotPathScanHelpers.GetLastIdentifierSegment(attr.Name)));

    static bool HasCustomEditorAttribute(IReadOnlyList<AttributeInfo> attributes) =>
        attributes.Any(attr => IsCustomEditorName(attr.Name.Split('.')[^1]));

    static bool IsCustomEditorName(string? name) =>
        name is "CustomEditor" or "CustomEditorForRenderPipeline";

    static bool IsDirectBaseName(string? baseType, string simpleName)
    {
        if (baseType is null)
            return false;

        var segment = baseType.Split('<')[0].Split('.')[^1];
        return segment == simpleName;
    }

    static IReadOnlySet<string> CollectHotPathMethodNames(
        TypeDeclarationSyntax typeDecl,
        SemanticModel? model)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in typeDecl.Members)
        {
            if (member is not MethodDeclarationSyntax method)
                continue;

            var name = method.Identifier.Text;
            if (AlwaysHotPathMethods.Contains(name) || IsCoroutineMethod(method, model))
                names.Add(name);
        }

        return names;
    }

    static bool IsCoroutineMethod(MethodDeclarationSyntax method, SemanticModel? model)
    {
        if (UnityHotPathScanHelpers.GetLastIdentifierSegment(method.ReturnType) == "IEnumerator")
            return true;

        if (model is null)
            return false;

        var returnType = model.GetTypeInfo(method.ReturnType).Type;
        return returnType is not null && IsIEnumerator(returnType);
    }

    static bool IsIEnumerator(ITypeSymbol returnType)
    {
        if (returnType.SpecialType == SpecialType.System_Collections_IEnumerator)
            return true;

        if (returnType.Name != "IEnumerator")
            return false;

        var ns = returnType.ContainingNamespace?.ToDisplayString();
        return ns is "System.Collections" or "global::System.Collections";
    }
}
