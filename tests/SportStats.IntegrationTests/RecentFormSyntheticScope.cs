using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using SportStats.Application.Football.Coverage;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.CombinedIngestion;

namespace SportStats.IntegrationTests;

/// <summary>
/// P4 synthetic PL 2026 scope: 20 teams, 380 directed fixtures and their provider mappings, built around an
/// existing football Sport row. Entirely synthetic; never provider or authority evidence. Identifiers carry a
/// per-run random tag so a run never depends on fixed UUIDs. Finished fixtures are chosen so that teams have
/// 0, 1, 2, exactly 5 and more than 5 eligible results, all three outcomes occur, eight results share one
/// kickoff (tie ordering with adversarial UUIDs) and one result kicks off exactly at the cutoff.
/// </summary>
internal sealed class RecentFormSyntheticScope
{
    internal static readonly DateTime Now = new(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);
    internal static readonly DateTime CutoffUtc = Now.AddMinutes(-2);
    internal static readonly DateTime ExpiresAtUtc = Now.AddMinutes(5);
    internal static readonly DateTime TiedKickoffUtc = Now.AddDays(-2);
    internal const string PolicyVersion = "p4-synthetic-policy";
    internal const string CutoffMeaning = "observation-as-of";
    private static readonly string[] AdversarialPrefixes =
    [
        "7fffffff-ffff-4fff-bfff-", "80000000-0000-4000-8000-", "ffffffff-0000-4000-8000-", "00000000-ffff-4000-8000-",
        "80000000-ffff-4000-8000-", "80000000-0000-4000-ff00-", "7fffffff-0000-4000-8000-", "00000001-0000-4000-8000-"
    ];

    private readonly string tag = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();

    internal RecentFormSyntheticScope(Sport football)
    {
        Competition = new Competition(Id(1000), football, "PL", "P4 synthetic Premier League");
        Season = new Season(Id(1001), Competition, "2026/27", new(2026, 8, 21), new(2027, 5, 30));
        Participants = Enumerable.Range(1, 20).Select(i => new FootballSeasonTeam(Season, new FootballTeam(Id(i), $"P4 synthetic {i}"))).ToArray();
        var pairs = (from home in Enumerable.Range(1, 20) from away in Enumerable.Range(1, 20) where home != away select (home, away)).ToArray();
        var results = new FixtureResult[pairs.Length];
        var finished = 0;
        var tied = 0;
        var matchIds = new Guid[pairs.Length];
        for (var index = 0; index < pairs.Length; index++)
        {
            var (home, away) = pairs[index];
            matchIds[index] = Id(2000 + index);
            if (home == 1 && away is >= 2 and <= 19 || home == 2 && away is >= 3 and <= 6)
            {
                var k = finished++;
                var (h, a) = (k % 3) switch { 0 => (2, 1), 1 => (1, 1), _ => (0, 2) };
                var kickoff = Now.AddDays(-30).AddHours(k * 6);
                if (home == 1 && away is >= 12 and <= 19)
                {
                    kickoff = TiedKickoffUtc;
                    matchIds[index] = Guid.Parse(AdversarialPrefixes[tied++] + tag + "0001");
                }
                if (home == 2 && away == 6) kickoff = CutoffUtc;
                results[index] = new(kickoff, "FINISHED", h, a);
            }
            else results[index] = new(Now.AddDays(1 + index % 30), index % 50 == 0 ? "POSTPONED" : "TIMED", null, null);
        }
        Results = results;
        Matches = pairs.Select((pair, index) => new FootballMatch(matchIds[index], Season, Participants[pair.home - 1], Participants[pair.away - 1])).ToArray();
        Fixtures = pairs.Select((pair, index) => new FixtureIdentity((index + 1).ToString(CultureInfo.InvariantCulture), Matches[index].Id,
            pair.home.ToString(CultureInfo.InvariantCulture), pair.away.ToString(CultureInfo.InvariantCulture),
            Participants[pair.home - 1].TeamId, Participants[pair.away - 1].TeamId)).ToArray();
        StandingRows = Participants.Select((team, index) =>
        {
            int w = 0, d = 0, l = 0, gf = 0, ga = 0;
            for (var i = 0; i < Fixtures.Length; i++)
            {
                if (Results[i].Status != "FINISHED") continue;
                var isHome = Fixtures[i].HomeTeamId == team.TeamId;
                if (!isHome && Fixtures[i].AwayTeamId != team.TeamId) continue;
                var own = isHome ? Results[i].HomeGoals!.Value : Results[i].AwayGoals!.Value;
                var other = isHome ? Results[i].AwayGoals!.Value : Results[i].HomeGoals!.Value;
                gf += own; ga += other;
                if (own > other) w++; else if (own == other) d++; else l++;
            }
            return new NormalizedStanding(index + 1, (index + 1).ToString(CultureInfo.InvariantCulture), w + d + l, w, d, l, gf, ga, gf - ga, 3 * w + d);
        }).ToArray();
        MatchJson = BuildMatchJson();
        StandingsJson = BuildStandingsJson(StandingRows);
    }

    internal Guid Id(int number) => Guid.Parse($"{tag}-0000-4000-8000-{number:D12}");
    internal Guid StateId => Id(5000);
    internal Competition Competition { get; }
    internal Season Season { get; }
    internal FootballSeasonTeam[] Participants { get; }
    internal FootballMatch[] Matches { get; }
    internal FixtureIdentity[] Fixtures { get; }
    internal IReadOnlyList<FixtureResult> Results { get; }
    internal NormalizedStanding[] StandingRows { get; }
    internal string MatchJson { get; }
    internal string StandingsJson { get; }
    internal SourceCaptureMetadata Capture { get; } = new(Now.AddMinutes(-2), Now.AddMinutes(-1));
    internal static FootballIngestionScope IngestionScope => new(FootballDataStandingsProfile.ProviderKey, "TOTAL", "REGULAR_SEASON", null);

    internal sealed record FixtureResult(DateTime KickoffUtc, string Status, int? HomeGoals, int? AwayGoals)
    {
        internal string? Duration => Status == "FINISHED" ? "REGULAR" : null;
    }

    /// <summary>Every row the seed adds, in an order EF can insert. The sport already exists and is not added.</summary>
    internal IEnumerable<object> IdentityRows()
    {
        yield return Competition;
        yield return Season;
        foreach (var participant in Participants) yield return participant;
        foreach (var match in Matches) yield return match;
        yield return new CompetitionExternalIdentity(Id(6000), FootballDataStandingsProfile.ProviderKey,
            FootballDataStandingsProfile.CompetitionScope, FootballDataStandingsProfile.CompetitionId, Competition.Id);
        yield return new SeasonExternalIdentity(Id(6001), FootballDataStandingsProfile.ProviderKey,
            FootballDataStandingsProfile.SeasonScope, FootballDataStandingsProfile.SeasonId, Season.Id);
        for (var i = 0; i < Participants.Length; i++)
            yield return new FootballTeamExternalIdentity(Id(6100 + i), FootballDataStandingsProfile.ProviderKey,
                FootballDataStandingsProfile.CompetitionScope, (i + 1).ToString(CultureInfo.InvariantCulture), Participants[i].TeamId);
        for (var i = 0; i < Fixtures.Length; i++)
            yield return new FootballMatchExternalIdentity(Id(7000 + i), FootballDataStandingsProfile.ProviderKey,
                FootballDataStandingsProfile.SeasonScope, Fixtures[i].ProviderMatchId, Fixtures[i].MatchId);
    }

    internal FootballSeasonIngestionState NewState(long generation = 0) => new(StateId, Season, IngestionScope, generation);

    internal CombinedIngestionRequest Request(int batch, string key, long baseline, string? standingsJson = null) =>
        new(StateId, Id(batch), key, baseline, MatchJson, Capture, standingsJson ?? StandingsJson, Capture);

    internal CombinedIngestionApprovedEvidence Evidence(int generation, IReadOnlyList<StandingStatistics>? rows = null)
    {
        var version = CombinedIngestionOperation.CanonicalVersion(StateId, generation);
        var profile = CoverageProfile.PremierLeague2026(Competition.Id, Season.Id);
        var participants = Participants.Select((participant, index) =>
            new ParticipantMapping((index + 1).ToString(CultureInfo.InvariantCulture), participant.TeamId)).ToArray();
        var observations = Fixtures.Select((identity, index) => new CanonicalMatchEvidence(profile.Scope, identity,
            Results[index].KickoffUtc, Results[index].Status, Results[index].HomeGoals, Results[index].AwayGoals, Results[index].Duration,
            new(Id(generation * 10000 + 3000 + index), "competition-matches-season", null, null, version,
                Capture.RetrievedAtUtc, null, EvidenceState.Verified, true, true, true, true))).ToArray();
        rows ??= StandingRows.Select((row, index) => new StandingStatistics(Participants[index].TeamId,
            row.Played, row.Wins, row.Draws, row.Losses, row.GoalsFor, row.GoalsAgainst, row.GoalDifference)).ToArray();
        return new(new(profile,
                new(Id(generation * 10000 + 4000), profile.Scope, version, EvidenceState.Verified, participants, Fixtures),
                new(Id(generation * 10000 + 4001), profile.Scope, version, CutoffUtc, EvidenceState.Verified, rows),
                observations, new(version, Now, EvidenceState.Verified, Id(generation * 10000 + 4002)), version, Now),
            PolicyVersion, "p4-synthetic-manifest", CutoffMeaning, ExpiresAtUtc);
    }

    /// <summary>Authenticated-adverse replacement for the published generation 1, as the offline lifecycle test
    /// builds it: altered standings that cannot reconcile, bound to the exact checkpoint and capture digests.</summary>
    internal (CombinedIngestionRequest Request, CombinedIngestionApprovedEvidence Evidence) AdverseReplacement(Guid checkpointId)
    {
        var altered = StandingRows.Select(row => row with { GoalsFor = row.GoalsFor + 1, GoalDifference = row.GoalDifference + 1 }).ToArray();
        var request = Request(5002, "p4-adverse-batch", 1, BuildStandingsJson(altered));
        var evidence = Evidence(2, altered.Select((row, index) => new StandingStatistics(Participants[index].TeamId,
            row.Played, row.Wins, row.Draws, row.Losses, row.GoalsFor, row.GoalsAgainst, row.GoalDifference)).ToArray());
        var capture = CombinedIngestionCapturePreparation.Prepare(request);
        return (request, evidence with { Adverse = new(StateId, 1, checkpointId, capture.MatchesCapture.Digest,
            capture.StandingsCapture.Digest, evidence.PolicyVersion, "p4-synthetic-authenticated-adverse") });
    }

    /// <summary>The offline calculator's answer for the same observations; the reader must match it.</summary>
    internal RecentFormCalculation Calculate() => RecentFormCalculator.Calculate(new RecentFormScope(Competition.Id, Season.Id),
        Participants.Select(p => p.TeamId), Fixtures.Select((identity, index) => new RecentFormMatchCandidate(identity.MatchId,
            identity.ProviderMatchId, new RecentFormScope(Competition.Id, Season.Id), identity.HomeTeamId, identity.AwayTeamId,
            Results[index].KickoffUtc, Results[index].Status, Results[index].HomeGoals, Results[index].AwayGoals,
            Results[index].Duration, Results[index].Status == "FINISHED")), CutoffUtc);

    private string BuildMatchJson()
    {
        var competition = new { id = 2021, code = "PL" };
        var season = new { id = 2502, startDate = "2026-08-21", endDate = "2027-05-30" };
        return JsonSerializer.Serialize(new
        {
            competition,
            filters = new { season = 2026 },
            matches = Fixtures.Select((fixture, index) => new
            {
                id = index + 1,
                competition,
                season,
                homeTeam = new { id = int.Parse(fixture.ProviderHomeTeamId, CultureInfo.InvariantCulture) },
                awayTeam = new { id = int.Parse(fixture.ProviderAwayTeamId, CultureInfo.InvariantCulture) },
                utcDate = Results[index].KickoffUtc.ToString("O", CultureInfo.InvariantCulture),
                status = Results[index].Status,
                stage = "REGULAR_SEASON",
                group = (string?)null,
                score = new { duration = Results[index].Duration, fullTime = new { home = Results[index].HomeGoals, away = Results[index].AwayGoals } }
            })
        });
    }

    private static string BuildStandingsJson(IEnumerable<NormalizedStanding> rows)
    {
        var competition = new { id = 2021, code = "PL" };
        var season = new { id = 2502, startDate = "2026-08-21", endDate = "2027-05-30" };
        return JsonSerializer.Serialize(new
        {
            competition,
            season,
            standings = new[] { new { type = "TOTAL", stage = "REGULAR_SEASON", group = (string?)null,
                table = rows.Select(row => new { position = row.Position, team = new { id = int.Parse(row.ProviderTeamId, CultureInfo.InvariantCulture) },
                    playedGames = row.Played, won = row.Wins, draw = row.Draws, lost = row.Losses,
                    goalsFor = row.GoalsFor, goalsAgainst = row.GoalsAgainst, goalDifference = row.GoalDifference, points = row.Points }) } }
        });
    }
}
