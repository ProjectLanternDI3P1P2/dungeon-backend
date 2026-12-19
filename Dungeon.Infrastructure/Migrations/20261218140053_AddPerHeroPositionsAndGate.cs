using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dungeon.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPerHeroPositionsAndGate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "GateDeadline",
                table: "DungeonRuns",
                type: "timestamp with time zone",
                nullable: true
            );

            migrationBuilder.AddColumn<bool>(
                name: "AtGate",
                table: "DungeonRunParticipants",
                type: "boolean",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.AddColumn<int>(
                name: "X",
                table: "DungeonRunParticipants",
                type: "integer",
                nullable: false,
                defaultValue: 0
            );

            migrationBuilder.AddColumn<int>(
                name: "Y",
                table: "DungeonRunParticipants",
                type: "integer",
                nullable: false,
                defaultValue: 0
            );

            // Until now the party shared one place, the run's: each hero starts where it stood.
            migrationBuilder.Sql(
                """
                UPDATE "DungeonRunParticipants" AS participant
                SET "X" = run."HeroX", "Y" = run."HeroY"
                FROM "DungeonRuns" AS run
                WHERE participant."DungeonRunId" = run."DungeonRunId"
                """
            );

            migrationBuilder.CreateIndex(
                name: "IX_DungeonRuns_GateDeadline",
                table: "DungeonRuns",
                column: "GateDeadline",
                filter: "\"GateDeadline\" IS NOT NULL"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_DungeonRuns_GateDeadline", table: "DungeonRuns");

            migrationBuilder.DropColumn(name: "GateDeadline", table: "DungeonRuns");

            migrationBuilder.DropColumn(name: "AtGate", table: "DungeonRunParticipants");

            migrationBuilder.DropColumn(name: "X", table: "DungeonRunParticipants");

            migrationBuilder.DropColumn(name: "Y", table: "DungeonRunParticipants");
        }
    }
}
