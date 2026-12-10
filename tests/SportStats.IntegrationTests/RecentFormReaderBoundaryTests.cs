using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SportStats.Application.Football.Standings;
using SportStats.Infrastructure;
using SportStats.Infrastructure.Persistence.Standings;
using Xunit;

namespace SportStats.IntegrationTests;

public sealed class RecentFormReaderBoundaryTests
{
    [Fact]
    public void InfrastructureRegistrationRetainsStandingsReaderAndNeverRegistersRecentFormReader()
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection().Build());
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(EfRecentFormReader)
            || descriptor.ImplementationType == typeof(EfRecentFormReader));
        var standings = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IStandingsReader));
        Assert.Equal(typeof(EfStandingsReader), standings.ImplementationType);
        var row = new StandingRowResponse(1, new(Guid.NewGuid(), "Synthetic Club"), 0, 0, 0, 0, 0, 0, 0, 0);
        Assert.Equal("unavailable", row.RecentForm.Availability);
        Assert.Equal("match_coverage_unverified", row.RecentForm.Reason);
        Assert.Null(row.RecentForm.Results);
    }
}
