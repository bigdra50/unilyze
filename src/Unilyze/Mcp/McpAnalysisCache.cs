using Unilyze.Cli;
using Unilyze.Runners;
using Unilyze.Pipeline;
using Unilyze.Serve;
namespace Unilyze.Mcp;

internal sealed class McpAnalysisCache
{
    AnalysisResult? _cached;
    string? _cacheKey;
    string? _inputStamp;

    public AnalysisResult Load(McpToolArgs args, bool includeApiSurface = false)
    {
        var key = $"{args.Input ?? Path.GetFullPath(args.PathOrDefault())}|api={includeApiSurface}";
        if (_cached is not null && _cacheKey == key && _inputStamp == ComputeInputStamp(args, _cached.ProjectPath))
            return _cached;

        // Stamp sources before reading them: an edit during the analysis must miss the cache next time.
        var stamp = args.Input is null ? ComputeInputStamp(args, snapshotProjectPath: null) : null;
        _cached = null;
        var result = QueryRunner.LoadAnalysis(args.Input, args.PathOrDefault(), [], includeApiSurface);
        _inputStamp = stamp ?? ComputeInputStamp(args, result.ProjectPath);
        _cacheKey = key;
        _cached = result;
        return result;
    }

    static string ComputeInputStamp(McpToolArgs args, string? snapshotProjectPath)
    {
        if (args.Input is null)
        {
            var projectRoot = ProgramHelpers.ResolveProjectRoot(args.PathOrDefault());
            return ServeInputFingerprint.Compute(
                projectRoot, ServeInputFingerprint.ResolveExplicitInputPaths(projectRoot, []));
        }

        // The project's triage verdicts are applied to a snapshot too.
        var file = new FileInfo(args.Input);
        var stamp = file.Exists ? $"{file.Length}|{file.LastWriteTimeUtc.Ticks}" : "missing";
        if (!Directory.Exists(snapshotProjectPath))
            return stamp;

        var root = ProgramHelpers.ResolveProjectRoot(snapshotProjectPath);
        var explicitInputs = ServeInputFingerprint.StampExplicitInputs(
            root, ServeInputFingerprint.ResolveExplicitInputPaths(root, []));
        return string.Join('\n', explicitInputs.Select(s => $"{s.Key}|{s.Value}").Prepend(stamp));
    }
}
