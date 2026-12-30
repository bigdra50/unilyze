using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Unilyze.Tests.Helpers;

internal static class GoldenCorpusTestSupport
{
    internal const string GoldenProjectPath = "/golden-fixture";

    internal static readonly string FixtureRoot = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "golden"));

    internal static readonly string ExpectedPath = Path.Combine(FixtureRoot, "expected.json");
    internal static readonly string CsprojPath = Path.Combine(FixtureRoot, "Golden.csproj");

    internal static JsonObject ParseNormalized(string json)
        => JsonNode.Parse(NormalizeForComparison(json))?.AsObject()
           ?? throw new InvalidOperationException("Failed to parse normalized golden JSON.");

    internal static string NormalizeForComparison(string json)
    {
        var root = JsonNode.Parse(json)?.AsObject()
            ?? throw new InvalidOperationException("Golden analysis output was not valid JSON.");

        var fixtureRoot = Path.GetFullPath(FixtureRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        root["projectPath"] = GoldenProjectPath;
        root.Remove("analyzedAt");
        root.Remove("toolVersion");

        NormalizePaths(root, fixtureRoot);
        return Serialize(root);
    }

    internal static string Serialize(JsonNode node)
        => node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine;

    internal static AnalysisResult LoadGoldenAnalysis() =>
        JsonSerializer.Deserialize(File.ReadAllText(ExpectedPath), AnalysisJsonContext.Default.AnalysisResult)
        ?? throw new InvalidOperationException("Failed to load golden fixture");

    internal static TypeMetrics CreateType(string name, string ns, double codeHealth) =>
        new(
            name, ns, "Test", 10, 1, 0, 0, 0, 0, 0, 0, codeHealth,
            [],
            FilePath: $"{ns}/{name}.cs",
            StartLine: 1,
            QualifiedName: $"{ns}.{name}",
            TypeId: $"Test::{ns}.{name}");

    static void NormalizePaths(JsonNode? node, string fixtureRoot)
    {
        if (node is null)
            return;

        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj.ToList())
                {
                    if (value is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var text))
                        obj[key] = NormalizePathString(text, fixtureRoot);
                    else
                        NormalizePaths(value, fixtureRoot);
                }
                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonValue jsonValue && jsonValue.TryGetValue<string>(out var text))
                        array[i] = NormalizePathString(text, fixtureRoot);
                    else
                        NormalizePaths(array[i], fixtureRoot);
                }
                break;
        }
    }

    static string NormalizePathString(string value, string fixtureRoot)
    {
        if (value.StartsWith(fixtureRoot, StringComparison.OrdinalIgnoreCase))
            return GoldenProjectPath + value[fixtureRoot.Length..].Replace('\\', '/');

        return value;
    }
}
