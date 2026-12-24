using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dungeon.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class VerifyRunEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ExpectedExplorationEffects",
                table: "DungeonRuns",
                type: "integer",
                nullable: true
            );

            migrationBuilder.AddColumn<bool>(
                name: "CombatStartVerified",
                table: "DungeonRunEncounters",
                type: "boolean",
                nullable: true
            );

            migrationBuilder.AddColumn<bool>(
                name: "IsSimulated",
                table: "DungeonRunEncounters",
                type: "boolean",
                nullable: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "ExpectedExplorationEffects", table: "DungeonRuns");

            migrationBuilder.DropColumn(name: "CombatStartVerified", table: "DungeonRunEncounters");

            migrationBuilder.DropColumn(name: "IsSimulated", table: "DungeonRunEncounters");
        }
    }
}
