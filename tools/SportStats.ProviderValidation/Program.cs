using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SportStats.Application.Football.Ingestion;
using SportStats.Infrastructure;
using SportStats.Infrastructure.FootballData;
using SportStats.ProviderValidation;

if (!ValidationOptions.TryParse(args, out var options) || !options.Live && !options.Reconcile)
{
    Console.WriteLine("No requests made. Usage: --reconcile --standings-artifact PATH --matches-artifact PATH OR --live [--competition PL] [--year YYYY] [--spacing-seconds 7..300] [--compare] OR --live --standings --competition PL --season YYYY [--artifact-output PATH] OR --live --matches --competition PL --season YYYY [--standings-context PATH] [--artifact-output PATH]");
    return 2;
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
try
{
    // Offline reconciliation never initializes configuration, credentials or HTTP services.
    if (options.Reconcile)
        return await new OfflineReconciliationRunner().RunAsync(options.StandingsArtifact!, options.MatchesArtifact!,
            Console.Out, cancellation.Token);

    // No application host, database services, configuration files or startup side effects.
    var configuration = new ConfigurationBuilder().AddEnvironmentVariables().Build();
    var services = new ServiceCollection();
    services.AddFootballDataClient(configuration);
    services.AddSingleton<IFootballMatchObservationNormalizer, FootballDataNormalizer>();
    using var provider = services.BuildServiceProvider();
    if (options.Standings)
    {
        var standings = new StandingsValidationRunner(
            (IFootballStandingsClient)provider.GetRequiredService<IFootballDataClient>());
        return await standings.RunAsync(options, Console.Out, cancellation.Token);
    }
    if (options.Matches)
    {
        string? contextJson = null;
        if (options.StandingsContext is not null)
        {
            // Bound the stream rather than trusting a mutable file length. Paths and contents are never logged.
            await using var stream = File.OpenRead(options.StandingsContext);
            using var body = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellation.Token)) != 0)
            {
                if (body.Length + read > MatchValidationRunner.MaximumContextBytes)
                {
                    Console.WriteLine("No requests made: standings context exceeds the size limit.");
                    return 2;
                }
                body.Write(buffer, 0, read);
            }
            contextJson = new System.Text.UTF8Encoding(false, true).GetString(body.ToArray()).TrimStart('\uFEFF');
        }
        var matches = new MatchValidationRunner(
            (IFootballSeasonMatchesClient)provider.GetRequiredService<IFootballDataClient>());
        return await matches.RunAsync(options, Console.Out, cancellation.Token, contextJson);
    }
    var runner = new ProviderValidationRunner(provider.GetRequiredService<IFootballDataClient>(),
        provider.GetRequiredService<IFootballMatchObservationNormalizer>());
    return await runner.RunAsync(options, Console.Out, Console.In, cancellation.Token);
}
catch (OperationCanceledException) { Console.WriteLine("Validation cancelled."); return 130; }
catch (Exception) { Console.WriteLine("Validation failed; details suppressed to protect credentials and payloads."); return 1; }
