namespace Unilyze.DI;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class ZenjectRegistrationResolver
{
    internal static DIRegistration? ResolveSemantic(
        InvocationExpressionSyntax invocation, IMethodSymbol method)
    {
        var name = method.Name;

        switch (name)
        {
            case "Bind":
            {
                var (serviceType, serviceQualified) = method.TypeArguments.Length > 0
                    ? (method.TypeArguments[0].Name, DISymbolNaming.Qualify(method.TypeArguments[0]))
                    : ("Unknown", (string?)null);
                var (implType, implQualified) = TraceZenjectChain(invocation);
                return new DIRegistration(
                    serviceType, implType ?? serviceType,
                    serviceQualified, implQualified ?? serviceQualified);
            }
            case "BindInterfacesTo" or "BindInterfacesAndSelfTo":
            {
                var (implType, implQualified) = method.TypeArguments.Length > 0
                    ? (method.TypeArguments[0].Name, DISymbolNaming.Qualify(method.TypeArguments[0]))
                    : ("Unknown", (string?)null);
                return new DIRegistration(implType, implType, implQualified, implQualified);
            }
            default:
                return null;
        }
    }

    internal static DIRegistration? ResolveSyntactic(
        InvocationExpressionSyntax invocation, string methodName, IReadOnlyList<string> typeArgs)
    {
        switch (methodName)
        {
            case "Bind":
            {
                var serviceRaw = typeArgs.Count > 0 ? typeArgs[0] : "Unknown";
                var serviceType = DISymbolNaming.SimpleName(serviceRaw);
                var serviceQualified = DISymbolNaming.QualifiedFromSyntax(serviceRaw);
                var (implType, implQualified) = TraceZenjectChain(invocation);
                return new DIRegistration(
                    serviceType, implType ?? serviceType,
                    serviceQualified, implQualified ?? serviceQualified);
            }
            case "BindInterfacesTo" or "BindInterfacesAndSelfTo":
            {
                var implRaw = typeArgs.Count > 0 ? typeArgs[0] : "Unknown";
                var implType = DISymbolNaming.SimpleName(implRaw);
                var implQualified = DISymbolNaming.QualifiedFromSyntax(implRaw);
                return new DIRegistration(implType, implType, implQualified, implQualified);
            }
            default:
                return null;
        }
    }

    // Walks the fluent chain after Bind/BindInterfacesTo (e.g. .To<T>().AsSingle()).
    // Shared by the semantic and syntactic paths: the chain shape is purely syntactic,
    // so the impl type carries a qualified candidate only when written fully qualified.
    private static (string? ImplType, string? ImplQualified) TraceZenjectChain(
        InvocationExpressionSyntax startInvocation)
    {
        string? implType = null;
        string? implQualified = null;

        var current = startInvocation.Parent;
        while (current is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax chainInvocation } memberAccess)
        {
            ApplyZenjectChainLink(memberAccess.Name, ref implType, ref implQualified);
            current = chainInvocation.Parent;
        }

        return (implType, implQualified);
    }

    private static void ApplyZenjectChainLink(
        SimpleNameSyntax chainName, ref string? implType, ref string? implQualified)
    {
        if (chainName is GenericNameSyntax { Identifier.Text: "To", TypeArgumentList.Arguments: [var firstArg, ..] })
        {
            var raw = firstArg.ToString();
            implType = DISymbolNaming.SimpleName(raw);
            implQualified = DISymbolNaming.QualifiedFromSyntax(raw);
        }
    }
}
