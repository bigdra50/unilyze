namespace Unilyze.Dup;

internal readonly record struct CloneTokenRange(string FilePath, int StartIndex, int EndIndexExclusive)
{
    public int Length => EndIndexExclusive - StartIndex;

    public bool Contains(CloneTokenRange other) =>
        FilePath == other.FilePath
        && StartIndex <= other.StartIndex
        && other.EndIndexExclusive <= EndIndexExclusive;
}
