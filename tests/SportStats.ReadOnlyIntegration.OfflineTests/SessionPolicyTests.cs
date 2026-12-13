using SportStats.ReadOnlyIntegration;
using Xunit;

namespace SportStats.ReadOnlyIntegration.OfflineTests;

public sealed class SessionPolicyTests
{
    [Fact]
    public void AdmissionPolicyRejectsPostgreSql18MaintenanceAuthorityAndUnsupportedVersions()
    {
        // Offline policy regression: no SQL is parsed by or sent to a database.
        // The privilege grammar still needs separately authorized live verification.
        Assert.Contains("TRIGGER,MAINTAIN", NpgsqlReadOnlySession.ValidationSql);
        Assert.Contains("BETWEEN 180000 AND 189999", NpgsqlReadOnlySession.ValidationSql);
        Assert.DoesNotContain("LIKE 'pg_%'", NpgsqlReadOnlySession.ValidationSql);
        Assert.Contains("c.relkind IN ('r','p')", NpgsqlReadOnlySession.ValidationSql);
    }
}
