using Unilyze.Pipeline;

namespace Unilyze.Incremental;

// Finds the unchanged files to parse again because they share a partial type with a changed file.
internal static class PartialTypeInvalidation
{
    // Cached types of files that changed or no longer exist.
    internal static List<TypeNodeInfo> GetStaleRawTypes(
        IReadOnlyDictionary<string, SyntaxCacheFileEntry> existingByPath,
        IReadOnlyList<SyntaxIncrementalCollector.FileScanEntry> scannedFiles,
        IReadOnlySet<string> changedFiles)
    {
        var unchanged = scannedFiles
            .Where(f => !changedFiles.Contains(f.AbsolutePath))
            .Select(f => f.RelativePath)
            .ToHashSet(StringComparer.Ordinal);
        return existingByPath.Values
            .Where(f => !unchanged.Contains(f.RelativePath))
            .SelectMany(f => f.RawTypes)
            .ToList();
    }

    // Enrichment reads every declaration of a type, so an unchanged file must be parsed too when
    // another declaration of one of its types was edited, added or removed.
    internal static void Expand(
        IReadOnlyDictionary<string, IReadOnlyList<TypeNodeInfo>> rawTypesByFile,
        IReadOnlyList<TypeNodeInfo> staleRawTypes,
        HashSet<string> filesToParse)
    {
        var changedTypeIds = filesToParse
            .SelectMany(file => rawTypesByFile.GetValueOrDefault(file, []))
            .Concat(staleRawTypes)
            .Select(TypeIdentity.GetTypeId)
            .ToHashSet(StringComparer.Ordinal);

        // A file read again re-enriches all of its types, so their other files are needed as well
        bool added;
        do
        {
            added = false;
            foreach (var (file, types) in rawTypesByFile)
            {
                var typeIds = types.Select(TypeIdentity.GetTypeId).ToList();
                if (!typeIds.Any(changedTypeIds.Contains) || !filesToParse.Add(file))
                    continue;
                changedTypeIds.UnionWith(typeIds);
                added = true;
            }
        } while (added);
    }
}
