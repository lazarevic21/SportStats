using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SportStats.Application.Football.Ingestion;
using SportStats.ControlledIngestion;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;
using SportStats.Infrastructure.FootballData;

namespace SportStats.UnitTests.ControlledIngestion;

/// <summary>Entirely synthetic PL-shaped payloads: 20 teams, 380 directed fixtures. Never provider evidence.
/// Team names carry a marker the leakage tests search for.</summary>
internal sealed class SyntheticCaptures
{
    internal const string TeamNameMarker = "Synthetic Club Name";
    internal const string FakeToken = "fake-token-for-tests";
    internal const string FakePassword = "fake-pw-for-tests";
    internal static readonly DateTime Start = new(2026, 10, 28, 12, 0, 0, DateTimeKind.Utc);
    private static readonly object Competition = new { id = 2021, code = "PL", name = "Premier League" };
    private static readonly object Season = new { id = 2502, startDate = "2026-08-21", endDate = "2027-05-30" };

    internal sealed record Fixture(int Id, int Home, int Away, string Status, int? HomeGoals, int? AwayGoals, string? Duration,
        bool DurationPresent, DateTime? KickoffUtc);

    internal List<Fixture> Fixtures { get; }
    internal List<int> TeamNumbers { get; } = Enumerable.Range(1, 20).ToList();
    internal object MatchSeason { get; init; } = Season;
    internal object StandingsSeason { get; init; } = Season;
    /// <summary>The competition id in requests 1 to 3 and 5; the standings always carry 2021.</summary>
    internal int CompetitionId { get; init; } = 2021;
    private object MatchCompetition => new { id = CompetitionId, code = "PL", name = "Premier League" };

    internal SyntheticCaptures()
    {
        var pairs = (from home in Enumerable.Range(1, 20) from away in Enumerable.Range(1, 20) where home != away select (home, away)).ToArray();
        Fixtures = pairs.Select((pair, index) =>
        {
            var finished = index % 4 == 0;
            var kickoff = finished ? new DateTime(2026, 8, 22, 12, 0, 0, DateTimeKind.Utc).AddHours(index)
                : new DateTime(2026, 11, 1, 15, 0, 0, DateTimeKind.Utc).AddHours(index);
            return finished
                ? new Fixture(1000 + index, pair.home, pair.away, "FINISHED", index % 3, (index / 3) % 2, "REGULAR", true, kickoff)
                : new Fixture(1000 + index, pair.home, pair.away, "TIMED", null, null, "REGULAR", true, kickoff);
        }).ToList();
    }

    internal static string TeamId(int team) => (100 + team).ToString(CultureInfo.InvariantCulture);
    internal static string TeamName(int team) => $"{TeamNameMarker} {team:D2}";

    internal SyntheticCaptures With(int index, Func<Fixture, Fixture> change)
    {
        Fixtures[index] = change(Fixtures[index]);
        return this;
    }

    /// <summary>Exactly this many finished fixtures; the rest are TIMED. Every kickoff is before the capture.</summary>
    internal SyntheticCaptures WithFinished(int count)
    {
        for (var i = 0; i < Fixtures.Count; i++)
        {
            var (done, kickoff) = (i < count, new DateTime(2026, 8, 22, 12, 0, 0, DateTimeKind.Utc).AddHours(i));
            With(i, f => f with { Status = done ? "FINISHED" : "TIMED", HomeGoals = done ? 1 : null, AwayGoals = done ? 0 : null, KickoffUtc = kickoff });
        }
        return this;
    }

    internal string CompetitionJson => JsonSerializer.Serialize(new
    {
        id = CompetitionId, code = "PL", name = "Premier League", currentSeason = Season
    });

    internal string TeamsJson => JsonSerializer.Serialize(new
    {
        count = TeamNumbers.Count, competition = MatchCompetition, season = Season,
        teams = TeamNumbers.Select(t => new { id = 100 + t, name = TeamName(t) })
    });

    internal string MatchesJson
    {
        get
        {
            var matches = Fixtures.Select((f, index) =>
            {
                var score = new Dictionary<string, object?>
                {
                    ["fullTime"] = new { home = f.HomeGoals, away = f.AwayGoals }
                };
                if (f.DurationPresent) score["duration"] = f.Duration;
                var match = new Dictionary<string, object?>
                {
                    ["id"] = f.Id, ["competition"] = MatchCompetition, ["season"] = MatchSeason,
                    ["homeTeam"] = new { id = 100 + f.Home, name = TeamName(f.Home) },
                    ["awayTeam"] = new { id = 100 + f.Away, name = TeamName(f.Away) },
                    ["status"] = f.Status, ["matchday"] = index / 10 + 1, ["stage"] = "REGULAR_SEASON", ["group"] = null,
                    ["lastUpdated"] = "2026-10-27T00:00:00Z", ["score"] = score
                };
                if (f.KickoffUtc is DateTime kickoff) match["utcDate"] = kickoff.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
                return match;
            });
            return JsonSerializer.Serialize(new
            {
                competition = MatchCompetition, filters = new { season = 2026 }, resultSet = new { count = Fixtures.Count }, matches
            });
        }
    }

    internal string StandingsJson
    {
        get
        {
            var rows = Enumerable.Range(1, 20).Select(team =>
            {
                int w = 0, d = 0, l = 0, gf = 0, ga = 0;
                foreach (var f in Fixtures.Where(f => f.Status == "FINISHED" && (f.Home == team || f.Away == team)))
                {
                    var own = f.Home == team ? f.HomeGoals!.Value : f.AwayGoals!.Value;
                    var other = f.Home == team ? f.AwayGoals!.Value : f.HomeGoals!.Value;
                    gf += own; ga += other;
                    if (own > other) w++; else if (own == other) d++; else l++;
                }
                return new { team, w, d, l, gf, ga };
            }).OrderByDescending(x => 3 * x.w + x.d).ThenBy(x => x.team).ToArray();
            return JsonSerializer.Serialize(new
            {
                competition = Competition, season = StandingsSeason,
                standings = new[]
                {
                    new
                    {
                        type = "TOTAL", stage = "REGULAR_SEASON", group = (string?)null,
                        table = rows.Select((r, index) => new
                        {
                            position = index + 1, team = new { id = 100 + r.team, name = TeamName(r.team) },
                            playedGames = r.w + r.d + r.l, won = r.w, draw = r.d, lost = r.l,
                            goalsFor = r.gf, goalsAgainst = r.ga, goalDifference = r.gf - r.ga, points = 3 * r.w + r.d
                        })
                    }
                }
            });
        }
    }

    /// <summary>Canonical rows for the same scope, as the trial database would hold them after C1.</summary>
    internal sealed class Canonical
    {
        internal Canonical()
        {
            var sport = new Sport(Guid.NewGuid(), "football", "Football");
            CompetitionEntity = new Competition(Guid.NewGuid(), sport, "PL", "Premier League");
            SeasonEntity = new Season(Guid.NewGuid(), CompetitionEntity, "2026/27", new(2026, 8, 21), new(2027, 5, 30));
            Participants = Enumerable.Range(1, 20).ToDictionary(TeamId,
                t => new FootballSeasonTeam(SeasonEntity, new FootballTeam(Guid.NewGuid(), TeamName(t))), StringComparer.Ordinal);
            var fixtures = new SyntheticCaptures().Fixtures;
            Matches = fixtures.ToDictionary(f => f.Id.ToString(CultureInfo.InvariantCulture),
                f => new FootballMatch(Guid.NewGuid(), SeasonEntity, Participants[TeamId(f.Home)], Participants[TeamId(f.Away)]),
                StringComparer.Ordinal);
        }

        internal Competition CompetitionEntity { get; }
        internal Season SeasonEntity { get; }
        internal IReadOnlyDictionary<string, FootballSeasonTeam> Participants { get; }
        internal IReadOnlyDictionary<string, FootballMatch> Matches { get; }

        internal ScopeSnapshot Snapshot(params ScopeState[] states) => new(1, 1, 20, 380, CompetitionEntity.Id, SeasonEntity.Id,
            Participants.ToDictionary(x => x.Key, x => x.Value.TeamId, StringComparer.Ordinal),
            Matches.ToDictionary(x => x.Key, x => new ScopeMatch(x.Value.Id, x.Value.HomeTeamId, x.Value.AwayTeamId), StringComparer.Ordinal),
            states, new(SeasonEntity.StartDate, SeasonEntity.EndDate, "PL", "football", 20));
    }
}

/// <summary>Routes each provider path to a scripted response and records every call. Never touches the network.</summary>
internal sealed class FakeFootballDataHandler : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> routes = new(StringComparer.Ordinal);
    internal List<string> Calls { get; } = [];
    internal List<string?> Tokens { get; } = [];

    internal FakeFootballDataHandler(SyntheticCaptures captures)
    {
        Ok("/v4/competitions/PL", captures.CompetitionJson);
        Ok("/v4/competitions/PL/teams", captures.TeamsJson);
        Ok("/v4/competitions/PL/matches", captures.MatchesJson);
        Ok("/v4/competitions/PL/standings?season=2026", captures.StandingsJson);
        Ok("/v4/competitions/PL/matches?season=2026", captures.MatchesJson);
    }

    internal void Ok(string path, string json) => routes[path] = () => new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
        Headers = { Date = new DateTimeOffset(2026, 10, 28, 12, 0, 0, TimeSpan.Zero) }
    };

    internal void Respond(string path, Func<HttpResponseMessage> response) => routes[path] = response;

    internal void Timeout(string path) => routes[path] = () => throw new TaskCanceledException("synthetic timeout");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.PathAndQuery;
        Calls.Add(path);
        Tokens.Add(request.Headers.TryGetValues("X-Auth-Token", out var values) ? values.Single() : null);
        return Task.FromResult(routes[path]());
    }

    internal FootballDataClient Client() => new(new HttpClient(this), Options.Create(new FootballDataOptions { ApiToken = SyntheticCaptures.FakeToken }));
}

/// <summary>Deterministic clock: each read advances by Step; delays advance by the delayed amount.</summary>
internal sealed class FakeClock(DateTime start) : IClock
{
    internal DateTime Now { get; set; } = start;
    internal TimeSpan Step { get; set; } = TimeSpan.FromMilliseconds(250);
    internal List<TimeSpan> Delays { get; } = [];
    public DateTime UtcNow { get { var value = Now; Now += Step; return value; } }

    internal Task Delay(TimeSpan delay, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Delays.Add(delay);
        Now += delay;
        return Task.CompletedTask;
    }
}

internal sealed class FakeConsole : IOperatorConsole
{
    private readonly Queue<string?> lines = new();
    internal FakeConsole(params string?[] input) { foreach (var line in input) lines.Enqueue(line); }
    internal StringWriter Writer { get; } = new();
    public TextWriter Out => Writer;
    public bool IsInputRedirected { get; init; }
    internal bool NeverAnswers { get; init; }
    /// <summary>A line already waiting in the console buffer when the prompt appears.</summary>
    internal string? TypedAhead { get; set; }
    public void DiscardPendingInput() => TypedAhead = null;
    internal int Reads { get; private set; }
    /// <summary>Runs inside the read, before it returns: a console that blocks its caller.</summary>
    internal Action? OnRead { get; set; }
    public Task<string?> ReadLineAsync(CancellationToken token)
    {
        Reads++;
        OnRead?.Invoke();
        if (NeverAnswers) return Task.Delay(Timeout.Infinite, token).ContinueWith(_ => (string?)null, TaskScheduler.Default);
        if (TypedAhead is { } early) return Task.FromResult<string?>(early);
        return Task.FromResult(lines.Count > 0 ? lines.Dequeue() : null);
    }
    internal string Output => Writer.ToString();
    internal string LastLine => Output.TrimEnd().Split('\n').Last().TrimEnd('\r');
}
