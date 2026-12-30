using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Unilyze.Tests.Helpers;

namespace Unilyze.Tests.Runners;

public sealed class CliRobustnessTests : IDisposable
{
    readonly string _tempDir = Directory.CreateTempSubdirectory("unilyze-robust-").FullName;

    public CliRobustnessTests()
    {
        Write("App.csproj",
            """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>""");
        Write("A.cs", "public class A { public void M() { try { } catch { } } }");
    }

    public void Dispose()
    {
        // Files under .git are read-only on Windows
        foreach (var file in Directory.EnumerateFiles(_tempDir, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_tempDir, recursive: true);
    }

    string Write(string relativePath, string content)
    {
        var path = Path.Combine(_tempDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    static (int ExitCode, string StdOut, string StdErr) Run(params string[] args) => IncrementalCliHelper.Run(args);

    static (int ExitCode, string StdOut, string StdErr) RunIn(string workingDirectory, string fileName, params string[] args)
    {
        var psi = new ProcessStartInfo { FileName = fileName, WorkingDirectory = workingDirectory };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        return TestProcessRunner.Run(psi);
    }

    static (int ExitCode, string StdOut, string StdErr) RunCliIn(string workingDirectory, params string[] args) =>
        RunIn(workingDirectory, IncrementalCliHelper.DotnetHostPath, [IncrementalCliHelper.AppDllPath, .. args]);

    static void AssertOneLineError((int ExitCode, string StdOut, string StdErr) run)
    {
        Assert.Equal(1, run.ExitCode);
        Assert.DoesNotContain("Unhandled exception", run.StdErr);
    }

    [Theory]
    [InlineData("set")]
    [InlineData("list")]
    [InlineData("prune")]
    public void Triage_BrokenFile_IsReported(string subcommand)
    {
        Write(".unilyze/triage.json", "{ broken");
        string[] args = subcommand == "set"
            ? ["triage", "set", "abc", "false-positive", "-p", _tempDir]
            : ["triage", subcommand, "-p", _tempDir];

        var run = Run(args);

        AssertOneLineError(run);
        Assert.Contains("'b' is an invalid", run.StdErr);
    }

    [Fact]
    public void Trend_BrokenSnapshot_IsSkipped()
    {
        var snapshot = Run("-p", _tempDir, "-f", "json", "--level", "syntax").StdOut;
        Write("trend/1.json", "{ broken");
        Write("trend/2.json", snapshot);

        var run = Run("trend", Path.Combine(_tempDir, "trend"));

        Assert.Equal(0, run.ExitCode);
        Assert.Contains("Skipping invalid file", run.StdErr);
    }

    [Fact]
    public void Diff_NullSnapshot_IsReported()
    {
        var file = Write("null.json", "null");
        AssertOneLineError(Run("diff", file, file));
        AssertOneLineError(Run("diff", "--base-ref", "HEAD", file, "-p", _tempDir));
    }

    [Theory]
    [InlineData("--baseline")]
    [InlineData("--triage")]
    public void Input_WithBaselineOrTriage_IsUsageError(string option)
    {
        var run = Run("-i", "missing.json", option, "nope.json");
        Assert.Equal(1, run.ExitCode);
        Assert.Contains($"{option} cannot be combined with -i", run.StdErr);
    }

    [Fact]
    public void Serve_PortInUse_ExitsWithOne()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            AssertOneLineError(Run("serve", "-p", _tempDir, "--no-open", "--port", port.ToString()));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Theory]
    [InlineData("install")]
    [InlineData("uninstall")]
    public void SkillsSubcommandHelp_OnlyPrintsHelp(string subcommand)
    {
        var skill = Write(".claude/skills/quality-audit/SKILL.md", "mine");

        RunIn(_tempDir, IncrementalCliHelper.DotnetHostPath,
            IncrementalCliHelper.AppDllPath, "skills", subcommand, "--claude", "--help");

        Assert.Equal("mine", File.ReadAllText(skill));
        Assert.Single(Directory.GetFiles(Path.Combine(_tempDir, ".claude"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void ConfigList_ShowsEveryRule()
    {
        Write(".unilyze.json", """{ "rules": { "UNI017": "off" } }""");

        var run = RunIn(_tempDir, IncrementalCliHelper.DotnetHostPath, IncrementalCliHelper.AppDllPath, "config", "list");

        Assert.Contains("UNI017: off", run.StdOut);
        Assert.Contains("UNI025: on", run.StdOut);
    }

    [Fact]
    public void Statusline_LevelsDoNotShareCache()
    {
        Run("statusline", "--refresh-now", "--level", "syntax", "-p", _tempDir);
        Run("statusline", "--refresh-now", "--level", "complete", "-p", _tempDir);

        // Fresh cache, so this neither analyzes nor starts a background refresh
        Assert.Contains("[syntax]", Run("statusline", "--level", "syntax", "-p", _tempDir).StdOut);
    }

    [Fact]
    public void Hotspot_CountsChangesOfTheExactFile()
    {
        void Git(params string[] args)
        {
            var run = RunIn(_tempDir, "git",
                ["-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false", .. args]);
            Assert.True(run.ExitCode == 0, run.StdErr);
        }

        const string body = "public class {0} {{ public void M(int x) {{ if (x > 0) {{ if (x > 1) {{ }} }} }} }} // {1}";
        Git("init", "-q");
        Write("sub/A/Program.cs", string.Format(body, "Untouched", 0));
        Git("add", "-A");
        Git("commit", "-qm", "old", "--date", "2001-01-01T00:00:00");
        for (var i = 1; i <= 3; i++)
        {
            Write("sub/B/Program.cs", string.Format(body, "Busy", i));
            Write("sub/プレイヤー.cs", string.Format(body, "Player", i));
            Git("add", "-A");
            Git("commit", "-qm", "change");
        }

        foreach (var path in new[] { _tempDir, Path.Combine(_tempDir, "sub") })
        {
            var run = Run("hotspot", "-p", path);
            Assert.True(run.ExitCode == 0, run.StdErr);
            using var doc = JsonDocument.Parse(run.StdOut);
            var counts = doc.RootElement.GetProperty("hotspots").EnumerateArray()
                .ToDictionary(h => h.GetProperty("typeName").GetString()!, h => h.GetProperty("changeCount").GetInt32());
            Assert.Equal(3, counts["Busy"]);
            Assert.Equal(3, counts["Player"]);
            Assert.Equal(1, counts["Untouched"]);
        }
    }

    [Fact]
    public void Hotspot_Snapshot_WorksFromOtherDirectoriesAndCheckouts()
    {
        void Git(string dir, params string[] args)
        {
            var run = RunIn(dir, "git",
                ["-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false", .. args]);
            Assert.True(run.ExitCode == 0, run.StdErr);
        }

        const string body = "public class {0} {{ public void M(int x) {{ if (x > 0) {{ if (x > 1) {{ }} }} }} }}";
        var repo = Path.Combine(_tempDir, "repo");
        Write("repo/game/Game.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"/>");
        Write("repo/game/A/Program.cs", string.Format(body, "Busy"));
        Git(repo, "init", "-q");
        Git(repo, "add", "-A");
        Git(repo, "commit", "-qm", "one");
        Git(_tempDir, "clone", "-q", "repo", "clone");

        var game = Path.Combine(repo, "game");
        var relative = Path.Combine(_tempDir, "relative.json");
        var absolute = Path.Combine(_tempDir, "absolute.json");
        Assert.Equal(0, RunCliIn(repo, "-p", "game", "-f", "json", "-o", relative).ExitCode);
        Assert.Equal(0, RunCliIn(repo, "-p", game, "-f", "json", "-o", absolute).ExitCode);

        foreach (var (dir, path, snapshot) in new[]
                 {
                     (game, ".", relative),
                     (repo, "game", relative),
                     (Path.Combine(_tempDir, "clone"), "game", absolute),
                 })
        {
            var run = RunCliIn(dir, "hotspot", "-p", path, "-i", snapshot);
            Assert.True(run.ExitCode == 0, run.StdErr);
            using var doc = JsonDocument.Parse(run.StdOut);
            var hotspot = Assert.Single(doc.RootElement.GetProperty("hotspots").EnumerateArray());
            Assert.Equal(1, hotspot.GetProperty("changeCount").GetInt32());
        }

        Write("elsewhere/readme.txt", "");
        Git(Path.Combine(_tempDir, "elsewhere"), "init", "-q");
        Git(Path.Combine(_tempDir, "elsewhere"), "commit", "-qm", "empty", "--allow-empty");
        Assert.Contains("Warning", RunCliIn(Path.Combine(_tempDir, "elsewhere"), "hotspot", "-i", absolute).StdErr);
    }

    [Fact]
    public void Badge_IncludeGeneratedSetting_MatchesAnalyze()
    {
        Write(".unilyze.json", """{ "includeGenerated": true }""");
        Write("obj/Debug/net8.0/generated/Gen.g.cs", "public static class Gen { public static void Take(object o) { } }");
        Write("B.cs", "public class B { public void M(int i) { Gen.Take(i); } }");

        var badge = Run("badge", "-p", _tempDir, "--metric", "smells");
        var analysis = Run("-p", _tempDir, "-f", "json");

        Assert.Contains("BoxingAllocation", analysis.StdOut);
        Assert.Contains("\"message\":\"2", badge.StdOut.Replace(" ", ""));
    }
}
