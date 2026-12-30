using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Pipeline;

internal static class TypeDeclarationExtensions
{
    // Nested types are analyzed on their own, so their nodes must not count for the outer type too.
    internal static IEnumerable<TNode> DescendantsOutsideNestedTypes<TNode>(this TypeDeclarationSyntax typeDecl)
        where TNode : SyntaxNode =>
        typeDecl.DescendantNodes(node => node == typeDecl || node is not BaseTypeDeclarationSyntax).OfType<TNode>();
}
