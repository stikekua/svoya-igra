using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SvoyaIgra.DbMigrations.Migrations.Game.PostgreSql
{
    /// <inheritdoc />
    public partial class AddSessionSetup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "FinishedAt",
                schema: "Game",
                table: "GameSessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HostPersonId",
                schema: "Game",
                table: "GameSessions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Name",
                schema: "Game",
                table: "GameSessions",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StartedAt",
                schema: "Game",
                table: "GameSessions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GameSessionCells",
                schema: "Game",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Round = table.Column<int>(type: "integer", nullable: false),
                    TopicOrder = table.Column<int>(type: "integer", nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    TopicId = table.Column<int>(type: "integer", nullable: false),
                    QuestionId = table.Column<int>(type: "integer", nullable: true),
                    Special = table.Column<int>(type: "integer", nullable: false),
                    CatPrice = table.Column<int>(type: "integer", nullable: true),
                    TextOverride = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    AnswerOverride = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsChosen = table.Column<bool>(type: "boolean", nullable: false),
                    PlayedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameSessionCells", x => new { x.SessionId, x.Round, x.TopicOrder, x.Level });
                    table.ForeignKey(
                        name: "FK_GameSessionCells_GameSessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "Game",
                        principalTable: "GameSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GameSessionNotes",
                schema: "Game",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Seq = table.Column<int>(type: "integer", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Round = table.Column<int>(type: "integer", nullable: true),
                    TopicOrder = table.Column<int>(type: "integer", nullable: true),
                    Level = table.Column<int>(type: "integer", nullable: true),
                    QuestionId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameSessionNotes", x => new { x.SessionId, x.Seq });
                    table.ForeignKey(
                        name: "FK_GameSessionNotes_GameSessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "Game",
                        principalTable: "GameSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GameSessionTeams",
                schema: "Game",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Index = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameSessionTeams", x => new { x.SessionId, x.Index });
                    table.ForeignKey(
                        name: "FK_GameSessionTeams_GameSessions_SessionId",
                        column: x => x.SessionId,
                        principalSchema: "Game",
                        principalTable: "GameSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GameSessionTeamMembers",
                schema: "Game",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Index = table.Column<int>(type: "integer", nullable: false),
                    PersonId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GameSessionTeamMembers", x => new { x.SessionId, x.Index, x.PersonId });
                    table.ForeignKey(
                        name: "FK_GameSessionTeamMembers_GameSessionTeams_SessionId_Index",
                        columns: x => new { x.SessionId, x.Index },
                        principalSchema: "Game",
                        principalTable: "GameSessionTeams",
                        principalColumns: new[] { "SessionId", "Index" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GameSessionCells_QuestionId",
                schema: "Game",
                table: "GameSessionCells",
                column: "QuestionId");

            migrationBuilder.CreateIndex(
                name: "IX_GameSessionCells_TopicId",
                schema: "Game",
                table: "GameSessionCells",
                column: "TopicId");

            // Sessions from before the board was stored are games already played: read-only, no cells.
            migrationBuilder.Sql(@"UPDATE ""Game"".""GameSessions"" SET ""StartedAt"" = ""CreatedAt"", ""FinishedAt"" = ""CreatedAt""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GameSessionCells",
                schema: "Game");

            migrationBuilder.DropTable(
                name: "GameSessionNotes",
                schema: "Game");

            migrationBuilder.DropTable(
                name: "GameSessionTeamMembers",
                schema: "Game");

            migrationBuilder.DropTable(
                name: "GameSessionTeams",
                schema: "Game");

            migrationBuilder.DropColumn(
                name: "FinishedAt",
                schema: "Game",
                table: "GameSessions");

            migrationBuilder.DropColumn(
                name: "HostPersonId",
                schema: "Game",
                table: "GameSessions");

            migrationBuilder.DropColumn(
                name: "Name",
                schema: "Game",
                table: "GameSessions");

            migrationBuilder.DropColumn(
                name: "StartedAt",
                schema: "Game",
                table: "GameSessions");
        }
    }
}
