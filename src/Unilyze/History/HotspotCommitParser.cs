namespace Unilyze.History;

internal static class HotspotCommitParser
{
    const char RecordDelimiter = '\x01';
    const char FieldDelimiter = '\x1f';

    internal static IReadOnlyList<GitCommitRecord> ParseCommitLog(string gitLogOutput)
    {
        var commits = new List<GitCommitRecord>();
        List<string>? files = null;

        foreach (var line in gitLogOutput.Split(
                     ['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line[0] != RecordDelimiter)
            {
                files?.Add(line);
                continue;
            }

            files = null;
            var fields = line[1..].Split(FieldDelimiter);
            if (fields.Length < 4)
                continue;

            _ = long.TryParse(fields[3], out var timestamp);
            files = [];
            commits.Add(new GitCommitRecord(fields[0], fields[1], fields[2], timestamp, files));
        }

        return commits;
    }
}
