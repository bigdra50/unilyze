namespace Unilyze.DI;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static class VContainerRegistrationResolver
{
    internal static DIRegistration? ResolveSemantic(
        InvocationExpressionSyntax invocation, IMethodSymbol method)
    {
        var name = method.Name;

        switch (name)
        {
            case "Register":
            {
                var typeArgs = method.TypeArguments;
                if (typeArgs.Length is 1 or 2)
                    return new DIRegistration(
                        typeArgs[0].Name, typeArgs[^1].Name,
                        DISymbolNaming.Qualify(typeArgs[0]), DISymbolNaming.Qualify(typeArgs[^1]));
                return null;
            }
            case "RegisterInstance":
            {
                var (implType, implQualified) = method.TypeArguments.Length > 0
                    ? (method.TypeArguments[0].Name, DISymbolNaming.Qualify(method.TypeArguments[0]))
                    : InferInstanceType(invocation, method);
                return new DIRegistration(implType, implType, implQualified, implQualified);
            }
            case "RegisterFactory":
            {
                var (factoryType, factoryQualified) = method.TypeArguments.Length > 0
                    ? (method.TypeArguments[0].Name, DISymbolNaming.Qualify(method.TypeArguments[0]))
                    : ("Unknown", (string?)null);
                return new DIRegistration(factoryType, factoryType, factoryQualified, factoryQualified);
            }
            default:
                return null;
        }
    }

    private static (string Name, string? Qualified) InferInstanceType(
        InvocationExpressionSyntax invocation, IMethodSymbol method)
    {
        if (invocation.ArgumentList.Arguments.Count > 0)
        {
            var argType = method.Parameters.FirstOrDefault()?.Type;
            if (argType is not null)
                return (argType.Name, DISymbolNaming.Qualify(argType));
        }
        return ("Unknown", null);
    }

    internal static DIRegistration? ResolveSyntactic(
        InvocationExpressionSyntax invocation, string methodName, IReadOnlyList<string> typeArgs)
    {
        switch (methodName)
        {
            case "Register":
            {
                if (typeArgs.Count is 1 or 2)
                    return new DIRegistration(
                        DISymbolNaming.SimpleName(typeArgs[0]), DISymbolNaming.SimpleName(typeArgs[^1]),
                        DISymbolNaming.QualifiedFromSyntax(typeArgs[0]), DISymbolNaming.QualifiedFromSyntax(typeArgs[^1]));
                return null;
            }
            case "RegisterInstance":
            {
                var instType = typeArgs.Count > 0 ? typeArgs[0] : InferInstanceTypeSyntactic(invocation);
                return new DIRegistration(
                    DISymbolNaming.SimpleName(instType), DISymbolNaming.SimpleName(instType),
                    DISymbolNaming.QualifiedFromSyntax(instType), DISymbolNaming.QualifiedFromSyntax(instType));
            }
            case "RegisterFactory":
            {
                var factoryType = typeArgs.Count > 0 ? typeArgs[0] : "Unknown";
                return new DIRegistration(
                    DISymbolNaming.SimpleName(factoryType), DISymbolNaming.SimpleName(factoryType),
                    DISymbolNaming.QualifiedFromSyntax(factoryType), DISymbolNaming.QualifiedFromSyntax(factoryType));
            }
            default:
                return null;
        }
    }

    private static string InferInstanceTypeSyntactic(InvocationExpressionSyntax invocation)
    {
        if (invocation.ArgumentList.Arguments.Count > 0)
        {
            return invocation.ArgumentList.Arguments[0].Expression switch
            {
                ObjectCreationExpressionSyntax creation => creation.Type.ToString(),
                CastExpressionSyntax cast => cast.Type.ToString(),
                var expression => expression.ToString()
            };
        }

        return "Unknown";
    }
}
