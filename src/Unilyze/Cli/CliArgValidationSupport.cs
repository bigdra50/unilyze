namespace Unilyze.Cli;

internal static class CliArgValidationSupport
{
    public static bool IsHelpRequest(string[] args) =>
        args.Any(arg => arg is "-h" or "--help");

    public static int ReportUnknown(string kind, string token, IEnumerable<string> candidates)
    {
        var message = $"Unknown {kind}: '{token}'";
        var suggestion = FindClosestMatch(token, candidates);
        if (suggestion is not null)
            message += $". Did you mean '{suggestion}'?";
        Console.Error.WriteLine(message);
        return 1;
    }

    public static string? FindUnknownOption(
        string[] args,
        IReadOnlySet<string> valueOptions,
        IReadOnlySet<string> booleanOptions)
    {
        for (var i = 0; i < args.Length; i++)
        {
            var option = args[i];
            if (!option.StartsWith('-'))
                continue;
            if (!valueOptions.Contains(option) && !booleanOptions.Contains(option))
                return option;
            if (valueOptions.Contains(option))
                i++;
        }

        return null;
    }

    public static List<string> ExtractPositionalArgs(
        string[] args,
        IReadOnlySet<string> valueOptions)
    {
        var positionals = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith('-'))
                positionals.Add(args[i]);
            else if (valueOptions.Contains(args[i]))
                i++;
        }
        return positionals;
    }

    public static int ValidateSubcommand(string subcommand, IEnumerable<string> candidates) =>
        candidates.Contains(subcommand)
            ? 0
            : ReportUnknown("subcommand", subcommand, candidates);

    public static int ValidateOptionsAndPositionals(
        string[] args,
        IReadOnlySet<string> valueOptions,
        IReadOnlySet<string> booleanOptions,
        string command)
    {
        if (IsHelpRequest(args))
            return 0;

        var optionError = ValidateOptions(args, valueOptions, booleanOptions);
        if (optionError != 0)
            return optionError;

        var extra = ExtractPositionalArgs(args, valueOptions).FirstOrDefault();
        return extra is null ? 0 : ReportUnknown("subcommand", extra, [command]);
    }

    public static int ValidateOptions(
        string[] args,
        IReadOnlySet<string> valueOptions,
        IReadOnlySet<string> booleanOptions)
    {
        var unknown = FindUnknownOption(args, valueOptions, booleanOptions);
        return unknown is null
            ? 0
            : ReportUnknown("option", unknown, valueOptions.Concat(booleanOptions));
    }

    static string? FindClosestMatch(string token, IEnumerable<string> candidates, int maxDistance = 2)
    {
        string? best = null;
        var bestDistance = int.MaxValue;

        foreach (var candidate in candidates)
        {
            var distance = LevenshteinDistance(token, candidate);
            if (distance > maxDistance || distance >= bestDistance)
                continue;
            bestDistance = distance;
            best = candidate;
        }

        return best;
    }

    static int LevenshteinDistance(string source, string target)
    {
        var previous = Enumerable.Range(0, target.Length + 1).ToArray();
        var current = new int[target.Length + 1];

        for (var i = 1; i <= source.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= target.Length; j++)
            {
                var substitutionCost = source[i - 1] == target[j - 1] ? 0 : 1;
                current[j] = Math.Min(
                    Math.Min(current[j - 1] + 1, previous[j] + 1),
                    previous[j - 1] + substitutionCost);
            }

            (previous, current) = (current, previous);
        }

        return previous[target.Length];
    }
}
