using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dungeon.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDungeonRunReservation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ConfirmedAt",
                table: "DungeonRuns",
                type: "timestamp with time zone",
                nullable: true
            );

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReservedUntil",
                table: "DungeonRuns",
                type: "timestamp with time zone",
                nullable: true
            );

            migrationBuilder.CreateIndex(
                name: "IX_DungeonRuns_AwaitingConfirmation",
                table: "DungeonRuns",
                column: "ReservedUntil",
                filter: "\"ConfirmedAt\" IS NULL AND \"ReservedUntil\" IS NOT NULL"
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DungeonRuns_AwaitingConfirmation",
                table: "DungeonRuns"
            );

            migrationBuilder.DropColumn(name: "ConfirmedAt", table: "DungeonRuns");

            migrationBuilder.DropColumn(name: "ReservedUntil", table: "DungeonRuns");
        }
    }
}
