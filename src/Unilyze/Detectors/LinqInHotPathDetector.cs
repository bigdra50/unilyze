using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Detectors;

internal sealed class LinqInHotPathDetector : ISmellDetector
{
    static readonly HashSet<string> LinqOperatorNames = new(StringComparer.Ordinal)
    {
        "Where", "Select", "SelectMany", "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending",
        "GroupBy", "ToList", "ToArray", "ToDictionary", "ToHashSet", "First", "FirstOrDefault",
        "Last", "LastOrDefault", "Single", "SingleOrDefault", "Any", "All", "Count", "Sum", "Min",
        "Max", "Average", "Aggregate", "Distinct", "Concat", "Union", "Intersect", "Except", "Zip",
        "Skip", "Take", "Reverse", "Contains",
    };

    public IReadOnlyList<DetectedSmell> Detect(TypeDeclarationSyntax typeDecl, SemanticModel? model) =>
        UnityHotPathScanHelpers.Scan(typeDecl, model, ScanMethod);

    static void ScanMethod(UnityHotPathScanHelpers.HotPathMethodScan scan)
    {
        foreach (var node in scan.ScanRoot.DescendantNodes())
            TryDetect(node, scan);
    }

    static void TryDetect(SyntaxNode node, UnityHotPathScanHelpers.HotPathMethodScan scan)
    {
        string what;
        if (node is QueryExpressionSyntax)
            what = "query";
        else if (node is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax memberAccess } invocation
                 && !invocation.Ancestors().OfType<QueryExpressionSyntax>().Any()
                 && IsLinqInvocation(invocation, memberAccess, scan.Model))
            what = $"'{memberAccess.Name.Identifier.Text}'";
        else
            return;

        scan.Smells.Add(UnityHotPathScanHelpers.CreateSmell(
            CodeSmellKind.LinqInHotPath,
            scan.TypeName,
            scan.MethodName,
            $"LINQ {what} in hot-path method '{scan.MethodName}'",
            node));
    }

    static bool IsLinqInvocation(
        InvocationExpressionSyntax invocation,
        MemberAccessExpressionSyntax memberAccess,
        SemanticModel? model)
    {
        if (model is not null)
        {
            var symbol = model.GetSymbolInfo(invocation).Symbol as IMethodSymbol;
            if (symbol is not null)
                return IsLinqContainingType(symbol.ContainingType);
        }

        return LinqOperatorNames.Contains(memberAccess.Name.Identifier.Text);
    }

    static bool IsLinqContainingType(INamedTypeSymbol? type) =>
        type?.Name is "Enumerable" or "Queryable"
        && type.ContainingNamespace?.ToDisplayString() == "System.Linq";
}
