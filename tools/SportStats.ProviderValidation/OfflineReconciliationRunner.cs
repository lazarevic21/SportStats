using System.Text;
using System.Text.Json;

namespace SportStats.ProviderValidation;

/// <summary>Offline-only reconciliation. No services, secrets, network or canonical persistence are required.</summary>
public sealed class OfflineReconciliationRunner
{
    public async Task<int> RunAsync(string standingsPath, string matchesPath, TextWriter output,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var standings = await ReadAsync(standingsPath, cancellationToken);
            var matches = await ReadAsync(matchesPath, cancellationToken);
            return await InspectAsync(standings, matches, output, cancellationToken);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or FormatException or NotSupportedException or System.Security.SecurityException)
        {
            await output.WriteLineAsync("reconciliation: artifact input unavailable, invalid or oversized; paths, contents and exception details suppressed. recentForm=unavailable; canonicalCoverage=unverified.");
            return 1;
        }
    }

    public async Task<int> InspectAsync(string standingsJson, string matchesJson, TextWriter output,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var standings = ReconciliationArtifactCodec.Parse(standingsJson);
            var matches = ReconciliationArtifactCodec.Parse(matchesJson);
            if (standings.Kind != "standings" || matches.Kind != "matches") throw new FormatException();
            var identityMatches = standings.SeasonStartDate == matches.SeasonStartDate
                && standings.SeasonEndDate == matches.SeasonEndDate;
            var earliest = new[] { ReconciliationArtifactCodec.Utc(standings.RequestStartedAtUtc),
                ReconciliationArtifactCodec.Utc(matches.RequestStartedAtUtc) }.Min();
            var latest = new[] { ReconciliationArtifactCodec.Utc(standings.RetrievedAtUtc),
                ReconciliationArtifactCodec.Utc(matches.RetrievedAtUtc) }.Max();
            var timeMatches = latest - earliest <= ReconciliationArtifactCodec.MaximumObservationWindow;
            await output.WriteLineAsync($"observation: maximumWindowSeconds=300; actualWindowSeconds={(latest - earliest).TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)}; comparable={timeMatches}; seasonIdentityMatches={identityMatches}. HTTP Date is transport metadata, not a provider revision; a close window does not prove atomicity or freshness.");
            if (!identityMatches || !timeMatches)
            {
                await output.WriteLineAsync("reconciliation: snapshots cannot safely compare; passed=False; comparable=False; recentForm=unavailable; canonicalCoverage=unverified.");
                return 1;
            }

            var expected = new Dictionary<int, ReconciliationStanding>();
            var positions = new HashSet<int>();
            var duplicateTeams = 0;
            var duplicatePositions = 0;
            var inconsistentRows = 0;
            foreach (var row in standings.Standings!)
            {
                if (!expected.TryAdd(row.TeamId, row)) duplicateTeams++;
                if (!positions.Add(row.Position)) duplicatePositions++;
                if ((long)row.Played != (long)row.Wins + row.Draws + row.Losses
                    || (long)row.GoalDifference != (long)row.GoalsFor - row.GoalsAgainst) inconsistentRows++;
            }
            var matchIds = new HashSet<int>();
            var pairs = new HashSet<(int Home, int Away)>();
            var teams = new HashSet<int>();
            var totals = new Dictionary<int, Totals>();
            var duplicateMatches = 0;
            var duplicateFixtures = 0;
            var finished = 0;
            foreach (var match in matches.Matches!)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!matchIds.Add(match.MatchId)) duplicateMatches++;
                if (!pairs.Add((match.HomeTeamId, match.AwayTeamId))) duplicateFixtures++;
                teams.Add(match.HomeTeamId); teams.Add(match.AwayTeamId);
                totals.TryAdd(match.HomeTeamId, new()); totals.TryAdd(match.AwayTeamId, new());
                if (match.Status != "FINISHED") continue;
                finished++;
                totals[match.HomeTeamId].Add(match.HomeGoals!.Value, match.AwayGoals!.Value);
                totals[match.AwayTeamId].Add(match.AwayGoals!.Value, match.HomeGoals!.Value);
            }
            var missingTeams = expected.Keys.Except(teams).Count();
            var unexpectedTeams = teams.Except(expected.Keys).Count();
            var fixtureShape = matches.Matches!.Length == 380 && matchIds.Count == 380 && pairs.Count == 380
                && teams.Count == 20 && matches.ReportedCount == matches.Matches.Length && matches.ReportedPlayed == finished;
            await output.WriteLineAsync($"identity: standingsTeams={expected.Count}; matchTeams={teams.Count}; missingTeams={missingTeams}; unexpectedTeams={unexpectedTeams}; duplicateTeams={duplicateTeams}; duplicatePositions={duplicatePositions}; inconsistentStandingsRows={inconsistentRows}; duplicateMatches={duplicateMatches}; duplicateFixtures={duplicateFixtures}.");
            await output.WriteLineAsync($"matches: observed={matches.Matches.Length}; reported={matches.ReportedCount}; finished={finished}; reportedPlayed={matches.ReportedPlayed}; fixtureShapeMatches={fixtureShape}; nonFinishedExcluded={matches.Matches.Length - finished}.");

            var mismatches = new long[7];
            foreach (var row in expected.Values)
            {
                var total = totals.GetValueOrDefault(row.TeamId) ?? new();
                long[] actual = [total.Played, total.Wins, total.Draws, total.Losses,
                    total.GoalsFor, total.GoalsAgainst, total.GoalsFor - total.GoalsAgainst];
                long[] wanted = [row.Played, row.Wins, row.Draws, row.Losses,
                    row.GoalsFor, row.GoalsAgainst, row.GoalDifference];
                for (var index = 0; index < mismatches.Length; index++) if (actual[index] != wanted[index]) mismatches[index]++;
            }
            await output.WriteLineAsync($"statistics: playedMismatches={mismatches[0]}; winsMismatches={mismatches[1]}; drawsMismatches={mismatches[2]}; lossesMismatches={mismatches[3]}; goalsForMismatches={mismatches[4]}; goalsAgainstMismatches={mismatches[5]}; goalDifferenceMismatches={mismatches[6]}. Points and ranking are preserved as supplied; no universal points formula or ranking order is imposed.");
            var valid = identityMatches && timeMatches && fixtureShape && expected.Count == 20
                && missingTeams + unexpectedTeams + duplicateTeams + duplicatePositions + inconsistentRows
                    + duplicateMatches + duplicateFixtures == 0 && mismatches.All(value => value == 0);
            await output.WriteLineAsync($"reconciliation: passed={valid}; comparable={identityMatches && timeMatches}; recentForm=unavailable; canonicalCoverage=unverified. This offline cross-check does not attest provider completeness, source authority, freshness, correction handling or canonical ingestion.");
            return valid ? 0 : 1;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception error) when (error is JsonException or FormatException or ArgumentException
            or InvalidOperationException or KeyNotFoundException)
        {
            await output.WriteLineAsync("reconciliation: invalid artifact schema, identity, timestamps or eligible scores; cannot safely compare; payload and exception details suppressed. recentForm=unavailable; canonicalCoverage=unverified.");
            return 1;
        }
    }

    private static async Task<string> ReadAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var stream = new FileStream(ReconciliationArtifactCodec.LocalPath(path), FileMode.Open, FileAccess.Read, FileShare.Read,
            8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var body = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) != 0)
        {
            if (body.Length + read > ReconciliationArtifactCodec.MaximumBytes) throw new FormatException();
            body.Write(buffer, 0, read);
        }
        return new UTF8Encoding(false, true).GetString(body.ToArray()).TrimStart('\uFEFF');
    }

    private sealed class Totals
    {
        public long Played, Wins, Draws, Losses, GoalsFor, GoalsAgainst;
        public void Add(int scored, int conceded)
        {
            Played++; GoalsFor += scored; GoalsAgainst += conceded;
            if (scored > conceded) Wins++; else if (scored == conceded) Draws++; else Losses++;
        }
    }
}
