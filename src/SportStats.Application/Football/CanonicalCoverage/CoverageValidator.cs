using SportStats.Domain;

namespace SportStats.Application.Football.Coverage;

/// <summary>Offline, bounded validation. Performs no reads, writes, provider requests or activation.</summary>
public static class CoverageValidator
{
    public const int MaximumTeams = 256;
    public const int MaximumFixtures = 65536;

    public static CoverageValidation Validate(CoverageRequest? request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reasons = new SortedSet<string>(StringComparer.Ordinal);
        var reconciled = new List<TeamReconciliation>();
        CoverageValidation Result(CoverageState state) => new(state, Array.AsReadOnly(reasons.ToArray()),
            Array.AsReadOnly(reconciled.OrderBy(x => x.TeamId).ToArray()), request?.Snapshot?.SnapshotId ?? Guid.Empty,
            request?.Manifest?.ManifestId ?? Guid.Empty, Token(request?.CurrentCanonicalVersion) ? request!.CurrentCanonicalVersion : null,
            request?.Snapshot?.CutoffUtc ?? default);
        if (request?.Profile?.Scope is null || request.Manifest is null || request.Snapshot is null
            || request.Freshness is null || request.Observations is null)
        { reasons.Add("invalid_request"); return Result(CoverageState.Rejected); }
        var p = request.Profile;
        var manifest = request.Manifest;
        var snapshot = request.Snapshot;
        var freshness = request.Freshness;
        if (manifest.Participants is null || manifest.Fixtures is null || snapshot.Rows is null
            || p.ExpectedTeams is < 2 or > MaximumTeams || p.ExpectedFixtures is < 1 or > MaximumFixtures
            || p.FixturesPerDirectedPair < 1 || p.MaximumVerificationAge <= TimeSpan.Zero
            || (long)p.ExpectedTeams * (p.ExpectedTeams - 1) * p.FixturesPerDirectedPair != p.ExpectedFixtures
            || manifest.Participants.Count > MaximumTeams || snapshot.Rows.Count > MaximumTeams
            || manifest.Fixtures.Count > MaximumFixtures || request.Observations.Count > MaximumFixtures)
        { reasons.Add("invalid_bounds"); return Result(CoverageState.Rejected); }
        var scope = p.Scope;
        if (!Token(scope.ProviderKey, TextByteBounds.ProviderKey) || !Token(scope.ProviderCompetitionId) || !Token(scope.ProviderSeasonId)
            || scope.QueryYear < 1 || scope.CompetitionId == Guid.Empty || scope.SeasonId == Guid.Empty
            || !Token(scope.TableType, TextByteBounds.ScopeToken) || !Token(scope.Scope, TextByteBounds.ScopeToken) || !Token(scope.Stage, TextByteBounds.ScopeToken)
            || scope.Group is not null && !Token(scope.Group, TextByteBounds.Group)) reasons.Add("invalid_scope");
        if (manifest.Scope != scope || snapshot.Scope != scope) reasons.Add("scope_mismatch");
        if (manifest.ManifestId == Guid.Empty || snapshot.SnapshotId == Guid.Empty) reasons.Add("missing_evidence_identity");
        CheckState(manifest.State, "manifest", reasons);
        CheckState(snapshot.State, "snapshot", reasons);
        CheckState(freshness.State, "freshness", reasons);
        var version = request.CurrentCanonicalVersion;
        if (!Token(version) || manifest.CanonicalVersion != version || snapshot.CanonicalVersion != version
            || freshness.CanonicalVersion != version) reasons.Add("canonical_version_mismatch");
        if (request.EvaluatedAtUtc.Kind != DateTimeKind.Utc || snapshot.CutoffUtc.Kind != DateTimeKind.Utc
            || freshness.VerifiedAtUtc.Kind != DateTimeKind.Utc || snapshot.CutoffUtc > request.EvaluatedAtUtc
            || freshness.VerifiedAtUtc > request.EvaluatedAtUtc || freshness.VerifiedAtUtc < snapshot.CutoffUtc
            || freshness.VerificationId == Guid.Empty) reasons.Add("invalid_freshness_evidence");
        if (request.EvaluatedAtUtc - freshness.VerifiedAtUtc > p.MaximumVerificationAge) reasons.Add("canonical_verification_stale");
        if (request.Invalidated) reasons.Add("checkpoint_invalidated");

        var participants = BoundedSnapshot(manifest.Participants, MaximumTeams, cancellationToken);
        var fixtures = BoundedSnapshot(manifest.Fixtures, MaximumFixtures, cancellationToken);
        var observations = BoundedSnapshot(request.Observations, MaximumFixtures, cancellationToken);
        var rows = BoundedSnapshot(snapshot.Rows, MaximumTeams, cancellationToken);
        if (participants.Length > MaximumTeams || rows.Length > MaximumTeams
            || fixtures.Length > MaximumFixtures || observations.Length > MaximumFixtures)
        { reasons.Add("invalid_bounds"); return Result(CoverageState.Rejected); }
        var teams = new Dictionary<Guid, string>();
        var providerTeams = new HashSet<string>(StringComparer.Ordinal);
        foreach (var team in participants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (team is null || team.TeamId == Guid.Empty || !Token(team.ProviderTeamId)
                || !teams.TryAdd(team.TeamId, team.ProviderTeamId) || !providerTeams.Add(team.ProviderTeamId))
                reasons.Add("participant_mapping_invalid");
        }
        if (participants.Length != p.ExpectedTeams || teams.Count != p.ExpectedTeams) reasons.Add("participant_mapping_incomplete");
        var byMatch = new Dictionary<Guid, FixtureIdentity>();
        var sourceMatches = new HashSet<string>(StringComparer.Ordinal);
        var pairs = new Dictionary<(Guid, Guid), int>();
        foreach (var fixture in fixtures)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ValidIdentity(fixture, teams)) { reasons.Add("manifest_identity_invalid"); continue; }
            if (!byMatch.TryAdd(fixture.MatchId, fixture) || !sourceMatches.Add(fixture.ProviderMatchId)) reasons.Add("manifest_duplicate_fixture");
            var pair = (fixture.HomeTeamId, fixture.AwayTeamId);
            pairs[pair] = pairs.GetValueOrDefault(pair) + 1;
        }
        if (fixtures.Length != p.ExpectedFixtures || byMatch.Count != p.ExpectedFixtures
            || pairs.Count != p.ExpectedTeams * (p.ExpectedTeams - 1)
            || pairs.Values.Any(count => count != p.FixturesPerDirectedPair)) reasons.Add("manifest_incomplete");

        var seen = new HashSet<Guid>();
        var observedSourceIds = new HashSet<string>(StringComparer.Ordinal);
        var observationIds = new HashSet<Guid>();
        var totals = teams.Keys.ToDictionary(id => id, _ => new long[6]);
        foreach (var match in observations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (match is null || !ValidIdentity(match.Identity, teams)) { reasons.Add("observation_identity_invalid"); continue; }
            if (match.Scope != scope) reasons.Add("observation_scope_mismatch");
            if (!seen.Add(match.Identity.MatchId) || !observedSourceIds.Add(match.Identity.ProviderMatchId)) reasons.Add("duplicate_observation");
            if (!byMatch.TryGetValue(match.Identity.MatchId, out var expected) || expected != match.Identity) reasons.Add("fixture_identity_conflict");
            var evidence = match.Provenance;
            if (evidence is null) reasons.Add("provenance_missing");
            else
            {
                CheckState(evidence.State, "provenance", reasons);
                if (evidence.ObservationId == Guid.Empty || !observationIds.Add(evidence.ObservationId)
                    || !Token(evidence.SourceIdentity) || !evidence.KickoffVerified || !evidence.StatusVerified
                    || !evidence.FullTimeScoreVerified || !evidence.DurationVerified) reasons.Add("provenance_fields_unverified");
                if (evidence.CanonicalVersion != version) reasons.Add("match_version_mismatch");
                if (evidence.SupersedesObservationId == evidence.ObservationId || evidence.SupersedesObservationId == Guid.Empty
                    || evidence.RejectionCode is not null
                    || evidence.ProviderObservationId is not null && !Token(evidence.ProviderObservationId)
                    || evidence.ProviderRevisionId is not null && !Token(evidence.ProviderRevisionId))
                    reasons.Add("provenance_rejected");
                if (evidence.RetrievedAtUtc.Kind != DateTimeKind.Utc || evidence.RetrievedAtUtc > freshness.VerifiedAtUtc
                    || evidence.ProviderUpdatedAtUtc is DateTime updated && (updated.Kind != DateTimeKind.Utc || updated > evidence.RetrievedAtUtc))
                    reasons.Add("observation_time_invalid");
            }
            if (match.KickoffUtc is not DateTime kickoff || kickoff.Kind != DateTimeKind.Utc) reasons.Add("kickoff_unverified");
            if (match.Status is not ("SCHEDULED" or "TIMED" or "IN_PLAY" or "PAUSED" or "POSTPONED" or "CANCELLED" or "SUSPENDED" or "FINISHED"))
                reasons.Add("status_unverified");
            if (match.HomeGoals < 0 || match.AwayGoals < 0) reasons.Add("score_invalid");
            if (match.Status != "FINISHED")
            {
                if (match.HomeGoals is not null || match.AwayGoals is not null
                    || match.Status is "IN_PLAY" or "PAUSED" && match.KickoffUtc > snapshot.CutoffUtc)
                    reasons.Add("unfinished_fields_conflict");
                continue;
            }
            if (match.Duration != "REGULAR" || match.HomeGoals is not >= 0 || match.AwayGoals is not >= 0
                || match.KickoffUtc is not DateTime finishedAt || finishedAt > snapshot.CutoffUtc
                || evidence is not null && finishedAt > evidence.RetrievedAtUtc)
            { reasons.Add("finished_fields_conflict"); continue; }
            Add(totals[match.Identity.HomeTeamId], match.HomeGoals.Value, match.AwayGoals.Value);
            Add(totals[match.Identity.AwayTeamId], match.AwayGoals.Value, match.HomeGoals.Value);
        }
        if (observations.Length != p.ExpectedFixtures || seen.Count != byMatch.Count || byMatch.Keys.Any(id => !seen.Contains(id)))
            reasons.Add("fixture_coverage_incomplete");
        var rowTeams = new HashSet<Guid>();
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (row is null || !rowTeams.Add(row.TeamId) || !totals.TryGetValue(row.TeamId, out var t))
            { reasons.Add("standings_participant_invalid"); continue; }
            var equal = row.Played == t[0] && row.Wins == t[1] && row.Draws == t[2] && row.Losses == t[3]
                && row.GoalsFor == t[4] && row.GoalsAgainst == t[5] && row.GoalDifference == t[4] - t[5];
            if (!equal) reasons.Add("team_statistics_mismatch");
            reconciled.Add(new(row.TeamId, t[0], t[1], t[2], t[3], t[4], t[5], t[4] - t[5], equal));
        }
        if (rowTeams.Count != p.ExpectedTeams || rows.Length != p.ExpectedTeams) reasons.Add("standings_participant_incomplete");
        if (reasons.Any(x => x.EndsWith("_invalidated", StringComparison.Ordinal))) return Result(CoverageState.Invalidated);
        if (reasons.Contains("canonical_verification_stale")) return Result(CoverageState.Stale);
        if (reasons.Any(x => x.EndsWith("_unverified", StringComparison.Ordinal))) return Result(CoverageState.Unverified);
        return Result(reasons.Count == 0 ? CoverageState.EligibleForAtomicCommit : CoverageState.Rejected);
    }

    private static T[] BoundedSnapshot<T>(IEnumerable<T> values, int maximum, CancellationToken cancellationToken)
    {
        var result = new List<T>();
        foreach (var value in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add(value);
            if (result.Count > maximum) break;
        }
        return result.ToArray();
    }

    private static void CheckState(EvidenceState state, string prefix, ISet<string> reasons)
    {
        if (state != EvidenceState.Verified) reasons.Add(prefix + (state == EvidenceState.Invalidated ? "_invalidated"
            : state == EvidenceState.Unverified ? "_unverified" : "_rejected"));
    }
    private static bool Token(string? value, int maxBytes = 128) => value is { Length: > 0 } && value.Length <= maxBytes
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':' or '/');
    private static bool ValidIdentity(FixtureIdentity? f, IReadOnlyDictionary<Guid, string> teams) => f is not null
        && f.MatchId != Guid.Empty && Token(f.ProviderMatchId, TextByteBounds.ProviderMatchId) && f.HomeTeamId != f.AwayTeamId
        && teams.TryGetValue(f.HomeTeamId, out var home) && home == f.ProviderHomeTeamId
        && teams.TryGetValue(f.AwayTeamId, out var away) && away == f.ProviderAwayTeamId;
    private static void Add(long[] t, int goals, int against)
    { t[0]++; t[goals > against ? 1 : goals == against ? 2 : 3]++; t[4] += goals; t[5] += against; }
}
