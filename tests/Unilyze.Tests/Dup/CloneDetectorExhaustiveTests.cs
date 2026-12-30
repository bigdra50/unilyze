namespace Unilyze.Tests.Dup;

// Checks the detector against the definition of a clone on every small input instead of
// hand-picked ones: all triples of files with up to 5 tokens over {a, b} (43,680 inputs), with a
// window of 2 tokens.
public sealed class CloneDetectorExhaustiveTests
{
    const int MinTokens = 2;

    static readonly string[] SmallFiles = Enumerable.Range(0, 6)
        .SelectMany(length => Enumerable.Range(0, 1 << length)
            .Select(bits => string.Concat(Enumerable.Range(0, length).Select(i => (bits >> i & 1) == 0 ? 'a' : 'b'))))
        .ToArray();

    [Fact]
    public void EveryInput_ReportsExactlyTheDuplicatedTokens()
    {
        for (var i = 0; i < SmallFiles.Length; i++)
            for (var j = i; j < SmallFiles.Length; j++)
                for (var k = j; k < SmallFiles.Length; k++)
                    Check(SmallFiles[i], SmallFiles[j], SmallFiles[k]);
    }

    [Fact]
    public void OverlappingBlocksCopiedToDifferentFiles_AreTwoClones()
    {
        var classes = Detect(3, "abcdefg", "abcd", "defg");
        Assert.Equal(["0:0-4 1:0-4", "0:3-7 2:0-4"], classes.Select(Describe).Order());
    }

    [Fact]
    public void SharedBlockWithLongerPairwiseMatch_ReportsBoth()
    {
        var classes = Detect(3, "abcdeXY", "abcdeZW", "abcQ");
        Assert.Equal(["0:0-3 1:0-3 2:0-3", "0:0-5 1:0-5"], classes.Select(Describe).Order());
    }

    static void Check(params string[] files)
    {
        var classes = Detect(MinTokens, files);
        var covered = files.Select(f => new bool[f.Length]).ToArray();

        foreach (var cloneClass in classes)
        {
            var name = $"[{string.Join(" ", files)}] {Describe(cloneClass)}";
            Assert.True(cloneClass.Occurrences.Count >= 2, name);
            Assert.True(cloneClass.TokenCount >= MinTokens, name);
            var previous = (File: -1, End: 0);
            foreach (var (file, start, end) in cloneClass.Occurrences.Select(Position))
            {
                Assert.True(file != previous.File || start >= previous.End, $"{name}: overlapping occurrences");
                Assert.True(end - start >= cloneClass.TokenCount, $"{name}: occurrence shorter than the clone");
                previous = (file, end);
                for (var i = start; i < end; i++)
                    covered[file][i] = true;
            }

            // The shared text appears in every occurrence, and fills it (repeating text may overlap itself)
            var (f0, s0, _) = Position(cloneClass.Occurrences.MinBy(o => o.EndLine - o.StartLine)!);
            var text = files[f0].Substring(s0, cloneClass.TokenCount);
            foreach (var (file, start, end) in cloneClass.Occurrences.Select(Position))
                Assert.True(IsFilledBy(files[file][start..end], text), $"{name}: '{text}' does not fill file {file}");
        }

        // Every window that also occurs in another file is reported
        for (var file = 0; file < files.Length; file++)
            for (var start = 0; start + MinTokens <= files[file].Length; start++)
            {
                var window = files[file].Substring(start, MinTokens);
                if (files.Where((other, index) => index != file && other.Contains(window)).Any())
                    Assert.True(covered[file][start] && covered[file][start + MinTokens - 1],
                        $"[{string.Join(" ", files)}] file {file} '{window}' at {start} is not reported");
            }
    }

    static bool IsFilledBy(string region, string text)
    {
        var filled = 0;
        for (var i = 0; i + text.Length <= region.Length; i++)
            if (i <= filled && string.CompareOrdinal(region, i, text, 0, text.Length) == 0)
                filled = i + text.Length;
        return filled == region.Length;
    }

    // Token index + 1 is used as the line number, so occurrences can be read back as token ranges
    static IReadOnlyList<CloneClass> Detect(int minTokens, params string[] files) =>
        CloneDetector.Detect(
            files.Select((text, index) => new FileTokenSequence(
                index.ToString(),
                text.Select((c, i) => new NormalizedToken(c.ToString(), i + 1, i + 1)).ToList(),
                text.Length)).ToList(),
            minTokens);

    static (int File, int Start, int End) Position(CloneOccurrence o) => (int.Parse(o.File), o.StartLine - 1, o.EndLine);

    static string Describe(CloneClass c) =>
        string.Join(" ", c.Occurrences.Select(Position).Select(p => $"{p.File}:{p.Start}-{p.End}"));
}
