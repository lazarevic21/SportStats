using System.Diagnostics;
using SportStats.ControlledIngestion;
using Xunit;

namespace SportStats.UnitTests.ControlledIngestion;

/// <summary>Runs the built tool as a separate process, so Program.cs and stderr are covered too. Every case stops at or
/// before target verification: no provider request is possible, and nothing listens on the loopback port used.</summary>
public sealed class ControlledIngestionProcessTests
{
    private const string OptionsMarker = "synthetic-pgoptions-marker";

    private static string Connection(string user) => $"Host=127.0.0.1;Port=1;Database=sportstats_ingest_trial;Username={user};Password="
        + SyntheticCaptures.FakePassword + ";Pooling=false;Enlist=false;Timeout=1";

    private static Dictionary<string, string> Variables(string ingestUser = "sportstats_ingest") => new()
    {
        [TargetConfiguration.IngestVariable] = Connection(ingestUser),
        [TargetConfiguration.ReaderVariable] = Connection("sportstats_trial_reader"),
        [TargetConfiguration.TokenVariable] = SyntheticCaptures.FakeToken
    };

    private sealed record ToolRun(int Exit, string Out, string Error);

    /// <summary>Every run is checked for leaks on both streams.</summary>
    private static async Task<ToolRun> RunAsync(Dictionary<string, string> variables, params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false
        };
        start.ArgumentList.Add(typeof(ControlledIngestionRunner).Assembly.Location);
        foreach (var argument in args) start.ArgumentList.Add(argument);
        // Nothing real reaches the child: drop every guarded variable by name, then add the synthetic ones.
        foreach (var name in start.Environment.Keys.Where(x => x.StartsWith("SPORTSTATS_", StringComparison.OrdinalIgnoreCase)
            || x.StartsWith("FootballData", StringComparison.OrdinalIgnoreCase) || x.StartsWith("PG", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(name);
        foreach (var (name, value) in variables) start.Environment[name] = value;
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { await process.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        var run = new ToolRun(process.ExitCode, await output, await error);
        Assert.Equal("", run.Error);
        Assert.NotEqual("", run.Out);
        foreach (var secret in new[] { SyntheticCaptures.FakeToken, SyntheticCaptures.FakePassword, OptionsMarker, "Password", "127.0.0.1", "   at " })
            Assert.DoesNotContain(secret, run.Out, StringComparison.OrdinalIgnoreCase);
        return run;
    }

    [Theory]
    [InlineData("--preview")]
    [InlineData("--commit")]
    [InlineData("--lookup", "bootstrap")]
    [InlineData("--lookup", "recent-form", "--state", "7f4b6c1e-1d1a-4e8f-9a33-2b7a1a6c9d01")]
    public async Task RefusesToStartWhenPgOptionsIsSet(params string[] args)
    {
        var variables = Variables();
        variables[TargetConfiguration.OptionsVariable] = "-c application_name=" + OptionsMarker;
        var run = await RunAsync(variables, args);
        Assert.Equal(ExitCodes.Stopped, run.Exit);
        Assert.Contains("pgoptions_set", run.Out);
        Assert.Contains("No requests made. No writes performed.", run.Out);
    }

    [Fact]
    public async Task RefusesAWrongTargetWithoutEchoingIt()
    {
        var run = await RunAsync(Variables("sportstats_app"), "--commit");
        Assert.Equal(ExitCodes.Stopped, run.Exit);
        Assert.Contains(TargetConfiguration.ConfigurationRefused, run.Out);
    }

    [Theory]
    [InlineData("--preview")]
    [InlineData("--commit")]
    [InlineData("--lookup", "bootstrap")]
    [InlineData("--lookup", "recent-form", "--state", "7f4b6c1e-1d1a-4e8f-9a33-2b7a1a6c9d01")]
    public async Task AnUnreachableTargetFailsBeforeAnyRequestWithoutDetails(params string[] args)
    {
        var run = await RunAsync(Variables(), args);
        Assert.Equal(ExitCodes.Stopped, run.Exit);
        Assert.Contains("failed; details suppressed", run.Out);
        Assert.Contains("unexpected_failure", run.Out);
        Assert.DoesNotContain("request 1", run.Out);
    }

    [Fact]
    public async Task UsageErrorsDoNotEchoTheArguments()
    {
        var run = await RunAsync(Variables(), "--commit", SyntheticCaptures.FakePassword);
        Assert.Equal(ExitCodes.NotConfirmed, run.Exit);
        Assert.Contains("No requests made. Usage:", run.Out);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-c role=x")]
    public void AnyPgOptionsValueIsRefusedAndAnUnsetOneIsNot(string value)
    {
        Assert.Equal(TargetConfiguration.OptionsRefused,
            Assert.Throws<TargetRefusedException>(() => TargetConfiguration.RefuseAmbientOptions(value)).Message);
        TargetConfiguration.RefuseAmbientOptions(null);
    }
}
