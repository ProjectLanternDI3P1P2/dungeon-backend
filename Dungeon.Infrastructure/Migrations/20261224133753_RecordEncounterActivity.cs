using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dungeon.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RecordEncounterActivity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CombatStartedAt",
                table: "DungeonRunEncounters",
                type: "timestamp with time zone",
                nullable: true
            );

            migrationBuilder.AddColumn<Guid[]>(
                name: "KnockedOutHeroIds",
                table: "DungeonRunEncounters",
                type: "uuid[]",
                nullable: true
            );

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ResolvedAt",
                table: "DungeonRunEncounters",
                type: "timestamp with time zone",
                nullable: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "CombatStartedAt", table: "DungeonRunEncounters");

            migrationBuilder.DropColumn(name: "KnockedOutHeroIds", table: "DungeonRunEncounters");

            migrationBuilder.DropColumn(name: "ResolvedAt", table: "DungeonRunEncounters");
        }
    }
}
