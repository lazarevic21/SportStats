using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SportStats.Application.Competitions;
using SportStats.Application.Football.Ingestion;
using SportStats.Infrastructure.Persistence;
using SportStats.Infrastructure.Persistence.Competitions;

namespace SportStats.ReadOnlyIntegration;

internal enum HarnessStatus { Refused, Passed, Partial, TimedOut, Failed }
internal sealed record HarnessReport(HarnessStatus Status, int CompetitionCount = 0, int SeasonCount = 0);
internal sealed record HarnessHttpReply(int StatusCode, byte[] Body);

/// <summary>The factory must remain uncalled until authorization has passed.</summary>
internal interface IReadOnlyApiTransport : IAsyncDisposable
{
    Task<HarnessHttpReply> SendAsync(string path, CancellationToken cancellationToken);
}

internal static class ReadOnlyApiHarness
{
    public const int MaximumResponseBytes = 65536;
    public static readonly TimeSpan OverallDeadline = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan RequestDeadline = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan CleanupDeadline = TimeSpan.FromSeconds(5);

    public static async Task<HarnessReport> RunAsync(Func<bool> authorizationGate,
        Func<IReadOnlyApiTransport> transportFactory, CancellationToken cancellationToken = default)
    {
        // No host, transport, configuration or database service is constructed before this gate.
        try { if (!authorizationGate()) return new(HarnessStatus.Refused); }
        catch { return new(HarnessStatus.Refused); }
        using var overall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        overall.CancelAfter(OverallDeadline);
        IReadOnlyApiTransport? transport = null;
        HarnessReport report;
        try
        {
            overall.Token.ThrowIfCancellationRequested();
            var startup = Task.Run(transportFactory, overall.Token);
            try { transport = await startup.WaitAsync(overall.Token); }
            catch
            {
                // A late host must never start requests or escape disposal after cancellation.
                _ = startup.ContinueWith(async completed =>
                {
                    try
                    {
                        if (completed.Status == TaskStatus.RanToCompletion)
                            await completed.Result.DisposeAsync();
                        else _ = completed.Exception;
                    }
                    catch { /* Fixed report only; late cleanup cannot authorize execution. */ }
                }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default).Unwrap();
                throw;
            }
            report = await ExecuteAsync(transport, overall.Token).WaitAsync(overall.Token);
        }
        catch (OperationCanceledException) { report = new(HarnessStatus.TimedOut); }
        catch { report = new(HarnessStatus.Failed); }
        if (transport is not null)
        {
            try
            {
                // Task.Run also bounds a disposer that blocks before returning its ValueTask.
                var cleanup = Task.Run(async () => await transport.DisposeAsync());
                await cleanup.WaitAsync(CleanupDeadline);
            }
            catch { report = new(HarnessStatus.Failed); }
        }
        return report;
    }

    private static async Task<HarnessReport> ExecuteAsync(IReadOnlyApiTransport transport, CancellationToken cancellationToken)
    {
            var token = cancellationToken;
            var health = await Send(transport, "/health", token);
            Require(health.StatusCode == 200);
            using (var doc = Parse(health))
            {
                Exact(doc.RootElement, "status");
                Require(doc.RootElement.GetProperty("status").GetString() == "Healthy");
            }
            Require((await Send(transport, "/api/competitions?page=0&pageSize=2", token)).StatusCode == 400);
            Require((await Send(transport, "/api/competitions/not-a-guid/seasons?pageSize=2", token)).StatusCode == 400);
            var competitions = await Send(transport, "/api/competitions?page=1&pageSize=2", token);
            Require(competitions.StatusCode == 200);
            using var page = Parse(competitions);
            var rows = ValidatePage(page.RootElement);
            var ids = new HashSet<Guid>();
            Guid selected = default;
            foreach (var row in rows.EnumerateArray())
            {
                Exact(row, "id", "code", "name", "sportId", "sportCode", "sportName");
                var id = Identifier(row, "id");
                Require(ids.Add(id));
                if (selected == default) selected = id;
                _ = Identifier(row, "sportId");
                foreach (var field in new[] { "code", "name", "sportCode", "sportName" }) Text(row, field);
            }
            if (ids.Count == 0) return new(HarnessStatus.Partial);
            var seasons = await Send(transport, $"/api/competitions/{selected:D}/seasons?page=1&pageSize=2", token);
            Require(seasons.StatusCode == 200);
            using var seasonPage = Parse(seasons);
            var seasonRows = ValidatePage(seasonPage.RootElement);
            var seasonIds = new HashSet<Guid>();
            foreach (var row in seasonRows.EnumerateArray())
            {
                Exact(row, "id", "competitionId", "key", "startDate", "endDate");
                Require(seasonIds.Add(Identifier(row, "id")));
                Require(Identifier(row, "competitionId") == selected);
                Text(row, "key");
                foreach (var field in new[] { "startDate", "endDate" })
                {
                    var value = row.GetProperty(field);
                    Require(value.ValueKind == JsonValueKind.Null ||
                        value.ValueKind == JsonValueKind.String && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", out _));
                }
            }
            return new(seasonIds.Count == 0 ? HarnessStatus.Partial : HarnessStatus.Passed, ids.Count, seasonIds.Count);
    }

    private static async Task<HarnessHttpReply> Send(IReadOnlyApiTransport transport, string path, CancellationToken token)
    {
        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        request.CancelAfter(RequestDeadline);
        var reply = await transport.SendAsync(path, request.Token).WaitAsync(request.Token);
        request.Token.ThrowIfCancellationRequested();
        Require(reply.Body.Length <= MaximumResponseBytes);
        return reply;
    }

    private static JsonDocument Parse(HarnessHttpReply reply) => JsonDocument.Parse(reply.Body,
        new JsonDocumentOptions { MaxDepth = 8, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow });

    private static JsonElement ValidatePage(JsonElement root)
    {
        Exact(root, "items", "page", "pageSize", "hasNextPage");
        Require(root.GetProperty("page").GetInt32() == 1 && root.GetProperty("pageSize").GetInt32() == 2);
        var next = root.GetProperty("hasNextPage").GetBoolean();
        var rows = root.GetProperty("items");
        Require(rows.ValueKind == JsonValueKind.Array && rows.GetArrayLength() <= 2);
        Require(!next || rows.GetArrayLength() == 2);
        return rows;
    }

    private static Guid Identifier(JsonElement row, string name)
    {
        Require(row.GetProperty(name).TryGetGuid(out var id) && id != Guid.Empty);
        return id;
    }
    private static void Text(JsonElement row, string name) => Require(
        row.GetProperty(name).ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(row.GetProperty(name).GetString()));
    private static void Exact(JsonElement value, params string[] names)
    {
        Require(value.ValueKind == JsonValueKind.Object);
        var actual = value.EnumerateObject().Select(x => x.Name).ToArray();
        Require(actual.Length == names.Length && actual.Distinct(StringComparer.Ordinal).Count() == names.Length &&
            actual.All(x => names.Contains(x, StringComparer.Ordinal)));
    }
    private static void Require(bool condition) { if (!condition) throw new InvalidOperationException("Invalid response."); }
}

/// <summary>TestServer uses no network listener. Only the explicit readers can resolve a database session.</summary>
internal sealed class InProcessReadOnlyApiTransport : IReadOnlyApiTransport
{
    private readonly WebApplicationFactory<global::Program> factory;
    private readonly HttpClient client;

    internal InProcessReadOnlyApiTransport(HarnessConfiguration configuration, Func<IReadOnlySession> sessionFactory)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(sessionFactory);
        factory = new WebApplicationFactory<global::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.Sources.Clear();
                config.AddInMemoryCollection(new Dictionary<string, string?> { ["Api:ServiceName"] = "Read-only verification" });
            });
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<SportStatsDbContext>();
                services.AddScoped<SportStatsDbContext>(_ => throw new InvalidOperationException("Database resolution refused."));
                services.RemoveAll<ICompetitionReader>();
                services.RemoveAll<ICompetitionSeasonReader>();
                services.AddScoped<ICompetitionReader>(_ => new TransactionCompetitionReader(sessionFactory));
                services.AddScoped<ICompetitionSeasonReader>(_ => new TransactionSeasonReader(sessionFactory));
                services.RemoveAll<IFootballDataClient>();
                services.AddScoped<IFootballDataClient>(_ => throw new InvalidOperationException("Provider access refused."));
            });
        });
        try
        {
            client = factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false, HandleCookies = false, BaseAddress = new Uri("http://localhost")
            });
            client.Timeout = Timeout.InfiniteTimeSpan;
        }
        catch { factory.Dispose(); throw; }
    }

    public async Task<HarnessHttpReply> SendAsync(string path, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (response.Content.Headers.ContentLength > ReadOnlyApiHarness.MaximumResponseBytes)
            throw new InvalidOperationException("Response limit exceeded.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) != 0)
        {
            if (buffer.Length + read > ReadOnlyApiHarness.MaximumResponseBytes)
                throw new InvalidOperationException("Response limit exceeded.");
            buffer.Write(chunk, 0, read);
        }
        return new((int)response.StatusCode, buffer.ToArray());
    }

    public async ValueTask DisposeAsync()
    {
        client.Dispose();
        await factory.DisposeAsync();
    }
}

internal sealed class TransactionCompetitionReader(Func<IReadOnlySession> sessionFactory) : ICompetitionReader
{
    public async Task<CompetitionPageResponse> ReadAsync(CompetitionPageRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var session = sessionFactory();
        await session.OpenAsync(cancellationToken);
        var page = await new EfCompetitionReader(session.Context).ReadAsync(request, cancellationToken);
        await session.CompleteAsync(cancellationToken);
        return page;
    }
}

internal sealed class TransactionSeasonReader(Func<IReadOnlySession> sessionFactory) : ICompetitionSeasonReader
{
    public async Task<SeasonPageResponse> ReadAsync(CompetitionSeasonPageRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var session = sessionFactory();
        await session.OpenAsync(cancellationToken);
        var page = await new EfCompetitionSeasonReader(session.Context).ReadAsync(request, cancellationToken);
        await session.CompleteAsync(cancellationToken);
        return page;
    }
}
