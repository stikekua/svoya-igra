using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SvoyaIgra.DbMigrations.Migrations.Game
{
    /// <inheritdoc />
    public partial class AddAway : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AwayAt",
                schema: "Game",
                table: "GameSessions",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AwayPackageId",
                schema: "Game",
                table: "GameSessions",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ExternalId",
                schema: "Game",
                table: "GameSessionNotes",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_GameSessionNotes_SessionId_ExternalId",
                schema: "Game",
                table: "GameSessionNotes",
                columns: new[] { "SessionId", "ExternalId" },
                unique: true,
                filter: "[ExternalId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_GameSessionNotes_SessionId_ExternalId",
                schema: "Game",
                table: "GameSessionNotes");

            migrationBuilder.DropColumn(
                name: "AwayAt",
                schema: "Game",
                table: "GameSessions");

            migrationBuilder.DropColumn(
                name: "AwayPackageId",
                schema: "Game",
                table: "GameSessions");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                schema: "Game",
                table: "GameSessionNotes");
        }
    }
}
