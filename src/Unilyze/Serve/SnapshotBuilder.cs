using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Unilyze.Cli;
using Unilyze.Config;
using Unilyze.Findings;
using Unilyze.Pipeline;

namespace Unilyze.Serve;

/// <summary>
/// Runs one analysis (<c>incremental:true</c>: a warm edit re-enriches only the changed types
/// at the resolved semantic level, falling back to a full re-enrich on any structural change;
/// the dependency/coupling graph and global aggregation are always rebuilt full, so the result
/// is identical to a non-incremental run) and turns it into a serve snapshot. The analysis path
/// mirrors the one-shot <c>analyze</c> command (config merge, reference resolution, baseline,
/// triage) so the live view matches what <c>analyze</c> would produce.
/// </summary>
internal sealed class SnapshotBuilder
{
    readonly ServeOptions _options;
    readonly string _projectRoot;

    // Input stamps of the last published and the last finished build. The next build is diffed
    // against the published one to learn which source files the user edited. Only touched on the
    // single analysis worker thread (AnalysisCoordinator.Loop), so no synchronization is needed.
    IReadOnlyDictionary<string, string>? _publishedStamps;
    IReadOnlyDictionary<string, string>? _builtStamps;

    // "Generation" for --verify-incremental purposes: this builder's own call count, incremented
    // once per Build(). Deliberately independent of SnapshotStore's published-snapshot Generation
    // (which only advances on success) — sampling by call count is simpler to reason about and
    // keeps this class decoupled from the store. Only touched on the single analysis worker
    // thread, like the stamps above.
    int _generationCount;

    public SnapshotBuilder(ServeOptions options)
    {
        _options = options;
        _projectRoot = ProgramHelpers.ResolveProjectRoot(options.Path);
    }

    public ServeSnapshotContent Build()
    {
        // Taken before the analysis, so that an edit made during it still counts as new next time.
        var stamps = ServeInputFingerprint.ComputeStamps(_projectRoot);
        var sw = Stopwatch.StartNew();
        var rawResult = RunAnalysis(incremental: true);
        var result = ApplyBaselineAndTriage(rawResult);
        var analysisMillis = sw.Elapsed.TotalMilliseconds; // excludes shadow verification below

        _generationCount++;
        MaybeRunShadowVerification(rawResult);

        sw.Restart();
        var sanitized = SnapshotSanitizer.Sanitize(result, [_projectRoot]);
        var sanitizeMillis = sw.Elapsed.TotalMilliseconds;

        sw.Restart();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(sanitized.Result, AnalysisJsonContext.Default.AnalysisResult);
        var serializeMillis = sw.Elapsed.TotalMilliseconds;

        var changedFileIds = ServeChangedFiles.Detect(_publishedStamps, stamps, sanitized.FileIdToDisplayPath);
        _builtStamps = stamps;

        return new ServeSnapshotContent(
            JsonBytes: bytes,
            ETag: ComputeETag(bytes),
            AnalyzedAtUtc: DateTimeOffset.UtcNow,
            Metrics: new ServeAnalysisMetrics(analysisMillis, bytes.Length, sanitizeMillis, serializeMillis),
            FileIdToAbsolutePath: sanitized.FileIdToAbsolutePath,
            FileIdToDisplayPath: sanitized.FileIdToDisplayPath,
            AllowedSourceRoots: sanitized.AllowedSourceRoots,
            ChangedFileIds: changedFileIds);
    }

    /// <summary>
    /// Makes the last build the baseline for changed files. A build that is not published must
    /// not become the baseline, or the edits that it saw are never reported.
    /// </summary>
    public void MarkPublished() => _publishedStamps = _builtStamps;

    public IReadOnlyList<string> ResolveWatchedInputPaths() =>
        ServeInputFingerprint.ResolveExplicitInputPaths(_projectRoot, _options.ExcludeDirs, _options.Profile);

    // Returns the raw pipeline result, before baseline and triage are applied, so that an active
    // baseline or triage file never shows up as a divergence in the shadow verification.
    AnalysisResult RunAnalysis(bool incremental)
    {
        var config = UnilyzeConfig.LoadMerged(_projectRoot, _options.ExcludeDirs, _options.Profile);
        var references = ReferenceAnalysisSettings.LoadMerged(
            _projectRoot, _options.ResolveNuget, _options.IncludeGenerated, _options.TargetFramework);

        return AnalysisPipeline.Build(AnalysisBuildOptions.FromConfig(_options.Path, config, references) with
        {
            Prefix = _options.Prefix,
            AssemblyFilter = _options.Assembly,
            RequestedLevel = _options.RequestedLevel,
            Incremental = incremental,
        });
    }

    // Shadow verification (design doc §7.3): opt-in (ServeOptions.VerifyIncrementalEveryN is null
    // by default), and — even when enabled — sampled every N generations so the extra full
    // analysis doesn't double the cost of every warm edit. Never throws and never affects the
    // primary (incremental) result being served: a divergence is a diagnostic signal for the
    // person running serve with this flag on, not a serving failure.
    void MaybeRunShadowVerification(AnalysisResult rawIncrementalResult)
    {
        if (_options.VerifyIncrementalEveryN is not { } everyN || everyN <= 0)
            return;
        if (_generationCount % everyN != 0)
            return;

        try
        {
            var rawFullResult = RunAnalysis(incremental: false);
            var report = ServeVerifyIncremental.Compare(rawFullResult, rawIncrementalResult);
            if (report.Diverged)
                Console.Error.WriteLine($"[incremental] DIVERGENCE: {string.Join(", ", report.TypeIds)}");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // The shadow run is a diagnostic safety net — its own failure must never affect the
            // primary snapshot Build() already computed from the incremental result.
            Console.Error.WriteLine($"[incremental] shadow verification failed: {ex.Message}");
        }
    }

    AnalysisResult ApplyBaselineAndTriage(AnalysisResult result)
    {
        var config = UnilyzeConfig.LoadMerged(_projectRoot, _options.ExcludeDirs, _options.Profile);

        var baselinePath = config.Baseline;
        if (baselinePath is not null)
        {
            if (ProgramHelpers.TryApplyBaseline(
                    result, _projectRoot, baselinePath, out result) is 1)
            {
                throw new ServeAnalysisException(
                    "BASELINE_APPLY_FAILED",
                    "The configured baseline could not be applied.",
                    $"Failed to apply baseline '{BaselineFile.ResolvePath(_projectRoot, baselinePath)}'.");
            }
        }

        var emptyOpts = new Dictionary<string, string>();
        var triagePath = TriageApplication.ResolvePath(emptyOpts, config, _projectRoot);
        if (TriageApplication.TryApply(result, triagePath, out result) is 1)
        {
            throw new ServeAnalysisException(
                "TRIAGE_APPLY_FAILED",
                "The configured triage file could not be applied.",
                $"Failed to apply triage file '{triagePath}'.");
        }

        return result;
    }

    static string ComputeETag(byte[] bytes)
    {
        var hash = SHA256.HashData(bytes);
        return "\"" + Convert.ToHexString(hash) + "\"";
    }
}
