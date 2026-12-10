using SportStats.Domain.Platform;

namespace SportStats.Domain.Football;

public sealed class FootballStandingSnapshot
{
    private FootballStandingSnapshot() { }
    public FootballStandingSnapshot(Guid id, Season season, string providerKey, DateTime retrievedAtUtc, string tableType, string scope,
        string? stage = null, string? group = null, string? providerCompetitionId = null,
        string? providerSeasonId = null, int? queryYear = null)
    {
        DomainGuard.Football(season);
        Id = DomainGuard.Id(id, nameof(id));
        Season = season;
        SeasonId = season.Id;
        ProviderKey = DomainGuard.Text(providerKey, nameof(providerKey), TextByteBounds.ProviderKey);
        RetrievedAtUtc = DomainGuard.Utc(retrievedAtUtc, nameof(retrievedAtUtc));
        TableType = DomainGuard.Text(tableType, nameof(tableType), TextByteBounds.ScopeToken);
        Scope = DomainGuard.Text(scope, nameof(scope), TextByteBounds.ScopeToken);
        Stage = stage is null ? null : DomainGuard.Text(stage, nameof(stage), TextByteBounds.ScopeToken);
        Group = group is null ? null : DomainGuard.Text(group, nameof(group), TextByteBounds.Group);
        StageKey = Stage is null ? "N" : "V" + Stage;
        GroupKey = Group is null ? "N" : "V" + Group;
        ProviderCompetitionId = providerCompetitionId is null ? null : DomainGuard.Text(providerCompetitionId, nameof(providerCompetitionId));
        ProviderSeasonId = providerSeasonId is null ? null : DomainGuard.Text(providerSeasonId, nameof(providerSeasonId));
        if (queryYear is < 2000 or > 2100) throw new ArgumentOutOfRangeException(nameof(queryYear));
        QueryYear = queryYear;
    }
    public FootballStandingSnapshot(Season season, string providerKey, DateTime retrievedAtUtc, string tableType, string scope,
        string? stage = null, string? group = null, string? providerCompetitionId = null,
        string? providerSeasonId = null, int? queryYear = null)
        : this(Guid.NewGuid(), season, providerKey, retrievedAtUtc, tableType, scope,
            stage, group, providerCompetitionId, providerSeasonId, queryYear) { }
    public Guid Id { get; private set; }
    public Guid SeasonId { get; private set; }
    public Season Season { get; private set; } = null!;
    public string ProviderKey { get; private set; } = null!;
    public DateTime RetrievedAtUtc { get; private set; }
    public string TableType { get; private set; } = null!;
    public string Scope { get; private set; } = null!;
    public string? Stage { get; private set; }
    public string? Group { get; private set; }
    public string StageKey { get; private set; } = null!;
    public string GroupKey { get; private set; } = null!;
    public string? ProviderCompetitionId { get; private set; }
    public string? ProviderSeasonId { get; private set; }
    public int? QueryYear { get; private set; }
}
