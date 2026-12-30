using Unilyze.Metrics;

namespace Unilyze.Pipeline;

// Replaces the source paths carried through the pipeline with indexes into one path table.
internal static class SourceTableBuilder
{
    public static (List<string> Table, IReadOnlyList<TypeNodeInfo> Types, IReadOnlyList<TypeMetrics> Metrics) Build(
        IReadOnlyList<TypeNodeInfo> types, IReadOnlyList<TypeMetrics> metrics)
    {
        var table = types
            .SelectMany(GetPaths)
            .Where(path => !string.IsNullOrEmpty(path))
            .Select(path => path!)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        var pathToIndex = table
            .Select((path, index) => (path, index))
            .ToDictionary(e => e.path, e => e.index, StringComparer.Ordinal);

        int ResolveRef(string? path) => pathToIndex.GetValueOrDefault(path ?? "", 0);

        return (
            table,
            types.Select(t => ReplacePaths(t, ResolveRef)).ToList(),
            metrics.Select(m => ReplacePaths(m, ResolveRef)).ToList());
    }

    static IEnumerable<string?> GetPaths(TypeNodeInfo type) =>
        type.Members.Select(m => m.SourceFile)
            .Concat((type.Declarations ?? []).Select(d => d.SourceFile))
            .Prepend(type.FilePath);

    static TypeNodeInfo ReplacePaths(TypeNodeInfo type, Func<string?, int> resolveRef) => type with
    {
        Members = type.Members.Select(m => m with
        {
            Location = m.Location is { } location
                ? location with { FileRef = resolveRef(m.SourceFile ?? type.FilePath) }
                : null,
            SourceFile = null
        }).ToList(),
        Declarations = type.Declarations?.Select(d => d with
        {
            FileRef = resolveRef(d.SourceFile ?? type.FilePath),
            SourceFile = null
        }).ToList()
    };

    static TypeMetrics ReplacePaths(TypeMetrics metrics, Func<string?, int> resolveRef) => metrics with
    {
        CodeSmells = metrics.CodeSmells?.Select(s => s.SourceFile is null
            ? s
            : s with { FileRef = resolveRef(s.SourceFile), SourceFile = null }).ToList()
    };
}
