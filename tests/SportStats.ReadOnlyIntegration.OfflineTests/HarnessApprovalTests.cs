using System.Text.Json;
using System.Text.Json.Nodes;
using SportStats.ReadOnlyIntegration;
using Xunit;

namespace SportStats.ReadOnlyIntegration.OfflineTests;

public sealed class HarnessApprovalTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 23, 0, 0, 0, TimeSpan.Zero);
    private const string Hash = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    internal static HarnessApprovalRequest Approved() => Sign(new HarnessApprovalRequest
    {
        Scope = HarnessApproval.ApprovedScope, TargetHost = "127.0.0.1", TargetPort = 5432,
        Database = "synthetic_database", Role = "synthetic_reader", Password = "synthetic-password",
        ArtifactSha256 = Hash, Nonce = Hash, ExpiresUtc = Now.AddMinutes(5), EvidenceReference = "synthetic-evidence",
        IndependentIdentityVerified = true, HbaAndTransportVerified = true, LeastPrivilegeVerified = true,
        SchemaVerified = true, PrivacyControlsAccepted = true
    });

    private static HarnessApprovalRequest Sign(HarnessApprovalRequest request) => Change(request, "ApprovalDigest", JsonValue.Create(HarnessApproval.ComputeDigest(request))!);
    private static HarnessApprovalRequest Change(HarnessApprovalRequest request, string key, JsonNode value)
    {
        var json = JsonSerializer.SerializeToNode(request)!;
        json[key] = value;
        return json.Deserialize<HarnessApprovalRequest>()!;
    }

    [Fact]
    public void ValidExplicitApprovalBuildsConfigurationWithoutOpeningAConnection()
    {
        var configuration = HarnessApproval.Validate(Approved(), Hash, Now);
        Assert.Equal("HarnessConfiguration [REDACTED]", configuration.ToString());
        Assert.Equal("HarnessApprovalRequest [REDACTED]", Approved().ToString());
    }

    [Theory]
    [InlineData("Scope", "")]
    [InlineData("TargetHost", "localhost")]
    [InlineData("TargetHost", "127.0.0.1,localhost")]
    [InlineData("TargetHost", "/synthetic/socket")]
    [InlineData("Database", " ")]
    [InlineData("Role", "reader\nprivate")]
    [InlineData("Password", "")]
    [InlineData("EvidenceReference", "")]
    [InlineData("Nonce", "bad")]
    [InlineData("ArtifactSha256", "bad")]
    [InlineData("ApprovalDigest", "bad")]
    public void MissingAmbiguousOrChangedInputIsRefusedWithoutReflection(string field, string value)
    {
        var error = Assert.Throws<InvalidOperationException>(() => HarnessApproval.Validate(Change(Approved(), field, JsonValue.Create(value)!), Hash, Now));
        Assert.Equal("Read-only integration authorization refused.", error.Message);
        Assert.Null(error.InnerException);
    }

    [Theory]
    [InlineData("IndependentIdentityVerified")]
    [InlineData("HbaAndTransportVerified")]
    [InlineData("LeastPrivilegeVerified")]
    [InlineData("SchemaVerified")]
    [InlineData("PrivacyControlsAccepted")]
    public void EveryEvidenceAttestationIsRequired(string field)
    {
        var request = Sign(Change(Approved(), field, JsonValue.Create(false)!));
        Assert.Throws<InvalidOperationException>(() => HarnessApproval.Validate(request, Hash, Now));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(16)]
    public void ExpiredOrExcessivelyLongApprovalIsRefused(int minutes)
    {
        var request = Sign(Change(Approved(), "ExpiresUtc", JsonValue.Create(Now.AddMinutes(minutes))!));
        Assert.Throws<InvalidOperationException>(() => HarnessApproval.Validate(request, Hash, Now));
    }

    [Fact]
    public void ArtifactMismatchIsRefused() => Assert.Throws<InvalidOperationException>(() => HarnessApproval.Validate(Approved(), new string('B', 64), Now));

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void InvalidPortIsRefused(int port) => Assert.Throws<InvalidOperationException>(() => HarnessApproval.Validate(Change(Approved(), "TargetPort", JsonValue.Create(port)!), Hash, Now));
}
