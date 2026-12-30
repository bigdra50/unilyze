namespace Unilyze.Tests.Discovery;

public sealed class DirectoryGlobMatcherTests : TempDirectoryTest
{
    public DirectoryGlobMatcherTests()
    {
        Directory.CreateDirectory(Path.Combine(_tempDir, "packages", "a"));
        Directory.CreateDirectory(Path.Combine(_tempDir, "packages", "b"));
        Directory.CreateDirectory(Path.Combine(_tempDir, "packages", "a", "Runtime"));
        Directory.CreateDirectory(Path.Combine(_tempDir, "nested", "deep", "Modules", "core"));
    }

    [Fact]
    public void Expand_SingleStar_MatchesDirectChildren()
    {
        var matches = DirectoryGlobMatcher.Expand([Path.Combine(_tempDir, "packages", "*")]);
        Assert.Equal(2, matches.Count);
        Assert.Contains(matches, m => m.Path.EndsWith($"{Path.DirectorySeparatorChar}a", StringComparison.Ordinal));
        Assert.Contains(matches, m => m.Path.EndsWith($"{Path.DirectorySeparatorChar}b", StringComparison.Ordinal));
    }

    [Fact]
    public void Expand_DoubleStar_MatchesNestedDirectories()
    {
        var matches = DirectoryGlobMatcher.Expand([Path.Combine(_tempDir, "nested", "**", "Modules", "*")]);
        Assert.Single(matches);
        Assert.EndsWith($"{Path.DirectorySeparatorChar}core", matches[0].Path);
    }

    [Fact]
    public void Expand_NoMatches_ReturnsEmpty()
    {
        var matches = DirectoryGlobMatcher.Expand([Path.Combine(_tempDir, "missing", "*")]);
        Assert.Empty(matches);
    }

    [Fact]
    public void Expand_MultiplePatterns_DeduplicatesAndSorts()
    {
        var pattern = Path.Combine(_tempDir, "packages", "a");
        var matches = DirectoryGlobMatcher.Expand(
        [
            Path.Combine(_tempDir, "packages", "*"),
            pattern,
        ]);
        Assert.Equal(2, matches.Count);
        Assert.Equal(matches.OrderBy(m => m.Path, StringComparer.Ordinal).ToList(), matches);
    }

    [Fact]
    public void DeriveProjectName_ReplacesSeparatorsWithDash()
    {
        var pattern = Path.Combine(_tempDir, "packages", "*");
        var match = Path.Combine(_tempDir, "packages", "a", "Runtime");
        var name = DirectoryGlobMatcher.DeriveProjectName(pattern, match);
        Assert.Equal("a-Runtime", name);
    }

    [Fact]
    public void DeriveProjectName_SingleSegment_UsesDirectoryName()
    {
        var pattern = Path.Combine(_tempDir, "packages", "*");
        var match = Path.Combine(_tempDir, "packages", "b");
        var name = DirectoryGlobMatcher.DeriveProjectName(pattern, match);
        Assert.Equal("b", name);
    }

    [Fact]
    public void Expand_PrefixedWildcard_MatchesByPrefix()
    {
        foreach (var name in new[] { "Game", "GameA", "GameB", "Tool" })
            Directory.CreateDirectory(Path.Combine(_tempDir, "mono", name, "Src"));
        var pattern = Path.Combine(_tempDir, "mono", "Game*");

        var matches = DirectoryGlobMatcher.Expand([pattern]);

        Assert.Equal(
            ["Game", "GameA", "GameB"],
            matches.Select(m => DirectoryGlobMatcher.DeriveProjectName(m.Pattern, m.Path)));
    }
}
