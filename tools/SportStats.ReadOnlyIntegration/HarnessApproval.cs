using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace SportStats.ReadOnlyIntegration;

// Explicit fields intentionally exclude connection-string aliases and provider/environment fallbacks.
internal sealed class HarnessApprovalRequest
{
    public string Scope { get; init; } = "";
    public string TargetHost { get; init; } = "";
    public int TargetPort { get; init; }
    public string Database { get; init; } = "";
    public string Role { get; init; } = "";
    public string Password { get; init; } = "";
    public string ArtifactSha256 { get; init; } = "";
    public string ApprovalDigest { get; init; } = "";
    public string Nonce { get; init; } = "";
    public DateTimeOffset ExpiresUtc { get; init; }
    public string EvidenceReference { get; init; } = "";
    public bool IndependentIdentityVerified { get; init; }
    public bool HbaAndTransportVerified { get; init; }
    public bool LeastPrivilegeVerified { get; init; }
    public bool SchemaVerified { get; init; }
    public bool PrivacyControlsAccepted { get; init; }
    public override string ToString() => "HarnessApprovalRequest [REDACTED]";
}

internal sealed class HarnessConfiguration
{
    private HarnessConfiguration(string connectionString, string database, string role)
        => (ConnectionString, ExpectedDatabase, ExpectedRole) = (connectionString, database, role);

    internal string ConnectionString { get; }
    internal string ExpectedDatabase { get; }
    internal string ExpectedRole { get; }
    internal static HarnessConfiguration CreateValidated(string connectionString, string database, string role)
        => new(connectionString, database, role);
    public override string ToString() => "HarnessConfiguration [REDACTED]";
}

internal static class HarnessApproval
{
    internal const string ApprovedScope = "SPORTSTATS_READONLY_ENDPOINTS_V1";

    internal static HarnessConfiguration Validate(HarnessApprovalRequest request,
        string actualArtifactSha256, DateTimeOffset? nowUtc = null)
    {
        try
        {
            var now = nowUtc ?? DateTimeOffset.UtcNow;
            if (request.Scope != ApprovedScope || request.ExpiresUtc.Offset != TimeSpan.Zero ||
                request.ExpiresUtc <= now || request.ExpiresUtc > now.AddMinutes(15) ||
                !Hex(request.Nonce, 64) || !Hex(request.ArtifactSha256, 64) ||
                !Hex(actualArtifactSha256, 64) ||
                !EqualHex(request.ArtifactSha256, actualArtifactSha256) ||
                !request.IndependentIdentityVerified || !request.HbaAndTransportVerified ||
                !request.LeastPrivilegeVerified || !request.SchemaVerified || !request.PrivacyControlsAccepted ||
                !SafeText(request.EvidenceReference, 128) || !Hex(request.ApprovalDigest, 64))
                throw new InvalidOperationException();
            var connection = BuildConnection(request);
            if (!EqualHex(request.ApprovalDigest, ComputeDigest(request))) throw new InvalidOperationException();
            return HarnessConfiguration.CreateValidated(connection, request.Database, request.Role);
        }
        catch
        {
            throw new InvalidOperationException("Read-only integration authorization refused.");
        }
    }

    // A digest binds operator approval to inputs; it is not a signature or proof of external evidence.
    internal static string ComputeDigest(HarnessApprovalRequest request)
    {
        try
        {
            var canonical = JsonSerializer.Serialize(new
            {
                Scope = request.Scope,
                Connection = BuildConnection(request),
                Artifact = request.ArtifactSha256.ToUpperInvariant(),
                Nonce = request.Nonce.ToUpperInvariant(),
                Expires = request.ExpiresUtc.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                Evidence = request.EvidenceReference,
                request.IndependentIdentityVerified, request.HbaAndTransportVerified,
                request.LeastPrivilegeVerified, request.SchemaVerified, request.PrivacyControlsAccepted
            });
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
        }
        catch { throw new InvalidOperationException("Read-only integration authorization refused."); }
    }

    private static string BuildConnection(HarnessApprovalRequest request)
    {
        if (request.TargetHost is not ("127.0.0.1" or "::1") || request.TargetPort is < 1 or > 65535 ||
            !SafeText(request.Database, 63) || !SafeText(request.Role, 63) ||
            string.IsNullOrWhiteSpace(request.Password) || request.Password.Length > 1024 ||
            request.Password.Any(char.IsControl)) throw new InvalidOperationException();
        return new NpgsqlConnectionStringBuilder
        {
            Host = request.TargetHost, Port = request.TargetPort, Database = request.Database,
            Username = request.Role, Password = request.Password,
            Pooling = false, Enlist = false, Timeout = 5, CommandTimeout = 5,
            CancellationTimeout = 1000, IncludeErrorDetail = false, LogParameters = false,
            PersistSecurityInfo = false, SslMode = SslMode.VerifyFull,
            Options = "-c default_transaction_read_only=on -c statement_timeout=5000 -c lock_timeout=1000"
        }.ConnectionString;
    }

    private static bool SafeText(string value, int maximum) => !string.IsNullOrWhiteSpace(value) &&
        value.Length <= maximum && value == value.Trim() && !value.Any(char.IsControl);
    private static bool Hex(string value, int length) => value is not null && value.Length == length &&
        value.All(Uri.IsHexDigit);
    private static bool EqualHex(string left, string right) => CryptographicOperations.FixedTimeEquals(
        Convert.FromHexString(left), Convert.FromHexString(right));
}
