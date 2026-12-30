using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Metrics;

internal static class RfcCalculator
{
    public static int Calculate(TypeDeclarationSyntax typeDecl, SemanticModel? model)
    {
        return model is not null
            ? CalculateSemantic(typeDecl, model)
            : CalculateSyntactic(typeDecl);
    }

    static int CalculateSemantic(TypeDeclarationSyntax typeDecl, SemanticModel model)
    {
        var members = GetMethodsAndConstructors(typeDecl);
        var calledMethods = new HashSet<ISymbol>(SymbolEqualityComparer.Default);

        foreach (var member in members)
            CollectInvokedSymbols(member, model, calledMethods);

        return members.Count + calledMethods.Count;
    }

    static List<MemberDeclarationSyntax> GetMethodsAndConstructors(TypeDeclarationSyntax typeDecl) =>
        typeDecl.Members
            .Where(m => m is MethodDeclarationSyntax or ConstructorDeclarationSyntax)
            .ToList();

    static void CollectInvokedSymbols(SyntaxNode memberNode, SemanticModel model, HashSet<ISymbol> calledMethods)
    {
        foreach (var invocation in memberNode.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var symbolInfo = model.GetSymbolInfo(invocation);
            if (symbolInfo.Symbol is IMethodSymbol methodSymbol)
            {
                calledMethods.Add(methodSymbol.OriginalDefinition);
            }
        }
    }

    static int CalculateSyntactic(TypeDeclarationSyntax typeDecl)
    {
        var members = GetMethodsAndConstructors(typeDecl);
        var invokedNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var member in members)
        {
            foreach (var invocation in member.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var name = ExtractInvocationName(invocation);
                if (name is not null)
                    invokedNames.Add(name);
            }
        }

        return members.Count + invokedNames.Count;
    }

    static string? ExtractInvocationName(InvocationExpressionSyntax invocation)
    {
        return invocation.Expression switch
        {
            IdentifierNameSyntax id => id.Identifier.Text,
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.Text,
            GenericNameSyntax generic => generic.Identifier.Text,
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.Text,
            _ => invocation.Expression.ToString()
        };
    }
}
