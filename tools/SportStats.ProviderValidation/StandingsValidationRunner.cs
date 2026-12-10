using System.Globalization;
using System.Text.Json;
using SportStats.Application.Football.Ingestion;

namespace SportStats.ProviderValidation;

/// <summary>One explicitly selected read-only request; only allowlisted diagnostics leave memory.</summary>
public sealed class StandingsValidationRunner(IFootballStandingsClient client,
    TimeProvider? timeProvider = null)
{
    public async Task<int> RunAsync(ValidationOptions options, TextWriter output,
        CancellationToken cancellationToken = default)
    {
        if (!options.Live || !options.Standings || !options.IsValid)
        {
            await output.WriteLineAsync("No requests made: standings requires --live --standings --competition PL --season YYYY.");
            return 2;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!MatchValidationRunner.ArtifactDestinationAvailable(options.ArtifactOutput))
        {
            await output.WriteLineAsync("No requests made: artifact output must be a new file in an existing directory.");
            return 2;
        }
        var season = options.Season!.Value;
        await output.WriteLineAsync(FormattableString.Invariant(
            $"request: provider=football-data.org; competition=PL; season={season}; method=GET; path=/v4/competitions/PL/standings; query=season={season}."));
        await output.WriteLineAsync("One read-only request; no retries, database access or raw response storage. Verify account quota before execution.");
        await output.WriteLineAsync("Provider limitation: past-season deductions may be removed; filtered standings may be match-derived. This validation does not certify official adjusted points or match coverage.");
        var started = (timeProvider ?? TimeProvider.System).GetUtcNow();
        var response = await client.GetStandingsAsync("PL", season, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var retrieved = (timeProvider ?? TimeProvider.System).GetUtcNow();
        await output.WriteLineAsync($"response: retrievedAtUtc={retrieved.ToString("O", CultureInfo.InvariantCulture)}; HTTP={response.Metadata?.StatusCode ?? response.Failure?.StatusCode}; bytes={response.Metadata?.ResponseBytes}; serverDateUtc={response.Metadata?.DateUtc?.ToString("O", CultureInfo.InvariantCulture)}.");
        if (!response.IsSuccess)
        {
            var failure = response.Failure;
            await output.WriteLineAsync($"standings: failed kind={failure?.Kind}; retryAfterSeconds={failure?.RetryAfter?.TotalSeconds.ToString(CultureInfo.InvariantCulture)}; retryAfterUtc={failure?.RetryAfterUtc?.ToString("O", CultureInfo.InvariantCulture)}. Stopped; no retry.");
            return 1;
        }

        var valid = await StandingsResponseInspector.InspectAsync(response.Json!, season, output);
        if (valid && options.ArtifactOutput is not null)
        {
            try
            {
                var artifact = await ReconciliationArtifactCodec.FromStandingsAsync(response.Json!, started, retrieved, response.Metadata?.DateUtc);
                await ReconciliationArtifactCodec.WriteNewAsync(options.ArtifactOutput, artifact, cancellationToken);
                await output.WriteLineAsync("artifact: sanitized standings observation written to a new file; raw payload and credentials excluded.");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or FormatException or InvalidOperationException or JsonException)
            {
                await output.WriteLineAsync("artifact: export failed; paths, payload and exception details suppressed. Existing files were not overwritten.");
                return 1;
            }
        }
        await output.WriteLineAsync(valid
            ? "standings: structure validated; observation only, not proof of completeness, freshness or official points authority."
            : "standings: incomplete or invalid observation; backend source verification remains blocked.");
        return valid ? 0 : 1;
    }
}
