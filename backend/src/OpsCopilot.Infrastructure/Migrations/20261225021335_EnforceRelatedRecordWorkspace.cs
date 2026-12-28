using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OpsCopilot.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EnforceRelatedRecordWorkspace : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddUniqueConstraint(
                name: "AK_Records_WorkspaceId_Id",
                table: "Records",
                columns: new[] { "WorkspaceId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Records_WorkspaceId_RelatedRecordId",
                table: "Records",
                columns: new[] { "WorkspaceId", "RelatedRecordId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Records_Records_WorkspaceId_RelatedRecordId",
                table: "Records",
                columns: new[] { "WorkspaceId", "RelatedRecordId" },
                principalTable: "Records",
                principalColumns: new[] { "WorkspaceId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Records_Records_WorkspaceId_RelatedRecordId",
                table: "Records");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Records_WorkspaceId_Id",
                table: "Records");

            migrationBuilder.DropIndex(
                name: "IX_Records_WorkspaceId_RelatedRecordId",
                table: "Records");
        }
    }
}
