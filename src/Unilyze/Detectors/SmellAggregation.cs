using Unilyze.Findings;
namespace Unilyze.Detectors;

internal static class SmellAggregation
{
    internal static bool CountsForGate(CodeSmell smell, bool excludeBaselined)
        => smell.Suppressed != true
           && !(excludeBaselined && smell.Baselined == true)
           && !TriageVerdicts.ExcludesFromGates(smell.Triage);

    internal static bool CountsForTrend(CodeSmell smell)
        => smell.Suppressed != true && !TriageVerdicts.ExcludesFromTrend(smell.Triage);

    internal static bool CountsForDiff(CodeSmell smell)
        => CountsForGate(smell, excludeBaselined: false);
}
