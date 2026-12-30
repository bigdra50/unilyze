namespace Unilyze.Unity;

internal static class SerializedReferenceTargetResolver
{
    public static bool TryResolveTypeId(
        UnityObjectReference reference,
        UnityAssetParseResult currentParsed,
        SerializedReferenceScanContext context,
        out string toTypeId)
    {
        toTypeId = null!;
        var parsed = currentParsed;
        if (reference.Guid is not null
            && (!context.GuidIndex.TryGetAssetPath(reference.Guid, out var targetAsset)
                || !context.TryGetParsedAsset(targetAsset, out parsed)))
            return false;

        return parsed.MonoBehaviours.TryGetValue(reference.FileId, out var block)
            && context.GuidIndex.TryGetTypeId(block.ScriptGuid, out toTypeId);
    }
}
