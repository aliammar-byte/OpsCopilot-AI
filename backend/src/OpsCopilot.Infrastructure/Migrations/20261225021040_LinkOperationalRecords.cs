using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpsCopilot.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class LinkOperationalRecords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "RelatedRecordId",
                table: "Records",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Records_WorkspaceId_Kind_RelatedRecordId",
                table: "Records",
                columns: new[] { "WorkspaceId", "Kind", "RelatedRecordId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Records_WorkspaceId_Kind_RelatedRecordId",
                table: "Records");

            migrationBuilder.DropColumn(
                name: "RelatedRecordId",
                table: "Records");
        }
    }
}
