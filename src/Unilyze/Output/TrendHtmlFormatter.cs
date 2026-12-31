using Unilyze.History;
using Unilyze.Config;
using Unilyze.Cli;
using Unilyze.Pipeline;
using System.Net;
using System.Text.Json;

namespace Unilyze.Output;

internal static class TrendHtmlFormatter
{
    static readonly string Template = EmbeddedCliText.LoadEmbedded("Unilyze.Templates.trend.html");

    public static string Generate(string trendJson, string inputDir)
    {
        var pageTitle = Path.GetFileName(inputDir.TrimEnd('/', '\\'));
        if (string.IsNullOrEmpty(pageTitle))
            pageTitle = "Trend";

        var trend = JsonSerializer.Deserialize(trendJson, AnalysisJsonContext.Default.TrendResult)
            ?? throw new InvalidOperationException("Failed to parse trend JSON.");
        var charts = TrendChartRenderer.RenderAll(trend.Snapshots);
        var warnings = string.Join(" ", BuildWarnings(trend.Snapshots));
        var safeJson = trendJson.Replace("</script", "<\\/script", StringComparison.Ordinal);

        return Template
            .Replace("__TREND_DATA_PLACEHOLDER__", safeJson)
            .Replace("__INPUT_DIR_PLACEHOLDER__", WebUtility.HtmlEncode(inputDir))
            .Replace("__TITLE__", WebUtility.HtmlEncode(pageTitle))
            .Replace("__HEALTH_CHART_PLACEHOLDER__", charts.Health)
            .Replace("__SMELLS_CHART_PLACEHOLDER__", charts.Smells)
            .Replace("__ENERGY_CHART_PLACEHOLDER__", charts.Energy)
            .Replace("__TYPES_CHART_PLACEHOLDER__", charts.Types)
            .Replace("__WARNINGS_PLACEHOLDER__", WebUtility.HtmlEncode(warnings));
    }

    internal static IReadOnlyList<string> BuildWarnings(IReadOnlyList<TrendSnapshot> snapshots)
    {
        var msgs = new List<string>();
        var versions = snapshots.Select(s => s.MetricsVersion).Distinct().ToList();
        if (versions.Count > 1)
        {
            var formatted = string.Join(", ", versions.Select(ToolVersionInfo.FormatMetricsVersion));
            msgs.Add(
                $"Warning: metrics versions differ across snapshots ({formatted}). Trend deltas may be unreliable.");
        }

        var profiles = snapshots.Select(s => s.Profile ?? SmellThresholdProfiles.DefaultProfileName).Distinct().ToList();
        if (profiles.Count > 1)
        {
            msgs.Add(
                $"Warning: profiles differ across snapshots ({string.Join(", ", profiles)}). "
                + "Trend smell deltas may be unreliable.");
        }

        return msgs;
    }
}
