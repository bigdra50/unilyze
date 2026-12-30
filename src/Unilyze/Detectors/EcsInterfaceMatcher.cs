using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Detectors;

internal static class EcsInterfaceMatcher
{
    internal static bool IsEcsSystem(TypeDeclarationSyntax typeDecl, SemanticModel? model)
        => IsStructImplementing(typeDecl, model, "ISystem");

    internal static bool IsEcsJob(TypeDeclarationSyntax typeDecl, SemanticModel? model)
        => IsStructImplementing(typeDecl, model, "IJobEntity", "IJobChunk");

    internal static bool IsEcsComponentData(TypeDeclarationSyntax typeDecl, SemanticModel? model)
        => IsStructImplementing(typeDecl, model, "IComponentData");

    static bool IsStructImplementing(
        TypeDeclarationSyntax typeDecl, SemanticModel? model, params string[] interfaceNames)
    {
        if (typeDecl is not StructDeclarationSyntax)
            return false;

        return model?.GetDeclaredSymbol(typeDecl) is INamedTypeSymbol symbol
            ? symbol.AllInterfaces.Any(i => interfaceNames.Contains(i.Name) && IsUnityEntitiesType(i))
            : ImplementsInterfaceSyntax(typeDecl, interfaceNames);
    }

    internal static bool ImplementsInterfaceName(IReadOnlyList<string> interfaces, string interfaceName)
    {
        foreach (var iface in interfaces)
        {
            var segment = iface.Split('<')[0].Split('.')[^1];
            if (segment == interfaceName)
                return true;
        }

        return false;
    }

    internal static bool ImplementsJobInterfaceName(IReadOnlyList<string> interfaces)
        => ImplementsInterfaceName(interfaces, "IJobEntity")
           || ImplementsInterfaceName(interfaces, "IJobChunk");

    static bool ImplementsInterfaceSyntax(TypeDeclarationSyntax typeDecl, string[] interfaceNames)
    {
        if (typeDecl.BaseList is null)
            return false;

        foreach (var baseType in typeDecl.BaseList.Types)
        {
            var segment = UnityHotPathScanHelpers.GetLastIdentifierSegment(baseType.Type);
            if (segment is not null && interfaceNames.Contains(segment))
                return true;
        }

        return false;
    }

    static bool IsUnityEntitiesType(INamedTypeSymbol type)
        => type.ContainingNamespace is { Name: "Entities", ContainingNamespace.Name: "Unity" };
}
