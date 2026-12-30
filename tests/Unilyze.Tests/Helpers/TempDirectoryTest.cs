namespace Unilyze.Tests.Helpers;

/// <summary>Gives each test its own temporary directory and removes it afterwards.</summary>
public abstract class TempDirectoryTest : IDisposable
{
    protected readonly string _tempDir = Directory.CreateTempSubdirectory("unilyze-test-").FullName;

    protected string WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(_tempDir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public virtual void Dispose()
    {
        try
        {
            // git marks object files read-only; Windows refuses to recursively delete them.
            foreach (var file in Directory.EnumerateFiles(_tempDir, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_tempDir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: Windows keeps DLLs that Roslyn has loaded from the directory locked.
        }
    }
}
