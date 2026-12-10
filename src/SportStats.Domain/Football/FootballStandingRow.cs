namespace SportStats.Domain.Football;

public sealed class FootballStandingRow
{
    private FootballStandingRow() { }
    public FootballStandingRow(FootballStandingSnapshot snapshot, FootballSeasonTeam participant, int position,
        int? played = null, int? wins = null, int? draws = null, int? losses = null,
        int? goalsFor = null, int? goalsAgainst = null, int? goalDifference = null, int? points = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(participant);
        if (snapshot.SeasonId != participant.SeasonId) throw new ArgumentException("The team must participate in the snapshot season.", nameof(participant));
        if (position < 1) throw new ArgumentOutOfRangeException(nameof(position));
        Nonnegative(played, nameof(played));
        Nonnegative(wins, nameof(wins));
        Nonnegative(draws, nameof(draws));
        Nonnegative(losses, nameof(losses));
        Nonnegative(goalsFor, nameof(goalsFor));
        Nonnegative(goalsAgainst, nameof(goalsAgainst));
        if (played.HasValue && wins.HasValue && draws.HasValue && losses.HasValue &&
            (long)played.Value != (long)wins.Value + draws.Value + losses.Value)
            throw new ArgumentException("Played must equal the supplied wins, draws and losses.");
        if (goalsFor.HasValue && goalsAgainst.HasValue && goalDifference.HasValue &&
            (long)goalDifference.Value != (long)goalsFor.Value - goalsAgainst.Value)
            throw new ArgumentException("Goal difference must match the supplied goal totals.");
        Snapshot = snapshot;
        SnapshotId = snapshot.Id;
        SeasonId = snapshot.SeasonId;
        Team = participant.Team;
        TeamId = participant.TeamId;
        Position = position;
        Played = played;
        Wins = wins;
        Draws = draws;
        Losses = losses;
        GoalsFor = goalsFor;
        GoalsAgainst = goalsAgainst;
        GoalDifference = goalDifference;
        Points = points;
    }
    public Guid SnapshotId { get; private set; }
    public Guid SeasonId { get; private set; }
    public Guid TeamId { get; private set; }
    public FootballStandingSnapshot Snapshot { get; private set; } = null!;
    public FootballTeam Team { get; private set; } = null!;
    public int Position { get; private set; }
    public int? Played { get; private set; }
    public int? Wins { get; private set; }
    public int? Draws { get; private set; }
    public int? Losses { get; private set; }
    public int? GoalsFor { get; private set; }
    public int? GoalsAgainst { get; private set; }
    public int? GoalDifference { get; private set; }
    public int? Points { get; private set; }

    private static void Nonnegative(int? value, string name)
    {
        if (value < 0) throw new ArgumentOutOfRangeException(name);
    }
}
