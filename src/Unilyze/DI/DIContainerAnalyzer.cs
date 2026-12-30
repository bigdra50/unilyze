namespace Unilyze.DI;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal sealed record DIRegistration(
    string ServiceType,
    string ImplementationType,
    string? ServiceTypeQualified = null,
    string? ImplementationTypeQualified = null);

internal static class DIContainerAnalyzer
{
    public static IReadOnlyList<DIRegistration> Analyze(
        IReadOnlyList<SyntaxTree> syntaxTrees,
        Compilation? compilation)
    {
        var results = new List<DIRegistration>();

        foreach (var tree in syntaxTrees)
        {
            var model = compilation?.GetSemanticModel(tree);
            var root = tree.GetRoot();

            CollectInvocationRegistrations(root, model, results);
            CollectInjectAttributes(root, model, results);
        }

        return results;
    }

    static void CollectInvocationRegistrations(
        SyntaxNode root, SemanticModel? model, List<DIRegistration> results)
    {
        foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var reg = model is not null
                ? TryResolveSemantic(invocation, model)
                : TryResolveSyntactic(invocation);

            if (reg is not null)
                results.Add(reg);
        }
    }

    static DIRegistration? TryResolveSemantic(
        InvocationExpressionSyntax invocation, SemanticModel model)
    {
        var symbolInfo = model.GetSymbolInfo(invocation);

        // The invocation does not bind to any method (e.g. VContainer/Zenject is an
        // external package not referenced in the compilation, so the receiver is
        // object/unresolved). Fall back to name-based matching so DI edges are still
        // detected. A resolved-but-foreign method symbol is treated as authoritative
        // negative below, preventing false positives from unrelated Register/Bind APIs.
        if (symbolInfo.Symbol is not IMethodSymbol methodSymbol)
            return TryResolveSyntactic(invocation);

        var containingNs = GetRootNamespace(methodSymbol.ContainingType);

        return containingNs switch
        {
            "VContainer" => VContainerRegistrationResolver.ResolveSemantic(invocation, methodSymbol),
            "Zenject" => ZenjectRegistrationResolver.ResolveSemantic(invocation, methodSymbol),
            _ => null
        };
    }

    static string GetRootNamespace(INamedTypeSymbol? type)
    {
        if (type is null) return "";
        var ns = type.ContainingNamespace;
        while (ns is { IsGlobalNamespace: false })
        {
            if (ns.ContainingNamespace is { IsGlobalNamespace: true })
                return ns.Name;
            ns = ns.ContainingNamespace;
        }
        return "";
    }

    static DIRegistration? TryResolveSyntactic(InvocationExpressionSyntax invocation)
    {
        var name = invocation.Expression switch
        {
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name,
            SimpleNameSyntax simpleName => simpleName,
            _ => null
        };
        if (name is null) return null;

        var methodName = name.Identifier.Text;
        IReadOnlyList<string> typeArgs = name is GenericNameSyntax generic
            ? generic.TypeArgumentList.Arguments.Select(a => a.ToString()).ToList()
            : [];

        return VContainerRegistrationResolver.ResolveSyntactic(invocation, methodName, typeArgs)
            ?? ZenjectRegistrationResolver.ResolveSyntactic(invocation, methodName, typeArgs);
    }

    static void CollectInjectAttributes(
        SyntaxNode root, SemanticModel? model, List<DIRegistration> results)
    {
        foreach (var attrSyntax in root.DescendantNodes().OfType<AttributeSyntax>())
        {
            var attrName = attrSyntax.Name.ToString();
            if (!IsInjectAttribute(attrName, attrSyntax, model))
                continue;

            foreach (var targetType in GetInjectTargetTypes(attrSyntax))
                results.Add(new DIRegistration(targetType, targetType));
        }
    }

    static bool IsInjectAttribute(string attrName, AttributeSyntax attrSyntax, SemanticModel? model)
    {
        if (attrName is not ("Inject" or "InjectAttribute"
            or "VContainer.Inject" or "VContainer.InjectAttribute"
            or "Zenject.Inject" or "Zenject.InjectAttribute"
            or "Zenject.InjectOptional" or "Zenject.InjectOptionalAttribute"))
            return false;

        if (model is null)
            return true;

        var symbolInfo = model.GetSymbolInfo(attrSyntax);
        if (symbolInfo.Symbol is IMethodSymbol ctorSymbol)
        {
            var ns = GetRootNamespace(ctorSymbol.ContainingType);
            return ns is "VContainer" or "Zenject";
        }

        return true;
    }

    static IEnumerable<string> GetInjectTargetTypes(AttributeSyntax attrSyntax)
    {
        var parent = attrSyntax.Parent?.Parent;
        return parent switch
        {
            FieldDeclarationSyntax field => [field.Declaration.Type.ToString()],
            PropertyDeclarationSyntax prop => [prop.Type.ToString()],
            // Methods and constructors are injected through their parameters
            BaseMethodDeclarationSyntax method => method.ParameterList.Parameters
                .Select(p => p.Type?.ToString() ?? "Unknown"),
            ParameterSyntax param => [param.Type?.ToString() ?? "Unknown"],
            _ => ["Unknown"]
        };
    }
}
