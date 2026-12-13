using SportStats.ReadOnlyIntegration;
using Xunit;

namespace SportStats.ReadOnlyIntegration.OfflineTests;

// Fake operations contain no database API and cannot open any connections.
public sealed class ReadOnlySessionWorkflowTests
{
    [Fact]
    public async Task AdmissionAndCompletionEnforceExactReadOnlySequence()
    {
        var operations = new FakeOperations();
        var workflow = new ReadOnlySessionWorkflow(operations);
        Assert.False(workflow.IsReady);
        await workflow.OpenAsync(CancellationToken.None);
        Assert.True(workflow.IsReady);
        await workflow.CompleteAsync(CancellationToken.None);
        Assert.False(workflow.IsReady);
        Assert.Equal(new[] { "open", "begin-read-only", "timeouts", "validate", "validate", "rollback" }, operations.Calls);
    }

    [Theory]
    [InlineData("open")]
    [InlineData("begin-read-only")]
    [InlineData("timeouts")]
    [InlineData("validate")]
    public async Task AnyAdmissionFailurePreventsReadinessAndRetry(string stage)
    {
        var operations = new FakeOperations { FailAt = stage };
        var workflow = new ReadOnlySessionWorkflow(operations);
        await Assert.ThrowsAsync<InvalidOperationException>(() => workflow.OpenAsync(CancellationToken.None));
        Assert.False(workflow.IsReady);
        var count = operations.Calls.Count;
        await Assert.ThrowsAsync<InvalidOperationException>(() => workflow.CompleteAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => workflow.OpenAsync(CancellationToken.None));
        Assert.Equal(count, operations.Calls.Count);
    }

    [Fact]
    public async Task CancellationBeforeAdmissionPreventsAllOperations()
    {
        var operations = new FakeOperations();
        var workflow = new ReadOnlySessionWorkflow(operations);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => workflow.OpenAsync(new CancellationToken(true)));
        Assert.Empty(operations.Calls);
        Assert.False(workflow.IsReady);
    }

    [Fact]
    public async Task TokenIsPropagatedToEveryOperationAndCanceledValidationCannotAdmit()
    {
        using var cancellation = new CancellationTokenSource();
        var operations = new FakeOperations { CancelOnValidation = cancellation };
        var workflow = new ReadOnlySessionWorkflow(operations);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => workflow.OpenAsync(cancellation.Token));
        Assert.All(operations.Tokens, token => Assert.Equal(cancellation.Token, token));
        Assert.False(workflow.IsReady);
    }

    [Fact]
    public async Task CompletionValidationFailureRevokesAdmissionBeforeRollback()
    {
        var operations = new FakeOperations();
        var workflow = new ReadOnlySessionWorkflow(operations);
        await workflow.OpenAsync(CancellationToken.None);
        operations.FailAt = "validate";
        await Assert.ThrowsAsync<InvalidOperationException>(() => workflow.CompleteAsync(CancellationToken.None));
        Assert.False(workflow.IsReady);
        Assert.DoesNotContain("rollback", operations.Calls);
    }

    [Fact]
    public async Task ClosingRevokesAdmission()
    {
        var workflow = new ReadOnlySessionWorkflow(new FakeOperations());
        await workflow.OpenAsync(CancellationToken.None);
        workflow.Close();
        Assert.False(workflow.IsReady);
        await Assert.ThrowsAsync<InvalidOperationException>(() => workflow.CompleteAsync(CancellationToken.None));
    }

    private sealed class FakeOperations : IReadOnlySessionOperations
    {
        internal string? FailAt;
        internal CancellationTokenSource? CancelOnValidation;
        internal List<string> Calls { get; } = [];
        internal List<CancellationToken> Tokens { get; } = [];
        private Task Invoke(string operation, CancellationToken token)
        {
            Calls.Add(operation); Tokens.Add(token);
            token.ThrowIfCancellationRequested();
            if (operation == FailAt) throw new InvalidOperationException("synthetic failure");
            if (operation == "validate") CancelOnValidation?.Cancel();
            return Task.CompletedTask;
        }
        public Task OpenConnectionAsync(CancellationToken token) => Invoke("open", token);
        public Task BeginReadOnlyAsync(CancellationToken token) => Invoke("begin-read-only", token);
        public Task ConfigureTimeoutsAsync(CancellationToken token) => Invoke("timeouts", token);
        public Task ValidateAsync(CancellationToken token) => Invoke("validate", token);
        public Task RollbackAsync(CancellationToken token) => Invoke("rollback", token);
    }
}
