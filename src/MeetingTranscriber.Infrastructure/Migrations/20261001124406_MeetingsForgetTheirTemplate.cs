using System;

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MeetingTranscriber.Infrastructure.Migrations
{
    public partial class MeetingsForgetTheirTemplate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_meetings_templates_template_id",
                table: "meetings");

            migrationBuilder.DropIndex(
                name: "ix_meetings_template_id",
                table: "meetings");

            migrationBuilder.DropColumn(
                name: "template_id",
                table: "meetings");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "template_id",
                table: "meetings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_meetings_template_id",
                table: "meetings",
                column: "template_id");

            migrationBuilder.AddForeignKey(
                name: "fk_meetings_templates_template_id",
                table: "meetings",
                column: "template_id",
                principalTable: "templates",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
