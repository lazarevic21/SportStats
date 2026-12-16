using Microsoft.EntityFrameworkCore;
using SportStats.Application.Football.Standings;
using SportStats.ControlledIngestion;
using SportStats.Domain.Football;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.Standings;
using Xunit;

namespace SportStats.UnitTests.ControlledIngestion;

/// <summary>P5-7 check 6, offline. Synthetic data only; the reader's answer is built here by hand, never read from a database.</summary>
public sealed class RecentFormCheckTests
{
    private static readonly DateTime Verified = new(2026, 12, 16, 17, 31, 0, DateTimeKind.Utc);

    /// <summary>The last five finished matches per team, oldest first, by plain LINQ instead of the calculator.</summary>
    internal static RecentFormEvidence Evidence()
    {
        var canonical = new SyntheticCaptures.Canonical();
        var captures = new SyntheticCaptures();
        var checkpoint = new RecentFormCheckpoint(Guid.NewGuid(), Guid.NewGuid(), canonical.CompetitionEntity.Id, canonical.SeasonEntity.Id,
            Verified.AddSeconds(-10), Verified, Verified.AddHours(24));
        var teams = canonical.Participants.Values.Select(x => x.TeamId).ToArray();
        var versions = captures.Fixtures.Select(f =>
        {
            var match = canonical.Matches[f.Id.ToString()];
            return new RecentFormVersion(match.Id, f.Id.ToString(), match.HomeTeamId, match.AwayTeamId, f.KickoffUtc,
                f.Status == "FINISHED" ? FootballMatchStatus.Finished : FootballMatchStatus.Scheduled, f.HomeGoals, f.AwayGoals, f.Duration);
        }).ToArray();
        var results = teams.ToDictionary(team => team, team => (IReadOnlyList<CalculatedRecentFormResult>)versions
            .Where(x => x.Status == FootballMatchStatus.Finished && (x.HomeTeamId == team || x.AwayTeamId == team))
            .OrderByDescending(x => x.KickoffUtc).Take(5).Reverse()
            .Select(x =>
            {
                var margin = (x.HomeGoals!.Value - x.AwayGoals!.Value) * (x.HomeTeamId == team ? 1 : -1);
                return new CalculatedRecentFormResult(x.MatchId, x.ProviderMatchId, x.KickoffUtc!.Value, x.HomeTeamId, x.AwayTeamId,
                    x.HomeGoals.Value, x.AwayGoals.Value, margin > 0 ? "W" : margin == 0 ? "D" : "L");
            }).ToArray());
        return new(checkpoint, teams, versions, RecentFormCheck.EvaluatedAt(checkpoint),
            new(checkpoint.SnapshotId, checkpoint.Id, true, results));
    }

    private static RecentFormEvidence WithResults(RecentFormEvidence source, Action<Dictionary<Guid, IReadOnlyList<CalculatedRecentFormResult>>> change)
    {
        var results = source.Read.ResultsByTeam.ToDictionary(x => x.Key, x => x.Value);
        change(results);
        return source with { Read = source.Read with { ResultsByTeam = results } };
    }

    [Fact]
    public void EqualAnswersPassWithCountsAndTimesOnly()
    {
        var evidence = Evidence();
        var check = RecentFormCheck.Compare(evidence);
        Assert.True(check.Equal, check.Reason);
        Assert.Equal([
            "checkpoint: found, window 2026-12-16T17:31:00Z to 2026-12-17T17:31:00Z",
            "policy: p5-trial-1, observation-as-of; evaluated at 2026-12-16T18:31:00Z",
            "versions: 380, finished 95; teams 20",
            "calculator: succeeded; teams 20, results " + evidence.Read.ResultsByTeam.Sum(x => x.Value.Count),
            "reader: coverage verified yes; teams 20, results " + evidence.Read.ResultsByTeam.Sum(x => x.Value.Count),
            "comparison: teams 20, different 0"
        ], check.Lines);
    }

    public static TheoryData<string, string> Faults => new()
    {
        { "missing", "checkpoint_missing" }, { "outside", "evaluation_outside_window" }, { "expiry", "evaluation_outside_window" },
        { "team-short", "unexpected_counts" }, { "version-short", "unexpected_counts" }, { "unknown-status", "calculator_failed" },
        { "unverified", "reader_unverified" }, { "checkpoint", "reader_used_another_checkpoint" },
        { "snapshot", "reader_used_another_checkpoint" }, { "result", "results_differ" }, { "order", "results_differ" },
        { "dropped-team", "results_differ" }, { "extra-team", "results_differ" }, { "dropped-match", "results_differ" },
        { "score", "results_differ" }
    };

    [Theory]
    [MemberData(nameof(Faults))]
    public void EveryDifferenceIsReported(string fault, string reason)
    {
        var good = Evidence();
        var team = good.Teams[0];
        RecentFormEvidence? bad = fault switch
        {
            "missing" => null,
            "outside" => good with { EvaluatedAtUtc = Verified.AddTicks(-1) },
            "expiry" => good with { EvaluatedAtUtc = good.Checkpoint.ExpiresAtUtc },
            "team-short" => good with { Teams = good.Teams.Skip(1).ToArray() },
            "version-short" => good with { Versions = good.Versions.Skip(1).ToArray() },
            "unknown-status" => good with { Versions = good.Versions.Select((x, i) => i == 1 ? x with { Status = null } : x).ToArray() },
            "unverified" => good with { Read = good.Read with { CoverageVerified = false } },
            "checkpoint" => good with { Read = good.Read with { CheckpointId = Guid.NewGuid() } },
            "snapshot" => good with { Read = good.Read with { SnapshotId = Guid.NewGuid() } },
            "result" => WithResults(good, r => r[team] = r[team].Select((x, i) => i == 0 ? x with { Result = x.Result == "W" ? "L" : "W" } : x).ToArray()),
            "order" => WithResults(good, r => r[team] = r[team].Reverse().ToArray()),
            "dropped-team" => WithResults(good, r => r.Remove(team)),
            "extra-team" => WithResults(good, r => r[Guid.NewGuid()] = []),
            "dropped-match" => WithResults(good, r => r[team] = r[team].Skip(1).ToArray()),
            _ => WithResults(good, r => r[team] = r[team].Select((x, i) => i == 0 ? x with { HomeGoals = x.HomeGoals + 1 } : x).ToArray())
        };
        var check = RecentFormCheck.Compare(bad);
        Assert.False(check.Equal);
        Assert.Equal(reason, check.Reason);
        Assert.All(check.Lines, x => Assert.DoesNotMatch("[0-9a-f]{8}-[0-9a-f]{4}", x));
    }

    [Fact]
    public void TheReaderSqlTouchesOnlyTablesTheTrialReaderMaySelect()
    {
        using var context = new SportStatsDbContext(new DbContextOptionsBuilder<SportStatsDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=x;Username=x").Options);
        var sql = new EfRecentFormReader(context).BuildQuery(new(Guid.NewGuid(), 1, 20), RecentFormCheck.Policy, Verified).ToQueryString();
        Assert.Equal([
            "football.checkpoint_matches", "football.coverage_checkpoints", "football.ingestion_batches", "football.match_versions",
            "football.season_ingestion_state", "football.standing_rows", "football.standing_snapshots",
            "platform.competitions", "platform.seasons", "platform.sports"
        ], ReaderQueryTests.Relations(sql).Where(x => x.Contains('.')).Distinct()
            // Not relations: IS DISTINCT FROM s."Group" and EXTRACT(YEAR FROM season."StartDate"). Names without a schema are CTEs.
            .Except(["s.Group", "season.StartDate"]).Order(StringComparer.Ordinal));
    }
}
