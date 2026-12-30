using Unilyze.Pipeline;
namespace Unilyze.Metrics;

internal static class WmcCalculator
{
    public static int Calculate(IReadOnlyList<MemberInfo> members) =>
        members.Sum(m => m.CyclomaticComplexity ?? 0);
}
