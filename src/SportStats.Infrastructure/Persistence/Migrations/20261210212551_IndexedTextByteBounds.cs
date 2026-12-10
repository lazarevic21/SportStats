using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SportStats.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IndexedTextByteBounds : Migration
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

            // Pre-validate existing rows against the same literal byte bounds before adding
            // the checks. A violation raises a clear error naming only the table and column
            // (never the value) and rolls the migration back; data is never repaired or truncated.
            migrationBuilder.Sql("""
                DO $f3$
                BEGIN
                    IF EXISTS (SELECT 1 FROM football.checkpoint_matches WHERE octet_length("IdentityScope") NOT BETWEEN 1 AND 128) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.checkpoint_matches.IdentityScope has values outside 1..128 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.checkpoint_matches WHERE octet_length("ProviderKey") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.checkpoint_matches.ProviderKey has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.checkpoint_matches WHERE octet_length("ProviderMatchId") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.checkpoint_matches.ProviderMatchId has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.coverage_checkpoints WHERE "Group" IS NOT NULL AND octet_length("Group") > 128) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.coverage_checkpoints.Group has values outside NULL or 0..128 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.coverage_checkpoints WHERE octet_length("GroupKey") NOT BETWEEN 1 AND 129) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.coverage_checkpoints.GroupKey has values outside 1..129 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.coverage_checkpoints WHERE octet_length("ProviderKey") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.coverage_checkpoints.ProviderKey has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.coverage_checkpoints WHERE octet_length("Scope") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.coverage_checkpoints.Scope has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.coverage_checkpoints WHERE octet_length("Stage") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.coverage_checkpoints.Stage has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.coverage_checkpoints WHERE octet_length("StageKey") NOT BETWEEN 1 AND 33) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.coverage_checkpoints.StageKey has values outside 1..33 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.coverage_checkpoints WHERE octet_length("TableType") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.coverage_checkpoints.TableType has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.ingestion_batches WHERE octet_length("GroupKey") NOT BETWEEN 1 AND 129) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.ingestion_batches.GroupKey has values outside 1..129 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.ingestion_batches WHERE octet_length("IdempotencyKey") NOT BETWEEN 1 AND 384) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.ingestion_batches.IdempotencyKey has values outside 1..384 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.ingestion_batches WHERE octet_length("ProviderKey") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.ingestion_batches.ProviderKey has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.ingestion_batches WHERE octet_length("Scope") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.ingestion_batches.Scope has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.ingestion_batches WHERE octet_length("Stage") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.ingestion_batches.Stage has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.ingestion_batches WHERE octet_length("TableType") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.ingestion_batches.TableType has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.match_external_ids WHERE octet_length("ExternalId") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.match_external_ids.ExternalId has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.match_external_ids WHERE octet_length("IdentityScope") NOT BETWEEN 1 AND 128) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.match_external_ids.IdentityScope has values outside 1..128 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.match_external_ids WHERE octet_length("ProviderKey") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.match_external_ids.ProviderKey has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.match_versions WHERE octet_length("IdentityScope") NOT BETWEEN 1 AND 128) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.match_versions.IdentityScope has values outside 1..128 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.match_versions WHERE octet_length("ProviderKey") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.match_versions.ProviderKey has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.match_versions WHERE octet_length("ProviderMatchId") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.match_versions.ProviderMatchId has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.matches WHERE octet_length("Status") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.matches.Status has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.season_ingestion_state WHERE octet_length("GroupKey") NOT BETWEEN 1 AND 129) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.season_ingestion_state.GroupKey has values outside 1..129 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.season_ingestion_state WHERE octet_length("ProviderKey") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.season_ingestion_state.ProviderKey has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.season_ingestion_state WHERE octet_length("Scope") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.season_ingestion_state.Scope has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.season_ingestion_state WHERE octet_length("Stage") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.season_ingestion_state.Stage has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.season_ingestion_state WHERE octet_length("TableType") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.season_ingestion_state.TableType has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.standing_snapshots WHERE "Group" IS NOT NULL AND octet_length("Group") > 128) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.standing_snapshots.Group has values outside NULL or 0..128 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.standing_snapshots WHERE "Stage" IS NOT NULL AND octet_length("Stage") > 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.standing_snapshots.Stage has values outside NULL or 0..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.standing_snapshots WHERE octet_length("GroupKey") NOT BETWEEN 1 AND 129) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.standing_snapshots.GroupKey has values outside 1..129 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.standing_snapshots WHERE octet_length("ProviderKey") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.standing_snapshots.ProviderKey has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.standing_snapshots WHERE octet_length("Scope") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.standing_snapshots.Scope has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.standing_snapshots WHERE octet_length("StageKey") NOT BETWEEN 1 AND 33) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.standing_snapshots.StageKey has values outside 1..33 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.standing_snapshots WHERE octet_length("TableType") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.standing_snapshots.TableType has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.team_external_ids WHERE octet_length("ExternalId") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.team_external_ids.ExternalId has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.team_external_ids WHERE octet_length("IdentityScope") NOT BETWEEN 1 AND 128) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.team_external_ids.IdentityScope has values outside 1..128 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM football.team_external_ids WHERE octet_length("ProviderKey") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: football.team_external_ids.ProviderKey has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM platform.competition_external_ids WHERE octet_length("ExternalId") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: platform.competition_external_ids.ExternalId has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM platform.competition_external_ids WHERE octet_length("IdentityScope") NOT BETWEEN 1 AND 128) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: platform.competition_external_ids.IdentityScope has values outside 1..128 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM platform.competition_external_ids WHERE octet_length("ProviderKey") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: platform.competition_external_ids.ProviderKey has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM platform.competitions WHERE octet_length("Code") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: platform.competitions.Code has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM platform.season_external_ids WHERE octet_length("ExternalId") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: platform.season_external_ids.ExternalId has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM platform.season_external_ids WHERE octet_length("IdentityScope") NOT BETWEEN 1 AND 128) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: platform.season_external_ids.IdentityScope has values outside 1..128 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM platform.season_external_ids WHERE octet_length("ProviderKey") NOT BETWEEN 1 AND 64) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: platform.season_external_ids.ProviderKey has values outside 1..64 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM platform.seasons WHERE octet_length("Key") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: platform.seasons.Key has values outside 1..32 bytes';
                    END IF;
                    IF EXISTS (SELECT 1 FROM platform.sports WHERE octet_length("Code") NOT BETWEEN 1 AND 32) THEN
                        RAISE EXCEPTION 'F3 pre-validation failed: platform.sports.Code has values outside 1..32 bytes';
                    END IF;
                END
                $f3$;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_team_external_ids_ExternalId_bytes",
                schema: "football",
                table: "team_external_ids",
                sql: "octet_length(\"ExternalId\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_team_external_ids_IdentityScope_bytes",
                schema: "football",
                table: "team_external_ids",
                sql: "octet_length(\"IdentityScope\") BETWEEN 1 AND 128");

            migrationBuilder.AddCheckConstraint(
                name: "CK_team_external_ids_ProviderKey_bytes",
                schema: "football",
                table: "team_external_ids",
                sql: "octet_length(\"ProviderKey\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_standing_snapshots_Group_bytes",
                schema: "football",
                table: "standing_snapshots",
                sql: "\"Group\" IS NULL OR octet_length(\"Group\") <= 128");

            migrationBuilder.AddCheckConstraint(
                name: "CK_standing_snapshots_GroupKey_bytes",
                schema: "football",
                table: "standing_snapshots",
                sql: "octet_length(\"GroupKey\") BETWEEN 1 AND 129");

            migrationBuilder.AddCheckConstraint(
                name: "CK_standing_snapshots_ProviderKey_bytes",
                schema: "football",
                table: "standing_snapshots",
                sql: "octet_length(\"ProviderKey\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_standing_snapshots_Scope_bytes",
                schema: "football",
                table: "standing_snapshots",
                sql: "octet_length(\"Scope\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_standing_snapshots_Stage_bytes",
                schema: "football",
                table: "standing_snapshots",
                sql: "\"Stage\" IS NULL OR octet_length(\"Stage\") <= 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_standing_snapshots_StageKey_bytes",
                schema: "football",
                table: "standing_snapshots",
                sql: "octet_length(\"StageKey\") BETWEEN 1 AND 33");

            migrationBuilder.AddCheckConstraint(
                name: "CK_standing_snapshots_TableType_bytes",
                schema: "football",
                table: "standing_snapshots",
                sql: "octet_length(\"TableType\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_sports_Code_bytes",
                schema: "platform",
                table: "sports",
                sql: "octet_length(\"Code\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_seasons_Key_bytes",
                schema: "platform",
                table: "seasons",
                sql: "octet_length(\"Key\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_season_ingestion_state_GroupKey_bytes",
                schema: "football",
                table: "season_ingestion_state",
                sql: "octet_length(\"GroupKey\") BETWEEN 1 AND 129");

            migrationBuilder.AddCheckConstraint(
                name: "CK_season_ingestion_state_ProviderKey_bytes",
                schema: "football",
                table: "season_ingestion_state",
                sql: "octet_length(\"ProviderKey\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_season_ingestion_state_Scope_bytes",
                schema: "football",
                table: "season_ingestion_state",
                sql: "octet_length(\"Scope\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_season_ingestion_state_Stage_bytes",
                schema: "football",
                table: "season_ingestion_state",
                sql: "octet_length(\"Stage\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_season_ingestion_state_TableType_bytes",
                schema: "football",
                table: "season_ingestion_state",
                sql: "octet_length(\"TableType\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_season_external_ids_ExternalId_bytes",
                schema: "platform",
                table: "season_external_ids",
                sql: "octet_length(\"ExternalId\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_season_external_ids_IdentityScope_bytes",
                schema: "platform",
                table: "season_external_ids",
                sql: "octet_length(\"IdentityScope\") BETWEEN 1 AND 128");

            migrationBuilder.AddCheckConstraint(
                name: "CK_season_external_ids_ProviderKey_bytes",
                schema: "platform",
                table: "season_external_ids",
                sql: "octet_length(\"ProviderKey\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_matches_Status_bytes",
                schema: "football",
                table: "matches",
                sql: "octet_length(\"Status\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_match_versions_IdentityScope_bytes",
                schema: "football",
                table: "match_versions",
                sql: "octet_length(\"IdentityScope\") BETWEEN 1 AND 128");

            migrationBuilder.AddCheckConstraint(
                name: "CK_match_versions_ProviderKey_bytes",
                schema: "football",
                table: "match_versions",
                sql: "octet_length(\"ProviderKey\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_match_versions_ProviderMatchId_bytes",
                schema: "football",
                table: "match_versions",
                sql: "octet_length(\"ProviderMatchId\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_match_external_ids_ExternalId_bytes",
                schema: "football",
                table: "match_external_ids",
                sql: "octet_length(\"ExternalId\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_match_external_ids_IdentityScope_bytes",
                schema: "football",
                table: "match_external_ids",
                sql: "octet_length(\"IdentityScope\") BETWEEN 1 AND 128");

            migrationBuilder.AddCheckConstraint(
                name: "CK_match_external_ids_ProviderKey_bytes",
                schema: "football",
                table: "match_external_ids",
                sql: "octet_length(\"ProviderKey\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ingestion_batches_GroupKey_bytes",
                schema: "football",
                table: "ingestion_batches",
                sql: "octet_length(\"GroupKey\") BETWEEN 1 AND 129");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ingestion_batches_IdempotencyKey_bytes",
                schema: "football",
                table: "ingestion_batches",
                sql: "octet_length(\"IdempotencyKey\") BETWEEN 1 AND 384");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ingestion_batches_ProviderKey_bytes",
                schema: "football",
                table: "ingestion_batches",
                sql: "octet_length(\"ProviderKey\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ingestion_batches_Scope_bytes",
                schema: "football",
                table: "ingestion_batches",
                sql: "octet_length(\"Scope\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ingestion_batches_Stage_bytes",
                schema: "football",
                table: "ingestion_batches",
                sql: "octet_length(\"Stage\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ingestion_batches_TableType_bytes",
                schema: "football",
                table: "ingestion_batches",
                sql: "octet_length(\"TableType\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_coverage_checkpoints_Group_bytes",
                schema: "football",
                table: "coverage_checkpoints",
                sql: "\"Group\" IS NULL OR octet_length(\"Group\") <= 128");

            migrationBuilder.AddCheckConstraint(
                name: "CK_coverage_checkpoints_GroupKey_bytes",
                schema: "football",
                table: "coverage_checkpoints",
                sql: "octet_length(\"GroupKey\") BETWEEN 1 AND 129");

            migrationBuilder.AddCheckConstraint(
                name: "CK_coverage_checkpoints_ProviderKey_bytes",
                schema: "football",
                table: "coverage_checkpoints",
                sql: "octet_length(\"ProviderKey\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_coverage_checkpoints_Scope_bytes",
                schema: "football",
                table: "coverage_checkpoints",
                sql: "octet_length(\"Scope\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_coverage_checkpoints_Stage_bytes",
                schema: "football",
                table: "coverage_checkpoints",
                sql: "octet_length(\"Stage\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_coverage_checkpoints_StageKey_bytes",
                schema: "football",
                table: "coverage_checkpoints",
                sql: "octet_length(\"StageKey\") BETWEEN 1 AND 33");

            migrationBuilder.AddCheckConstraint(
                name: "CK_coverage_checkpoints_TableType_bytes",
                schema: "football",
                table: "coverage_checkpoints",
                sql: "octet_length(\"TableType\") BETWEEN 1 AND 32");

            migrationBuilder.AddCheckConstraint(
                name: "CK_competitions_Code_bytes",
                schema: "platform",
                table: "competitions",
                sql: "octet_length(\"Code\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_competition_external_ids_ExternalId_bytes",
                schema: "platform",
                table: "competition_external_ids",
                sql: "octet_length(\"ExternalId\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_competition_external_ids_IdentityScope_bytes",
                schema: "platform",
                table: "competition_external_ids",
                sql: "octet_length(\"IdentityScope\") BETWEEN 1 AND 128");

            migrationBuilder.AddCheckConstraint(
                name: "CK_competition_external_ids_ProviderKey_bytes",
                schema: "platform",
                table: "competition_external_ids",
                sql: "octet_length(\"ProviderKey\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_checkpoint_matches_IdentityScope_bytes",
                schema: "football",
                table: "checkpoint_matches",
                sql: "octet_length(\"IdentityScope\") BETWEEN 1 AND 128");

            migrationBuilder.AddCheckConstraint(
                name: "CK_checkpoint_matches_ProviderKey_bytes",
                schema: "football",
                table: "checkpoint_matches",
                sql: "octet_length(\"ProviderKey\") BETWEEN 1 AND 64");

            migrationBuilder.AddCheckConstraint(
                name: "CK_checkpoint_matches_ProviderMatchId_bytes",
                schema: "football",
                table: "checkpoint_matches",
                sql: "octet_length(\"ProviderMatchId\") BETWEEN 1 AND 64");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_team_external_ids_ExternalId_bytes",
                schema: "football",
                table: "team_external_ids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_team_external_ids_IdentityScope_bytes",
                schema: "football",
                table: "team_external_ids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_team_external_ids_ProviderKey_bytes",
                schema: "football",
                table: "team_external_ids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_standing_snapshots_Group_bytes",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropCheckConstraint(
                name: "CK_standing_snapshots_GroupKey_bytes",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropCheckConstraint(
                name: "CK_standing_snapshots_ProviderKey_bytes",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropCheckConstraint(
                name: "CK_standing_snapshots_Scope_bytes",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropCheckConstraint(
                name: "CK_standing_snapshots_Stage_bytes",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropCheckConstraint(
                name: "CK_standing_snapshots_StageKey_bytes",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropCheckConstraint(
                name: "CK_standing_snapshots_TableType_bytes",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropCheckConstraint(
                name: "CK_sports_Code_bytes",
                schema: "platform",
                table: "sports");

            migrationBuilder.DropCheckConstraint(
                name: "CK_seasons_Key_bytes",
                schema: "platform",
                table: "seasons");

            migrationBuilder.DropCheckConstraint(
                name: "CK_season_ingestion_state_GroupKey_bytes",
                schema: "football",
                table: "season_ingestion_state");

            migrationBuilder.DropCheckConstraint(
                name: "CK_season_ingestion_state_ProviderKey_bytes",
                schema: "football",
                table: "season_ingestion_state");

            migrationBuilder.DropCheckConstraint(
                name: "CK_season_ingestion_state_Scope_bytes",
                schema: "football",
                table: "season_ingestion_state");

            migrationBuilder.DropCheckConstraint(
                name: "CK_season_ingestion_state_Stage_bytes",
                schema: "football",
                table: "season_ingestion_state");

            migrationBuilder.DropCheckConstraint(
                name: "CK_season_ingestion_state_TableType_bytes",
                schema: "football",
                table: "season_ingestion_state");

            migrationBuilder.DropCheckConstraint(
                name: "CK_season_external_ids_ExternalId_bytes",
                schema: "platform",
                table: "season_external_ids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_season_external_ids_IdentityScope_bytes",
                schema: "platform",
                table: "season_external_ids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_season_external_ids_ProviderKey_bytes",
                schema: "platform",
                table: "season_external_ids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_matches_Status_bytes",
                schema: "football",
                table: "matches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_match_versions_IdentityScope_bytes",
                schema: "football",
                table: "match_versions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_match_versions_ProviderKey_bytes",
                schema: "football",
                table: "match_versions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_match_versions_ProviderMatchId_bytes",
                schema: "football",
                table: "match_versions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_match_external_ids_ExternalId_bytes",
                schema: "football",
                table: "match_external_ids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_match_external_ids_IdentityScope_bytes",
                schema: "football",
                table: "match_external_ids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_match_external_ids_ProviderKey_bytes",
                schema: "football",
                table: "match_external_ids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ingestion_batches_GroupKey_bytes",
                schema: "football",
                table: "ingestion_batches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ingestion_batches_IdempotencyKey_bytes",
                schema: "football",
                table: "ingestion_batches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ingestion_batches_ProviderKey_bytes",
                schema: "football",
                table: "ingestion_batches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ingestion_batches_Scope_bytes",
                schema: "football",
                table: "ingestion_batches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ingestion_batches_Stage_bytes",
                schema: "football",
                table: "ingestion_batches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ingestion_batches_TableType_bytes",
                schema: "football",
                table: "ingestion_batches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_coverage_checkpoints_Group_bytes",
                schema: "football",
                table: "coverage_checkpoints");

            migrationBuilder.DropCheckConstraint(
                name: "CK_coverage_checkpoints_GroupKey_bytes",
                schema: "football",
                table: "coverage_checkpoints");

            migrationBuilder.DropCheckConstraint(
                name: "CK_coverage_checkpoints_ProviderKey_bytes",
                schema: "football",
                table: "coverage_checkpoints");

            migrationBuilder.DropCheckConstraint(
                name: "CK_coverage_checkpoints_Scope_bytes",
                schema: "football",
                table: "coverage_checkpoints");

            migrationBuilder.DropCheckConstraint(
                name: "CK_coverage_checkpoints_Stage_bytes",
                schema: "football",
                table: "coverage_checkpoints");

            migrationBuilder.DropCheckConstraint(
                name: "CK_coverage_checkpoints_StageKey_bytes",
                schema: "football",
                table: "coverage_checkpoints");

            migrationBuilder.DropCheckConstraint(
                name: "CK_coverage_checkpoints_TableType_bytes",
                schema: "football",
                table: "coverage_checkpoints");

            migrationBuilder.DropCheckConstraint(
                name: "CK_competitions_Code_bytes",
                schema: "platform",
                table: "competitions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_competition_external_ids_ExternalId_bytes",
                schema: "platform",
                table: "competition_external_ids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_competition_external_ids_IdentityScope_bytes",
                schema: "platform",
                table: "competition_external_ids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_competition_external_ids_ProviderKey_bytes",
                schema: "platform",
                table: "competition_external_ids");

            migrationBuilder.DropCheckConstraint(
                name: "CK_checkpoint_matches_IdentityScope_bytes",
                schema: "football",
                table: "checkpoint_matches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_checkpoint_matches_ProviderKey_bytes",
                schema: "football",
                table: "checkpoint_matches");

            migrationBuilder.DropCheckConstraint(
                name: "CK_checkpoint_matches_ProviderMatchId_bytes",
                schema: "football",
                table: "checkpoint_matches");
        }
    }
}
