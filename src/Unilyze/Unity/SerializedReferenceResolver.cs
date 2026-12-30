using Unilyze.Pipeline;
namespace Unilyze.Unity;

internal static class SerializedReferenceResolver
{
    public static IReadOnlyList<TypeDependency> Resolve(
        string assetsDir,
        IReadOnlyList<TypeNodeInfo> types,
        IReadOnlyList<string>? excludeDirectories,
        bool applyAnyDepthExcludes)
    {
        var guidIndex = UnityAssetGuidIndex.Build(
            assetsDir, types, excludeDirectories, applyAnyDepthExcludes);
        var serializedFields = SerializedReferenceFieldIndex.Build(types);
        if (serializedFields.Count == 0)
            return [];

        var context = new SerializedReferenceScanContext(guidIndex, serializedFields);
        var edges = new HashSet<(string FromTypeId, string ToTypeId)>();

        foreach (var assetFile in UnitySerializedAssetEnumerator.Enumerate(
                     assetsDir, excludeDirectories, applyAnyDepthExcludes))
        {
            if (!context.TryGetParsedAsset(assetFile, out var parsed))
                continue;
            SerializedReferenceEdgeCollector.CollectFromAsset(parsed, context, edges);
        }

        var typeById = types.ToDictionary(TypeIdentity.GetTypeId, StringComparer.Ordinal);
        return edges
            .Select(edge => new TypeDependency(
                typeById[edge.FromTypeId].Name,
                typeById[edge.ToTypeId].Name,
                DependencyKind.SerializedReference,
                edge.FromTypeId,
                edge.ToTypeId))
            .ToList();
    }
}
