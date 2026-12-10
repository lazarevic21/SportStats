namespace SportStats.ProviderValidation;

public sealed record ValidationOptions(bool Live, string Competition = "PL", int? Year = null,
    bool Compare = false, int SpacingSeconds = 7, bool Standings = false, int? Season = null,
    bool Matches = false, string? StandingsContext = null, bool Reconcile = false,
    string? StandingsArtifact = null, string? MatchesArtifact = null, string? ArtifactOutput = null)
{
    public static bool TryParse(string[] args, out ValidationOptions options)
    {
        options = new(false);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (!seen.Add(arg)) return false;
            if (arg == "--live") options = options with { Live = true };
            else if (arg == "--standings") options = options with { Standings = true };
            else if (arg == "--matches") options = options with { Matches = true };
            else if (arg == "--reconcile") options = options with { Reconcile = true };
            else if (arg == "--compare") options = options with { Compare = true };
            else if (arg is "--competition" or "--year" or "--spacing-seconds" or "--season" or "--standings-context"
                or "--standings-artifact" or "--matches-artifact" or "--artifact-output")
            {
                if (++i >= args.Length) return false;
                var value = args[i];
                if (arg == "--competition") options = options with { Competition = value };
                else if (arg == "--standings-context") options = options with { StandingsContext = value };
                else if (arg == "--standings-artifact") options = options with { StandingsArtifact = value };
                else if (arg == "--matches-artifact") options = options with { MatchesArtifact = value };
                else if (arg == "--artifact-output") options = options with { ArtifactOutput = value };
                else if (int.TryParse(value, out var number))
                    options = arg == "--year" ? options with { Year = number }
                        : arg == "--season" ? options with { Season = number }
                        : options with { SpacingSeconds = number };
                else return false;
            }
            else return false;
        }
        return options.IsValid && (!options.Reconcile || seen.All(argument =>
            argument is "--reconcile" or "--standings-artifact" or "--matches-artifact"));
    }

    public bool IsValid => Reconcile
        ? !Live && !Standings && !Matches && !Compare && Year is null && Season is null
            && Competition == "PL" && SpacingSeconds == 7 && StandingsContext is null && ArtifactOutput is null
            && ValidPath(StandingsArtifact) && ValidPath(MatchesArtifact)
        : StandingsArtifact is null && MatchesArtifact is null && Competition is { Length: > 0 and <= 64 } &&
        Competition.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') &&
        (Year is null or >= 2000 and <= 2100) && SpacingSeconds is >= 7 and <= 300 &&
        !(Standings && Matches) &&
        (Standings || Matches ? Competition == "PL" && Season is >= 2000 and <= 2100 && Year is null && !Compare
            : Season is null) &&
        (!Matches || Season == 2026) &&
        (StandingsContext is null || Matches && ValidPath(StandingsContext)) &&
        (ArtifactOutput is null || (Standings || Matches) && Season == 2026 && ValidPath(ArtifactOutput));

    private static bool ValidPath(string? path) => !string.IsNullOrWhiteSpace(path)
        && path.Length <= 4096 && !path.Any(char.IsControl);
}
