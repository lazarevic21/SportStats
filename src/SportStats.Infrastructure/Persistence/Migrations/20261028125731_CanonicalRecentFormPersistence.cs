using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SportStats.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CanonicalRecentFormPersistence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The migration runner owns the transaction. Bound waits without changing
            // persistent server configuration or treating partial DDL as success.
            migrationBuilder.Sql("""
                SET LOCAL lock_timeout = '5s';
                SET LOCAL statement_timeout = '60s';
                """);

            // Legacy snapshots retain nullable Stage/Group. Populate their exact
            // null-safe identity before making either new key required; no default
            // can correctly represent every existing scope.
            migrationBuilder.AddColumn<string>(
                name: "GroupKey",
                schema: "football",
                table: "standing_snapshots",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StageKey",
                schema: "football",
                table: "standing_snapshots",
                type: "text",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE football.standing_snapshots
                SET "StageKey" = CASE WHEN "Stage" IS NULL THEN 'N' ELSE 'V' || "Stage" END,
                    "GroupKey" = CASE WHEN "Group" IS NULL THEN 'N' ELSE 'V' || "Group" END;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "GroupKey",
                schema: "football",
                table: "standing_snapshots",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "StageKey",
                schema: "football",
                table: "standing_snapshots",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_standing_snapshots_Id_SeasonId_ProviderKey_TableType_Scope_~",
                schema: "football",
                table: "standing_snapshots",
                columns: new[] { "Id", "SeasonId", "ProviderKey", "TableType", "Scope", "StageKey", "GroupKey" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_seasons_Id_CompetitionId",
                schema: "platform",
                table: "seasons",
                columns: new[] { "Id", "CompetitionId" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_matches_Id_SeasonId_HomeTeamId_AwayTeamId",
                schema: "football",
                table: "matches",
                columns: new[] { "Id", "SeasonId", "HomeTeamId", "AwayTeamId" });

            migrationBuilder.CreateTable(
                name: "checkpoint_matches",
                schema: "football",
                columns: table => new
                {
                    CheckpointId = table.Column<Guid>(type: "uuid", nullable: false),
                    MatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    CheckpointGeneration = table.Column<long>(type: "bigint", nullable: false),
                    VersionGeneration = table.Column<long>(type: "bigint", nullable: false),
                    StateId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderKey = table.Column<string>(type: "text", nullable: false),
                    MatchVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    HomeTeamId = table.Column<Guid>(type: "uuid", nullable: false),
                    AwayTeamId = table.Column<Guid>(type: "uuid", nullable: false),
                    IdentityScope = table.Column<string>(type: "text", nullable: false),
                    ProviderMatchId = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_checkpoint_matches", x => new { x.CheckpointId, x.MatchId });
                    table.CheckConstraint("CK_checkpoint_matches_distinct_teams", "\"HomeTeamId\" <> \"AwayTeamId\"");
                    table.CheckConstraint("CK_checkpoint_matches_generations", "\"VersionGeneration\" >= 0 AND \"VersionGeneration\" <= \"CheckpointGeneration\"");
                });

            migrationBuilder.CreateTable(
                name: "coverage_checkpoints",
                schema: "football",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StateId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderKey = table.Column<string>(type: "text", nullable: false),
                    BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    SnapshotId = table.Column<Guid>(type: "uuid", nullable: false),
                    TableType = table.Column<string>(type: "text", nullable: false),
                    Scope = table.Column<string>(type: "text", nullable: false),
                    Stage = table.Column<string>(type: "text", nullable: false),
                    StageKey = table.Column<string>(type: "text", nullable: false),
                    Group = table.Column<string>(type: "text", nullable: true),
                    GroupKey = table.Column<string>(type: "text", nullable: false),
                    Generation = table.Column<long>(type: "bigint", nullable: false),
                    MappingGeneration = table.Column<long>(type: "bigint", nullable: false),
                    ManifestVersion = table.Column<string>(type: "text", nullable: false),
                    ManifestBaselineId = table.Column<Guid>(type: "uuid", nullable: true),
                    PolicyVersion = table.Column<string>(type: "text", nullable: false),
                    CutoffUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CutoffMeaning = table.Column<string>(type: "text", nullable: false),
                    VerifiedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpectedMatchCount = table.Column<int>(type: "integer", nullable: false),
                    Complete = table.Column<bool>(type: "boolean", nullable: false),
                    Reconciled = table.Column<bool>(type: "boolean", nullable: false),
                    InvalidatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    InvalidationReason = table.Column<string>(type: "text", nullable: true),
                    SuccessorId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_coverage_checkpoints", x => x.Id);
                    table.UniqueConstraint("AK_coverage_checkpoints_Id_StateId_SeasonId_ProviderKey", x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey });
                    table.UniqueConstraint("AK_coverage_checkpoints_Id_StateId_SeasonId_ProviderKey_Genera~", x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.Generation });
                    table.CheckConstraint("CK_coverage_checkpoints_generations", "\"Generation\" >= 0 AND \"MappingGeneration\" >= 0 AND \"ExpectedMatchCount\" >= 0");
                    table.CheckConstraint("CK_coverage_checkpoints_lifecycle", "\"ExpiresAtUtc\" >= \"VerifiedAtUtc\" AND ((\"InvalidatedAtUtc\" IS NULL AND \"InvalidationReason\" IS NULL) OR (\"InvalidatedAtUtc\" IS NOT NULL AND \"InvalidationReason\" IS NOT NULL AND length(\"InvalidationReason\") > 0)) AND (\"SuccessorId\" IS NULL OR (\"SuccessorId\" <> \"Id\" AND \"InvalidatedAtUtc\" IS NOT NULL))");
                    table.CheckConstraint("CK_coverage_checkpoints_scope", "\"StageKey\" = CASE WHEN \"Stage\" IS NULL THEN 'N' ELSE 'V' || \"Stage\" END AND \"GroupKey\" = CASE WHEN \"Group\" IS NULL THEN 'N' ELSE 'V' || \"Group\" END");
                    table.ForeignKey(
                        name: "FK_coverage_checkpoints_coverage_checkpoints_ManifestBaselineI~",
                        columns: x => new { x.ManifestBaselineId, x.StateId, x.SeasonId, x.ProviderKey },
                        principalSchema: "football",
                        principalTable: "coverage_checkpoints",
                        principalColumns: new[] { "Id", "StateId", "SeasonId", "ProviderKey" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_coverage_checkpoints_coverage_checkpoints_SuccessorId_State~",
                        columns: x => new { x.SuccessorId, x.StateId, x.SeasonId, x.ProviderKey },
                        principalSchema: "football",
                        principalTable: "coverage_checkpoints",
                        principalColumns: new[] { "Id", "StateId", "SeasonId", "ProviderKey" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_coverage_checkpoints_standing_snapshots_SnapshotId_SeasonId~",
                        columns: x => new { x.SnapshotId, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.StageKey, x.GroupKey },
                        principalSchema: "football",
                        principalTable: "standing_snapshots",
                        principalColumns: new[] { "Id", "SeasonId", "ProviderKey", "TableType", "Scope", "StageKey", "GroupKey" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "season_ingestion_state",
                schema: "football",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CompetitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderKey = table.Column<string>(type: "text", nullable: false),
                    TableType = table.Column<string>(type: "text", nullable: false),
                    Scope = table.Column<string>(type: "text", nullable: false),
                    Stage = table.Column<string>(type: "text", nullable: false),
                    GroupKey = table.Column<string>(type: "text", nullable: false),
                    Generation = table.Column<long>(type: "bigint", nullable: false),
                    CurrentCheckpointId = table.Column<Guid>(type: "uuid", nullable: true),
                    ManifestBaselineId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_season_ingestion_state", x => x.Id);
                    table.UniqueConstraint("AK_season_ingestion_state_Id_SeasonId_ProviderKey_TableType_Sc~", x => new { x.Id, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.Stage, x.GroupKey });
                    table.CheckConstraint("CK_season_ingestion_state_generation", "\"Generation\" >= 0");
                    table.CheckConstraint("CK_season_ingestion_state_scope", "\"Scope\" IN ('REGULAR_SEASON') AND \"TableType\" IN ('TOTAL','HOME','AWAY') AND \"Stage\" IN ('REGULAR_SEASON','GROUP_STAGE','LAST_16','QUARTER_FINALS','SEMI_FINALS','FINAL','THIRD_PLACE','QUALIFICATION','PRELIMINARY_ROUND','PLAYOFFS') AND (\"GroupKey\" = 'N' OR left(\"GroupKey\",1) = 'V')");
                    table.ForeignKey(
                        name: "FK_season_ingestion_state_coverage_checkpoints_CurrentCheckpoi~",
                        columns: x => new { x.CurrentCheckpointId, x.Id, x.SeasonId, x.ProviderKey, x.Generation },
                        principalSchema: "football",
                        principalTable: "coverage_checkpoints",
                        principalColumns: new[] { "Id", "StateId", "SeasonId", "ProviderKey", "Generation" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_season_ingestion_state_coverage_checkpoints_ManifestBaselin~",
                        columns: x => new { x.ManifestBaselineId, x.Id, x.SeasonId, x.ProviderKey },
                        principalSchema: "football",
                        principalTable: "coverage_checkpoints",
                        principalColumns: new[] { "Id", "StateId", "SeasonId", "ProviderKey" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_season_ingestion_state_seasons_SeasonId_CompetitionId",
                        columns: x => new { x.SeasonId, x.CompetitionId },
                        principalSchema: "platform",
                        principalTable: "seasons",
                        principalColumns: new[] { "Id", "CompetitionId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ingestion_batches",
                schema: "football",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StateId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderKey = table.Column<string>(type: "text", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "text", nullable: false),
                    Stage = table.Column<string>(type: "text", nullable: false),
                    TableType = table.Column<string>(type: "text", nullable: false),
                    Scope = table.Column<string>(type: "text", nullable: false),
                    GroupKey = table.Column<string>(type: "text", nullable: false),
                    Profile = table.Column<string>(type: "text", nullable: false),
                    ProviderCompetitionId = table.Column<string>(type: "text", nullable: false),
                    ProviderSeasonId = table.Column<string>(type: "text", nullable: false),
                    PolicyVersion = table.Column<string>(type: "text", nullable: false),
                    MatchObservation = table.Column<string>(type: "text", nullable: false),
                    MatchEncoding = table.Column<string>(type: "text", nullable: false),
                    MatchDigest = table.Column<string>(type: "text", nullable: false),
                    MatchCaptureStartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    MatchCaptureCompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    MatchProviderRevision = table.Column<string>(type: "text", nullable: true),
                    StandingsObservation = table.Column<string>(type: "text", nullable: false),
                    StandingsEncoding = table.Column<string>(type: "text", nullable: false),
                    StandingsDigest = table.Column<string>(type: "text", nullable: false),
                    StandingsCaptureStartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StandingsCaptureCompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StandingsProviderRevision = table.Column<string>(type: "text", nullable: true),
                    BaselineGeneration = table.Column<long>(type: "bigint", nullable: false),
                    FinalGeneration = table.Column<long>(type: "bigint", nullable: false),
                    Outcome = table.Column<int>(type: "integer", nullable: false),
                    VerifiedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RequestFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ingestion_batches", x => x.Id);
                    table.UniqueConstraint("AK_ingestion_batches_Id_StateId_SeasonId_ProviderKey_FinalGene~", x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.FinalGeneration });
                    table.UniqueConstraint("AK_ingestion_batches_Id_StateId_SeasonId_ProviderKey_TableType~", x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.Stage, x.GroupKey, x.FinalGeneration });
                    table.CheckConstraint("CK_ingestion_batches_capture", "\"MatchCaptureCompletedAtUtc\" >= \"MatchCaptureStartedAtUtc\" AND \"StandingsCaptureCompletedAtUtc\" >= \"StandingsCaptureStartedAtUtc\" AND octet_length(\"MatchObservation\") BETWEEN 1 AND 4194304 AND octet_length(\"StandingsObservation\") BETWEEN 1 AND 4194304");
                    table.CheckConstraint("CK_ingestion_batches_generations", "\"BaselineGeneration\" >= 0 AND \"FinalGeneration\" >= \"BaselineGeneration\"");
                    table.CheckConstraint("CK_ingestion_batches_outcome", "\"Outcome\" IN (0,1,2)");
                    table.CheckConstraint("CK_ingestion_batches_request_fingerprint", "\"RequestFingerprint\" IS NULL OR \"RequestFingerprint\" ~ '^[0-9a-f]{64}$'");
                    table.ForeignKey(
                        name: "FK_ingestion_batches_season_ingestion_state_StateId_SeasonId_P~",
                        columns: x => new { x.StateId, x.SeasonId, x.ProviderKey, x.TableType, x.Scope, x.Stage, x.GroupKey },
                        principalSchema: "football",
                        principalTable: "season_ingestion_state",
                        principalColumns: new[] { "Id", "SeasonId", "ProviderKey", "TableType", "Scope", "Stage", "GroupKey" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "match_versions",
                schema: "football",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StateId = table.Column<Guid>(type: "uuid", nullable: false),
                    SeasonId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderKey = table.Column<string>(type: "text", nullable: false),
                    BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    MatchId = table.Column<Guid>(type: "uuid", nullable: false),
                    HomeTeamId = table.Column<Guid>(type: "uuid", nullable: false),
                    AwayTeamId = table.Column<Guid>(type: "uuid", nullable: false),
                    IdentityScope = table.Column<string>(type: "text", nullable: false),
                    ProviderMatchId = table.Column<string>(type: "text", nullable: false),
                    ObservationIndex = table.Column<int>(type: "integer", nullable: false),
                    Generation = table.Column<long>(type: "bigint", nullable: false),
                    PolicyVersion = table.Column<string>(type: "text", nullable: false),
                    PredecessorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Disposition = table.Column<int>(type: "integer", nullable: false),
                    KickoffUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    KickoffPresence = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: true),
                    StatusPresence = table.Column<int>(type: "integer", nullable: false),
                    HomeGoals = table.Column<int>(type: "integer", nullable: true),
                    HomeGoalsPresence = table.Column<int>(type: "integer", nullable: false),
                    AwayGoals = table.Column<int>(type: "integer", nullable: true),
                    AwayGoalsPresence = table.Column<int>(type: "integer", nullable: false),
                    Duration = table.Column<string>(type: "text", nullable: true),
                    DurationPresence = table.Column<int>(type: "integer", nullable: false),
                    Stage = table.Column<string>(type: "text", nullable: true),
                    StagePresence = table.Column<int>(type: "integer", nullable: false),
                    Group = table.Column<string>(type: "text", nullable: true),
                    GroupPresence = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_match_versions", x => x.Id);
                    table.UniqueConstraint("AK_match_versions_Id_StateId_SeasonId_ProviderKey_MatchId_Home~", x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.MatchId, x.HomeTeamId, x.AwayTeamId, x.IdentityScope, x.ProviderMatchId, x.Generation });
                    table.UniqueConstraint("AK_match_versions_Id_StateId_SeasonId_ProviderKey_MatchId_Iden~", x => new { x.Id, x.StateId, x.SeasonId, x.ProviderKey, x.MatchId, x.IdentityScope, x.ProviderMatchId });
                    table.CheckConstraint("CK_match_versions_AwayGoalsPresence", "\"AwayGoalsPresence\" IN (0,1,2,3) AND ((\"AwayGoalsPresence\" = 2 AND \"AwayGoals\" IS NOT NULL) OR (\"AwayGoalsPresence\" <> 2 AND \"AwayGoals\" IS NULL))");
                    table.CheckConstraint("CK_match_versions_duration", "\"Duration\" IS NULL OR \"Duration\" IN ('REGULAR','EXTRA_TIME','PENALTY_SHOOTOUT')");
                    table.CheckConstraint("CK_match_versions_DurationPresence", "\"DurationPresence\" IN (0,1,2,3) AND ((\"DurationPresence\" = 2 AND \"Duration\" IS NOT NULL) OR (\"DurationPresence\" <> 2 AND \"Duration\" IS NULL))");
                    table.CheckConstraint("CK_match_versions_finished", "\"Status\" IS DISTINCT FROM 3 OR (\"KickoffUtc\" IS NOT NULL AND \"HomeGoals\" IS NOT NULL AND \"AwayGoals\" IS NOT NULL AND \"Duration\" IS NOT NULL AND \"Duration\" = 'REGULAR')");
                    table.CheckConstraint("CK_match_versions_goals", "(\"HomeGoals\" IS NULL OR \"HomeGoals\" >= 0) AND (\"AwayGoals\" IS NULL OR \"AwayGoals\" >= 0)");
                    table.CheckConstraint("CK_match_versions_GroupPresence", "\"GroupPresence\" IN (0,1,2,3) AND ((\"GroupPresence\" = 2 AND \"Group\" IS NOT NULL) OR (\"GroupPresence\" <> 2 AND \"Group\" IS NULL))");
                    table.CheckConstraint("CK_match_versions_HomeGoalsPresence", "\"HomeGoalsPresence\" IN (0,1,2,3) AND ((\"HomeGoalsPresence\" = 2 AND \"HomeGoals\" IS NOT NULL) OR (\"HomeGoalsPresence\" <> 2 AND \"HomeGoals\" IS NULL))");
                    table.CheckConstraint("CK_match_versions_identity", "\"HomeTeamId\" <> \"AwayTeamId\" AND \"ObservationIndex\" >= 0 AND \"Generation\" >= 0 AND (\"PredecessorId\" IS NULL OR \"PredecessorId\" <> \"Id\") AND \"Disposition\" IN (0,1)");
                    table.CheckConstraint("CK_match_versions_KickoffPresence", "\"KickoffPresence\" IN (0,1,2,3) AND ((\"KickoffPresence\" = 2 AND \"KickoffUtc\" IS NOT NULL) OR (\"KickoffPresence\" <> 2 AND \"KickoffUtc\" IS NULL))");
                    table.CheckConstraint("CK_match_versions_stage", "\"Stage\" IS NULL OR \"Stage\" IN ('REGULAR_SEASON','GROUP_STAGE','LAST_16','QUARTER_FINALS','SEMI_FINALS','FINAL','THIRD_PLACE','QUALIFICATION','PRELIMINARY_ROUND','PLAYOFFS')");
                    table.CheckConstraint("CK_match_versions_StagePresence", "\"StagePresence\" IN (0,1,2,3) AND ((\"StagePresence\" = 2 AND \"Stage\" IS NOT NULL) OR (\"StagePresence\" <> 2 AND \"Stage\" IS NULL))");
                    table.CheckConstraint("CK_match_versions_status", "\"Status\" IS NULL OR \"Status\" IN (0,1,2,3,4,5,6)");
                    table.CheckConstraint("CK_match_versions_StatusPresence", "\"StatusPresence\" IN (0,1,2,3) AND ((\"StatusPresence\" = 2 AND \"Status\" IS NOT NULL) OR (\"StatusPresence\" <> 2 AND \"Status\" IS NULL))");
                    table.ForeignKey(
                        name: "FK_match_versions_ingestion_batches_BatchId_StateId_SeasonId_P~",
                        columns: x => new { x.BatchId, x.StateId, x.SeasonId, x.ProviderKey, x.Generation },
                        principalSchema: "football",
                        principalTable: "ingestion_batches",
                        principalColumns: new[] { "Id", "StateId", "SeasonId", "ProviderKey", "FinalGeneration" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_match_versions_match_versions_PredecessorId_StateId_SeasonI~",
                        columns: x => new { x.PredecessorId, x.StateId, x.SeasonId, x.ProviderKey, x.MatchId, x.IdentityScope, x.ProviderMatchId },
                        principalSchema: "football",
                        principalTable: "match_versions",
                        principalColumns: new[] { "Id", "StateId", "SeasonId", "ProviderKey", "MatchId", "IdentityScope", "ProviderMatchId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_match_versions_matches_MatchId_SeasonId_HomeTeamId_AwayTeam~",
                        columns: x => new { x.MatchId, x.SeasonId, x.HomeTeamId, x.AwayTeamId },
                        principalSchema: "football",
                        principalTable: "matches",
                        principalColumns: new[] { "Id", "SeasonId", "HomeTeamId", "AwayTeamId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_match_versions_season_teams_SeasonId_AwayTeamId",
                        columns: x => new { x.SeasonId, x.AwayTeamId },
                        principalSchema: "football",
                        principalTable: "season_teams",
                        principalColumns: new[] { "SeasonId", "TeamId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_match_versions_season_teams_SeasonId_HomeTeamId",
                        columns: x => new { x.SeasonId, x.HomeTeamId },
                        principalSchema: "football",
                        principalTable: "season_teams",
                        principalColumns: new[] { "SeasonId", "TeamId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_standing_snapshots_scope_keys",
                schema: "football",
                table: "standing_snapshots",
                sql: "\"StageKey\" = CASE WHEN \"Stage\" IS NULL THEN 'N' ELSE 'V' || \"Stage\" END AND \"GroupKey\" = CASE WHEN \"Group\" IS NULL THEN 'N' ELSE 'V' || \"Group\" END");

            migrationBuilder.CreateIndex(
                name: "IX_checkpoint_matches_CheckpointId_ProviderKey_IdentityScope_P~",
                schema: "football",
                table: "checkpoint_matches",
                columns: new[] { "CheckpointId", "ProviderKey", "IdentityScope", "ProviderMatchId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_checkpoint_matches_CheckpointId_StateId_SeasonId_ProviderKe~",
                schema: "football",
                table: "checkpoint_matches",
                columns: new[] { "CheckpointId", "StateId", "SeasonId", "ProviderKey", "CheckpointGeneration" });

            migrationBuilder.CreateIndex(
                name: "IX_checkpoint_matches_MatchVersionId_StateId_SeasonId_Provider~",
                schema: "football",
                table: "checkpoint_matches",
                columns: new[] { "MatchVersionId", "StateId", "SeasonId", "ProviderKey", "MatchId", "HomeTeamId", "AwayTeamId", "IdentityScope", "ProviderMatchId", "VersionGeneration" });

            migrationBuilder.CreateIndex(
                name: "IX_coverage_checkpoints_BatchId_StateId_SeasonId_ProviderKey_T~",
                schema: "football",
                table: "coverage_checkpoints",
                columns: new[] { "BatchId", "StateId", "SeasonId", "ProviderKey", "TableType", "Scope", "Stage", "GroupKey", "Generation" });

            migrationBuilder.CreateIndex(
                name: "IX_coverage_checkpoints_ManifestBaselineId_StateId_SeasonId_Pr~",
                schema: "football",
                table: "coverage_checkpoints",
                columns: new[] { "ManifestBaselineId", "StateId", "SeasonId", "ProviderKey" });

            migrationBuilder.CreateIndex(
                name: "IX_coverage_checkpoints_SnapshotId_SeasonId_ProviderKey_TableT~",
                schema: "football",
                table: "coverage_checkpoints",
                columns: new[] { "SnapshotId", "SeasonId", "ProviderKey", "TableType", "Scope", "StageKey", "GroupKey" });

            migrationBuilder.CreateIndex(
                name: "IX_coverage_checkpoints_StateId_Generation",
                schema: "football",
                table: "coverage_checkpoints",
                columns: new[] { "StateId", "Generation" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_coverage_checkpoints_SuccessorId_StateId_SeasonId_ProviderK~",
                schema: "football",
                table: "coverage_checkpoints",
                columns: new[] { "SuccessorId", "StateId", "SeasonId", "ProviderKey" });

            migrationBuilder.CreateIndex(
                name: "IX_ingestion_batches_StateId_IdempotencyKey",
                schema: "football",
                table: "ingestion_batches",
                columns: new[] { "StateId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ingestion_batches_StateId_SeasonId_ProviderKey_TableType_Sc~",
                schema: "football",
                table: "ingestion_batches",
                columns: new[] { "StateId", "SeasonId", "ProviderKey", "TableType", "Scope", "Stage", "GroupKey" });

            migrationBuilder.CreateIndex(
                name: "IX_match_versions_BatchId_IdentityScope_ProviderMatchId",
                schema: "football",
                table: "match_versions",
                columns: new[] { "BatchId", "IdentityScope", "ProviderMatchId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_match_versions_BatchId_MatchId",
                schema: "football",
                table: "match_versions",
                columns: new[] { "BatchId", "MatchId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_match_versions_BatchId_ObservationIndex",
                schema: "football",
                table: "match_versions",
                columns: new[] { "BatchId", "ObservationIndex" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_match_versions_BatchId_StateId_SeasonId_ProviderKey_Generat~",
                schema: "football",
                table: "match_versions",
                columns: new[] { "BatchId", "StateId", "SeasonId", "ProviderKey", "Generation" });

            migrationBuilder.CreateIndex(
                name: "IX_match_versions_MatchId_SeasonId_HomeTeamId_AwayTeamId",
                schema: "football",
                table: "match_versions",
                columns: new[] { "MatchId", "SeasonId", "HomeTeamId", "AwayTeamId" });

            migrationBuilder.CreateIndex(
                name: "IX_match_versions_PredecessorId_StateId_SeasonId_ProviderKey_M~",
                schema: "football",
                table: "match_versions",
                columns: new[] { "PredecessorId", "StateId", "SeasonId", "ProviderKey", "MatchId", "IdentityScope", "ProviderMatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_match_versions_SeasonId_AwayTeamId",
                schema: "football",
                table: "match_versions",
                columns: new[] { "SeasonId", "AwayTeamId" });

            migrationBuilder.CreateIndex(
                name: "IX_match_versions_SeasonId_HomeTeamId",
                schema: "football",
                table: "match_versions",
                columns: new[] { "SeasonId", "HomeTeamId" });

            migrationBuilder.CreateIndex(
                name: "IX_match_versions_StateId_MatchId_Generation",
                schema: "football",
                table: "match_versions",
                columns: new[] { "StateId", "MatchId", "Generation" });

            migrationBuilder.CreateIndex(
                name: "IX_season_ingestion_state_CurrentCheckpointId_Id_SeasonId_Prov~",
                schema: "football",
                table: "season_ingestion_state",
                columns: new[] { "CurrentCheckpointId", "Id", "SeasonId", "ProviderKey", "Generation" });

            migrationBuilder.CreateIndex(
                name: "IX_season_ingestion_state_ManifestBaselineId_Id_SeasonId_Provi~",
                schema: "football",
                table: "season_ingestion_state",
                columns: new[] { "ManifestBaselineId", "Id", "SeasonId", "ProviderKey" });

            migrationBuilder.CreateIndex(
                name: "IX_season_ingestion_state_SeasonId_CompetitionId",
                schema: "football",
                table: "season_ingestion_state",
                columns: new[] { "SeasonId", "CompetitionId" });

            migrationBuilder.CreateIndex(
                name: "IX_season_ingestion_state_SeasonId_ProviderKey_TableType_Scope~",
                schema: "football",
                table: "season_ingestion_state",
                columns: new[] { "SeasonId", "ProviderKey", "TableType", "Scope", "Stage", "GroupKey" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_checkpoint_matches_coverage_checkpoints_CheckpointId_StateI~",
                schema: "football",
                table: "checkpoint_matches",
                columns: new[] { "CheckpointId", "StateId", "SeasonId", "ProviderKey", "CheckpointGeneration" },
                principalSchema: "football",
                principalTable: "coverage_checkpoints",
                principalColumns: new[] { "Id", "StateId", "SeasonId", "ProviderKey", "Generation" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_checkpoint_matches_match_versions_MatchVersionId_StateId_Se~",
                schema: "football",
                table: "checkpoint_matches",
                columns: new[] { "MatchVersionId", "StateId", "SeasonId", "ProviderKey", "MatchId", "HomeTeamId", "AwayTeamId", "IdentityScope", "ProviderMatchId", "VersionGeneration" },
                principalSchema: "football",
                principalTable: "match_versions",
                principalColumns: new[] { "Id", "StateId", "SeasonId", "ProviderKey", "MatchId", "HomeTeamId", "AwayTeamId", "IdentityScope", "ProviderMatchId", "Generation" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_coverage_checkpoints_ingestion_batches_BatchId_StateId_Seas~",
                schema: "football",
                table: "coverage_checkpoints",
                columns: new[] { "BatchId", "StateId", "SeasonId", "ProviderKey", "TableType", "Scope", "Stage", "GroupKey", "Generation" },
                principalSchema: "football",
                principalTable: "ingestion_batches",
                principalColumns: new[] { "Id", "StateId", "SeasonId", "ProviderKey", "TableType", "Scope", "Stage", "GroupKey", "FinalGeneration" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_season_ingestion_state_coverage_checkpoints_CurrentCheckpoi~",
                schema: "football",
                table: "season_ingestion_state");

            migrationBuilder.DropForeignKey(
                name: "FK_season_ingestion_state_coverage_checkpoints_ManifestBaselin~",
                schema: "football",
                table: "season_ingestion_state");

            migrationBuilder.DropTable(
                name: "checkpoint_matches",
                schema: "football");

            migrationBuilder.DropTable(
                name: "match_versions",
                schema: "football");

            migrationBuilder.DropTable(
                name: "coverage_checkpoints",
                schema: "football");

            migrationBuilder.DropTable(
                name: "ingestion_batches",
                schema: "football");

            migrationBuilder.DropTable(
                name: "season_ingestion_state",
                schema: "football");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_standing_snapshots_Id_SeasonId_ProviderKey_TableType_Scope_~",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropCheckConstraint(
                name: "CK_standing_snapshots_scope_keys",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_seasons_Id_CompetitionId",
                schema: "platform",
                table: "seasons");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_matches_Id_SeasonId_HomeTeamId_AwayTeamId",
                schema: "football",
                table: "matches");

            migrationBuilder.DropColumn(
                name: "GroupKey",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropColumn(
                name: "StageKey",
                schema: "football",
                table: "standing_snapshots");
        }
    }
}
