using SportStats.Application.Football.InitialImport;
using SportStats.ControlledIngestion;
using SportStats.Infrastructure.FootballData;

namespace SportStats.UnitTests.ControlledIngestion;

/// <summary>Offline rehearsal of the --commit prompt (plan, P5-5 runbook section 7, option D). The real runner and the real
/// SystemConsole run over the synthetic captures and the in-memory fakes of these tests. It reads no environment variable,
/// opens no connection and sends no request, so even the exact phrase can write nothing.</summary>
internal static class PromptRehearsal
{
    internal const string Argument = "prompt-rehearsal";
    internal const string Header = "REHEARSAL: synthetic data in memory; no provider request, no database, nothing can be written";
    /// <summary>The season of the P5-6 runbook, so the manifest at the prompt looks the same.</summary>
    internal const int Finished = 150;

    private static InitialImportCount[] Counts() => new (string Entity, int Created)[]
        { ("Competitions", 1), ("Seasons", 1), ("Teams", 20), ("Matches", 380), ("Memberships", 20), ("Mappings", 402) }
        .Select(x => new InitialImportCount(x.Entity, x.Created, 0, 0, 0)).ToArray();

    internal static async Task<int> RunAsync(IOperatorConsole console, IClock clock, Func<TimeSpan, CancellationToken, Task> delay,
        TimeSpan promptTimeout, Func<string> newConfirmationCode, CancellationToken token)
    {
        console.Out.WriteLine(Header);
        var trial = new FakeTrialDatabase { PreviewResult = new(false, Counts(), []), ApplyResult = new(true, Counts(), []) };
        trial.Scopes(ScopeSnapshot.Nothing, trial.Canonical.Snapshot());
        trial.OnOperation = name =>
        {
            if (FakeTrialDatabase.WriteOperations.Contains(name)) console.Out.WriteLine($"REHEARSAL: fake write {name} (in memory only)");
        };
        var client = new FakeFootballDataHandler(new SyntheticCaptures().WithFinished(Finished)).Client();
        var normalizer = new FootballDataNormalizer();
        var runner = new ControlledIngestionRunner(() => trial, () => throw new InvalidOperationException("No lookup in the rehearsal."),
            () => new ProviderCapture(client, client, client, clock, delay), new InitialImportValidator(normalizer, normalizer),
            clock, console, promptTimeout, newConfirmationCode);
        var exit = await runner.RunAsync(new(ControlledIngestionMode.Commit), token);
        var writes = trial.Writes.ToArray();
        console.Out.WriteLine(writes.Length == 0 ? "REHEARSAL: ended without any fake write"
            : "REHEARSAL: would commit; fake writes " + string.Join(", ", writes));
        return exit;
    }

    /// <summary>Entry point of this assembly when it is started directly. The test host never calls it.</summary>
    private static async Task<int> Main(string[] args)
    {
        if (args is not [Argument])
        {
            Console.WriteLine($"Nothing was run. Usage: {Argument}");
            return ExitCodes.NotConfirmed;
        }
        // The next two statements are the tool's own (Program.cs); a test keeps them identical.
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
        // Real clock, real 7 s spacing, the real 120 s limit and a real random code, as in --commit.
        return await RunAsync(new SystemConsole(), new SystemClock(), Task.Delay, ControlledIngestionRunner.DefaultPromptTimeout,
            ControlledIngestionRunner.NewConfirmationCode, cancellation.Token);
    }
}
