using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dungeon.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDungeonRunPresence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DungeonRunConnections",
                columns: table => new
                {
                    ConnectionId = table.Column<string>(
                        type: "character varying(128)",
                        maxLength: 128,
                        nullable: false
                    ),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlayerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectedAt = table.Column<DateTimeOffset>(
                        type: "timestamp with time zone",
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DungeonRunConnections", x => new
                    {
                        x.RunId,
                        x.ConnectionId,
                    });
                    table.ForeignKey(
                        name: "FK_DungeonRunConnections_DungeonRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "DungeonRuns",
                        principalColumn: "DungeonRunId",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "DungeonRunPresence",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlayerId = table.Column<Guid>(type: "uuid", nullable: false),
                    DisconnectedAt = table.Column<DateTimeOffset>(
                        type: "timestamp with time zone",
                        nullable: true
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DungeonRunPresence", x => new { x.RunId, x.PlayerId });
                    table.ForeignKey(
                        name: "FK_DungeonRunPresence_DungeonRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "DungeonRuns",
                        principalColumn: "DungeonRunId",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_DungeonRunConnections_RunId_PlayerId",
                table: "DungeonRunConnections",
                columns: new[] { "RunId", "PlayerId" }
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "DungeonRunConnections");

            migrationBuilder.DropTable(name: "DungeonRunPresence");
        }
    }
}
