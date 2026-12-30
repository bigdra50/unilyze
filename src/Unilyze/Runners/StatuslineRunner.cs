using Unilyze.Findings;
using Unilyze.Discovery;
using Unilyze.Output;
using Unilyze.Config;
using Unilyze.Cli;
using Unilyze.Pipeline;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Unilyze.Runners;

internal static class StatuslineRunner
{
    const string CachePrefix = "unilyze-sl-";
    const int DefaultRefreshSeconds = 60;

    sealed record StatuslineRequest(
        bool Verbose,
        bool Quiet,
        bool RefreshNow,
        bool Incremental,
        bool UseCodeHealthV1,
        bool ShowMi,
        string Path,
        int RefreshSeconds,
        string? BaselinePath,
        AnalysisLevel? RequestedLevel);

    sealed record StatuslineCachePaths(string TxtPath, string LockPath);

    public static int Run(string[] args)
    {
        if (CliArgValidationSupport.IsHelpRequest(args))
            return PrintUsage();

        var usageError = CliArgValidation.ValidateStatuslineArgs(args);
        if (usageError != 0)
            return usageError;

        if (!TryParseRequest(args, out var request))
            return 1;

        if (!TryResolveFullPath(request.Path, request.Verbose, out var fullPath))
            return 1;

        var paths = CreateCachePaths(fullPath, request);

        // Default is stale-while-revalidate: never block a foreground caller on analysis.
        // The detached child re-enters here with --refresh-now to run the synchronous path.
        return request.RefreshNow
            ? RunRefreshNow(fullPath, request, paths)
            : RunStaleWhileRevalidate(fullPath, request, paths);
    }

    static bool TryParseRequest(string[] args, out StatuslineRequest request)
    {
        var opts = ProgramHelpers.ParseOptions(args);

        var verbose = opts.ContainsKey("--verbose");
        var quiet = opts.ContainsKey("--quiet");
        // --refresh-now is the internal synchronous entry point the detached child runs.
        // --background-refresh is retained as an accepted no-op: non-blocking is now the default.
        var refreshNow = opts.ContainsKey("--refresh-now");
        var incremental = opts.ContainsKey("--incremental");
        var useCodeHealthV1 = opts.ContainsKey("--codehealth-v1");
        var showMi = opts.ContainsKey("--show-mi");

        var path = opts.GetValueOrDefault("-p") ?? opts.GetValueOrDefault("--path") ?? ".";
        var refreshStr = opts.GetValueOrDefault("--refresh") ?? DefaultRefreshSeconds.ToString();
        var baselinePath = opts.GetValueOrDefault("--baseline");
        if (!int.TryParse(refreshStr, out var refreshSeconds))
            refreshSeconds = DefaultRefreshSeconds;

        if (ProgramHelpers.HasFlagWithoutValue(args, "--baseline"))
        {
            Console.Error.WriteLine("--baseline requires a file path.");
            request = null!;
            return false;
        }

        if (!AnalysisLevelOption.TryParseRequested(opts.GetValueOrDefault("--level"), out var requestedLevel))
        {
            request = null!;
            return false;
        }

        request = new StatuslineRequest(
            verbose,
            quiet,
            refreshNow,
            incremental,
            useCodeHealthV1,
            showMi,
            path,
            refreshSeconds,
            baselinePath,
            requestedLevel);
        return true;
    }

    static bool TryResolveFullPath(string path, bool verbose, out string fullPath)
    {
        try
        {
            fullPath = ProgramHelpers.ResolveProjectRoot(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            if (verbose)
                Console.Error.WriteLine(ex);
            fullPath = null!;
            return false;
        }
    }

    static StatuslineCachePaths CreateCachePaths(string fullPath, StatuslineRequest request)
    {
        var cacheKey = fullPath;
        if (request.UseCodeHealthV1)
            cacheKey += "\0codehealth-v1";
        if (request.ShowMi)
            cacheKey += "\0show-mi";
        if (request.RequestedLevel is { } level)
            cacheKey += "\0level=" + level;
        if (request.BaselinePath is not null)
            cacheKey += "\0baseline=" + request.BaselinePath;
        var cacheHash = ComputePathHash(cacheKey);
        var cacheDir = Path.GetTempPath();
        return new StatuslineCachePaths(
            Path.Combine(cacheDir, $"{CachePrefix}{cacheHash}.txt"),
            Path.Combine(cacheDir, $"{CachePrefix}{cacheHash}.lock"));
    }

    // Stale-while-revalidate: the default path. Serves the cache (any age) without
    // ever running analysis in the foreground, and schedules a detached refresh when
    // the cache is stale or missing. A tight-budget consumer (e.g. a status bar that
    // kills children after ~250ms) always gets an immediate answer.
    static int RunStaleWhileRevalidate(string fullPath, StatuslineRequest request, StatuslineCachePaths paths)
    {
        // With no cache yet, print nothing (hidden segment) and warm it in the background.
        double? ageSeconds = null;
        if (File.Exists(paths.TxtPath))
        {
            ageSeconds = (DateTimeOffset.UtcNow - new DateTimeOffset(File.GetLastWriteTimeUtc(paths.TxtPath))).TotalSeconds;
            Console.Write(TryReadCache(paths.TxtPath));
        }

        if (ageSeconds is not { } age || age >= request.RefreshSeconds)
            TrySpawnBackgroundRefresh(fullPath, request, paths);
        return 0;
    }

    static string TryReadCache(string cacheTxtPath)
    {
        try
        {
            return File.ReadAllText(cacheTxtPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cache vanished or was mid-rename; a status bar prefers empty over a crash.
            return "";
        }
    }

    // Synchronous analysis path, run only by the detached refresh child (or an explicit
    // --refresh-now caller). Holds a lock so concurrent invocations do not stampede,
    // then atomically rewrites the cache.
    static int RunRefreshNow(string fullPath, StatuslineRequest request, StatuslineCachePaths paths)
    {
        if (!StatuslineRefreshLock.TryAcquire(paths.LockPath, out var lockStream))
        {
            // Another refresh already owns the lock and will write the cache; nothing to do.
            if (request.Verbose)
                PrintRefreshInProgress(paths.LockPath);
            return 0;
        }

        try
        {
            var built = BuildAnalysisResult(fullPath, request);
            if (built is null)
                return 1;

            var summary = StatuslineFormatter.ComputeSummary(
                built.Value.Result, built.Value.ExcludeBaselined, request.UseCodeHealthV1);
            var formatted = StatuslineFormatter.Format(summary, request.ShowMi);
            AtomicWriteCache(paths.TxtPath, formatted);
            TryWriteStdout(formatted);
            return 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or JsonException)
        {
            if (request.Verbose)
                Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            StatuslineRefreshLock.Release(lockStream, paths.LockPath);
        }
    }

    static void PrintRefreshInProgress(string lockPath)
    {
        StatuslineRefreshLock.IsHeldByLiveProcess(lockPath, out var holder);
        var owner = holder is null
            ? "lock holder unknown"
            : $"pid {holder.Pid}, since {holder.AcquiredAt:u}";
        Console.Error.WriteLine($"statusline: refresh already running ({owner}); not starting another");
    }

    // Writes to a sibling temp file then renames over the target so a concurrent reader
    // sees either the old or the new content, never a partial write. Same directory keeps
    // the rename atomic (same volume).
    static void AtomicWriteCache(string cacheTxtPath, string content)
    {
        var tmp = $"{cacheTxtPath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, content);
        try
        {
            File.Move(tmp, cacheTxtPath, overwrite: true);
        }
        catch
        {
            try { File.Delete(tmp); } catch { /* best-effort */ }
            throw;
        }
    }

    static void TryWriteStdout(string text)
    {
        try
        {
            Console.Write(text);
        }
        catch (IOException)
        {
            // Detached background child: the parent's pipe is already gone. The cache is
            // written regardless, so a broken stdout is harmless.
        }
    }

    static void TrySpawnBackgroundRefresh(string fullPath, StatuslineRequest request, StatuslineCachePaths paths)
    {
        // The running refresh rewrites the cache when it finishes; a second child would only
        // start, lose the lock and exit, and on every render until then.
        if (StatuslineRefreshLock.IsHeldByLiveProcess(paths.LockPath, out _))
        {
            if (request.Verbose)
                PrintRefreshInProgress(paths.LockPath);
            return;
        }

        var childArgs = BuildRefreshNowArgs(fullPath, request);
        var (host, args) = ResolveSelfInvocation(childArgs);

        try
        {
            StartDetachedProcess(host, args);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException)
        {
            // Best-effort background refresh; foreground caller must never block or fail.
        }
    }

    static List<string> BuildRefreshNowArgs(string fullPath, StatuslineRequest request)
    {
        var childArgs = new List<string>
        {
            "statusline",
            "--refresh-now",
            "-p",
            fullPath,
            // Keep the detached child's stderr silent; its stdout is discarded anyway.
            "--quiet",
        };

        if (request.RequestedLevel is { } level)
        {
            childArgs.Add("--level");
            childArgs.Add(level.ToString().ToLowerInvariant());
        }

        if (request.BaselinePath is not null)
        {
            childArgs.Add("--baseline");
            childArgs.Add(request.BaselinePath);
        }

        if (request.Incremental)
            childArgs.Add("--incremental");

        if (request.UseCodeHealthV1)
            childArgs.Add("--codehealth-v1");

        if (request.ShowMi)
            childArgs.Add("--show-mi");

        return childArgs;
    }

    // Spawns the refresh child fully detached: its stdio is redirected to pipes we never
    // read and never wait on, so (1) it does not inherit — and thus does not hold open —
    // the consumer's stdout (which would make a status bar block until analysis finishes),
    // and (2) it outlives this process. Redirecting is not enough for (1) on Windows; see
    // StopStdioInheritance.
    static void StartDetachedProcess(string host, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = host,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        StopStdioInheritance();
        var proc = Process.Start(psi);
        if (proc is null)
            return;

        // Close our end of stdin so the child sees EOF immediately, then walk away:
        // no WaitForExit, no draining. The child writes ~one short line long after we
        // exit; that write lands in a pipe nobody reads and is discarded.
        try
        {
            proc.StandardInput.Close();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // best-effort
        }
    }

    // On Windows, Process.Start passes every inheritable handle to the child, including the
    // stdio pipes this process got from the consumer. The refresh child would keep them open,
    // and a consumer that reads to EOF would wait for the whole analysis.
    static void StopStdioInheritance()
    {
        if (!OperatingSystem.IsWindows())
            return;

        const uint handleFlagInherit = 1;
        ReadOnlySpan<int> stdioHandleIds = [-10, -11, -12]; // stdin, stdout, stderr
        foreach (var id in stdioHandleIds)
            SetHandleInformation(GetStdHandle(id), handleFlagInherit, 0); // fails harmlessly without a handle
    }

    [DllImport("kernel32.dll")]
    static extern nint GetStdHandle(int stdHandleId);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetHandleInformation(nint handle, uint mask, uint flags);

    static (string Host, IReadOnlyList<string> Args) ResolveSelfInvocation(IReadOnlyList<string> args)
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(processPath) && !IsDotnetHost(processPath))
            return (processPath, args);

        // Single-file binaries never reach this point, so Location is populated.
        #pragma warning disable IL3000
        return ("dotnet", [typeof(StatuslineRunner).Assembly.Location, .. args]);
        #pragma warning restore IL3000
    }

    static bool IsDotnetHost(string path) =>
        Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase);

    static (AnalysisResult Result, bool ExcludeBaselined)? BuildAnalysisResult(
        string fullPath,
        StatuslineRequest request)
    {
        var config = UnilyzeConfig.LoadMerged(fullPath);
        var result = AnalysisPipeline.Build(AnalysisBuildOptions.FromConfig(fullPath, config) with
        {
            RequestedLevel = request.RequestedLevel,
            LogSink = new ConsoleAnalysisLogSink(request.Quiet),
            Incremental = request.Incremental,
        });

        var effectiveBaseline = request.BaselinePath ?? config.Baseline;
        var baselineError = ProgramHelpers.TryApplyBaseline(result, fullPath, effectiveBaseline, out result);
        if (baselineError is 1)
            return null;

        var triagePath = TriageApplication.ResolvePath(new Dictionary<string, string>(), config, fullPath);
        var triageError = TriageApplication.TryApply(result, triagePath, out result);
        return triageError is 1 ? null : (result, effectiveBaseline is not null);
    }

    static string ComputePathHash(string path)
    {
        #pragma warning disable CA5351 // cache key only, not security
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes(path));
        #pragma warning restore CA5351
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    internal static string BuildUsageText()
    {
        var tempDir = Path.GetTempPath();
        return $$"""
            unilyze statusline - Output compact code health for status line display

            Never blocks: it prints the cached line immediately (nothing on a cold cache)
            and refreshes a stale or missing cache in a detached background process.

            Usage:
              unilyze statusline                         Current directory (non-blocking)
              unilyze statusline -p <path>               Specified project (non-blocking)
              unilyze statusline -p <path> --refresh 30  Custom cache interval (seconds)

            Options:
              -p, --path     Project root (default: .)
              --refresh      Cache refresh interval in seconds (default: 60)
              --level        Pin analysis level: syntax, core, full, complete
              --baseline     Suppress known smells from a baseline file in smell counts
              --incremental  Reuse syntax-level parse cache in <project>/.unilyze/cache/ (requires --level syntax)
              --codehealth-v1
                             Display legacy CodeHealth v1 during the one-release migration window
              --show-mi      Append the reference Maintainability Index metric to the output
              --verbose      Print diagnostics (swallowed exceptions, stale-cache notes) to stderr
              --quiet        Suppress info lines on stderr (warnings still shown)
              --background-refresh
                             Accepted for compatibility; non-blocking refresh is now the default
              -h, --help     Show this help

            Progress:
              Per-phase progress is shown on stderr when stderr is a TTY.

            Output format: CH:9.4/3.2 W:9.1 T:7.8 87smells 🔴5 📦12 ♻3 [core]
              CH:<avg>/<min> = Code Health average and minimum (1.0-10.0), always shown
              <n>smells      = Warning code smells count, always shown
              🔴<n>          = Critical code smells count (hidden if 0)
              📦<n>          = Boxing allocation count (hidden if 0)
              ♻<n>           = Cyclic dependency count (hidden if 0)
              [level]        = Analysis level marker, shown only below Complete
                               ([syntax] / [core] / [full])

            With --show-mi:
              MI:<n>         = Average Maintainability Index (integer reference metric)

            Color coding:
              Code Health (avg and min): green (>=8.0), yellow (>=5.0), red (<5.0)
              Warnings (smells): yellow
              Criticals: red
              Boxing: cyan
              Cyclic dependencies: red
              Level marker: yellow

            With --show-mi:
              Maintainability Index: green (>=80), yellow (>=60), red (<60)

            Cache:
              Formatted statusline output is cached in {{tempDir}}unilyze-sl-{hash}.txt
              Use --refresh to control cache lifetime (default: 60 seconds)
              A missing cache prints nothing (one empty status line render) and exits
              immediately while analysis runs in the background; the next render shows it
              A refresh lock ({{tempDir}}unilyze-sl-{hash}.lock) records the refreshing process;
              no second refresh starts while that process is alive, and a lock left behind by
              a process that died is reclaimed on the next render
              Syntax-level parse cache (--incremental with --level syntax) is stored in
              <project>/.unilyze/cache/syntax/v1/ (auto-created; .gitignore contains *)
            """;
    }

    static int PrintUsage()
    {
        Console.WriteLine(BuildUsageText());
        return 0;
    }
}
