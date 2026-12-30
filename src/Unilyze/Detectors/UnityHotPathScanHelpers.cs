using Unilyze.Unity;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Detectors;

internal static class UnityHotPathScanHelpers
{
    internal sealed record HotPathMethodScan(
        SyntaxNode ScanRoot,
        string TypeName,
        string MethodName,
        SemanticModel? Model,
        List<DetectedSmell> Smells);

    internal static IReadOnlyList<DetectedSmell> Scan(
        TypeDeclarationSyntax typeDecl,
        SemanticModel? model,
        Action<HotPathMethodScan> scanMethod)
    {
        var context = UnityContextClassifier.Classify(typeDecl, model);
        if (!context.IsMonoBehaviour)
            return [];

        var typeName = SmellDetectorHelpers.GetTypeName(typeDecl);
        var smells = new List<DetectedSmell>();
        foreach (var method in typeDecl.Members.OfType<MethodDeclarationSyntax>())
        {
            var methodName = method.Identifier.Text;
            if (!context.HotPathMethodNames.Contains(methodName))
                continue;

            if (((SyntaxNode?)method.Body ?? method.ExpressionBody) is { } scanRoot)
                scanMethod(new HotPathMethodScan(scanRoot, typeName, methodName, model, smells));
        }

        return smells;
    }

    internal static DetectedSmell CreateSmell(
        CodeSmellKind kind,
        string typeName,
        string methodName,
        string message,
        SyntaxNode node) =>
        new(
            kind,
            SmellSeverity.Warning,
            typeName,
            methodName,
            message,
            node.GetLocation().GetLineSpan().StartLinePosition.Line + 1);

    internal static string? GetLastIdentifierSegment(TypeSyntax typeSyntax) =>
        typeSyntax switch
        {
            IdentifierNameSyntax id => id.Identifier.Text,
            QualifiedNameSyntax qual => qual.Right.Identifier.Text,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.Text,
            GenericNameSyntax gen => gen.Identifier.Text,
            _ => null,
        };

    internal static bool IsUnityEngineNamespace(INamespaceSymbol? ns)
    {
        var display = ns?.ToDisplayString();
        return display == "UnityEngine"
            || display?.StartsWith("UnityEngine.", StringComparison.Ordinal) == true;
    }
}
