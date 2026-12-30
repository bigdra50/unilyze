using System.Text.Json;

namespace Unilyze.Serve;

/// <summary>
/// Serializes <see cref="ServeStateView"/> for <c>GET /api/state</c>. Written by hand
/// (rather than via the analysis source-gen context) because it is a tiny, serve-only
/// shape; <c>phase</c> is the camelCase enum name the viewer's status bar consumes.
/// </summary>
internal static class ServeStateJson
{
    public static string Build(ServeStateView state)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("generation", state.Generation);
            writer.WriteString("phase", state.Phase.ToString().ToLowerInvariant());

            if (state.SnapshotGeneration is { } snapGen)
                writer.WriteNumber("snapshotGeneration", snapGen);
            else
                writer.WriteNull("snapshotGeneration");

            writer.WriteString("snapshotEtag", state.SnapshotETag);
            writer.WriteString("lastSuccessUtc", state.LastSuccessUtc?.UtcDateTime.ToString("o"));
            writer.WriteString("lastErrorCode", state.LastErrorCode);
            writer.WriteString("lastError", state.LastError);

            if (state.LastMetrics is { } metrics)
            {
                writer.WriteStartObject("metrics");
                writer.WriteNumber("analysisMillis", metrics.AnalysisMillis);
                writer.WriteNumber("jsonSizeBytes", metrics.JsonSizeBytes);
                writer.WriteNumber("sanitizeMillis", metrics.SanitizeMillis);
                writer.WriteNumber("serializeMillis", metrics.SerializeMillis);
                writer.WriteEndObject();
            }
            else
            {
                writer.WriteNull("metrics");
            }

            if (state.DeltaScore is { } delta)
            {
                writer.WriteStartObject("deltaScore");
                writer.WriteNumber("score", delta.Score);
                writer.WriteNumber("lowRiskCount", delta.LowRiskCount);
                writer.WriteNumber("highRiskCount", delta.HighRiskCount);
                writer.WriteEndObject();
            }
            else
            {
                writer.WriteNull("deltaScore");
            }

            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }
}
