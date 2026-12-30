namespace Unilyze.Tests.Pipeline;

public sealed class AnalysisLogSinkTests
{
    [Fact]
    public void QuietSink_SuppressesInfo_KeepsWarning()
    {
        var output = CaptureStderr(quiet: true, sink =>
        {
            sink.Info("info-line");
            sink.Warning("warn-line");
        });

        Assert.DoesNotContain("info-line", output);
        Assert.Contains("warn-line", output);
    }

    [Fact]
    public void NonQuietSink_WritesInfo()
    {
        Assert.Contains("info-line", CaptureStderr(quiet: false, sink => sink.Info("info-line")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RedirectedStderr_EmitsNoPhaseProgress(bool quiet)
    {
        var output = CaptureStderr(quiet, sink => sink.PhaseCompleted("discover", TimeSpan.FromSeconds(1.2)));

        Assert.DoesNotContain(" done ", output);
    }

    static string CaptureStderr(bool quiet, Action<ConsoleAnalysisLogSink> log)
    {
        var originalError = Console.Error;
        using var capture = new StringWriter();
        Console.SetError(capture);
        try
        {
            log(new ConsoleAnalysisLogSink(quiet: quiet));
            return capture.ToString();
        }
        finally
        {
            Console.SetError(originalError);
        }
    }
}
