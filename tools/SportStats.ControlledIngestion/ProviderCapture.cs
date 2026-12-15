using System.Diagnostics;
using SportStats.Application.Football.Ingestion;

namespace SportStats.ControlledIngestion;

internal interface IClock { DateTime UtcNow { get; } }

/// <summary>UTC anchored once, then advanced by a monotonic timer, so a system clock change during the run cannot
/// reorder capture, verification and evaluation times. One instance is shared by the whole run.</summary>
internal sealed class SystemClock : IClock
{
    private readonly DateTime anchor = DateTime.UtcNow;
    private readonly long started = Stopwatch.GetTimestamp();
    public DateTime UtcNow => anchor + Stopwatch.GetElapsedTime(started);
}

internal enum CaptureRequest { Competition, Teams, Matches, Standings, SeasonMatches }

/// <summary>One completed provider response. The body lives in memory only and is never printed or written.</summary>
internal sealed record CapturedResponse(CaptureRequest Request, string Json, DateTime StartedAtUtc, DateTime CompletedAtUtc,
    DateTime? ServerDateUtc, int StatusCode, int Bytes)
{
    internal TimeSpan Duration => CompletedAtUtc - StartedAtUtc;
    internal SourceCaptureMetadata Metadata => new(StartedAtUtc, CompletedAtUtc, ServerDateUtc);
}

internal sealed record CaptureFailure(CaptureRequest Request, string Reason, int? StatusCode, TimeSpan? RetryAfter,
    DateTimeOffset? RetryAfterUtc);

internal sealed record CaptureSet(IReadOnlyList<CapturedResponse> Responses, CaptureFailure? Failure)
{
    internal static readonly TimeSpan MaximumSpan = TimeSpan.FromMinutes(5);
    internal bool Complete => Failure is null;
    internal CapturedResponse? Get(CaptureRequest request) => Responses.SingleOrDefault(x => x.Request == request);
    /// <summary>K1: first request sent to last response read.</summary>
    internal TimeSpan Span => Responses.Count == 0 ? TimeSpan.Zero
        : Responses.Max(x => x.CompletedAtUtc) - Responses.Min(x => x.StartedAtUtc);
    internal DateTime FirstStartedAtUtc => Responses.Min(x => x.StartedAtUtc);
    internal DateTime LastCompletedAtUtc => Responses.Max(x => x.CompletedAtUtc);
    internal bool SpanWithinLimit => Span <= MaximumSpan;
}

/// <summary>D-P5-6: 5 GET requests (or 2 for --ingest), spaced at least 7 s, one attempt each. Any failure stops
/// the capture at once: no retry, no loop, no further request.</summary>
internal sealed class ProviderCapture(IFootballDataClient client, IFootballStandingsClient standings,
    IFootballSeasonMatchesClient seasonMatches, IClock clock, Func<TimeSpan, CancellationToken, Task> delay)
{
    internal const string Competition = "PL";
    internal const int Season = 2026;
    internal static readonly TimeSpan Spacing = TimeSpan.FromSeconds(7);

    internal static IReadOnlyList<CaptureRequest> Plan(bool bootstrap) => bootstrap
        ? [CaptureRequest.Competition, CaptureRequest.Teams, CaptureRequest.Matches, CaptureRequest.Standings, CaptureRequest.SeasonMatches]
        : [CaptureRequest.Standings, CaptureRequest.SeasonMatches];

    internal async Task<CaptureSet> CaptureAsync(bool bootstrap, CancellationToken token)
    {
        var responses = new List<CapturedResponse>();
        var plan = Plan(bootstrap);
        for (var i = 0; i < plan.Count; i++)
        {
            if (i > 0) await delay(Spacing, token);
            token.ThrowIfCancellationRequested();
            var started = clock.UtcNow;
            var response = await Send(plan[i], token);
            var completed = clock.UtcNow;
            if (!response.IsSuccess || response.Metadata is not { StatusCode: 200 } metadata)
            {
                var failure = response.Failure;
                return new(responses.AsReadOnly(), new(plan[i], Reason(failure?.Kind), failure?.StatusCode ?? response.Metadata?.StatusCode,
                    failure?.RetryAfter, failure?.RetryAfterUtc));
            }
            responses.Add(new(plan[i], response.Json!, started, completed, metadata.DateUtc?.UtcDateTime, metadata.StatusCode, metadata.ResponseBytes));
        }
        return new(responses.AsReadOnly(), null);
    }

    private Task<FootballDataResponse> Send(CaptureRequest request, CancellationToken token) => request switch
    {
        CaptureRequest.Competition => client.GetCompetitionAsync(Competition, token),
        CaptureRequest.Teams => client.GetTeamsAsync(Competition, token),
        CaptureRequest.Matches => client.GetMatchesAsync(Competition, token),
        CaptureRequest.Standings => standings.GetStandingsAsync(Competition, Season, token),
        _ => seasonMatches.GetMatchesAsync(Competition, Season, token)
    };

    private static string Reason(FootballDataFailureKind? kind) => kind switch
    {
        FootballDataFailureKind.RateLimited => "rate_limited",
        FootballDataFailureKind.Timeout => "timeout",
        FootballDataFailureKind.Unauthorized => "unauthorized",
        FootballDataFailureKind.Forbidden => "forbidden",
        FootballDataFailureKind.NotFound => "not_found",
        FootballDataFailureKind.ProviderFailure => "provider_failure",
        FootballDataFailureKind.NetworkFailure => "network_failure",
        FootballDataFailureKind.InvalidResponse => "invalid_response",
        FootballDataFailureKind.UnexpectedStatus => "unexpected_status",
        _ => "unexpected_response"
    };
}
