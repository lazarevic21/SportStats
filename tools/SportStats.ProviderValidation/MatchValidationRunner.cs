using System.Globalization;
using System.Text;
using System.Text.Json;
using SportStats.Application.Football.Ingestion;

namespace SportStats.ProviderValidation;

/// <summary>Exactly one explicitly season-selected GET; only sanitized diagnostics leave memory.</summary>
public sealed class MatchValidationRunner(IFootballSeasonMatchesClient client, TimeProvider? timeProvider = null)
{
    public const int MaximumContextBytes = 4 * 1024 * 1024;

    public async Task<int> RunAsync(ValidationOptions options, TextWriter output,
        CancellationToken cancellationToken = default, string? standingsContextJson = null)
    {
        if (!options.Live || !options.Matches || !options.IsValid)
        {
            await output.WriteLineAsync("No requests made: matches requires --live --matches --competition PL --season YYYY.");
            return 2;
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (!ArtifactDestinationAvailable(options.ArtifactOutput))
        {
            await output.WriteLineAsync("No requests made: artifact output must be a new file in an existing directory.");
            return 2;
        }
        if (options.StandingsContext is not null && standingsContextJson is null ||
            standingsContextJson is not null && Encoding.UTF8.GetByteCount(standingsContextJson) > MaximumContextBytes)
        {
            await output.WriteLineAsync("No requests made: standings context is missing or exceeds the size limit.");
            return 2;
        }
        if (standingsContextJson is not null && !await ValidContextAsync(standingsContextJson, options.Season!.Value))
        {
            await output.WriteLineAsync("No requests made: standings context is invalid for the requested season.");
            return 2;
        }
        var season = options.Season!.Value;
        await output.WriteLineAsync(FormattableString.Invariant(
            $"request: provider=football-data.org; competition=PL; season={season}; method=GET; path=/v4/competitions/PL/matches; query=season={season}."));
        await output.WriteLineAsync("One read-only request; no retries, database access or raw response storage. Verify account quota before execution.");
        var started = (timeProvider ?? TimeProvider.System).GetUtcNow();
        var response = await client.GetMatchesAsync("PL", season, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var retrieved = (timeProvider ?? TimeProvider.System).GetUtcNow();
        await output.WriteLineAsync($"response: retrievedAtUtc={retrieved.ToString("O", CultureInfo.InvariantCulture)}; HTTP={response.Metadata?.StatusCode ?? response.Failure?.StatusCode}; bytes={response.Metadata?.ResponseBytes}; serverDateUtc={response.Metadata?.DateUtc?.ToString("O", CultureInfo.InvariantCulture)}.");
        if (!response.IsSuccess)
        {
            var failure = response.Failure;
            await output.WriteLineAsync($"matches: failed kind={failure?.Kind}; retryAfterSeconds={failure?.RetryAfter?.TotalSeconds.ToString(CultureInfo.InvariantCulture)}; retryAfterUtc={failure?.RetryAfterUtc?.ToString("O", CultureInfo.InvariantCulture)}. Stopped; no retry.");
            return 1;
        }
        var valid = await MatchResponseInspector.InspectAsync(response.Json!, season, output, standingsContextJson);
        if (valid && options.ArtifactOutput is not null)
        {
            try
            {
                var artifact = await ReconciliationArtifactCodec.FromMatchesAsync(response.Json!, started, retrieved, response.Metadata?.DateUtc);
                await ReconciliationArtifactCodec.WriteNewAsync(options.ArtifactOutput, artifact, cancellationToken);
                await output.WriteLineAsync("artifact: sanitized match observation written to a new file; raw payload and credentials excluded.");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or FormatException or InvalidOperationException or JsonException)
            {
                await output.WriteLineAsync("artifact: export failed; paths, payload and exception details suppressed. Existing files were not overwritten.");
                return 1;
            }
        }
        await output.WriteLineAsync(valid
            ? "matches: observation diagnostics passed; counts alone do not establish completeness, freshness, canonical ingestion or Recent Form availability."
            : "matches: incomplete or invalid observation; Recent Form remains unavailable.");
        return valid ? 0 : 1;
    }

    internal static bool ArtifactDestinationAvailable(string? path)
    {
        if (path is null) return true;
        try
        {
            var fullPath = Path.GetFullPath(path);
            return !fullPath.StartsWith("\\\\", StringComparison.Ordinal)
                && Path.GetFileName(fullPath).IndexOfAny(Path.GetInvalidFileNameChars()) < 0
                && !File.Exists(fullPath) && !Directory.Exists(fullPath)
                && Directory.Exists(Path.GetDirectoryName(fullPath));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return false; }
    }

    private static async Task<bool> ValidContextAsync(string json, int season)
    {
        if (!await StandingsResponseInspector.InspectAsync(json, season, TextWriter.Null)) return false;
        // The inspector establishes the shape and uniqueness; this mode further pins the validated PL context.
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return root.GetProperty("season").GetProperty("id").GetInt32() == 2502
            && root.GetProperty("standings").EnumerateArray()
                .Single(table => table.GetProperty("type").GetString() == "TOTAL"
                    && table.GetProperty("stage").GetString() == "REGULAR_SEASON"
                    && table.GetProperty("group").ValueKind == JsonValueKind.Null)
                .GetProperty("table").GetArrayLength() == 20;
    }
}
