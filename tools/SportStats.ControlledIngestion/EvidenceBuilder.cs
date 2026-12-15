using System.Globalization;
using SportStats.Application.Football.Coverage;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.Standings;
using SportStats.Infrastructure.FootballData;
using SportStats.Infrastructure.Persistence.CombinedIngestion;

namespace SportStats.ControlledIngestion;

/// <summary>Canonical ids the evidence binds to: real ids read after C1/C2, or rehearsal placeholders.</summary>
internal sealed record EvidenceScope(Guid StateId, long BaselineGeneration, Guid CompetitionId, Guid SeasonId,
    IReadOnlyDictionary<string, Guid> Teams, IReadOnlyDictionary<string, ScopeMatch> Matches);

internal sealed record BuiltEvidence(CombinedIngestionRequest Request, CombinedIngestionApprovedEvidence Evidence);

/// <summary>Thrown with a fixed reason code only. Never carries provider values.</summary>
internal sealed class EvidenceRejectedException(string code) : Exception("Evidence could not be built.")
{
    internal string Code { get; } = code;
}

/// <summary>G2/G3 producer, tool-only (D-P5-4). Builds the CoverageRequest and the approved evidence from the two
/// ingest captures and the canonical ids. The user's typed confirmation plus T1/I1 are the approval it encodes.</summary>
internal static class EvidenceBuilder
{
    internal const string PolicyVersion = "p5-trial-1";
    internal const string ManifestVersion = "pl-2026-27-m1";
    internal const string CutoffMeaning = "observation-as-of";
    internal static readonly TimeSpan Validity = TimeSpan.FromHours(24);

    internal static BuiltEvidence Build(EvidenceScope scope, CapturedResponse standingsCapture, CapturedResponse matchesCapture,
        Guid batchId, string idempotencyKey, DateTime verifiedAtUtc, DateTime evaluatedAtUtc)
    {
        var request = new CombinedIngestionRequest(scope.StateId, batchId, idempotencyKey, scope.BaselineGeneration,
            matchesCapture.Json, matchesCapture.Metadata, standingsCapture.Json, standingsCapture.Metadata);
        SourcePreservingMatches projection;
        NormalizedStandings standings;
        try
        {
            projection = SourcePreservingMatchProjection.Project(matchesCapture.Json, matchesCapture.Metadata);
            standings = new FootballDataStandingsNormalizer().Normalize(standingsCapture.Json, FootballDataStandingsProfile.QueryYear,
                standingsCapture.CompletedAtUtc);
        }
        catch (Exception error) when (error is FormatException or ArgumentException)
        {
            throw new EvidenceRejectedException("capture_not_projectable");
        }
        var version = CombinedIngestionOperation.CanonicalVersion(scope.StateId, checked(scope.BaselineGeneration + 1));
        var profile = CoverageProfile.PremierLeague2026(scope.CompetitionId, scope.SeasonId);
        var participants = scope.Teams.OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(x => new ParticipantMapping(x.Key, x.Value)).ToArray();
        var fixtures = new List<FixtureIdentity>(projection.Matches.Count);
        var observations = new List<CanonicalMatchEvidence>(projection.Matches.Count);
        foreach (var source in projection.Matches)
        {
            if (!scope.Matches.TryGetValue(source.Identity.ExternalId, out var match)
                || !scope.Teams.TryGetValue(source.HomeTeam.ExternalId, out var home)
                || !scope.Teams.TryGetValue(source.AwayTeam.ExternalId, out var away)
                || match.HomeTeamId != home || match.AwayTeamId != away)
                throw new EvidenceRejectedException("fixture_identity_conflict");
            var fixture = new FixtureIdentity(source.Identity.ExternalId, match.MatchId, source.HomeTeam.ExternalId,
                source.AwayTeam.ExternalId, home, away);
            fixtures.Add(fixture);
            observations.Add(new(profile.Scope, fixture, Date(source.KickoffUtc), source.Status.Value, Number(source.HomeGoals),
                Number(source.AwayGoals), source.Duration.Value,
                new(Guid.NewGuid(), projection.Source.Endpoint, projection.Capture.ProviderObservationId,
                    projection.Capture.ProviderRevisionId, version, projection.Capture.RetrievedAtUtc, Date(source.ProviderUpdatedAtUtc),
                    EvidenceState.Verified, true, true, true, true)));
        }
        var rows = standings.Rows.Select(row => scope.Teams.TryGetValue(row.ProviderTeamId, out var team)
            ? new StandingStatistics(team, row.Played, row.Wins, row.Draws, row.Losses, row.GoalsFor, row.GoalsAgainst, row.GoalDifference)
            : throw new EvidenceRejectedException("standings_participant_unmapped")).ToArray();
        // D-P5-4: the cutoff is the earlier of the two capture completions.
        var cutoff = standingsCapture.CompletedAtUtc < matchesCapture.CompletedAtUtc ? standingsCapture.CompletedAtUtc : matchesCapture.CompletedAtUtc;
        var coverage = new CoverageRequest(profile,
            new(Guid.NewGuid(), profile.Scope, version, EvidenceState.Verified, participants, fixtures.AsReadOnly()),
            new(Guid.NewGuid(), profile.Scope, version, cutoff, EvidenceState.Verified, rows),
            observations.AsReadOnly(), new(version, verifiedAtUtc, EvidenceState.Verified, Guid.NewGuid()), version, evaluatedAtUtc);
        return new(request, new(coverage, PolicyVersion, ManifestVersion, CutoffMeaning, verifiedAtUtc + Validity));
    }

    /// <summary>EvaluatedAtUtc is set immediately before ExecuteAsync (D-P5-4); everything else stays as built.</summary>
    internal static BuiltEvidence EvaluatedAt(BuiltEvidence built, DateTime evaluatedAtUtc) =>
        built with { Evidence = built.Evidence with { Coverage = built.Evidence.Coverage with { EvaluatedAtUtc = evaluatedAtUtc } } };

    private static int? Number(SourceObservedField field) => field.Value is null ? null : int.Parse(field.Value, CultureInfo.InvariantCulture);
    private static DateTime? Date(SourceObservedField field) => field.Value is null ? null
        : DateTime.Parse(field.Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
