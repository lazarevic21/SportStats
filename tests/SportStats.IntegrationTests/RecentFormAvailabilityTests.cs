using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SportStats.Application.Football.Standings;
using Xunit;

namespace SportStats.IntegrationTests;

public sealed class RecentFormAvailabilityTests
{
    private static readonly Guid CompetitionId = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid SeasonId = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly Guid HomeId = Guid.Parse("30000000-0000-0000-0000-000000000001");
    private static readonly Guid AwayId = Guid.Parse("30000000-0000-0000-0000-000000000002");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OfflineCalculationNeverChangesPublicAvailabilityOrWireContract(bool provenanceVerified)
    {
        var kickoff = new DateTime(2026, 10, 25, 15, 0, 0, DateTimeKind.Utc);
        var scope = new RecentFormScope(CompetitionId, SeasonId);
        var candidate = new RecentFormMatchCandidate(Guid.Parse("40000000-0000-0000-0000-000000000001"),
            "101", scope, HomeId, AwayId, kickoff, "FINISHED", 2, 0,
            ScoreDuration: "REGULAR", ProvenanceVerified: provenanceVerified);
        var calculation = RecentFormCalculator.Calculate(scope, new[] { HomeId, AwayId },
            new[] { candidate }, kickoff.AddDays(1));
        Assert.Equal(provenanceVerified, calculation.Succeeded);
        if (provenanceVerified)
        {
            Assert.Equal("W", Assert.Single(calculation.ResultsByTeam[HomeId]).Result);
            Assert.Equal("L", Assert.Single(calculation.ResultsByTeam[AwayId]).Result);
        }

        // The calculated values have no route into the public row's availability gate.
        var row = new StandingRowResponse(2, new(HomeId, "Synthetic Club"), 1, 1, 0, 0, 2, 0, 2, -1);
        var snapshot = new StandingsSnapshotResponse(Guid.Parse("50000000-0000-0000-0000-000000000001"),
            "football-data.org", kickoff.AddMinutes(1), "TOTAL", "REGULAR_SEASON",
            "REGULAR_SEASON", null, "2021", "2502", 2026);
        var reader = new SyntheticReader(row, snapshot);
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:SportStats"] = null }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IStandingsReader>();
                services.AddSingleton<IStandingsReader>(reader);
            });
        });
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
        using var response = await client.GetAsync($"/api/seasons/{SeasonId}/standings");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, reader.Calls);
        Assert.Null(factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("SportStats"));
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = payload.RootElement;
        var item = Assert.Single(root.GetProperty("items").EnumerateArray());
        Assert.Equal(new[] { "position", "team", "played", "wins", "draws", "losses", "goalsFor",
            "goalsAgainst", "goalDifference", "points", "statisticsAvailability", "recentForm" }.Order(),
            item.EnumerateObject().Select(property => property.Name).Order());
        Assert.Equal(2, item.GetProperty("position").GetInt32());
        Assert.Equal(-1, item.GetProperty("points").GetInt32());
        Assert.Equal("available", item.GetProperty("statisticsAvailability").GetString());
        var form = item.GetProperty("recentForm");
        Assert.Equal(new[] { "availability", "reason", "results" },
            form.EnumerateObject().Select(property => property.Name).Order());
        Assert.Equal("unavailable", form.GetProperty("availability").GetString());
        Assert.Equal("match_coverage_unverified", form.GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, form.GetProperty("results").ValueKind);
        Assert.Equal("unverified", root.GetProperty("snapshot").GetProperty("coverage").GetString());
        Assert.Equal("unverified", root.GetProperty("snapshot").GetProperty("freshness").GetString());
    }

    private sealed class SyntheticReader(StandingRowResponse row, StandingsSnapshotResponse snapshot) : IStandingsReader
    {
        public int Calls { get; private set; }

        public Task<StandingsPageResponse> ReadAsync(StandingsPageRequest request, CancellationToken cancellationToken)
        {
            Calls++;
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new StandingsPageResponse(request.SeasonId, snapshot,
                new[] { row }, request.Page, request.PageSize, false));
        }
    }
}
