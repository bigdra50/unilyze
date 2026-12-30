using System.Diagnostics;
using Unilyze.Tests.Helpers;

namespace Unilyze.Tests.Incremental;

public sealed class IncrementalAnalysisTests : IDisposable
{
    readonly string _projectRoot;

    public IncrementalAnalysisTests()
    {
        _projectRoot = Path.Combine(Path.GetTempPath(), $"unilyze-inc-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_projectRoot);
        WriteInitialProject();
    }

    public void Dispose()
    {
        if (Directory.Exists(_projectRoot))
            Directory.Delete(_projectRoot, true);
    }

    [Fact]
    public void WarmIncremental_MatchesFullSyntaxRun()
    {
        var baseline = Analyze(fullIncremental: false);
        Analyze(fullIncremental: true); // cold cache build
        var warm = Analyze(fullIncremental: true);

        Assert.Equal(IncrementalCliHelper.Normalize(baseline), IncrementalCliHelper.Normalize(warm));
    }

    [Fact]
    public void WithoutIncremental_DoesNotCreateCache()
    {
        Analyze(fullIncremental: false);
        Assert.False(Directory.Exists(SyntaxCacheStore.GetCacheDirectory(_projectRoot)));
    }

    [Fact]
    public void IncrementalWithInput_IsUsageError()
    {
        var (exitCode, _, stderr) = IncrementalCliHelper.Run("-i", "missing.json", "--incremental");
        Assert.Equal(1, exitCode);
        Assert.Contains("--incremental cannot be combined", stderr);
    }

    [Fact]
    public void IncrementalAtSemanticLevel_BuildsCacheWithoutWarning()
    {
        var (exitCode, _, stderr) = IncrementalCliHelper.Run("-p", _projectRoot, "--incremental", "-f", "json");
        Assert.Equal(0, exitCode);
        Assert.DoesNotContain("syntax-level analysis only", stderr);
        Assert.True(Directory.Exists(SyntaxCacheStore.GetCacheDirectory(_projectRoot)));
    }

    [Theory]
    [InlineData("edit")]
    [InlineData("add")]
    [InlineData("delete")]
    [InlineData("partial")]
    [InlineData("interface-flip")]
    [InlineData("threshold")]
    [InlineData("define")]
    public void Mutations_StayEquivalentToFullRun(string mutation)
    {
        Analyze(fullIncremental: true); // seed cache
        ApplyMutation(mutation);
        var incremental = Analyze(fullIncremental: true);
        var full = Analyze(fullIncremental: false);
        Assert.Equal(IncrementalCliHelper.Normalize(full), IncrementalCliHelper.Normalize(incremental));
    }

    // Smells of a partial type come from every declaration, so editing, adding or removing one
    // declaration must re-read the other files even though they did not change.
    [Theory]
    [InlineData("Split.A.cs", "edit")]
    [InlineData("Split.B.cs", "edit")]
    [InlineData("Split.A.cs", "delete")]
    [InlineData("Split.B.cs", "delete")]
    [InlineData("Split.A.cs", "remove-declaration")]
    [InlineData("Split.B.cs", "remove-declaration")]
    [InlineData("Split.C.cs", "edit")]
    public void PartialDeclarationMutations_StayEquivalentToFullRun(string file, string mutation)
    {
        WriteClosureDeclaration("Split.A.cs", "First", captures: 1);
        WriteClosureDeclaration("Split.B.cs", "Second", captures: 1);
        Analyze(fullIncremental: true); // seed cache

        switch (mutation)
        {
            case "edit":
                WriteClosureDeclaration(file, Path.GetFileNameWithoutExtension(file).Replace('.', '_'), captures: 2);
                break;
            case "delete":
                File.Delete(Path.Combine(_projectRoot, file));
                break;
            case "remove-declaration":
                File.WriteAllText(Path.Combine(_projectRoot, file), "namespace Sample;");
                break;
        }

        var incremental = Analyze(fullIncremental: true);
        var full = Analyze(fullIncremental: false);
        Assert.Contains("ClosureCapture", full);
        Assert.Equal(IncrementalCliHelper.Normalize(full), IncrementalCliHelper.Normalize(incremental));
        // The merged result is also what gets cached
        Assert.Equal(IncrementalCliHelper.Normalize(full), IncrementalCliHelper.Normalize(Analyze(fullIncremental: true)));
    }

    // Reading Chain.B.cs again for one type re-enriches its other type too, whose remaining
    // declaration is in yet another file.
    [Fact]
    public void PartialTypesChainedThroughSharedFile_StayEquivalentToFullRun()
    {
        const string callsUnknown = "{ void Q() { var t = new Unknown(); System.Console.WriteLine(t); } }";
        File.WriteAllText(Path.Combine(_projectRoot, "Chain.A.cs"),
            "public partial class First { public int M(int x) { if (x > 0) { return 1; } return 2; } }");
        File.WriteAllText(Path.Combine(_projectRoot, "Chain.B.cs"),
            $"public partial class First {callsUnknown}\npublic partial class Second {{ }}");
        var edited = Path.Combine(_projectRoot, "Chain.C.cs");
        File.WriteAllText(edited, "public partial class Second { int f; }");
        Analyze(fullIncremental: true); // seed cache

        File.WriteAllText(edited, "public partial class Second { int f; int G() { return 1; } }");

        var incremental = Analyze(fullIncremental: true);
        var full = Analyze(fullIncremental: false);
        Assert.Equal(IncrementalCliHelper.Normalize(full), IncrementalCliHelper.Normalize(incremental));
    }

    void WriteClosureDeclaration(string file, string method, int captures)
    {
        var lambdas = string.Concat(Enumerable.Range(0, captures)
            .Select(i => $"        System.Func<int> f{i} = () => x + {i};\n"));
        File.WriteAllText(Path.Combine(_projectRoot, file),
            $"namespace Sample;\n\npublic partial class Split\n{{\n    public void {method}(int x)\n    {{\n{lambdas}    }}\n}}\n");
    }

    [Fact]
    public async Task ConcurrentIncrementalRuns_DoNotCorruptCache()
    {
        Analyze(fullIncremental: true);

        var psi = new ProcessStartInfo
        {
            FileName = IncrementalCliHelper.DotnetHostPath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(IncrementalCliHelper.AppDllPath);
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(_projectRoot);
        psi.ArgumentList.Add("--level");
        psi.ArgumentList.Add("syntax");
        psi.ArgumentList.Add("--incremental");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("json");

        using var first = Process.Start(psi)!;
        using var second = Process.Start(psi)!;
        var firstStdoutTask = first.StandardOutput.ReadToEndAsync();
        var firstStderrTask = first.StandardError.ReadToEndAsync();
        var secondStdoutTask = second.StandardOutput.ReadToEndAsync();
        var secondStderrTask = second.StandardError.ReadToEndAsync();

        var (_, firstStderr) = await WaitForExit(first, firstStdoutTask, firstStderrTask, "first");
        var (_, secondStderr) = await WaitForExit(second, secondStdoutTask, secondStderrTask, "second");
        if (first.ExitCode != 0)
            Assert.Fail($"First incremental analysis exited with code {first.ExitCode}. stderr:{Environment.NewLine}{firstStderr}");
        if (second.ExitCode != 0)
            Assert.Fail($"Second incremental analysis exited with code {second.ExitCode}. stderr:{Environment.NewLine}{secondStderr}");
        Assert.Equal(0, first.ExitCode);
        Assert.Equal(0, second.ExitCode);

        var full = Analyze(fullIncremental: false);
        var warm = Analyze(fullIncremental: true);
        Assert.Equal(IncrementalCliHelper.Normalize(full), IncrementalCliHelper.Normalize(warm));
    }

    static async Task<(string StdOut, string StdErr)> WaitForExit(
        Process process,
        Task<string> stdoutTask,
        Task<string> stderrTask,
        string processName)
    {
        if (!process.WaitForExit(120_000))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Best-effort cleanup; the timeout assertion below must still report diagnostics.
            }

            string stderr;
            try
            {
                stderr = await stderrTask.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (TimeoutException)
            {
                stderr = "<stderr drain did not complete after termination>";
            }

            Assert.Fail($"{processName} incremental analysis timed out. stderr:{Environment.NewLine}{stderr}");
        }

        return (await stdoutTask, await stderrTask);
    }

    [Fact]
    public void SelfAnalysis_WarmRunIsFasterThanColdSyntaxRun()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var cacheDir = SyntaxCacheStore.GetCacheDirectory(repoRoot);
        if (Directory.Exists(cacheDir))
            Directory.Delete(cacheDir, true);

        var args = new[]
        {
            "-p", repoRoot, "--level", "syntax", "-f", "json", "--incremental"
        };
        var (coldExitCode, _, coldStderr) = IncrementalCliHelper.Run(args);
        Assert.True(coldExitCode == 0,
            $"Cold incremental analysis exited with code {coldExitCode}. stderr:{Environment.NewLine}{coldStderr}");

        var (warmExitCode, _, warmStderr) = IncrementalCliHelper.Run(args);
        Assert.True(warmExitCode == 0,
            $"Warm incremental analysis exited with code {warmExitCode}. stderr:{Environment.NewLine}{warmStderr}");
        Assert.Contains("[incremental] cache hit:", warmStderr);
        Assert.DoesNotContain("[incremental] re-parsed:", warmStderr);
    }

    void WriteInitialProject()
    {
        File.WriteAllText(Path.Combine(_projectRoot, "App.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net8.0</TargetFramework>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_projectRoot, "Alpha.cs"), """
            namespace Sample;

            public class Alpha
            {
                public int Value { get; set; }
            }
            """);
        File.WriteAllText(Path.Combine(_projectRoot, "Beta.cs"), """
            namespace Sample;

            public partial class Beta
            {
                public void PartOne() { }
            }
            """);
        File.WriteAllText(Path.Combine(_projectRoot, "Beta.Part.cs"), """
            namespace Sample;

            public partial class Beta
            {
                public void PartTwo() { }
            }
            """);
        File.WriteAllText(Path.Combine(_projectRoot, "Gamma.cs"), """
            namespace Sample;

            public class Gamma : Delta { }
            """);
        File.WriteAllText(Path.Combine(_projectRoot, "Delta.cs"), """
            namespace Sample;

            public class Delta { }
            """);
    }

    void ApplyMutation(string mutation)
    {
        switch (mutation)
        {
            case "edit":
                File.AppendAllText(Path.Combine(_projectRoot, "Alpha.cs"), "\n// touch\n");
                break;
            case "add":
                File.WriteAllText(Path.Combine(_projectRoot, "Added.cs"), """
                    namespace Sample;
                    public class Added { }
                    """);
                break;
            case "delete":
                File.Delete(Path.Combine(_projectRoot, "Gamma.cs"));
                break;
            case "partial":
                File.AppendAllText(Path.Combine(_projectRoot, "Beta.Part.cs"), "\n// partial touch\n");
                break;
            case "interface-flip":
                File.WriteAllText(Path.Combine(_projectRoot, "Delta.cs"), """
                    namespace Sample;
                    public interface Delta { }
                    """);
                break;
            case "threshold":
                File.WriteAllText(Path.Combine(_projectRoot, ".unilyze.json"), """
                    { "smells": { "godClass": { "linesWarning": 9999 } } }
                    """);
                break;
            case "define":
                File.WriteAllText(Path.Combine(_projectRoot, "App.csproj"), """
                    <Project Sdk="Microsoft.NET.Sdk">
                      <PropertyGroup>
                        <TargetFramework>net8.0</TargetFramework>
                        <DefineConstants>INCREMENTAL_TEST</DefineConstants>
                      </PropertyGroup>
                    </Project>
                    """);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation), mutation, null);
        }
    }

    string Analyze(bool fullIncremental)
    {
        var args = new List<string> { "-p", _projectRoot, "--level", "syntax", "-f", "json" };
        if (fullIncremental)
            args.Add("--incremental");
        var (exitCode, stdout, stderr) = IncrementalCliHelper.Run(args.ToArray());
        Assert.Equal(0, exitCode);
        return stdout;
    }

    // The first run analyzed the old content, so its cache entry must not match the new one.
    [Fact]
    public void FileEditedDuringAnalysis_IsAnalyzedAgain()
    {
        var file = Path.Combine(_projectRoot, "EditedMidway.cs");
        File.WriteAllText(file, "public class EditedMidway { public void A() { } }");
        Build(new EditAfterParsing(() =>
            File.WriteAllText(file, "public class EditedMidway { public void A() { } public void B() { } }")));

        var next = Build(null);

        Assert.Equal(2, next.TypeMetrics!.Single(m => m.TypeName == "EditedMidway").MethodCount);

        AnalysisResult Build(IAnalysisLogSink? log) => AnalysisPipeline.Build(
            _projectRoot, null, null, requestedLevel: AnalysisLevel.Syntax, logSink: log, incremental: true);
    }

    sealed class EditAfterParsing(Action edit) : IAnalysisLogSink
    {
        public void Info(string message) { }
        public void Warning(string message) { }
        public void PhaseCompleted(string phase, TimeSpan elapsed) { }
        public void PhaseStarted(string phase)
        {
            if (phase == "aggregate")
                edit();
        }
    }
}
