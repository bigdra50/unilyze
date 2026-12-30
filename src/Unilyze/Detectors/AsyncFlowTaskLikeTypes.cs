namespace Unilyze.Detectors;

using Microsoft.CodeAnalysis;

internal static class AsyncFlowTaskLikeTypes
{
    public static bool IsTaskLike(ITypeSymbol type) =>
        type is INamedTypeSymbol
        && (type.ContainingNamespace?.ToDisplayString(), type.Name) is
            ("System.Threading.Tasks", "Task" or "ValueTask")
            or ("Cysharp.Threading.Tasks", "UniTask");
}
