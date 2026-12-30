using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Unilyze.Output;

// AnalysisLevel is an extra, non-standard field. shields.io ignores unknown keys in endpoint
// JSON, so it is safe to surface the analysis depth alongside the standard badge fields (issue 16).
internal sealed record ShieldsBadge(
    int SchemaVersion, string Label, string Message, string Color, string? AnalysisLevel = null);

internal enum BadgeMetric { CodeHealth, Mi, Smells, Energy, Dup }

internal enum BadgeFormat { Json, Svg }

internal static class BadgeFormatter
{
    internal static ShieldsBadge Build(
        BadgeMetric metric, StatuslineFormatter.Summary s, double? duplicationPercent = null)
    {
        var label = metric switch
        {
            BadgeMetric.CodeHealth => "code health",
            BadgeMetric.Mi => "maintainability",
            BadgeMetric.Smells => "smells",
            BadgeMetric.Energy => "energy pressure",
            BadgeMetric.Dup => "duplication",
            _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, null)
        };

        if (metric == BadgeMetric.Dup)
            return BuildDupBadge(label, duplicationPercent, s.AnalysisLevel);

        if (s.TypeCount == 0 || (metric == BadgeMetric.Energy && s.HotPathMethodCount == 0))
            return new ShieldsBadge(1, label, "n/a", "lightgrey", s.AnalysisLevel);

        return metric switch
        {
            BadgeMetric.CodeHealth => new ShieldsBadge(
                1,
                s.UsesCodeHealthV1 ? "code health v1" : label,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0:F1} / {1:F1} / w{2:F1} / t{3:F1}",
                    s.AverageCodeHealth,
                    s.MinCodeHealth,
                    s.EffectiveLocWeightedAverageCodeHealth,
                    s.EffectiveWorstDecileCodeHealth),
                s.EffectiveLocWeightedAverageCodeHealth switch
                {
                    >= 9.0 => "brightgreen",
                    >= 4.0 => "yellow",
                    _ => "red"
                },
                s.AnalysisLevel),
            BadgeMetric.Mi => new ShieldsBadge(
                1,
                label,
                s.AverageMaintainabilityIndex.ToString("F0", CultureInfo.InvariantCulture),
                s.AverageMaintainabilityIndex switch
                {
                    >= 80.0 => "brightgreen",
                    >= 60.0 => "yellow",
                    _ => "red"
                },
                s.AnalysisLevel),
            BadgeMetric.Smells => new ShieldsBadge(
                1,
                label,
                s.WarningCount.ToString(CultureInfo.InvariantCulture),
                s.CriticalCount > 0 ? "red" : s.WarningCount > 0 ? "yellow" : "brightgreen",
                s.AnalysisLevel),
            BadgeMetric.Energy => new ShieldsBadge(
                1,
                label,
                s.EnergyPressure.ToString("F2", CultureInfo.InvariantCulture),
                s.EnergyPressure switch
                {
                    0 => "brightgreen",
                    < 1.0 => "yellow",
                    _ => "red"
                },
                s.AnalysisLevel),
            _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, null)
        };
    }

    static ShieldsBadge BuildDupBadge(string label, double? duplicationPercent, string? analysisLevel)
    {
        if (duplicationPercent is null)
            return new ShieldsBadge(1, label, "n/a", "lightgrey", analysisLevel);

        var message = string.Format(CultureInfo.InvariantCulture, "{0:F1}%", duplicationPercent.Value);
        var color = duplicationPercent.Value switch
        {
            < 3.0 => "brightgreen",
            < 10.0 => "yellow",
            _ => "red"
        };
        return new ShieldsBadge(1, label, message, color, analysisLevel);
    }

    internal static bool TryParseMetric(string? value, out BadgeMetric metric)
    {
        (var known, metric) = (string.IsNullOrWhiteSpace(value) ? "codehealth" : value.ToLowerInvariant()) switch
        {
            "codehealth" => (true, BadgeMetric.CodeHealth),
            "mi" => (true, BadgeMetric.Mi),
            "smells" => (true, BadgeMetric.Smells),
            "energy" => (true, BadgeMetric.Energy),
            "dup" => (true, BadgeMetric.Dup),
            _ => (false, BadgeMetric.CodeHealth)
        };
        return known;
    }

    internal static bool TryParseFormat(string? value, out BadgeFormat format)
    {
        (var known, format) = (string.IsNullOrWhiteSpace(value) ? "json" : value.ToLowerInvariant()) switch
        {
            "json" => (true, BadgeFormat.Json),
            "svg" => (true, BadgeFormat.Svg),
            _ => (false, BadgeFormat.Json)
        };
        return known;
    }

    internal static string Serialize(ShieldsBadge badge) =>
        JsonSerializer.Serialize(badge, BadgeJsonContext.Default.ShieldsBadge);
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ShieldsBadge))]
internal partial class BadgeJsonContext : JsonSerializerContext;
