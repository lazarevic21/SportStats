using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SportStats.Application.Football.Ingestion;
using SportStats.Application.Football.InitialImport;
using SportStats.ControlledIngestion;
using SportStats.Infrastructure;
using SportStats.Infrastructure.FootballData;

// P5-4 controlled ingestion tool. Default is --preview (no writes). Credentials come only from three process
// environment variables set by the runbook from Read-Host; their values are never printed.
if (!ControlledIngestionOptions.TryParse(args, out var options))
{
    Console.WriteLine(ControlledIngestionOptions.Usage);
    return ExitCodes.NotConfirmed;
}
using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
ServiceProvider? provider = null;
try
{
    TargetConfiguration.RefuseAmbientOptions(Environment.GetEnvironmentVariable(TargetConfiguration.OptionsVariable));
    var clock = new SystemClock();
    var lookup = options.Mode is ControlledIngestionMode.LookupBootstrap or ControlledIngestionMode.LookupBatch
        or ControlledIngestionMode.LookupRecentForm;
    // Validate the target before any provider client exists or any request can be made.
    var connectionString = TargetConfiguration.Validate(Environment.GetEnvironmentVariable(
        lookup ? TargetConfiguration.ReaderVariable : TargetConfiguration.IngestVariable),
        lookup ? TargetRole.TrialReader : TargetRole.Ingest);
    Func<ProviderCapture> capture = () => throw new InvalidOperationException("No provider access in lookup mode.");
    if (!lookup)
    {
        // Only the token and the timeout reach configuration: no files, no other environment values.
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FootballData:ApiToken"] = Environment.GetEnvironmentVariable(TargetConfiguration.TokenVariable),
            ["FootballData:TimeoutSeconds"] = "30"
        }).Build();
        provider = new ServiceCollection().AddFootballDataClient(configuration).BuildServiceProvider();
        var client = (FootballDataClient)provider.GetRequiredService<IFootballDataClient>();
        capture = () => new ProviderCapture(client, client, client, clock, Task.Delay);
    }
    var normalizer = new FootballDataNormalizer();
    var runner = new ControlledIngestionRunner(() => new EfTrialDatabase(connectionString), () => new EfReaderDatabase(connectionString),
        capture, new InitialImportValidator(normalizer, normalizer), clock, new SystemConsole(),
        ControlledIngestionRunner.DefaultPromptTimeout, ControlledIngestionRunner.NewConfirmationCode);
    return await runner.RunAsync(options, cancellation.Token);
}
catch (TargetRefusedException refused)
{
    Console.WriteLine(refused.Message);
    Console.WriteLine("No requests made. No writes performed.");
    return ExitCodes.Stopped;
}
catch (OperationCanceledException)
{
    Console.WriteLine("Cancelled; no success is claimed.");
    return ExitCodes.Cancelled;
}
catch (Exception)
{
    Console.WriteLine("Failed before any request; details suppressed to protect credentials. No writes performed.");
    return ExitCodes.Stopped;
}
finally
{
    if (provider is not null) await provider.DisposeAsync();
}
