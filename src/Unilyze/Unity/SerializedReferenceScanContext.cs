namespace Unilyze.Unity;

internal sealed class SerializedReferenceScanContext(
    UnityAssetGuidIndex guidIndex,
    IReadOnlyDictionary<string, HashSet<string>> serializedFields)
{
    readonly Dictionary<string, UnityAssetParseResult> _parseCache = new(StringComparer.OrdinalIgnoreCase);

    public UnityAssetGuidIndex GuidIndex { get; } = guidIndex;
    public IReadOnlyDictionary<string, HashSet<string>> SerializedFields { get; } = serializedFields;

    public bool TryGetParsedAsset(string assetFile, out UnityAssetParseResult parsed)
    {
        if (_parseCache.TryGetValue(assetFile, out parsed!))
            return true;

        var parsedResult = UnitySceneReferenceParser.TryParseFile(assetFile);
        if (parsedResult is null)
            return false;

        _parseCache[assetFile] = parsedResult;
        parsed = parsedResult;
        return true;
    }
}
