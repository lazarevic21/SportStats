using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SportStats.ReadOnlyIntegration;
using Xunit;

namespace SportStats.ReadOnlyIntegration.OfflineTests;

public sealed class HarnessEntryPointTests
{
    [Theory]
    [InlineData("")]
    [InlineData("--help")]
    [InlineData("--approved")]
    public async Task DisabledInvocationNeverReadsInputHashesOrExecutes(string argument)
    {
        var reads = 0;
        var executes = 0;
        using var input = new UnreadableInput();
        var report = await HarnessEntryPoint.ExecuteAsync(argument.Length == 0 ? [] : [argument], input,
            () => { reads++; throw new Exception("private"); }, _ => { executes++; throw new Exception("private"); });
        Assert.Equal(HarnessStatus.Refused, report.Status);
        Assert.Equal(0, reads);
        Assert.Equal(0, executes);
        Assert.Equal(0, input.ReadAttempts);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("private secret malformed")]
    [InlineData("{\"Scope\":\"a\",\"Scope\":\"b\"}")]
    [InlineData("{\"UnknownPrivateField\":\"private\"}")]
    public async Task InvalidOrAmbiguousJsonCannotReachExecutor(string input)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(input));
        var executes = 0;
        var result = await HarnessEntryPoint.ExecuteAsync(["--approved-readonly"], stream, () => new string('A', 64),
            _ => { executes++; return Task.FromResult(new HarnessReport(HarnessStatus.Passed)); });
        Assert.Equal(HarnessStatus.Refused, result.Status);
        Assert.Equal(0, executes);
        Assert.Equal("READONLY|REFUSED", HarnessEntryPoint.Format(result));
    }

    [Fact]
    public async Task OversizeInputIsRefusedBeforeArtifactOrExecutor()
    {
        using var input = new MemoryStream(new byte[HarnessEntryPoint.MaximumApprovalBytes + 1]);
        var result = await HarnessEntryPoint.ExecuteAsync(["--approved-readonly"], input,
            () => throw new Exception("must not hash"), _ => throw new Exception("must not execute"));
        Assert.Equal(HarnessStatus.Refused, result.Status);
    }

    [Fact]
    public async Task ValidApprovalReachesOnlyExplicitSyntheticExecutor()
    {
        var json = JsonSerializer.SerializeToNode(HarnessApprovalTests.Approved())!;
        json["ExpiresUtc"] = JsonValue.Create(DateTimeOffset.UtcNow.AddMinutes(5));
        var unsigned = json.Deserialize<HarnessApprovalRequest>()!;
        json["ApprovalDigest"] = JsonValue.Create(HarnessApproval.ComputeDigest(unsigned));
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json.ToJsonString()));
        var executes = 0;
        var result = await HarnessEntryPoint.ExecuteAsync(["--approved-readonly"], input, () => new string('A', 64),
            _ => { executes++; return Task.FromResult(new HarnessReport(HarnessStatus.Partial)); });
        Assert.Equal(1, executes);
        Assert.Equal(HarnessStatus.Partial, result.Status);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(3, 0)]
    [InlineData(0, 3)]
    public void ReportsRejectOutOfBoundsCounts(int competitions, int seasons)
    {
        Assert.Equal("READONLY|FAILED", HarnessEntryPoint.Format(new HarnessReport(HarnessStatus.Passed, competitions, seasons)));
        Assert.Equal("READONLY|FAILED", HarnessEntryPoint.Format(new HarnessReport(HarnessStatus.Partial, competitions, seasons)));
    }

    [Fact]
    public void ReportsUseOnlyFixedCategoriesAndPublicCounts()
    {
        Assert.Equal("READONLY|PASSED|2|1", HarnessEntryPoint.Format(new HarnessReport(HarnessStatus.Passed, 2, 1)));
        Assert.Equal("READONLY|PARTIAL|0|0", HarnessEntryPoint.Format(new HarnessReport(HarnessStatus.Partial)));
        Assert.Equal("READONLY|TIMED_OUT", HarnessEntryPoint.Format(new HarnessReport(HarnessStatus.TimedOut)));
        Assert.Equal("READONLY|FAILED", HarnessEntryPoint.Format(new HarnessReport((HarnessStatus)999)));
    }

    private sealed class UnreadableInput : MemoryStream
    {
        internal int ReadAttempts;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ReadAttempts++;
            throw new InvalidOperationException("Input must remain unread.");
        }
    }
}
