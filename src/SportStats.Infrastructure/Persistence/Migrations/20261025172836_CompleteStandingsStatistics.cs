using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SportStats.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CompleteStandingsStatistics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Group",
                schema: "football",
                table: "standing_snapshots",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderCompetitionId",
                schema: "football",
                table: "standing_snapshots",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderSeasonId",
                schema: "football",
                table: "standing_snapshots",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QueryYear",
                schema: "football",
                table: "standing_snapshots",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Stage",
                schema: "football",
                table: "standing_snapshots",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Draws",
                schema: "football",
                table: "standing_rows",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GoalDifference",
                schema: "football",
                table: "standing_rows",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GoalsAgainst",
                schema: "football",
                table: "standing_rows",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GoalsFor",
                schema: "football",
                table: "standing_rows",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Losses",
                schema: "football",
                table: "standing_rows",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Played",
                schema: "football",
                table: "standing_rows",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Points",
                schema: "football",
                table: "standing_rows",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Wins",
                schema: "football",
                table: "standing_rows",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_standing_rows_SnapshotId_Position_TeamId",
                schema: "football",
                table: "standing_rows",
                columns: new[] { "SnapshotId", "Position", "TeamId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_standing_rows_SnapshotId_Position_TeamId",
                schema: "football",
                table: "standing_rows");

            migrationBuilder.DropColumn(
                name: "Group",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropColumn(
                name: "ProviderCompetitionId",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropColumn(
                name: "ProviderSeasonId",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropColumn(
                name: "QueryYear",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropColumn(
                name: "Stage",
                schema: "football",
                table: "standing_snapshots");

            migrationBuilder.DropColumn(
                name: "Draws",
                schema: "football",
                table: "standing_rows");

            migrationBuilder.DropColumn(
                name: "GoalDifference",
                schema: "football",
                table: "standing_rows");

            migrationBuilder.DropColumn(
                name: "GoalsAgainst",
                schema: "football",
                table: "standing_rows");

            migrationBuilder.DropColumn(
                name: "GoalsFor",
                schema: "football",
                table: "standing_rows");

            migrationBuilder.DropColumn(
                name: "Losses",
                schema: "football",
                table: "standing_rows");

            migrationBuilder.DropColumn(
                name: "Played",
                schema: "football",
                table: "standing_rows");

            migrationBuilder.DropColumn(
                name: "Points",
                schema: "football",
                table: "standing_rows");

            migrationBuilder.DropColumn(
                name: "Wins",
                schema: "football",
                table: "standing_rows");
        }
    }
}
