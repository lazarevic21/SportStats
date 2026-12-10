using System.Security.Cryptography;
using System.Text;

namespace SportStats.ProviderValidation;

/// <summary>Caller-supplied comparison constraints, never authority or proof of currentness.</summary>
public sealed record EvidenceAdmissionExpectations
{
    public Guid? CanonicalCompetitionId { get; init; }
    public Guid? CanonicalSeasonId { get; init; }
    public string? MappingVersion { get; init; }
    public string? CanonicalVersion { get; init; }
    public Guid? SnapshotId { get; init; }
    public string? SnapshotVersion { get; init; }
    public Guid? ManifestId { get; init; }
    public string? ManifestVersion { get; init; }
    public DateTimeOffset? CutoffUtc { get; init; }
    public IReadOnlyList<ExpectedObservationReference>? Observations { get; init; }
    public IReadOnlyList<ObservationCorrectionNotice>? Corrections { get; init; }
}

public sealed record ExpectedObservationReference(int ProviderMatchId, Guid ObservationId);
public enum ObservationCorrectionState { Superseded, Invalidated, Unresolved }
public sealed record ObservationCorrectionNotice(Guid ObservationId, ObservationCorrectionState State,
    Guid? ReplacementObservationId = null);

/// <summary>Future independently trusted verification seam. No implementation or registration exists.
/// A verifier must authenticate these exact content bindings against independently trusted records,
/// including mappings, versions, commit validity, current freshness and correction closure.
/// A digest or caller-supplied assessment cannot itself grant authority.</summary>
public interface ITrustedCanonicalEvidenceVerifier
{
    ValueTask<CanonicalAuthorityAssessment> VerifyAsync(CanonicalAuthorityChallenge challenge,
        CancellationToken cancellationToken = default);
}

/// <summary>All three digests must be bound to one authority decision and evaluation instant.</summary>
public sealed record CanonicalAuthorityChallenge(string StandingsDigest, string MatchesDigest,
    string SidecarDigest, DateTimeOffset EvaluatedAtUtc);
public enum CanonicalAuthorityState { Unknown, Rejected, Verified }
/// <summary>Future verifier output only; the disabled admission component never consumes this type.</summary>
public sealed record CanonicalAuthorityAssessment(CanonicalAuthorityChallenge Challenge,
    CanonicalAuthorityState Authentication, CanonicalAuthorityState Commit,
    CanonicalAuthorityState FreshnessAndCompleteness, CanonicalAuthorityState CorrectionClosure);

/// <summary>Diagnostics about untrusted inputs. No admitted evidence or write/public grant is produced.</summary>
public sealed class EvidenceAdmissionResult
{
    internal EvidenceAdmissionResult(bool structurallyValid, bool contentBound, bool claimsConsistent,
        string? sidecarContentDigest, IReadOnlyList<string> reasons)
    {
        StructurallyValid = structurallyValid;
        ContentBound = contentBound;
        ClaimsConsistent = claimsConsistent;
        SidecarContentDigest = sidecarContentDigest;
        Reasons = reasons;
    }
    public bool StructurallyValid { get; }
    public bool ContentBound { get; }
    public bool ClaimsConsistent { get; }
    public string? SidecarContentDigest { get; }
    public IReadOnlyList<string> Reasons { get; }
    public bool AdmissionEnabled => false;
    public bool IndependentlyAuthenticated => false;
    public bool CanonicallyCommitted => false;
    public bool FreshAndComplete => false;
    public bool Admitted => false;
    public bool AuthorizesPublicRecentForm => false;
}

/// <summary>Pure rejection boundary. Production authority verification is deliberately disabled.
/// Parsing, matching hashes and consistent claims never authenticate or admit canonical evidence.</summary>
public static class EvidenceAdmissionBoundary
{
    public const string SidecarDigestEncoding = "SS-CANONICAL-SIDECAR/1";
    public const int MaximumObservationReferences = 380;
    public const int MaximumCorrectionNotices = 760;

    public static EvidenceAdmissionResult Evaluate(string standingsJson, string matchesJson, string sidecarJson,
        DateTimeOffset evaluatedAtUtc, EvidenceAdmissionExpectations? expectations = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reasons = new SortedSet<string>(StringComparer.Ordinal)
        {
            "admission_disabled", "authority_verifier_unavailable", "canonical_commit_unverified",
            "canonical_freshness_unverified", "correction_history_unverified"
        };
        EvidenceAdmissionResult Result(bool schema, bool binding, bool consistent, string? digest = null) =>
            new(schema, binding, consistent, digest, Array.AsReadOnly(reasons.ToArray()));
        ObservationArtifactV2? standings = null, matches = null;
        CanonicalEvidenceSidecar? sidecar = null;
        try { standings = ObservationArtifactV2Codec.Parse(standingsJson); }
        catch (FormatException) { reasons.Add("invalid_standings_schema"); }
        cancellationToken.ThrowIfCancellationRequested();
        try { matches = ObservationArtifactV2Codec.Parse(matchesJson); }
        catch (FormatException) { reasons.Add("invalid_matches_schema"); }
        cancellationToken.ThrowIfCancellationRequested();
        try { sidecar = CanonicalEvidenceSidecarCodec.Parse(sidecarJson); }
        catch (FormatException) { reasons.Add("invalid_sidecar_schema"); }
        if (standings is null || matches is null || sidecar is null) return Result(false, false, false);

        // These records and arrays are newly parsed locally and are never exposed to callers.
        var digest = ComputeSidecarDigest(sidecar);
        var validation = CanonicalEvidenceSidecarValidator.Validate(sidecar, standings, matches,
            evaluatedAtUtc, cancellationToken: cancellationToken);
        foreach (var code in validation.Reasons) reasons.Add(code);
        var consistent = validation.State != SidecarClaimState.Rejected
            && validation.State != SidecarClaimState.Invalidated
            && validation.Reasons.All(code => code == "independent_authority_unverified" || code == "evidence_unknown");
        void Conflict(string code) { reasons.Add(code); consistent = false; }
        foreach (var decision in Decisions(sidecar))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (decision.Rejection == SidecarRejection.Superseded) Conflict("observation_superseded");
            if (decision.Rejection == SidecarRejection.Conflict) Conflict("unresolved_correction");
            if (decision.Rejection == SidecarRejection.Retracted || decision.State == SidecarClaimState.Invalidated)
                Conflict("evidence_invalidated");
        }

        if (expectations is null)
        {
            reasons.Add("admission_expectations_missing");
            return Result(true, validation.ContentBindingsMatch, false, digest);
        }
        // Snapshot and cap arbitrary caller collections independently of their reported Count.
        ExpectedObservationReference[] references;
        ObservationCorrectionNotice[] corrections;
        try
        {
            references = Snapshot(expectations.Observations, MaximumObservationReferences, cancellationToken);
            corrections = Snapshot(expectations.Corrections, MaximumCorrectionNotices, cancellationToken);
        }
        catch (Exception error) when (error is not OperationCanceledException and not OutOfMemoryException)
        { Conflict("invalid_expectation_context"); return Result(true, validation.ContentBindingsMatch, false, digest); }
        if (references.Length > MaximumObservationReferences || corrections.Length > MaximumCorrectionNotices)
        { Conflict("invalid_expectation_context"); return Result(true, validation.ContentBindingsMatch, false, digest); }
        if (!OptionalToken(expectations.CanonicalVersion) || !OptionalToken(expectations.MappingVersion)
            || !OptionalToken(expectations.SnapshotVersion)
            || !OptionalToken(expectations.ManifestVersion) || expectations.SnapshotId == Guid.Empty
            || expectations.ManifestId == Guid.Empty || expectations.CanonicalCompetitionId == Guid.Empty
            || expectations.CanonicalSeasonId == Guid.Empty
            || expectations.CutoffUtc is DateTimeOffset cutoff && cutoff.Offset != TimeSpan.Zero) Conflict("invalid_expectation_context");
        if (expectations.CanonicalCompetitionId is not null && sidecar.CanonicalCompetitionId != expectations.CanonicalCompetitionId)
            Conflict("canonical_competition_mismatch");
        if (expectations.CanonicalSeasonId is not null && sidecar.CanonicalSeasonId != expectations.CanonicalSeasonId)
            Conflict("canonical_season_mismatch");
        if (expectations.MappingVersion is not null && sidecar.MappingVersion != expectations.MappingVersion)
            Conflict("mapping_version_mismatch");
        if (expectations.CutoffUtc is not null && sidecar.CutoffUtc != expectations.CutoffUtc)
            Conflict("cutoff_mismatch");
        if (expectations.CanonicalVersion is null || expectations.SnapshotId is null || expectations.SnapshotVersion is null
            || expectations.ManifestId is null || expectations.ManifestVersion is null)
            Conflict("expected_version_references_missing");
        if (expectations.CanonicalVersion is not null && sidecar.CanonicalVersion != expectations.CanonicalVersion)
            Conflict("canonical_version_mismatch");
        if (expectations.SnapshotId is not null && sidecar.SnapshotId != expectations.SnapshotId)
            Conflict("snapshot_identity_mismatch");
        if (expectations.SnapshotVersion is not null && sidecar.SnapshotVersion != expectations.SnapshotVersion)
            Conflict("snapshot_version_mismatch");
        if (expectations.ManifestId is not null && sidecar.ManifestId != expectations.ManifestId)
            Conflict("manifest_identity_mismatch");
        if (expectations.ManifestVersion is not null && sidecar.ManifestVersion != expectations.ManifestVersion)
            Conflict("manifest_version_mismatch");
        var expected = new Dictionary<int, Guid>();
        var expectedObservations = new HashSet<Guid>();
        foreach (var reference in references)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reference is null || reference.ProviderMatchId <= 0 || reference.ObservationId == Guid.Empty)
            { Conflict("invalid_expectation_context"); continue; }
            if (!expected.TryAdd(reference.ProviderMatchId, reference.ObservationId)
                || !expectedObservations.Add(reference.ObservationId)) Conflict("observation_reference_conflict");
        }
        if (expectations.Observations is null || expected.Count != sidecar.Fixtures.Length)
            Conflict("observation_reference_incomplete");
        var actualObservations = new HashSet<Guid>();
        foreach (var fixture in sidecar.Fixtures)
        {
            if (fixture.ObservationId is Guid observation) actualObservations.Add(observation);
            if (!expected.TryGetValue(fixture.ProviderMatchId, out var observationId)) Conflict("observation_reference_incomplete");
            else if (fixture.ObservationId != observationId) Conflict("observation_reference_mismatch");
        }
        var noticeIds = new HashSet<Guid>();
        foreach (var notice in corrections)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (notice is null || notice.ObservationId == Guid.Empty || !Enum.IsDefined(notice.State)
                || notice.ReplacementObservationId == Guid.Empty || notice.ReplacementObservationId == notice.ObservationId)
            { Conflict("invalid_expectation_context"); continue; }
            if (!noticeIds.Add(notice.ObservationId)) Conflict("correction_reference_conflict");
            if (!actualObservations.Contains(notice.ObservationId))
            { Conflict("correction_reference_unresolved"); continue; }
            switch (notice.State)
            {
                case ObservationCorrectionState.Superseded: Conflict("observation_superseded"); break;
                case ObservationCorrectionState.Invalidated: Conflict("evidence_invalidated"); break;
                case ObservationCorrectionState.Unresolved: Conflict("unresolved_correction"); break;
            }
        }
        // An empty/absent correction list is not independently authenticated correction closure.
        return Result(true, validation.ContentBindingsMatch, consistent, digest);
    }

    public static string ComputeSidecarDigest(CanonicalEvidenceSidecar sidecar) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(SidecarDigestEncoding + "\n"
            + CanonicalEvidenceSidecarCodec.Serialize(sidecar))));

    private static IEnumerable<SidecarDecision> Decisions(CanonicalEvidenceSidecar sidecar)
    {
        yield return sidecar.MappingAuthority; yield return sidecar.SnapshotAuthority;
        yield return sidecar.ManifestAuthority; yield return sidecar.Invalidation;
        if (sidecar.Freshness is not null) yield return sidecar.Freshness.Decision;
        foreach (var fixture in sidecar.Fixtures)
        {
            yield return fixture.Kickoff; yield return fixture.Status;
            yield return fixture.FullTimeScores; yield return fixture.Duration;
        }
    }

    private static T[] Snapshot<T>(IEnumerable<T>? values, int maximum, CancellationToken token)
    {
        if (values is null) return [];
        var result = new List<T>();
        foreach (var value in values)
        {
            token.ThrowIfCancellationRequested();
            result.Add(value);
            if (result.Count > maximum) break;
        }
        return result.ToArray();
    }
    private static bool OptionalToken(string? value) => value is null || value is { Length: > 0 and <= 128 }
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':');
}
