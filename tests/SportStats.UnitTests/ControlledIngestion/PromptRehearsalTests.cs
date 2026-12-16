using System.Diagnostics;
using SportStats.ControlledIngestion;
using Xunit;

namespace SportStats.UnitTests.ControlledIngestion;

public sealed class PromptRehearsalTests
{
    private const string PromptLine = "Type COMMIT PL 2026 TRIAL 4821 to confirm this invocation's writes:";
    private const string Answer = "COMMIT PL 2026 TRIAL 4821";
    private const string NoWrite = "REHEARSAL: ended without any fake write";

    private static async Task<(int Exit, string[] Lines)> RunAsync(FakeConsole console, TimeSpan? timeout = null, CancellationToken token = default)
    {
        var clock = new FakeClock(SyntheticCaptures.Start);
        var exit = await PromptRehearsal.RunAsync(console, clock, clock.Delay, timeout ?? TimeSpan.FromSeconds(120), () => "4821", token);
        return (exit, console.Output.TrimEnd().Split(Environment.NewLine));
    }

    private static void AssertNoFakeWrite(string[] lines)
    {
        Assert.Equal(NoWrite, lines[^1]);
        Assert.DoesNotContain(lines, x => x.StartsWith("REHEARSAL: fake write", StringComparison.Ordinal) || x.StartsWith("C1 ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheExactPhraseReachesTheFakeCommitInOrder()
    {
        var (exit, lines) = await RunAsync(new FakeConsole(Answer));
        Assert.Equal(ExitCodes.Success, exit);
        Assert.Equal(PromptRehearsal.Header, lines[0]);
        Assert.Equal(["REHEARSAL: fake write apply-bootstrap (in memory only)", "REHEARSAL: fake write insert-state (in memory only)",
            "REHEARSAL: fake write execute (in memory only)"], lines.Where(x => x.Contains("fake write ", StringComparison.Ordinal)));
        Assert.True(Array.IndexOf(lines, PromptLine) < Array.FindIndex(lines, x => x.Contains("fake write ", StringComparison.Ordinal)));
        Assert.Contains("C3 combined session: Published", lines);
        Assert.Equal("REHEARSAL: would commit; fake writes apply-bootstrap, insert-state, execute", lines[^1]);
    }

    [Fact]
    public async Task TheManifestShowsTheNumbersOfTheP56Runbook()
    {
        var (_, lines) = await RunAsync(new FakeConsole(""));
        foreach (var expected in new[]
        {
            "season matches: fixtures 380, teams 20, finished 150", "bootstrap matches: fixtures 380, teams 20, finished 150",
            "bootstrap status check: different status 0, different score 0; finished bootstrap 150, season 150",
            "bootstrap preview Seasons: created 1, existing 0, rejected 0, conflicted 0",
            "bootstrap preview Mappings: created 402, existing 0, rejected 0, conflicted 0",
            "rehearsal (in memory, no database): Published, reached commit yes"
        }) Assert.Contains(expected, lines);
    }

    [Theory]
    [InlineData("commit pl 2026 trial 4821")]
    [InlineData("COMMIT PL 2026 TRIAL INGEST 4821")]
    // What the failed case e delivered: pasted before the prompt was visible, received after the discard.
    [InlineData("COMMIT PL 2026 TRIAL")]
    [InlineData("")]
    public async Task AnotherPhraseIsRefused(string answer)
    {
        var (exit, lines) = await RunAsync(new FakeConsole(answer));
        Assert.Equal(ExitCodes.NotConfirmed, exit);
        Assert.Equal("Commit not confirmed. No writes performed.", lines[^2]);
        AssertNoFakeWrite(lines);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoAnswerTimesOutAlsoWhenThePhraseWasPastedEarly(bool pastedEarly)
    {
        var console = new FakeConsole { NeverAnswers = true, TypedAhead = pastedEarly ? Answer : null };
        var (exit, lines) = await RunAsync(console, TimeSpan.FromMilliseconds(50));
        Assert.Null(console.TypedAhead);
        Assert.Equal(ExitCodes.NotConfirmed, exit);
        Assert.Equal("Commit not confirmed: no answer within the time limit. No writes performed.", lines[^2]);
        AssertNoFakeWrite(lines);
    }

    [Fact]
    public async Task CancellingAtThePromptWritesNothing()
    {
        using var cancellation = new CancellationTokenSource();
        var (exit, lines) = await RunAsync(new FakeConsole { NeverAnswers = true, OnRead = cancellation.Cancel }, token: cancellation.Token);
        Assert.Equal(ExitCodes.Cancelled, exit);
        Assert.Equal(["cancelled; no success is claimed", "state: nothing written", "recovery: none needed; a new window needs a new approval"], lines[^4..^1]);
        AssertNoFakeWrite(lines);
    }

    /// <summary>PowerShell passes piped output on line by line, so a prompt without a line end would stay invisible.</summary>
    [Fact]
    public async Task ThePromptIsACompleteLineBeforeTheAnswerIsRead()
    {
        var atRead = "";
        var console = new FakeConsole("");
        console.OnRead = () => atRead = console.Output;
        await RunAsync(console);
        Assert.EndsWith(PromptLine + Environment.NewLine, atRead);
    }

    [Fact]
    public void TheCodeIsFourDigitsAndChanges()
    {
        var codes = Enumerable.Range(0, 200).Select(_ => ControlledIngestionRunner.NewConfirmationCode()).ToArray();
        Assert.All(codes, x => Assert.Matches("^[1-9][0-9]{3}$", x));
        Assert.True(codes.Distinct().Count() > 100);
    }

    /// <summary>The code is made for each prompt, not once per process.</summary>
    [Fact]
    public async Task EveryPromptAsksForANewCode()
    {
        var made = 0;
        foreach (var expected in new[] { "1001", "1002" })
        {
            var console = new FakeConsole("COMMIT PL 2026 TRIAL 1001");
            var clock = new FakeClock(SyntheticCaptures.Start);
            var exit = await PromptRehearsal.RunAsync(console, clock, clock.Delay, TimeSpan.FromSeconds(120), () => (1001 + made++).ToString(), default);
            Assert.Contains($"Type COMMIT PL 2026 TRIAL {expected} to confirm", console.Output);
            Assert.Equal(expected == "1001" ? ExitCodes.Success : ExitCodes.NotConfirmed, exit);
        }
        Assert.Equal(2, made);
    }

    [Fact]
    public void TheToolUsesTheRandomCode()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "SportStats.slnx"))) root = root.Parent;
        Assert.Contains("ControlledIngestionRunner.NewConfirmationCode)", File.ReadAllText(Path.Combine(root!.FullName, "tools/SportStats.ControlledIngestion/Program.cs")));
    }

    [Fact]
    public void TheCtrlCHandlerIsTheOneOfTheTool()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "SportStats.slnx"))) root = root.Parent;
        string[] Handler(string path) => File.ReadAllLines(Path.Combine(root!.FullName, path)).Select(x => x.Trim())
            .Where(x => x.StartsWith("using var cancellation =", StringComparison.Ordinal) || x.StartsWith("Console.CancelKeyPress", StringComparison.Ordinal)).ToArray();
        var tool = Handler("tools/SportStats.ControlledIngestion/Program.cs");
        Assert.Equal(2, tool.Length);
        Assert.Equal(tool, Handler("tests/SportStats.UnitTests/ControlledIngestion/PromptRehearsal.cs"));
    }

    [Fact]
    public async Task StartedWithoutItsArgumentItRunsNothing()
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardInput = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(PromptRehearsalTests).Assembly.Location);
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var output = await process.StandardOutput.ReadToEndAsync(limit.Token);
        await process.WaitForExitAsync(limit.Token);
        Assert.Equal(ExitCodes.NotConfirmed, process.ExitCode);
        Assert.Equal("Nothing was run. Usage: prompt-rehearsal", output.Trim());
    }
}
