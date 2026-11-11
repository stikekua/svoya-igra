using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SvoyaIgra.DbMigrations.Migrations.Game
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
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HostPersonId",
                schema: "Game",
                table: "GameSessions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Name",
                schema: "Game",
                table: "GameSessions",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "StartedAt",
                schema: "Game",
                table: "GameSessions",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GameSessionCells",
                schema: "Game",
                columns: table => new
                {
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Round = table.Column<int>(type: "int", nullable: false),
                    TopicOrder = table.Column<int>(type: "int", nullable: false),
                    Level = table.Column<int>(type: "int", nullable: false),
                    TopicId = table.Column<int>(type: "int", nullable: false),
                    QuestionId = table.Column<int>(type: "int", nullable: true),
                    Special = table.Column<int>(type: "int", nullable: false),
                    CatPrice = table.Column<int>(type: "int", nullable: true),
                    TextOverride = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    AnswerOverride = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsChosen = table.Column<bool>(type: "bit", nullable: false),
                    PlayedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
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
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Seq = table.Column<int>(type: "int", nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Round = table.Column<int>(type: "int", nullable: true),
                    TopicOrder = table.Column<int>(type: "int", nullable: true),
                    Level = table.Column<int>(type: "int", nullable: true),
                    QuestionId = table.Column<int>(type: "int", nullable: true)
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
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Index = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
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
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Index = table.Column<int>(type: "int", nullable: false),
                    PersonId = table.Column<int>(type: "int", nullable: false)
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
            migrationBuilder.Sql(@"UPDATE [Game].[GameSessions] SET [StartedAt] = [CreatedAt], [FinishedAt] = [CreatedAt]");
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
