using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unilyze.Pipeline;

// Lookup tables from syntax trees, shared by BaseTypeResolver and SemanticEnricher.
internal static class SyntaxLookups
{
    internal static Dictionary<string, SyntaxTree> BuildTreeLookup(
        CompilationResult compilationResult,
        IReadOnlyList<SyntaxTree> syntaxTrees)
    {
        var treeByPath = new Dictionary<string, SyntaxTree>(StringComparer.Ordinal);
        var sourceSet = compilationResult.Compilation?.SyntaxTrees ?? syntaxTrees;
        foreach (var tree in sourceSet)
        {
            if (!string.IsNullOrEmpty(tree.FilePath))
                treeByPath.TryAdd(Path.GetFullPath(tree.FilePath), tree);
        }
        return treeByPath;
    }

    // Every declaration of each type; partial types have several, possibly in several files.
    // The first is the one at the type's own FilePath.
    internal static Dictionary<string, IReadOnlyList<TypeDeclarationSyntax>> BuildTypeDeclLookup(
        IReadOnlyList<TypeNodeInfo> allTypes,
        Dictionary<string, SyntaxTree> treeByPath)
    {
        var declsByFile = new Dictionary<(string Path, string Assembly), ILookup<string, TypeDeclarationSyntax>>();
        var typeDeclLookup = new Dictionary<string, IReadOnlyList<TypeDeclarationSyntax>>();
        foreach (var type in allTypes)
        {
            if (type.Kind is "enum" or "delegate") continue;

            var typeId = TypeIdentity.GetTypeId(type);
            var typeDecls = GetDeclaringFiles(type)
                .SelectMany(path => GetDeclarations(path, type.Assembly)[typeId])
                .ToList();
            if (typeDecls.Count > 0)
                typeDeclLookup.TryAdd(typeId, typeDecls);
        }
        return typeDeclLookup;

        ILookup<string, TypeDeclarationSyntax> GetDeclarations(string path, string assembly)
        {
            if (!declsByFile.TryGetValue((path, assembly), out var decls))
            {
                var nodes = treeByPath.TryGetValue(path, out var tree) ? tree.GetRoot().DescendantNodes() : [];
                decls = nodes.OfType<TypeDeclarationSyntax>()
                    .ToLookup(td => TypeIdentity.CreateTypeId(td, assembly), StringComparer.Ordinal);
                declsByFile[(path, assembly)] = decls;
            }
            return decls;
        }
    }

    static IEnumerable<string> GetDeclaringFiles(TypeNodeInfo type) =>
        (type.Declarations ?? [])
            .Select(d => d.SourceFile)
            .Prepend(type.FilePath)
            .Where(path => !string.IsNullOrEmpty(path))
            .Select(path => Path.GetFullPath(path!))
            .Distinct(StringComparer.Ordinal);
}
