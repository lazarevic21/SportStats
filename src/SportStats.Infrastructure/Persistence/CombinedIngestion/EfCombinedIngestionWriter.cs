using SportStats.Application.Football.Ingestion;

namespace SportStats.Infrastructure.Persistence.CombinedIngestion;

/// <summary>Concrete writer shell. No host registration, endpoint or background service enables this path.</summary>
public sealed class EfCombinedIngestionWriter(SportStatsDbContext context)
{
    internal static bool ApplySafetyVerified => false;

    public Task<CombinedIngestionResult> ApplyAsync(CombinedIngestionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        throw new InvalidOperationException("Combined ingestion is disabled pending source/correction policy approval and PostgreSQL verification.");
    }
}
