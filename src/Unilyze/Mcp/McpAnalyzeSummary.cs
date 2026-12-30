using Unilyze.Output;
using Unilyze.Metrics;
using Unilyze.Cli;
using Unilyze.Pipeline;
using System.Text;

namespace Unilyze.Mcp;

internal static class McpAnalyzeSummary
{
    public static string ToMarkdown(AnalysisResult result)
    {
        var summary = StatuslineFormatter.ComputeSummary(result);
        var sb = new StringBuilder();
        sb.AppendLine("# Analysis Summary");
        sb.AppendLine();
        sb.AppendLine($"Project: `{result.ProjectPath}`");
        sb.AppendLine(
            $"Types: {summary.TypeCount} | Assemblies: {result.Assemblies.Count}");
        sb.AppendLine(
            $"Code Health: avg {summary.AverageCodeHealth:F1} / min {summary.MinCodeHealth:F1}"
            + $" / LoC-weighted {summary.LocWeightedAverageCodeHealth:F1}"
            + $" / worst-decile {summary.WorstDecileCodeHealth:F1}");
        var categories = CountCategories(result);
        sb.AppendLine(
            $"Code Health categories: {categories.Healthy} healthy, "
            + $"{categories.Warning} warning, {categories.Alert} alert");
        sb.AppendLine(
            $"Smells: {summary.WarningCount} warning, {summary.CriticalCount} critical, "
            + $"{result.TypeMetrics?.Sum(t => t.InformationalCount ?? 0) ?? 0} informational");
        if (result.AnalysisLevel is not null)
            sb.AppendLine($"Level: {result.AnalysisLevel}");
        if (result.Profile is not null)
            sb.AppendLine($"Profile: {result.Profile}");
        var metricsVersion = result.MetricsVersion == 0
            ? AnalysisResult.CurrentMetricsVersion
            : result.MetricsVersion;
        var toolVersion = result.ToolVersion ?? ToolVersionInfo.Current;
        sb.AppendLine($"metricsVersion: {metricsVersion} | toolVersion: {toolVersion}");
        if (result.SuppressedCount is > 0)
            sb.AppendLine($"suppressedCount: {result.SuppressedCount}");
        return sb.ToString().TrimEnd() + Environment.NewLine;
    }

    static (int Healthy, int Warning, int Alert) CountCategories(AnalysisResult result)
    {
        var categories = (Healthy: 0, Warning: 0, Alert: 0);
        foreach (var type in result.TypeMetrics ?? [])
        {
            switch (type.CodeHealthCategory ?? CodeHealthCalculator.Classify(type.CodeHealth))
            {
                case "healthy": categories.Healthy++; break;
                case "warning": categories.Warning++; break;
                case "alert": categories.Alert++; break;
            }
        }

        return categories;
    }
}
