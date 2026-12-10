using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.Standings;
using SportStats.Domain.Football;
using SportStats.Infrastructure.FootballData;

namespace SportStats.Infrastructure.Persistence.CombinedIngestion;

internal sealed record CombinedIngestionCapture(SourcePreservingMatches Matches, NormalizedStandings Standings,
    FootballSourceCapture MatchesCapture, FootballSourceCapture StandingsCapture);

internal static class CombinedIngestionCapturePreparation
{
    internal static CombinedIngestionCapture Prepare(CombinedIngestionRequest request)
    {
        if (request.StateId == Guid.Empty || request.BatchId == Guid.Empty || request.BaselineGeneration < 0
            || string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 128)
            throw new ArgumentException("Invalid ingestion identity or baseline.");
        var matches = SourcePreservingMatchProjection.Project(request.MatchesJson, request.MatchCapture);
        var capture = request.StandingsCapture;
        if (capture is null || capture.RequestStartedAtUtc.Kind != DateTimeKind.Utc || capture.RetrievedAtUtc.Kind != DateTimeKind.Utc
            || capture.RequestStartedAtUtc > capture.RetrievedAtUtc || capture.ServerDateUtc is { Kind: not DateTimeKind.Utc }
            || string.IsNullOrWhiteSpace(request.StandingsJson)
            || Encoding.UTF8.GetByteCount(request.StandingsJson) > SourcePreservingMatchProjection.MaximumBytes)
            throw new ArgumentException("Invalid standings capture.");
        using (var document = JsonDocument.Parse(request.StandingsJson,
            new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false }))
        {
            if (document.RootElement.TryGetProperty("filters", out var filters))
            {
                if (filters.ValueKind != JsonValueKind.Object || filters.EnumerateObject().Any(f => f.Name != "season"))
                    throw new ArgumentException("Unsupported standings filters.");
                if (filters.TryGetProperty("season", out var year)
                    && !(year.ValueKind == JsonValueKind.Number && year.TryGetInt32(out var number) && number == 2026
                        || year.ValueKind == JsonValueKind.String && year.GetString() == "2026"))
                    throw new ArgumentException("Conflicting standings season.");
            }
        }
        var standings = new FootballDataStandingsNormalizer().Normalize(request.StandingsJson,
            FootballDataStandingsProfile.QueryYear, capture.RetrievedAtUtc);
        // Only normalized allowlisted fields are retained. Arbitrary raw response contents are discarded.
        var matchJson = JsonSerializer.Serialize(matches);
        var standingsJson = JsonSerializer.Serialize(new { Capture = capture, Standings = standings });
        if (Encoding.UTF8.GetByteCount(matchJson) > SourcePreservingMatchProjection.MaximumBytes
            || Encoding.UTF8.GetByteCount(standingsJson) > SourcePreservingMatchProjection.MaximumBytes)
            throw new ArgumentException("Sanitized observation exceeds the storage bound.");
        return new(matches, standings,
            new(matchJson, "source-preserving-matches-v1", Digest(matchJson), request.MatchCapture.RequestStartedAtUtc,
                request.MatchCapture.RetrievedAtUtc, request.MatchCapture.ProviderRevisionId),
            new(standingsJson, "source-preserving-standings-v1", Digest(standingsJson), capture.RequestStartedAtUtc,
                capture.RetrievedAtUtc, capture.ProviderRevisionId));
    }

    internal static string Digest(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
