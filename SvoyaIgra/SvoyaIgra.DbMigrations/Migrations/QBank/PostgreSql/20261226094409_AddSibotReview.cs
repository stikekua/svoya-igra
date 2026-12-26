using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SvoyaIgra.DbMigrations.Migrations.QBank.PostgreSql
{
    /// <inheritdoc />
    public partial class AddSibotReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ExternalId",
                schema: "QBank",
                table: "Author",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SibotReview",
                schema: "QBank",
                columns: table => new
                {
                    SibotQuestionId = table.Column<Guid>(type: "uuid", nullable: false),
                    SibotTopicId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    QuestionId = table.Column<int>(type: "integer", nullable: true),
                    FilesSeenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FilesTakenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Note = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SibotReview", x => x.SibotQuestionId);
                    table.ForeignKey(
                        name: "FK_SibotReview_Question_QuestionId",
                        column: x => x.QuestionId,
                        principalSchema: "QBank",
                        principalTable: "Question",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Author_ExternalId",
                schema: "QBank",
                table: "Author",
                column: "ExternalId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SibotReview_QuestionId",
                schema: "QBank",
                table: "SibotReview",
                column: "QuestionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SibotReview",
                schema: "QBank");

            migrationBuilder.DropIndex(
                name: "IX_Author_ExternalId",
                schema: "QBank",
                table: "Author");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                schema: "QBank",
                table: "Author");
        }
    }
}
