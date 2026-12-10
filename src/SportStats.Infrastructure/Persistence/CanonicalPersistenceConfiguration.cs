using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SportStats.Domain;
using SportStats.Domain.Football;
using SportStats.Domain.Platform;

namespace SportStats.Infrastructure.Persistence;

internal static class CanonicalPersistenceConfiguration
{
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<Season>().HasAlternateKey(x => new { x.Id, x.CompetitionId });
        model.Entity<FootballMatch>().HasAlternateKey(x => new { x.Id, x.SeasonId, x.HomeTeamId, x.AwayTeamId });
        model.Entity<FootballStandingSnapshot>().HasAlternateKey(x => new { x.Id, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.StageKey, x.GroupKey });
        model.Entity<FootballStandingSnapshot>().ToTable("standing_snapshots", "football", t => {
            t.HasCheckConstraint("CK_standing_snapshots_scope_keys", "\"StageKey\" = CASE WHEN \"Stage\" IS NULL THEN 'N' ELSE 'V' || \"Stage\" END AND \"GroupKey\" = CASE WHEN \"Group\" IS NULL THEN 'N' ELSE 'V' || \"Group\" END");
            TextBytes.Required(t, "standing_snapshots", "StageKey", TextByteBounds.StageKey);
            TextBytes.Required(t, "standing_snapshots", "GroupKey", TextByteBounds.GroupKey);
        });

        var state = model.Entity<FootballSeasonIngestionState>();
        state.ToTable("season_ingestion_state", "football", t => {
            t.HasCheckConstraint("CK_season_ingestion_state_generation", "\"Generation\" >= 0");
            t.HasCheckConstraint("CK_season_ingestion_state_scope", "\"Scope\" IN ('REGULAR_SEASON') AND \"TableType\" IN ('TOTAL','HOME','AWAY') AND \"Stage\" IN ('REGULAR_SEASON','GROUP_STAGE','LAST_16','QUARTER_FINALS','SEMI_FINALS','FINAL','THIRD_PLACE','QUALIFICATION','PRELIMINARY_ROUND','PLAYOFFS') AND (\"GroupKey\" = 'N' OR left(\"GroupKey\",1) = 'V')");
            TextBytes.Required(t, "season_ingestion_state", "ProviderKey", TextByteBounds.ProviderKey);
            TextBytes.Required(t, "season_ingestion_state", "TableType", TextByteBounds.ScopeToken);
            TextBytes.Required(t, "season_ingestion_state", "Scope", TextByteBounds.ScopeToken);
            TextBytes.Required(t, "season_ingestion_state", "Stage", TextByteBounds.ScopeToken);
            TextBytes.Required(t, "season_ingestion_state", "GroupKey", TextByteBounds.GroupKey);
        });
        state.HasKey(x => x.Id); state.Property(x => x.Id).ValueGeneratedNever();
        state.HasAlternateKey(x => new { x.Id, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.Stage, x.GroupKey });
        state.HasIndex(x => new { x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.Stage, x.GroupKey }).IsUnique();
        state.Property(x => x.Generation).IsConcurrencyToken();
        state.HasOne<Season>().WithMany().HasForeignKey(x => new { x.SeasonId, x.CompetitionId }).HasPrincipalKey(x => new { x.Id, x.CompetitionId }).OnDelete(DeleteBehavior.Restrict);
        state.HasOne<FootballCoverageCheckpoint>().WithMany().HasForeignKey(x => new { x.CurrentCheckpointId, x.Id, x.SeasonId, x.ProviderKey, x.Generation }).HasPrincipalKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.Generation }).OnDelete(DeleteBehavior.Restrict);
        state.HasOne<FootballCoverageCheckpoint>().WithMany().HasForeignKey(x => new { x.ManifestBaselineId, x.Id, x.SeasonId, x.ProviderKey }).HasPrincipalKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey }).OnDelete(DeleteBehavior.Restrict);

        var batch = model.Entity<FootballIngestionBatch>();
        batch.ToTable("ingestion_batches", "football", t => {
            t.HasCheckConstraint("CK_ingestion_batches_generations", "\"BaselineGeneration\" >= 0 AND \"FinalGeneration\" >= \"BaselineGeneration\"");
            t.HasCheckConstraint("CK_ingestion_batches_outcome", "\"Outcome\" IN (0,1,2)");
            t.HasCheckConstraint("CK_ingestion_batches_request_fingerprint", "\"RequestFingerprint\" IS NULL OR \"RequestFingerprint\" ~ '^[0-9a-f]{64}$'");
            t.HasCheckConstraint("CK_ingestion_batches_capture", "\"MatchCaptureCompletedAtUtc\" >= \"MatchCaptureStartedAtUtc\" AND \"StandingsCaptureCompletedAtUtc\" >= \"StandingsCaptureStartedAtUtc\" AND octet_length(\"MatchObservation\") BETWEEN 1 AND 4194304 AND octet_length(\"StandingsObservation\") BETWEEN 1 AND 4194304");
            TextBytes.Required(t, "ingestion_batches", "ProviderKey", TextByteBounds.ProviderKey);
            TextBytes.Required(t, "ingestion_batches", "TableType", TextByteBounds.ScopeToken);
            TextBytes.Required(t, "ingestion_batches", "Scope", TextByteBounds.ScopeToken);
            TextBytes.Required(t, "ingestion_batches", "Stage", TextByteBounds.ScopeToken);
            TextBytes.Required(t, "ingestion_batches", "GroupKey", TextByteBounds.GroupKey);
            TextBytes.Required(t, "ingestion_batches", "IdempotencyKey", TextByteBounds.IdempotencyKey);
        });
        batch.HasKey(x => x.Id); batch.Property(x => x.Id).ValueGeneratedNever();
        batch.Property(x => x.RequestFingerprint).HasMaxLength(64);
        batch.HasAlternateKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.FinalGeneration });
        batch.HasAlternateKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.Stage, x.GroupKey, x.FinalGeneration });
        batch.HasIndex(x => new { x.StateId, x.IdempotencyKey }).IsUnique();
        batch.HasOne<FootballSeasonIngestionState>().WithMany().HasForeignKey(x => new { x.StateId, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.Stage, x.GroupKey }).HasPrincipalKey(x => new { x.Id, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.Stage, x.GroupKey }).OnDelete(DeleteBehavior.Restrict);

        var version = model.Entity<FootballMatchVersion>();
        version.ToTable("match_versions", "football", t => {
            t.HasCheckConstraint("CK_match_versions_identity", "\"HomeTeamId\" <> \"AwayTeamId\" AND \"ObservationIndex\" >= 0 AND \"Generation\" >= 0 AND (\"PredecessorId\" IS NULL OR \"PredecessorId\" <> \"Id\") AND \"Disposition\" IN (0,1)");
            t.HasCheckConstraint("CK_match_versions_goals", "(\"HomeGoals\" IS NULL OR \"HomeGoals\" >= 0) AND (\"AwayGoals\" IS NULL OR \"AwayGoals\" >= 0)");
            t.HasCheckConstraint("CK_match_versions_status", "\"Status\" IS NULL OR \"Status\" IN (0,1,2,3,4,5,6)");
            t.HasCheckConstraint("CK_match_versions_duration", "\"Duration\" IS NULL OR \"Duration\" IN ('REGULAR','EXTRA_TIME','PENALTY_SHOOTOUT')");
            t.HasCheckConstraint("CK_match_versions_stage", "\"Stage\" IS NULL OR \"Stage\" IN ('REGULAR_SEASON','GROUP_STAGE','LAST_16','QUARTER_FINALS','SEMI_FINALS','FINAL','THIRD_PLACE','QUALIFICATION','PRELIMINARY_ROUND','PLAYOFFS')");
            t.HasCheckConstraint("CK_match_versions_finished", "\"Status\" IS DISTINCT FROM 3 OR (\"KickoffUtc\" IS NOT NULL AND \"HomeGoals\" IS NOT NULL AND \"AwayGoals\" IS NOT NULL AND \"Duration\" IS NOT NULL AND \"Duration\" = 'REGULAR')");
            foreach (var (presence, value) in new[] { ("KickoffPresence", "KickoffUtc"), ("StatusPresence", "Status"), ("HomeGoalsPresence", "HomeGoals"), ("AwayGoalsPresence", "AwayGoals"), ("DurationPresence", "Duration"), ("StagePresence", "Stage"), ("GroupPresence", "Group") })
                t.HasCheckConstraint($"CK_match_versions_{presence}", $"\"{presence}\" IN (0,1,2,3) AND ((\"{presence}\" = 2 AND \"{value}\" IS NOT NULL) OR (\"{presence}\" <> 2 AND \"{value}\" IS NULL))");
            TextBytes.Required(t, "match_versions", "ProviderKey", TextByteBounds.ProviderKey);
            TextBytes.Required(t, "match_versions", "IdentityScope", TextByteBounds.IdentityScope);
            TextBytes.Required(t, "match_versions", "ProviderMatchId", TextByteBounds.ProviderMatchId);
        });
        version.HasKey(x => x.Id); version.Property(x => x.Id).ValueGeneratedNever();
        version.HasAlternateKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.MatchId, x.HomeTeamId, x.AwayTeamId, x.IdentityScope, x.ProviderMatchId, x.Generation });
        version.HasAlternateKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.MatchId, x.IdentityScope, x.ProviderMatchId });
        version.HasIndex(x => new { x.BatchId, x.IdentityScope, x.ProviderMatchId }).IsUnique();
        version.HasIndex(x => new { x.BatchId, x.MatchId }).IsUnique();
        version.HasIndex(x => new { x.BatchId, x.ObservationIndex }).IsUnique();
        version.HasIndex(x => new { x.StateId, x.MatchId, x.Generation });
        version.HasOne<FootballIngestionBatch>().WithMany().HasForeignKey(x => new { x.BatchId, x.StateId, x.SeasonId, x.ProviderKey, x.Generation }).HasPrincipalKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.FinalGeneration }).OnDelete(DeleteBehavior.Restrict);
        version.HasOne<FootballMatch>().WithMany().HasForeignKey(x => new { x.MatchId, x.SeasonId, x.HomeTeamId, x.AwayTeamId }).HasPrincipalKey(x => new { x.Id, x.SeasonId, x.HomeTeamId, x.AwayTeamId }).OnDelete(DeleteBehavior.Restrict);
        version.HasOne<FootballSeasonTeam>().WithMany().HasForeignKey(x => new { x.SeasonId, x.HomeTeamId }).OnDelete(DeleteBehavior.Restrict);
        version.HasOne<FootballSeasonTeam>().WithMany().HasForeignKey(x => new { x.SeasonId, x.AwayTeamId }).OnDelete(DeleteBehavior.Restrict);
        version.HasOne<FootballMatchVersion>().WithMany().HasForeignKey(x => new { x.PredecessorId, x.StateId, x.SeasonId, x.ProviderKey, x.MatchId, x.IdentityScope, x.ProviderMatchId }).HasPrincipalKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.MatchId, x.IdentityScope, x.ProviderMatchId }).OnDelete(DeleteBehavior.Restrict);

        var checkpoint = model.Entity<FootballCoverageCheckpoint>();
        checkpoint.ToTable("coverage_checkpoints", "football", t => {
            t.HasCheckConstraint("CK_coverage_checkpoints_generations", "\"Generation\" >= 0 AND \"MappingGeneration\" >= 0 AND \"ExpectedMatchCount\" >= 0");
            t.HasCheckConstraint("CK_coverage_checkpoints_lifecycle", "\"ExpiresAtUtc\" >= \"VerifiedAtUtc\" AND ((\"InvalidatedAtUtc\" IS NULL AND \"InvalidationReason\" IS NULL) OR (\"InvalidatedAtUtc\" IS NOT NULL AND \"InvalidationReason\" IS NOT NULL AND length(\"InvalidationReason\") > 0)) AND (\"SuccessorId\" IS NULL OR (\"SuccessorId\" <> \"Id\" AND \"InvalidatedAtUtc\" IS NOT NULL))");
            t.HasCheckConstraint("CK_coverage_checkpoints_scope", "\"StageKey\" = CASE WHEN \"Stage\" IS NULL THEN 'N' ELSE 'V' || \"Stage\" END AND \"GroupKey\" = CASE WHEN \"Group\" IS NULL THEN 'N' ELSE 'V' || \"Group\" END");
            TextBytes.Required(t, "coverage_checkpoints", "ProviderKey", TextByteBounds.ProviderKey);
            TextBytes.Required(t, "coverage_checkpoints", "TableType", TextByteBounds.ScopeToken);
            TextBytes.Required(t, "coverage_checkpoints", "Scope", TextByteBounds.ScopeToken);
            TextBytes.Required(t, "coverage_checkpoints", "Stage", TextByteBounds.ScopeToken);
            TextBytes.Required(t, "coverage_checkpoints", "StageKey", TextByteBounds.StageKey);
            TextBytes.Required(t, "coverage_checkpoints", "GroupKey", TextByteBounds.GroupKey);
            TextBytes.Optional(t, "coverage_checkpoints", "Group", TextByteBounds.Group);
        });
        checkpoint.HasKey(x => x.Id); checkpoint.Property(x => x.Id).ValueGeneratedNever();
        checkpoint.HasAlternateKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey });
        checkpoint.HasAlternateKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.Generation });
        checkpoint.HasIndex(x => new { x.StateId, x.Generation }).IsUnique();
        checkpoint.Property(x => x.Stage).IsRequired();
        checkpoint.HasOne<FootballIngestionBatch>().WithMany().HasForeignKey(x => new { x.BatchId, x.StateId, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.Stage, x.GroupKey, x.Generation }).HasPrincipalKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.Stage, x.GroupKey, x.FinalGeneration }).OnDelete(DeleteBehavior.Restrict);
        checkpoint.HasOne<FootballStandingSnapshot>().WithMany().HasForeignKey(x => new { x.SnapshotId, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.StageKey, x.GroupKey }).HasPrincipalKey(x => new { x.Id, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.StageKey, x.GroupKey }).OnDelete(DeleteBehavior.Restrict);
        checkpoint.HasOne<FootballCoverageCheckpoint>().WithMany().HasForeignKey(x => new { x.ManifestBaselineId, x.StateId, x.SeasonId, x.ProviderKey }).HasPrincipalKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey }).OnDelete(DeleteBehavior.Restrict);
        checkpoint.HasOne<FootballCoverageCheckpoint>().WithMany().HasForeignKey(x => new { x.SuccessorId, x.StateId, x.SeasonId, x.ProviderKey }).HasPrincipalKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey }).OnDelete(DeleteBehavior.Restrict);

        var membership = model.Entity<FootballCheckpointMatch>();
        membership.ToTable("checkpoint_matches", "football", t => {
            t.HasCheckConstraint("CK_checkpoint_matches_distinct_teams", "\"HomeTeamId\" <> \"AwayTeamId\"");
            t.HasCheckConstraint("CK_checkpoint_matches_generations", "\"VersionGeneration\" >= 0 AND \"VersionGeneration\" <= \"CheckpointGeneration\"");
            TextBytes.Required(t, "checkpoint_matches", "ProviderKey", TextByteBounds.ProviderKey);
            TextBytes.Required(t, "checkpoint_matches", "IdentityScope", TextByteBounds.IdentityScope);
            TextBytes.Required(t, "checkpoint_matches", "ProviderMatchId", TextByteBounds.ProviderMatchId);
        });
        membership.HasKey(x => new { x.CheckpointId, x.MatchId });
        membership.HasIndex(x => new { x.CheckpointId, x.ProviderKey, x.IdentityScope, x.ProviderMatchId }).IsUnique();
        membership.HasOne<FootballCoverageCheckpoint>().WithMany().HasForeignKey(x => new { x.CheckpointId, x.StateId, x.SeasonId, x.ProviderKey, x.CheckpointGeneration }).HasPrincipalKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.Generation }).OnDelete(DeleteBehavior.Restrict);
        membership.HasOne<FootballMatchVersion>().WithMany().HasForeignKey(x => new { x.MatchVersionId, x.StateId, x.SeasonId, x.ProviderKey, x.MatchId, x.HomeTeamId, x.AwayTeamId, x.IdentityScope, x.ProviderMatchId, x.VersionGeneration }).HasPrincipalKey(x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.MatchId, x.HomeTeamId, x.AwayTeamId, x.IdentityScope, x.ProviderMatchId, x.Generation }).OnDelete(DeleteBehavior.Restrict);

        Immutable(batch); Immutable(version); Immutable(membership);
        foreach (var property in checkpoint.Metadata.GetProperties().Where(p => p.Name is not (nameof(FootballCoverageCheckpoint.InvalidatedAtUtc) or nameof(FootballCoverageCheckpoint.InvalidationReason) or nameof(FootballCoverageCheckpoint.SuccessorId)))) property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }

    private static void Immutable<T>(EntityTypeBuilder<T> builder) where T : class
    {
        foreach (var property in builder.Metadata.GetProperties()) property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}
