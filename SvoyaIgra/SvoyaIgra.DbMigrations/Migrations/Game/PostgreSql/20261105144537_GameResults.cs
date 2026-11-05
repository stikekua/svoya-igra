using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SvoyaIgra.DbMigrations.Migrations.Game.PostgreSql
{
    /// <inheritdoc />
    public partial class GameResults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GameScoreEvents",
                schema: "Game",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Seq = table.Column<int>(type: "integer", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Round = table.Column<int>(type: "integer", nullable: false),
                    Player = table.Column<int>(type: "integer", nullable: true),
                    Delta = table.Column<int>(type: "integer", nullable: false),
                    ScoreAfter = table.Column<int>(type: "integer", nullable: true),
                    Topic = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Price = table.Column<int>(type: "integer", nullable: true),
                    QuestionType = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    Special = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameScoreEvents", x => new { x.SessionId, x.Seq });
                    table.ForeignKey(
                        name: "FK_GameScoreEvents_GameSessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "Game",
                        principalTable: "GameSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GameSessionPlayers",
                schema: "Game",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Index = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Color = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameSessionPlayers", x => new { x.SessionId, x.Index });
                    table.ForeignKey(
                        name: "FK_GameSessionPlayers_GameSessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "Game",
                        principalTable: "GameSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GameScoreEvents",
                schema: "Game");

            migrationBuilder.DropTable(
                name: "GameSessionPlayers",
                schema: "Game");
        }
    }
}
